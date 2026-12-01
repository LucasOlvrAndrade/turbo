using System.Management;
using Microsoft.Win32;

namespace Turbo.Core.Hardware;

public sealed record GpuInfo(string Name, string? DriverVersion, DateTime? DriverDate, int? RefreshRate, string? Resolution);
public sealed record MemoryModule(long Bytes, int SmbiosType, int Speed, int ConfiguredSpeed, string? Manufacturer, string? PartNumber, string? Slot);
public sealed record DiskInfo(string Name, long Bytes, string? Media, string? Bus);

public sealed record SystemInfo(
    string Cpu, string CpuVendor, int Cores, int Threads, bool? VirtualizationFirmware,
    string Os, string? DisplayVersion, int Build,
    string Maker, string Model, string Board, string BoardMaker, string? BiosVersion, DateTime? BiosDate,
    IReadOnlyList<GpuInfo> Gpus, IReadOnlyList<MemoryModule> Memory, IReadOnlyList<DiskInfo> Disks)
{
    public long MemoryBytes => Memory.Sum(m => m.Bytes);
    public string? MemoryType => Memory.Select(m => Formatting.MemoryType(m.SmbiosType)).FirstOrDefault(t => t is not null);
    public int MemorySpeed => Memory.Count == 0 ? 0 : Memory.Max(m => m.ConfiguredSpeed);
}

/// <summary>Inventário do computador lido por WMI. A leitura leva alguns segundos e fica em cache.</summary>
public static class SystemInfoReader
{
    private static Task<SystemInfo>? _cache;

    public static Task<SystemInfo> GetAsync(bool refresh = false)
    {
        if (refresh || _cache is null || _cache.IsFaulted) _cache = Task.Run(Read);
        return _cache;
    }

    private static IEnumerable<ManagementBaseObject> Query(string wql, string scope = @"root\cimv2")
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, wql);
            return searcher.Get().Cast<ManagementBaseObject>().ToList();
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return [];
        }
    }

    private static string Str(ManagementBaseObject o, string name) => (o[name] as string ?? "").Trim();
    private static int Int(ManagementBaseObject o, string name) => o[name] is null ? 0 : Convert.ToInt32(o[name]);
    private static long Long(ManagementBaseObject o, string name) => o[name] is null ? 0 : Convert.ToInt64(o[name]);

    private static DateTime? Date(ManagementBaseObject o, string name)
    {
        try { return o[name] is string s && s.Length >= 8 ? ManagementDateTimeConverter.ToDateTime(s) : null; }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    private static readonly Dictionary<int, string> MediaTypes = new() { [3] = "HDD", [4] = "SSD", [5] = "SCM" };
    private static readonly Dictionary<int, string> BusTypes = new() { [7] = "USB", [8] = "RAID", [11] = "SATA", [17] = "NVMe" };

    private static SystemInfo Read()
    {
        var cpu = Query("SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors, VirtualizationFirmwareEnabled FROM Win32_Processor").FirstOrDefault();
        var os = Query("SELECT Caption, BuildNumber FROM Win32_OperatingSystem").FirstOrDefault();
        var cs = Query("SELECT Manufacturer, Model FROM Win32_ComputerSystem").FirstOrDefault();
        var bb = Query("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        var bios = Query("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();

        var gpus = Query("SELECT Name, DriverVersion, DriverDate, CurrentRefreshRate, CurrentHorizontalResolution, CurrentVerticalResolution FROM Win32_VideoController")
            .Select(g => new GpuInfo(Str(g, "Name"), Str(g, "DriverVersion") is { Length: > 0 } v ? v : null, Date(g, "DriverDate"),
                Int(g, "CurrentRefreshRate") is > 0 and var hz ? hz : null,
                Int(g, "CurrentHorizontalResolution") > 0 ? $"{Int(g, "CurrentHorizontalResolution")}x{Int(g, "CurrentVerticalResolution")}" : null))
            .Where(g => g.Name.Length > 0).ToList();

        var memory = Query("SELECT Capacity, SMBIOSMemoryType, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber, DeviceLocator FROM Win32_PhysicalMemory")
            .Select(m => new MemoryModule(Long(m, "Capacity"), Int(m, "SMBIOSMemoryType"), Int(m, "Speed"), Int(m, "ConfiguredClockSpeed"), Str(m, "Manufacturer"), Str(m, "PartNumber"), Str(m, "DeviceLocator")))
            .ToList();

        var disks = Query("SELECT FriendlyName, Size, MediaType, BusType FROM MSFT_PhysicalDisk", @"root\Microsoft\Windows\Storage")
            .Select(d => new DiskInfo(Str(d, "FriendlyName"), Long(d, "Size"), MediaTypes.GetValueOrDefault(Int(d, "MediaType")), BusTypes.GetValueOrDefault(Int(d, "BusType"))))
            .ToList();

        string? displayVersion = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            displayVersion = key?.GetValue("DisplayVersion") as string;
        }
        catch (System.Security.SecurityException) { /* sem acesso: fica nulo */ }

        return new SystemInfo(
            cpu is null ? "Processador não identificado" : Formatting.CpuName(Str(cpu, "Name")),
            cpu is null ? "" : Str(cpu, "Manufacturer"),
            cpu is null ? 0 : Int(cpu, "NumberOfCores"),
            cpu is null ? 0 : Int(cpu, "NumberOfLogicalProcessors"),
            cpu?["VirtualizationFirmwareEnabled"] as bool?,
            os is null ? "Windows" : Str(os, "Caption").Replace("Microsoft ", ""),
            displayVersion,
            os is null ? 0 : Int(os, "BuildNumber"),
            cs is null ? "" : Str(cs, "Manufacturer"),
            cs is null ? "" : Str(cs, "Model"),
            bb is null ? "" : $"{Str(bb, "Manufacturer")} {Str(bb, "Product")}".Trim(),
            bb is null ? "" : Str(bb, "Manufacturer"),
            bios is null ? null : Str(bios, "SMBIOSBIOSVersion"),
            bios is null ? null : Date(bios, "ReleaseDate"),
            gpus, memory, disks);
    }
}
