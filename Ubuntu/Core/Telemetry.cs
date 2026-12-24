using System.Runtime.InteropServices;
using static Legion.Hardware;

namespace Legion;

public record Vitals(int? Usage, double? CpuTemp, double? Frequency, int? Fan, double MemoryTotal,
    double MemoryUsed, double?[] Disks, Graphics? Gpu, FanPair Fans);
public record Graphics(uint? Usage, uint? Temp, double? Watts, uint? Frequency, double? Used, double? Total, double? EnforcedWatts);

public sealed class Telemetry : IDisposable
{
    private (long Total, long Idle)? _last;
    private readonly Nvml _nvidia = new();

    public static string CpuName => File.ReadLines("/proc/cpuinfo").FirstOrDefault(s => s.StartsWith("model name"))?
        .Split(':').Last().Replace("(R)", "").Replace("(TM)", "").Replace("Intel Core ", "").Trim() ?? "CPU";

    public static string? GpuName => Folders("/proc/driver/nvidia/gpus", "0000:01:00.0")
        .Where(p => Text("/sys/bus/pci/devices/" + Path.GetFileName(p), "power/runtime_status") == "active")
        .Select(p => Text(p, "information")?.Split('\n').FirstOrDefault(s => s.StartsWith("Model:"))?
            .Split(':').Last().Trim().Replace("NVIDIA ", "").Replace(" Laptop GPU", ""))
        .FirstOrDefault();

    private int? Usage()
    {
        var times = File.ReadLines("/proc/stat").First().Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1).Take(8).Select(long.Parse).ToArray();
        var total = times.Sum();
        var idle = times[3] + times[4];
        var prior = _last;
        _last = (total, idle);
        if (prior == null || prior.Value.Total >= total) return null;
        return (int)Math.Clamp(Math.Round(100.0 * (1.0 - (double)(idle - prior.Value.Idle) / (total - prior.Value.Total))), 0, 100);
    }

    public Vitals Read()
    {
        var hw = Folders("/sys/class/hwmon", "hwmon*").Order().ToLookup(path => Text(path, "name"));
        var mem = File.ReadLines("/proc/meminfo").Take(3).ToDictionary(
            line => line.Split(':')[0], line => long.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]));
        var total = mem["MemTotal"] / 1048576d;
        var free = mem["MemAvailable"] / 1048576d;
        var cpu = ReadCpu(hw, null);
        return new Vitals(cpu.Usage, cpu.Celsius, cpu.GHz, cpu.Rpm, total, total - free,
            hw["nvme"].Select(p => Number(p, "temp1_input") / 1000d).ToArray(), _nvidia.Read(), FanPair.Read());
    }

    public Graphics? ReadGpu() => _nvidia.Read();
    public void ReleaseGpu() => _nvidia.Dispose();

    public CpuSample ReadCpu(double? watts) => ReadCpu(
        Folders("/sys/class/hwmon", "hwmon*").Order().ToLookup(p => Text(p, "name")), watts);

    private CpuSample ReadCpu(ILookup<string?, string> hw, double? watts)
    {
        var frequency = Folders("/sys/devices/system/cpu/cpufreq", "policy*")
            .Select(p => Number(p, "scaling_cur_freq")).Average();
        return new(Environment.TickCount64, watts, Number(hw["coretemp"].FirstOrDefault(), "temp1_input") / 1000d,
            frequency / 1e6, Number(hw["acpi_fan"].FirstOrDefault(), "fan1_input"), Usage());
    }

    public void Dispose()
    {
        _last = null;
        _nvidia.Dispose();
    }
}

// NVML is optional. Never invoke nvidia-smi on a timer or query a suspended GPU.
internal sealed class Nvml : IDisposable
{
    private const string Lib = "libnvidia-ml.so.1";
    [StructLayout(LayoutKind.Sequential)]
    private struct Util { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Memory { public ulong Total, Free, Used; }

    [DllImport(Lib)] private static extern int nvmlInit_v2();
    [DllImport(Lib)] private static extern int nvmlShutdown();
    [DllImport(Lib)] private static extern int nvmlDeviceGetHandleByPciBusId_v2(string address, out nint handle);
    [DllImport(Lib)] private static extern int nvmlDeviceGetUtilizationRates(nint gpu, out Util result);
    [DllImport(Lib)] private static extern int nvmlDeviceGetTemperature(nint gpu, uint type, out uint temp);
    [DllImport(Lib)] private static extern int nvmlDeviceGetEnforcedPowerLimit(nint gpu, out uint milliwatts);
    [DllImport(Lib)] private static extern int nvmlDeviceGetPowerUsage(nint gpu, out uint milliwatts);
    [DllImport(Lib)] private static extern int nvmlDeviceGetClockInfo(nint gpu, uint type, out uint mhz);
    [DllImport(Lib)] private static extern int nvmlDeviceGetMemoryInfo(nint gpu, out Memory info);

    private readonly string? _pci = Folders("/proc/driver/nvidia/gpus", "0000:01:00.0").Select(Path.GetFileName).FirstOrDefault();
    private bool _initialized;
    public Graphics? Read()
    {
        if (_pci == null || Text("/sys/bus/pci/devices/" + _pci, "power/runtime_status") != "active")
        {
            Dispose();
            return null;
        }
        try
        {
            if (!_initialized && nvmlInit_v2() != 0) return null;
            _initialized = true;
            if (nvmlDeviceGetHandleByPciBusId_v2(_pci, out var gpu) != 0) return null;
            var hasMem = nvmlDeviceGetMemoryInfo(gpu, out var mem) == 0;
            return new Graphics(
                nvmlDeviceGetUtilizationRates(gpu, out var util) == 0 ? util.Gpu : null,
                nvmlDeviceGetTemperature(gpu, 0, out var t) == 0 ? t : null,
                nvmlDeviceGetPowerUsage(gpu, out var w) == 0 ? w / 1000d : null,
                nvmlDeviceGetClockInfo(gpu, 0, out var f) == 0 ? f : null,
                hasMem ? mem.Used / 1073741824d : null, hasMem ? mem.Total / 1073741824d : null,
                nvmlDeviceGetEnforcedPowerLimit(gpu, out var cap) == 0 ? cap / 1000d : null);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    public void Dispose()
    {
        if (_initialized) nvmlShutdown();
        _initialized = false;
    }
}
