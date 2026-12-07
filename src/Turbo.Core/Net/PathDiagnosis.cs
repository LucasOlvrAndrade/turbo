using System.Globalization;

namespace Turbo.Core.Net;

/// <summary>Uma medida: quando (segundos desde o início) e quanto demorou. Nulo = sem resposta.</summary>
public readonly record struct Sample(double At, double? Ms);

/// <summary>Resumo de um trecho do caminho.</summary>
public sealed record SegmentStats(int Count, double? Median, double? P95, double? Jitter, double Loss, IReadOnlyList<double> Spikes)
{
    public static SegmentStats Empty { get; } = new(0, null, null, null, 0, []);

    /// <summary>Um pico é uma resposta bem mais lenta que o normal do trecho: no Wi-Fi, 30 ms a mais já se sente no jogo.</summary>
    public static double SpikeThreshold(double median) => median + Math.Max(30, median * 0.5);

    /// <summary>Picos seguidos (a menos de 2 s um do outro) contam como um só evento.</summary>
    public const double MergeSeconds = 2;

    public static SegmentStats From(IReadOnlyList<Sample> samples)
    {
        if (samples.Count == 0) return Empty;
        var ok = samples.Where(s => s.Ms is not null).Select(s => s.Ms!.Value).ToList();
        var loss = 100.0 * (samples.Count - ok.Count) / samples.Count;
        if (ok.Count == 0) return new(samples.Count, null, null, null, loss, []);

        var sorted = ok.Order().ToList();
        var median = sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
        var p95 = sorted[Math.Clamp((int)Math.Ceiling(sorted.Count * 0.95) - 1, 0, sorted.Count - 1)];
        double? jitter = ok.Count < 2 ? null : ok.Zip(ok.Skip(1), (a, b) => Math.Abs(b - a)).Average();

        // guarda o início de cada evento: um pico longo não vira vários
        return new(samples.Count, median, p95, jitter, loss, MergeEvents(samples, SpikeThreshold(median)));
    }

    private static List<double> MergeEvents(IReadOnlyList<Sample> samples, double limit)
    {
        var events = new List<double>();
        double last = double.NegativeInfinity;
        foreach (var s in samples)
        {
            if (s.Ms is not null && s.Ms <= limit) continue;
            if (s.At - last > MergeSeconds) events.Add(s.At);
            last = s.At;
        }
        return events;
    }

    /// <summary>"Ruim" o bastante para atrapalhar uma partida.</summary>
    public bool Bad => Count > 0 && (Loss >= 1 || Spikes.Count >= 3 || P95 - Median >= 25 || Jitter >= 12);

    /// <summary>Algum pico ou perda, mas pouco.</summary>
    public bool Shaky => Count > 0 && !Bad && (Loss > 0 || Spikes.Count > 0 || Jitter >= 5);
}

public enum Verdict { Ok, Shaky, Local, Isp, Route }

/// <summary>Conclusão do diagnóstico, em linguagem de quem joga.</summary>
public sealed record Diagnosis(Verdict Verdict, string Title, string Detail, IReadOnlyList<string> Tips, bool Periodic);

/// <summary>
/// Separa o caminho em três trechos (PC → roteador, roteador → operadora, operadora → servidor) e diz onde está o problema.
/// Regra principal: um trecho só é culpado se o problema aparece nele e em todos os seguintes, porque tudo que passa por ele passa adiante.
/// </summary>
public static class PathDiagnosis
{
    /// <summary>
    /// Picos que se repetem a cada ~60 s no trecho local são a assinatura da busca de redes do Windows (WLAN AutoConfig).
    /// Exige três eventos com intervalos de 45 a 75 s entre si.
    /// </summary>
    public static bool IsPeriodic(IReadOnlyList<double> events)
    {
        if (events.Count < 3) return false;
        var gaps = events.Zip(events.Skip(1), (a, b) => b - a).ToList();
        var regular = gaps.Count(g => g is >= 45 and <= 75);
        return regular >= 2 && regular >= gaps.Count * 0.6;
    }

    public static Diagnosis Diagnose(SegmentStats local, SegmentStats isp, SegmentStats server, string serverName, WifiInfo? wifi, bool cable)
    {
        var tips = new List<string>();
        var periodic = IsPeriodic(local.Spikes);
        var where = cable ? "na rede de casa (entre o PC e o roteador)" : "no Wi-Fi (entre o PC e o roteador)";

        if (local.Count > 0 && local.Bad)
        {
            if (periodic)
                tips.Add("Os picos se repetem a cada ~1 minuto: é a busca automática de redes do Windows, que pausa o Wi-Fi por um instante. No Modo Jogo, ligue \"Pausar a busca de redes do Wi-Fi\": ela fica parada só durante a partida.");
            if (wifi is not null) tips.AddRange(WifiTips(wifi));
            if (!cable) tips.Add("Aplique \"Wi-Fi sem economia de energia\" (aqui embaixo ou em Otimizações): a placa para de cochilar entre pacotes.");
            if (cable) tips.Add("Mesmo no cabo: troque o cabo e a porta do roteador, e reinicie o roteador. Cabo velho ou mal encaixado perde pacotes.");
            else
            {
                tips.Add("O que mais resolve: cabo de rede. Se o roteador está longe, um adaptador de rede pela tomada (powerline) leva o cabo até o PC.");
                tips.Add("Downloads, streaming e outros aparelhos usando a rede ao mesmo tempo pioram o Wi-Fi. Feche o que puder durante a partida.");
            }
            return new(Verdict.Local, $"O problema está {where}",
                $"Até o roteador, que deveria responder em poucos ms sem falhar: {Summary(local)}. Tudo que você manda para o jogo passa por esse trecho, então os picos chegam ao servidor também.",
                tips, periodic);
        }

        var serverBad = server.Count > 0 && (server.Bad || !server.Median.HasValue);
        if (serverBad && isp.Count > 0 && isp.Bad)
        {
            tips.Add("Desligue o modem/ONT da operadora da tomada por 30 segundos e ligue de novo.");
            tips.Add("Se continuar, ligue para a operadora e diga que há perda de pacotes logo no primeiro equipamento deles. Este diagnóstico mostra isso.");
            tips.Add("Repita o teste em outro horário: se só piora à noite, a rede da operadora está congestionada.");
            return new(Verdict.Isp, "O problema começa na operadora",
                $"Sua rede de casa está boa ({Summary(local)}), mas o primeiro equipamento da operadora já mostra perda ou picos ({Summary(isp)}), que seguem até o servidor ({Summary(server)}).",
                tips, periodic);
        }

        if (serverBad)
        {
            tips.Add("Uma rota alternativa pode desviar desse trecho: compare com o Cloudflare WARP em \"Rota alternativa\", mais abaixo nesta tela.");
            tips.Add("Repita o teste em outro horário e com outra região: se só um destino piora, o problema é a rota até ele, não a sua internet.");
            return new(Verdict.Route, $"O problema está no caminho até {serverName}",
                $"Sua rede de casa ({Summary(local)}) e a entrada da operadora estão estáveis, mas a rota até o servidor tem perda ou picos ({Summary(server)}).",
                tips, periodic);
        }

        if (local.Shaky || server.Shaky)
        {
            if (wifi is not null) tips.AddRange(WifiTips(wifi));
            return new(Verdict.Shaky, "Conexão boa, com pequenos picos",
                $"Nada que derrube uma partida, mas há alguns picos: até o roteador {Summary(local)}; até {serverName} {Summary(server)}.",
                tips, periodic);
        }

        if (wifi is not null) tips.AddRange(WifiTips(wifi).Take(1));
        return new(Verdict.Ok, "Conexão estável",
            $"Até o roteador {Summary(local)}; até {serverName} {Summary(server)}. Se o jogo ainda trava, o problema não é a conexão neste momento: teste de novo durante a partida.",
            tips, periodic);
    }

    /// <summary>Dicas tiradas do estado do Wi-Fi: sinal, banda e vizinhos no mesmo canal.</summary>
    public static IEnumerable<string> WifiTips(WifiInfo wifi)
    {
        if (wifi.SignalPercent < 60)
            yield return $"Sinal fraco ({wifi.SignalPercent}%{(wifi.Rssi is { } r ? $", {r} dBm" : "")}). Aproxime o PC do roteador, tire obstáculos do caminho ou use um repetidor em modo cabeado (mesh).";
        if (wifi.Band == WifiBand.Ghz24)
            yield return "Você está em 2,4 GHz, a faixa mais disputada e lenta. Se o roteador tem 5 GHz (geralmente uma rede com \"5G\" no nome), conecte nela.";
        var competing = wifi.Competing.Count;
        if (competing >= 3)
        {
            var best = Wifi.BestChannel(wifi);
            yield return best != wifi.Channel
                ? $"{competing} redes vizinhas disputam o canal {wifi.Channel}. No painel do roteador, troque para o canal {best}, o menos ocupado agora."
                : $"{competing} redes vizinhas disputam o canal {wifi.Channel}, e os outros canais estão tão cheios quanto. A faixa de 5 GHz costuma estar mais livre.";
        }
    }

    public static string Summary(SegmentStats s)
    {
        if (s.Count == 0) return "sem medida";
        if (s.Median is not { } m) return "sem resposta";
        var parts = new List<string> { $"{Ms(m)} típico" };
        if (s.Loss > 0) parts.Add(s.Loss.ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + "% de perda");
        if (s.Spikes.Count > 0) parts.Add(s.Spikes.Count == 1 ? "1 pico" : $"{s.Spikes.Count} picos");
        if (s.P95 is { } p && p - m >= 10) parts.Add($"até {Ms(p)}");
        return string.Join(", ", parts);
    }

    private static string Ms(double v) => v.ToString(v < 10 ? "0.0" : "0", CultureInfo.InvariantCulture).Replace('.', ',') + " ms";
}
