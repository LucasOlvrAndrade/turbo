using System.Diagnostics;
using Microsoft.Win32;

namespace Turbo.Core.Tweaks;

public enum RegKind { DWord, QWord, String, ExpandString, MultiString, Other }

/// <summary>Resultado da leitura de um valor do registro.</summary>
public readonly record struct RegRead(bool Exists, RegKind Kind, object? Value)
{
    public static readonly RegRead Missing = new(false, RegKind.Other, null);
}

/// <summary>Acesso ao registro. Caminhos no formato "HKLM\SOFTWARE\..." ou "HKCU\...".</summary>
public interface IRegistry
{
    RegRead Read(string path, string name);
    void Write(string path, string name, RegKind kind, object value);
    void Delete(string path, string name);
    /// <summary>Apaga uma chave com tudo o que há dentro. Não faz nada se ela não existir.</summary>
    void DeleteTree(string path);
    IReadOnlyList<string> SubKeys(string path);
}

public interface ICommandRunner
{
    /// <summary>Executa um programa do sistema e devolve o código de saída e a saída padrão.</summary>
    (int Code, string Output) Run(string exe, string args);
}

/// <summary>Tudo o que um ajuste precisa para ler e alterar o sistema. Trocável nos testes.</summary>
public sealed record TweakContext(IRegistry Registry, ICommandRunner Runner)
{
    public static TweakContext Windows() => new(new WindowsRegistry(), new ProcessRunner());
}

public sealed class WindowsRegistry : IRegistry
{
    private static (RegistryKey Hive, string Sub) Split(string path)
    {
        var i = path.IndexOf('\\');
        var hive = (i < 0 ? path : path[..i]).ToUpperInvariant() switch
        {
            "HKLM" => Registry.LocalMachine,
            "HKCU" => Registry.CurrentUser,
            _ => throw new ArgumentException($"Hive desconhecido em {path}"),
        };
        return (hive, i < 0 ? "" : path[(i + 1)..]);
    }

    private static RegKind Map(RegistryValueKind k) => k switch
    {
        RegistryValueKind.DWord => RegKind.DWord,
        RegistryValueKind.QWord => RegKind.QWord,
        RegistryValueKind.String => RegKind.String,
        RegistryValueKind.ExpandString => RegKind.ExpandString,
        RegistryValueKind.MultiString => RegKind.MultiString,
        _ => RegKind.Other,
    };

    private static RegistryValueKind Map(RegKind k) => k switch
    {
        RegKind.DWord => RegistryValueKind.DWord,
        RegKind.QWord => RegistryValueKind.QWord,
        RegKind.String => RegistryValueKind.String,
        RegKind.ExpandString => RegistryValueKind.ExpandString,
        RegKind.MultiString => RegistryValueKind.MultiString,
        _ => throw new NotSupportedException("Tipo de valor de registro não suportado"),
    };

    public RegRead Read(string path, string name)
    {
        var (hive, sub) = Split(path);
        using var key = hive.OpenSubKey(sub, writable: false);
        var value = key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return value is null ? RegRead.Missing : new RegRead(true, Map(key!.GetValueKind(name)), value);
    }

    public void Write(string path, string name, RegKind kind, object value)
    {
        var (hive, sub) = Split(path);
        using var key = hive.CreateSubKey(sub, writable: true);
        key.SetValue(name, value, Map(kind));
    }

    public void Delete(string path, string name)
    {
        var (hive, sub) = Split(path);
        using var key = hive.OpenSubKey(sub, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    public void DeleteTree(string path)
    {
        var (hive, sub) = Split(path);
        if (sub.Count(c => c == '\\') < 3) throw new InvalidOperationException($"Chave ampla demais para apagar: {path}");
        hive.DeleteSubKeyTree(sub, throwOnMissingSubKey: false);
    }

    public IReadOnlyList<string> SubKeys(string path)
    {
        var (hive, sub) = Split(path);
        using var key = hive.OpenSubKey(sub, writable: false);
        return key?.GetSubKeyNames() ?? [];
    }
}

public sealed class ProcessRunner : ICommandRunner
{
    public (int Code, string Output) Run(string exe, string args)
    {
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException($"Não foi possível executar {exe}");
        var output = p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        if (!p.WaitForExit(60000)) { p.Kill(true); return (-1, output); }
        return (p.ExitCode, output);
    }
}
