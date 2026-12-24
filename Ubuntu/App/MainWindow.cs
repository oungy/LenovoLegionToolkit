using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;

namespace Legion.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly Preferences _preferences = new(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Environment.ProcessPath!);
    private readonly Hardware _hardware;
    private readonly Telemetry _telemetry = new();
    private readonly PowerRules _rules = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DeviceEvents _events;
    private readonly List<Action> _bindings = [];
    private readonly Options _options;
    private readonly string _cpu = Telemetry.CpuName;
    private string? _gpu;
    private bool _pending, _force, _built;
    private int _eventPosted;
    private bool Shown => IsVisible && WindowState != WindowState.Minimized;
    private bool DashboardActive => Monitoring.Dashboard(IsVisible, WindowState == WindowState.Minimized, _page);
    private DeviceState _state;
    private Panel? _panel;
    private ModeWindow? _popup;
    private Tuning? _tuning;
    private Vitals? _data;
    private DateTime _screenRead, _trayRead, _messageUntil;
    private bool _busy, _polling, _sync;
    private string _message = "";
    private bool _error;
    private int _page;
    private TextBlock _status = null!;
    private Border _body = null!;
    public Action? ExitRequested { get; set; }
    public Action<string>? ProfileChanged { get; set; }
    public bool Quitting { get; set; }
    public bool HasTray { get; private set; }

    public MainWindow(bool startHidden = false, Hardware? hardware = null)
    {
        _hardware = hardware ?? new Hardware();
        _options = _preferences.Load();
        _state = _hardware.Read();
        Title = "Lenovo Legion Toolkit";
        Icon = new WindowIcon(Path.Combine(AppContext.BaseDirectory, "logo.png"));
        Width = 1250;
        Height = 806;
        MinWidth = 1100;
        MinHeight = 650;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SystemDecorations = SystemDecorations.BorderOnly;
        FontFamily = new FontFamily("Ubuntu, Noto Sans CJK SC, sans-serif");
        FontSize = 14;
        if (!startHidden) Prepare();
        Closing += (_, e) =>
        {
            if (Quitting) return;
            e.Cancel = true;
            if (_options.Tray && HasTray) Hide();
            else Dispatcher.UIThread.Post(() => ExitRequested?.Invoke());
        };
        PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty || args.Property == WindowStateProperty)
            {
                UpdateActivity();
                if (Shown) _ = Poll(true);
            }
        };
        Opened += (_, _) => _ = Poll(true);
        Activated += (_, _) => _ = Poll(true);
        _monitorTimer.Tick += (_, _) => _ = SampleCpu();
        _timer.Tick += (_, _) => _ = Poll(false);
        _events = new DeviceEvents(() =>
        {
            if (Interlocked.Exchange(ref _eventPosted, 1) != 0) return;
            Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref _eventPosted, 0);
                if (Quitting) return;
                UpdateActivity();
                _ = Poll(false);
            });
        });
        UpdateActivity();
        _timer.Start();
        _ = Poll(true);
    }

    public void Prepare()
    {
        if (_built) return;
        _gpu = Telemetry.GpuName;
        Build();
        _built = true;
    }

    private void UpdateActivity()
    {
        UpdateMonitor();
        if (!DashboardActive)
        {
            _data = null;
            _telemetry.Dispose();
        }
        var interval = Monitoring.Interval(Shown, _events.Available, DashboardActive);
        if (_timer.Interval.TotalSeconds != interval) _timer.Interval = TimeSpan.FromSeconds(interval);
    }

    public void Stop()
    {
        Quitting = true;
        _timer.Stop();
        UpdateMonitor();
        _events.Dispose();
        _popup?.Dismiss();
        _telemetry.Dispose();
    }

    private void Notice(string text, bool error = false)
    {
        _message = text;
        _error = error;
        _messageUntil = DateTime.UtcNow.AddSeconds(error ? 12 : 4);
        if (!IsVisible && error) _ = Notify(text);
        Refresh();
    }

    private static async Task Notify(string text)
    {
        try { await DesktopBus.Run("/usr/bin/notify-send", "-a", "Legion Toolkit", "-t", "2400",
            "-i", "legion-toolkit", "Lenovo Legion Toolkit", text); }
        catch (Exception) { /* Notifications can be disabled by the desktop. */ }
    }

    private LinuxFeature Controller(Feature key) => new(key, _hardware.Read, DesktopBus.Run, DesktopBus.Screen);

    private async Task<string?> Current(Feature feature)
    {
        var v = (await Controller(feature).GetStateAsync()).Value;
        return string.IsNullOrEmpty(v) ? null : v;
    }

    private async Task Apply(Feature key, string value)
    {
        if (_hardware.Model != "83DG") throw new InvalidOperationException("当前版本仅支持拯救者 83DG");
        var controller = Controller(key);
        await controller.SetStateAsync(new Choice(value));
        if (controller.LastPanel != null)
        {
            _panel = controller.LastPanel;
            _screenRead = DateTime.UtcNow;
        }
    }

    public async void Request(Feature key, string value)
    {
        if (_sync || _busy || Quitting) return;
        if (LinuxFeature.Current(key, _state, _panel) == value) return;
        _busy = true;
        if (_built) _body.IsEnabled = false;
        try
        {
            var oldBrightness = _panel?.Brightness;
            await Apply(key, value);
            _rules.Forget(key);
            if (key == Feature.Rate && oldBrightness is int before &&
                _panel?.Brightness is int after && before != after)
                Notice($"已切换到 {value} Hz，屏幕亮度由 {before} 变为 {after}");
            else
                Notice("设置已应用");
        }
        catch (Exception ex) { Notice(ex.Message, true); }
        finally
        {
            _busy = false;
            if (_built) _body.IsEnabled = true;
            await Poll(false);
            Refresh();
        }
    }

    private async Task UpdateTray()
    {
        _trayRead = DateTime.UtcNow;
        try
        {
            HasTray = await DesktopBus.Run("/usr/bin/busctl", "--user", "get-property",
                "org.kde.StatusNotifierWatcher", "/StatusNotifierWatcher",
                "org.kde.StatusNotifierWatcher", "IsStatusNotifierHostRegistered") == "b true";
        }
        catch (Exception) { HasTray = false; }
    }

    private void ShowMode(string mode)
    {
        if (Quitting) return;
        (_popup ??= new ModeWindow()).Present(mode, _options);
    }

    private void UpdateState(DeviceState next)
    {
        if (_state.Power != next.Power && next.Power is string mode)
        {
            ProfileChanged?.Invoke(Mapping.Label(mode));
            if (_options.ModeOverlay) ShowMode(mode);
            else if (_options.Notify) _ = Notify(Mapping.Label(mode));
        }
        var changed = _state.Power != next.Power || _state.Ac != next.Ac;
        _state = next;
        if (!changed) return;
        InvalidateTuning(deviceChanged: true);
        // Each row captures a snapshot, including its range and readback.
        // Rebuild even when hidden so bringing the window back cannot show stale data.
        if (_built && _page == 5 && _section != "cpu") Build();
    }

    private async Task Poll(bool force)
    {
        if (Quitting) return;
        _force |= force;
        if (_polling || _busy)
        {
            _pending = true;
            return;
        }
        _polling = true;
        force = _force;
        _pending = _force = false;
        try
        {
            var old = _state;
            UpdateState(Shown ? _hardware.Read() : _hardware.ReadSignals(old));
            var ac = _state.Ac;
            _busy = true;
            try
            {
                await _rules.Observe(ac, _options, Current, Apply);
            }
            finally
            {
                _busy = false;
                if (old.Ac != ac)
                {
                    UpdateState(Shown ? _hardware.Read() : _hardware.ReadSignals(_state));
                    if (_state.Ac != ac) _pending = true;
                }
            }
            if (Quitting) return;
            if (Shown && _page == 5)
            {
                ReadCpu();
                if (!_reading && _controls == null && _readError == null) _ = ReadSection(false);
                if (force || old.Power != _state.Power) await ReadBackups();
            }
            if (DashboardActive)
            {
                _data = _telemetry.Read();
                _panel = _hardware.WithActualBrightness(_panel);
            }
            Refresh();
            if (force || Shown && (DateTime.UtcNow - _trayRead).TotalSeconds > 60) await UpdateTray();
            if (_busy || Quitting || _pending) return;
            if (DashboardActive && (force || (DateTime.UtcNow - _screenRead).TotalSeconds > 30))
            {
                var started = _screenRead = DateTime.UtcNow;
                Panel? screen;
                try { screen = await DesktopBus.Screen(); }
                catch (Exception) { screen = null; }
                if (!_busy && _screenRead == started) _panel = screen;
                Refresh();
            }
        }
        catch (Exception e) { Notice(e.Message, true); }
        finally
        {
            _polling = false;
            if (_pending && !_busy && !Quitting)
                Dispatcher.UIThread.Post(() => _ = Poll(false));
        }
    }

    private void Refresh()
    {
        if (!Shown || Quitting || _status == null) return;
        _sync = true;
        try
        {
            foreach (var bind in _bindings) bind();
            var alert = _messageUntil > DateTime.UtcNow;
            _status.Foreground = alert && _error ? ColorBrush(Dark ? "#FFA69A" : "#AF2E20") : Muted;
            _status.Text = alert ? _message : _state.Ac switch
            {
                true => "已连接电源", false => "正在使用电池", _ => "电源状态未知"
            };
            ToolTip.SetTip(_status, _status.Text);
        }
        finally { _sync = false; }
    }

    private void Save()
    {
        try { _preferences.Save(_options); }
        catch (Exception e) { Notice(e.Message, true); }
    }
}
