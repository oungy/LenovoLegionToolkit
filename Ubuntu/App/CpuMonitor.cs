using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Legion.Desktop;

public sealed partial class MainWindow
{
    private readonly DispatcherTimer _monitorTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly CpuTrend _trend = new();
    private readonly Telemetry _cpuOnly = new();
    private int _monitorSession;
    private bool _sampling;

    private void UpdateMonitor()
    {
        bool enabled = !Quitting && Monitoring.Custom(IsVisible, WindowState == WindowState.Minimized, _page);
        if (enabled == _monitorTimer.IsEnabled) return;
        _monitorSession++;
        if (enabled)
        {
            _monitorTimer.Start();
            _ = SampleCpu();
        }
        else
        {
            _monitorTimer.Stop();
            _trend.Clear();
            _cpuOnly.Dispose();
        }
    }

    private async Task SampleCpu()
    {
        if (_sampling || !_monitorTimer.IsEnabled) return;
        _sampling = true;
        int session = _monitorSession;
        try
        {
            var watts = await CpuTrend.Watts();
            if (session != _monitorSession || Quitting) return;
            _trend.Add(_cpuOnly.ReadCpu(watts) with
            {
                Fans = _hardware.ReadFans(),
                Gpu = ShowGpu ? _cpuOnly.ReadGpu() : null
            });
            Refresh();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException)
        {
            _trend.Clear();
            Refresh();
        }
        finally { _sampling = false; }
    }

    private string LiveSummary()
    {
        var v = _trend.Samples.LastOrDefault();
        if (_section == "fan")
            return $"CPU 风扇　{Num(v?.Fans?.Cpu, " RPM")}　·　GPU 风扇　{Num(v?.Fans?.Gpu, " RPM")}";
        if (ShowGpu)
            return $"GPU　{Num(v?.Gpu?.Watts, " W", "0.0")}　·　{Num(v?.Gpu?.Temp, " °C")}　·　{Num(v?.Gpu?.Frequency, " MHz")}";
        return $"CPU　{Num(v?.Watts, " W", "0.0")}　·　{Num(v?.Celsius, " °C")}　·　" +
               $"{Num(v?.GHz, " GHz", "0.00")}　·　{Num(v?.Rpm, " RPM")}";
    }

    private Control MonitorStrip()
    {
        var row = GridOf("*,*,*,*,*");
        void Gauge(int index, string name, Func<CpuSample, double?> read, string units, string precision, IBrush brush)
        {
            var panel = GridOf("*,Auto");
            panel.Margin = new Thickness(9, 0, 12, 0);
            var labels = Stack(3);
            labels.Children.Add(Detail(name));
            var value = Text("—", 19, true);
            labels.Children.Add(value);
            Place(panel, labels);
            var spark = new HistoryLine(_trend, read, brush)
            {
                Width = 67, Height = 32, VerticalAlignment = VerticalAlignment.Center
            };
            Place(panel, spark, 1);
            var frame = new Border
            {
                Child = panel, BorderBrush = Outline, BorderThickness = new Thickness(index == 0 ? 0 : 1, 0, 0, 0)
            };
            Place(row, frame, index);
            _bindings.Add(() =>
            {
                var sample = _trend.Samples.LastOrDefault();
                value.Text = Num(sample == null ? null : read(sample), units, precision);
                spark.InvalidateVisual();
            });
            ToolTip.SetTip(frame, index == 0 && !ShowGpu
                ? "由 CPU 封装能耗差计算平均功耗。初次采样或服务不可用时显示横线。"
                : "每 2 秒采样，显示最近 1 分钟的变化。");
        }
        if (ShowGpu)
        {
            IBrush heat = ColorBrush(Dark ? "#FFBD80" : "#CF6721");
            IBrush cool = ColorBrush(Dark ? "#69DECA" : "#118274");
            if (_section == "fan")
            {
                Gauge(0, "CPU 风扇", s => s.Fans?.Cpu, " RPM", "0", Accent);
                Gauge(1, "GPU 风扇", s => s.Fans?.Gpu, " RPM", "0", cool);
                Gauge(2, "CPU 温度", s => s.Celsius, " °C", "0", heat);
                Gauge(3, "GPU 温度", s => s.Gpu?.Temp, " °C", "0", heat);
                Gauge(4, "ACPI 单路", s => s.Rpm, " RPM", "0", Muted);
            }
            else
            {
                Gauge(0, "GPU 功耗", s => s.Gpu?.Watts, " W", "0.0", Accent);
                Gauge(1, "当前生效上限", s => s.Gpu?.EnforcedWatts, " W", "0.0", cool);
                Gauge(2, "核心温度", s => s.Gpu?.Temp, " °C", "0", heat);
                Gauge(3, "核心频率", s => s.Gpu?.Frequency, " MHz", "0", Accent);
                Gauge(4, "GPU 使用率", s => s.Gpu?.Usage, "%", "0", cool);
            }
            return Box(row, 13);
        }
        Gauge(0, "CPU 封装功耗", s => s.Watts, " W", "0.0", Accent);
        Gauge(1, "封装温度", s => s.Celsius, " °C", "0", ColorBrush(Dark ? "#FFBD80" : "#CF6721"));
        Gauge(2, "平均频率", s => s.GHz, " GHz", "0.00", ColorBrush(Dark ? "#C4AAFF" : "#7852C9"));
        Gauge(3, "使用率", s => s.Usage, "%", "0", Accent);
        Gauge(4, "风扇转速", s => s.Rpm, " RPM", "0", ColorBrush(Dark ? "#69DECA" : "#118274"));
        return Box(row, 13);
    }

    private sealed class HistoryLine(CpuTrend history, Func<CpuSample, double?> select, IBrush brush) : Control
    {
        public override void Render(DrawingContext context)
        {
            var samples = history.Samples;
            if (samples.Count < 2) return;
            var numbers = samples.Select(select).Where(x => x.HasValue).Select(x => x!.Value).ToArray();
            if (numbers.Length < 2) return;
            var low = numbers.Min();
            var high = numbers.Max();
            var margin = Math.Max(.1, Math.Max(Math.Abs(high) * .03, (high - low) * .15));
            var pen = new Pen(brush, 1.7, lineCap: PenLineCap.Round);
            Point? previous = null;
            foreach (var sample in samples)
            {
                if (select(sample) is not double value) { previous = null; continue; }
                var x = (sample.At - samples[0].At) * Bounds.Width / Math.Max(1L, samples[^1].At - samples[0].At);
                var y = (high + margin - value) * Bounds.Height / (high - low + 2 * margin);
                var point = new Point(x, y);
                if (previous is Point start) context.DrawLine(pen, start, point);
                previous = point;
            }
        }
    }
}
