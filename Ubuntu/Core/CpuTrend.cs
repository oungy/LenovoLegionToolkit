using System.Globalization;

namespace Legion;

public sealed record CpuSample(long At, double? Watts, double? Celsius, double? GHz, int? Rpm, int? Usage,
    FanPair? Fans = null, Graphics? Gpu = null);

public sealed class CpuTrend
{
    private readonly List<CpuSample> _samples = [];
    public IReadOnlyList<CpuSample> Samples => _samples;

    public void Add(CpuSample next)
    {
        if (_samples.Count > 0 && next.At - _samples[^1].At > 6000) Clear();
        _samples.RemoveAll(sample => next.At - sample.At >= 60000);
        if (_samples.Count >= 30) _samples.RemoveAt(0);
        _samples.Add(next);
    }

    public void Clear() => _samples.Clear();

    public static async Task<double?> Watts()
    {
        try
        {
            var result = await DesktopBus.Run("/usr/bin/busctl", "--system", "--timeout=1500ms", "call",
                "org.legionlinux.Toolkit", "/org/legionlinux/Toolkit", "org.legionlinux.Toolkit", "GetPackageWatts");
            if (result.StartsWith("d ") && double.TryParse(result.AsSpan(2), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var power) && power is >= 0 and <= 500)
                return power;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        return null;
    }
}
