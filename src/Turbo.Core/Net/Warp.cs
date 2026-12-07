using System.Text.Json;
using System.Text.Json.Nodes;
using Turbo.Core.Tweaks;

namespace Turbo.Core.Net;

public enum WarpState { NotInstalled, Disconnected, Connecting, Connected, Unknown }

/// <summary>Resultado da comparação: o mesmo servidor medido pela rota da operadora e pelo WARP.</summary>
public sealed record RouteComparison(ProbeResult Direct, ProbeResult Warp)
{
    /// <summary>Ganho no ping típico (positivo = WARP mais rápido).</summary>
    public double? Gain => Direct.Median - Warp.Median;
}

public enum RouteChoice { Direct, Warp, Tie, Failed }

/// <summary>
/// Cloudflare WARP (grátis) pelo warp-cli: liga, desliga e compara a rota até um servidor com e sem o túnel.
/// O Turbo nunca deixa o WARP ligado por conta própria: a comparação devolve o estado de antes.
/// </summary>
public sealed class Warp(ICommandRunner runner, string? cliPath = null)
{
    public static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Cloudflare", "Cloudflare WARP", "warp-cli.exe");
    public const string WingetId = "Cloudflare.Warp";

    public string Cli { get; } = cliPath ?? DefaultPath;
    public bool Installed => File.Exists(Cli);

    public static Warp Windows() => new(new ProcessRunner());

    private (int Code, string Output) Run(string args) => runner.Run(Cli, "--accept-tos " + args);

    /// <summary>Lê o estado pelo JSON do warp-cli ({"status": "Connected"}).</summary>
    public static WarpState ParseStatus(string json)
    {
        try
        {
            var status = JsonNode.Parse(json)?["status"]?.GetValue<string>() ?? "";
            return status switch
            {
                "Connected" => WarpState.Connected,
                "Connecting" => WarpState.Connecting,
                "Disconnected" => WarpState.Disconnected,
                _ => WarpState.Unknown,
            };
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return WarpState.Unknown; }
    }

    /// <summary>Precisa de cadastro (primeira vez, ou depois de reinstalar).</summary>
    public static bool MissingRegistration(string output) => output.Contains("Registration Missing", StringComparison.OrdinalIgnoreCase)
        || output.Contains("Missing registration", StringComparison.OrdinalIgnoreCase);

    public WarpState Status()
    {
        if (!Installed) return WarpState.NotInstalled;
        var r = Run("--json status");
        if (MissingRegistration(r.Output)) return WarpState.Disconnected;
        return ParseStatus(r.Output);
    }

    /// <summary>Modo de operação: só "warp", "warp+doh", "warp+dot" e "tunnel_only" criam o túnel; os outros só mexem no DNS.</summary>
    public static bool TunnelMode(string mode) => mode is "warp" or "warp+doh" or "warp+dot" or "tunnel_only";

    public string? Mode()
    {
        try { return JsonNode.Parse(Run("--json settings").Output)?["settings"]?["operation_mode"]?.GetValue<string>(); }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <summary>Liga e espera o túnel subir. Devolve o motivo da falha, ou nulo.</summary>
    public string? Connect(TimeSpan? timeout = null)
    {
        if (!Installed) return "O Cloudflare WARP não está instalado.";
        var r = Run("connect");
        if (MissingRegistration(r.Output) || MissingRegistration(Run("--json status").Output))
        {
            // primeira vez: cadastra o aparelho (conta gratuita, anônima) e tenta de novo
            if (!Run("registration new").Output.Contains("Success", StringComparison.OrdinalIgnoreCase))
                return "Não foi possível cadastrar o WARP neste PC.";
            Run("connect");
        }
        if (Mode() is { } mode && !TunnelMode(mode))
            return $"O WARP está no modo \"{mode}\", que só muda o DNS. Para a rota passar pela Cloudflare, use o modo WARP no aplicativo dele.";

        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(20));
        while (DateTime.UtcNow < until)
        {
            if (Status() == WarpState.Connected) return null;
            Thread.Sleep(500);
        }
        return "O WARP não conectou em 20 segundos. Uma VPN ligada ou um firewall pode estar bloqueando.";
    }

    public void Disconnect()
    {
        if (!Installed) return;
        Run("disconnect");
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < until && Status() is WarpState.Connected or WarpState.Connecting) Thread.Sleep(300);
    }

    /// <summary>
    /// Mede o servidor pela rota normal e pelo WARP, nessa ordem, e volta ao estado de antes.
    /// <paramref name="measure"/> é o teste de latência (trocável nos testes).
    /// </summary>
    public (RouteComparison? Result, string? Error) Compare(Func<ProbeResult> measure, Action<string>? progress = null)
    {
        var before = Status();
        try
        {
            if (before is WarpState.Connected or WarpState.Connecting)
            {
                progress?.Invoke("Desligando o WARP para medir a rota normal");
                Disconnect();
            }
            progress?.Invoke("Medindo pela rota da operadora");
            var direct = measure();

            progress?.Invoke("Ligando o WARP");
            if (Connect() is { } error) return (null, error);
            Thread.Sleep(1500); // deixa a rota assentar antes de medir
            progress?.Invoke("Medindo pelo WARP");
            var warp = measure();
            return (new RouteComparison(direct, warp), null);
        }
        finally
        {
            var connected = Status() == WarpState.Connected;
            if (before is WarpState.Connected or WarpState.Connecting) { if (!connected) Run("connect"); }
            else if (connected) Disconnect();
        }
    }

    /// <summary>
    /// Qual rota usar. O WARP só ganha com vantagem clara: 5 ms a menos no ping típico, ou menos perda e variação sem piorar o ping.
    /// Diferenças menores que isso não se sentem no jogo e não compensam passar tudo pela Cloudflare.
    /// </summary>
    public static RouteChoice Choose(RouteComparison c)
    {
        if (c.Direct.Median is not { } d || c.Warp.Median is not { } w)
            return c.Direct.Median is null && c.Warp.Median is not null ? RouteChoice.Warp
                : c.Warp.Median is null && c.Direct.Median is not null ? RouteChoice.Direct : RouteChoice.Failed;

        var steadierWarp = c.Warp.Loss + 2 < c.Direct.Loss || (c.Warp.Jitter ?? 0) + 5 < (c.Direct.Jitter ?? 0);
        var steadierDirect = c.Direct.Loss + 2 < c.Warp.Loss || (c.Direct.Jitter ?? 0) + 5 < (c.Warp.Jitter ?? 0);
        if (d - w >= 5 && !steadierDirect) return RouteChoice.Warp;
        if (steadierWarp && w - d < 5) return RouteChoice.Warp;
        if (w - d >= 5 || steadierDirect) return RouteChoice.Direct;
        return RouteChoice.Tie;
    }
}
