using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Blueprint.Storage;

sealed record PcSnapshot(string OS, string Architecture, string CPU, int LogicalCores, long? InstalledBytes,
    string GPU, long? DedicatedVideoBytes);
sealed record ProcessSample(DateTimeOffset Utc, long Resident, long Managed, long? Private);
interface IMachineReadings
{
    PcSnapshot Snapshot();
    ProcessSample Sample();
}

sealed class MachineReadings : IMachineReadings
{
    [DllImport("kernel32.dll")]
    static extern bool GetPhysicallyInstalledSystemMemory(out ulong kilobytes);

    static string? First(string path, string key) => File.ReadLines(path).FirstOrDefault(s => s.StartsWith(key + ":", StringComparison.Ordinal) ||
        s.StartsWith(key + "\t", StringComparison.Ordinal))?.Split(':', 2).Last().Trim();

    public PcSnapshot Snapshot()
    {
        string cpu = "unavailable", gpu = "adapter unavailable or ambiguous";
        long? ram = null, video = null;
        if (OperatingSystem.IsWindows())
        {
            try { cpu = Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString", null) as string ?? cpu; } catch { }
            try { if (GetPhysicallyInstalledSystemMemory(out var kib)) ram = checked((long)kib * 1024); } catch { }
            try { (gpu, video) = WindowsGraphicsMemory.Read(); }
            catch { }
        }
        if (OperatingSystem.IsLinux())
        {
            try { cpu = First("/proc/cpuinfo", "model name") ?? cpu; } catch { }
            // Firmware-installed capacity need not equal MemTotal (usable RAM).
            try
            {
                var cards = Directory.EnumerateDirectories("/sys/class/drm", "card*")
                    .Where(p => int.TryParse(Path.GetFileName(p).AsSpan(4), out _)).Take(2).ToArray();
                if (cards is [string card])
                {
                    var device = Path.Combine(card, "device");
                    var model = Path.Combine(device, "product_name");
                    if (File.Exists(model)) gpu = File.ReadAllText(model).Trim();
                    if (long.TryParse(File.ReadAllText(Path.Combine(device, "mem_info_vram_total")), out long bytes) && bytes > 0) video = bytes;
                }
            }
            catch { }
        }
        return new(DrawingIncidents.Clean(RuntimeInformation.OSDescription), RuntimeInformation.ProcessArchitecture.ToString(),
            DrawingIncidents.Clean(cpu), Environment.ProcessorCount, ram, DrawingIncidents.Clean(gpu), video);
    }

    public ProcessSample Sample()
    {
        using var process = Process.GetCurrentProcess();
        return new(DateTimeOffset.UtcNow, process.WorkingSet64, GC.GetTotalMemory(false),
            OperatingSystem.IsWindows() ? process.PrivateMemorySize64 : null);
    }
}
