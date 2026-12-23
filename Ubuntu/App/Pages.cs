using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Legion.Desktop;

public sealed partial class MainWindow
{
    private static string Num(double? value, string suffix = "", string format = "0") =>
        value is double n ? n.ToString(format) + suffix : "—";

    private TextBlock Live(Func<string> get, int size = 14, bool bold = false)
    {
        var label = Text("", size, bold);
        _bindings.Add(() => label.Text = get());
        return label;
    }

    private Grid Heading(string label, string? right = null)
    {
        var grid = GridOf("Auto,*");
        grid.Margin = new Thickness(0, 0, 0, 5);
        Place(grid, Text(label, 16, true));
        if (right != null)
        {
            var text = Text(right, 12);
            text.Foreground = Muted;
            text.TextAlignment = TextAlignment.Right;
            text.Margin = new Thickness(6, 0, 0, 0);
            ToolTip.SetTip(text, right);
            Place(grid, text, 1);
        }
        return grid;
    }

    private Grid Metric(string title, Func<string> get, Func<double?>? percent = null)
    {
        var grid = GridOf("*,Auto,Auto");
        grid.Height = 21;
        var key = Text(title, 13);
        key.Foreground = Muted;
        Place(grid, key);
        Place(grid, Live(get, 13, true), 1);
        if (percent != null)
        {
            var track = new Border
            {
                Background = ColorBrush(Dark ? "#626262" : "#DCDCDC"), Width = 43, Height = 6,
                Margin = new Thickness(8, 0, 0, 0), CornerRadius = new CornerRadius(1)
            };
            var fill = new Border
            {
                Background = ColorBrush(Dark ? "#1FAEEB" : "#008AD2"), HorizontalAlignment = HorizontalAlignment.Left,
                CornerRadius = new CornerRadius(1)
            };
            track.Child = fill;
            _bindings.Add(() => fill.Width = 0.43 * Math.Clamp(percent() ?? 0, 0, 100));
            Place(grid, track, 2);
        }
        return grid;
    }

    private Border Sensors(params Control[] items)
    {
        var s = Stack(6);
        foreach (var item in items) s.Children.Add(item);
        return Box(s, 14);
    }

    private Control Divider() => new Border
    {
        Height = 1, Background = Outline, Margin = new Thickness(0, 4)
    };

    private Control Dashboard()
    {
        var cpu = Sensors(Heading("CPU", _cpu),
            Metric("使用率", () => Num(_data?.Usage, "%"), () => _data?.Usage),
            Metric("平均频率", () => Num(_data?.Frequency, " GHz", "0.00"), () => _data?.Frequency * 20),
            Metric("封装温度", () => Num(_data?.CpuTemp, " °C"), () => _data?.CpuTemp),
            Metric("风扇转速", () => Num(_data?.Fan, " RPM")));
        var gpu = Sensors(Heading("GPU", _gpu ?? "NVIDIA"),
            Metric("使用率", () => Num(_data?.Gpu?.Usage, "%"), () => _data?.Gpu?.Usage),
            Metric("显存", () => Num(_data?.Gpu?.Used, " GB", "0.0"),
                () => 100 * _data?.Gpu?.Used / _data?.Gpu?.Total),
            Metric("核心温度", () => Num(_data?.Gpu?.Temp, " °C"), () => _data?.Gpu?.Temp),
            Metric("功耗", () => Num(_data?.Gpu?.Watts, " W", "0.0")));
        var battery = Sensors(Heading("电池"),
            Metric("电源", () => _state.Ac switch { true => "已接入", false => "电池供电", _ => "—" }),
            Metric("电量", () => Num(_state.Percent, "%"), () => _state.Percent),
            Metric("容量保持率", () => Num(_state.Health, "%", "0.0"), () => _state.Health),
            Metric("循环次数", () => Num(_state.Cycles)));
        var memory = Sensors(Heading("内存与存储"),
            Metric("内存", () => _data == null ? "—" : $"{_data.MemoryUsed:0.0} / {_data.MemoryTotal:0.0} GB",
                () => 100 * _data?.MemoryUsed / _data?.MemoryTotal),
            Divider(),
            Metric("SSD 1 温度", () => Num(_data?.Disks.ElementAtOrDefault(0), " °C")),
            Metric("SSD 2 温度", () => Num(_data?.Disks.ElementAtOrDefault(1), " °C")));
        var root = Stack(19);
        root.Children.Add(Pair(Pair(cpu, gpu, 10), Pair(battery, memory, 10), 10));
        var left = Section("电源");
        left.Children.Add(Row("power", "性能模式", "切换性能与散热策略，也可按 Fn + Q。", Select(Feature.Power)));
        left.Children.Add(ChargeRow());
        left.Children.Add(Row("usb", "USB 持续供电", "允许 USB 端口为外设供电。", Switch(Feature.Usb)));
        left.Children.Add(Row("keyboard", "键盘背光", "调整键盘照明，也可按 Fn + 空格。", Select(Feature.Backlight)));
        var right = Section("显示与设备");
        right.Children.Add(Row("monitor", "屏幕刷新率", "更改内屏刷新率，保留当前缩放比例。", Select(Feature.Rate)));
        right.Children.Add(Row("sun", "屏幕亮度", "调整内置显示器亮度。", Brightness()));
        right.Children.Add(Row("chip", "独立显卡", _gpu ?? "未检测到 NVIDIA 显卡",
            Live(() => _data?.Gpu?.Frequency is uint freq ? freq + " MHz" : "暂无数据")));
        right.Children.Add(Row("lock", "Fn 锁定", "切换 F1–F12 和多媒体按键的默认行为。", Switch(Feature.FnLock)));
        root.Children.Add(Pair(left, right));
        return root;
    }

    private static StackPanel Section(string heading)
    {
        var stack = Stack();
        var title = Text(heading, 24, true);
        title.Margin = new Thickness(0, 3, 0, 10);
        stack.Children.Add(title);
        return stack;
    }

    private Border ChargeRow() => Row("battery", "电池模式", "常规充电、快充或养护模式。", Select(Feature.Charge));

    private Control BatteryPage()
    {
        var page = Section("电池");
        var label = Live(() => Num(_state.Percent, "%"), 32, true);
        label.Foreground = Accent;
        var hero = Stack(12);
        hero.Children.Add(label);
        hero.Children.Add(Live(() => Mapping.Label(_state.Status ?? "—"), 15));
        var bar = new ProgressBar { Maximum = 100, Height = 7, Foreground = Accent };
        _bindings.Add(() => bar.Value = _state.Percent ?? 0);
        hero.Children.Add(bar);
        page.Children.Add(Box(hero, 22));
        page.Children.Add(ChargeRow());
        var info = Sensors(Heading("容量与寿命"),
            Metric("设计容量", () => Num(_state.Design / 1e6, " Wh", "0.00")),
            Metric("满充容量", () => Num(_state.Full / 1e6, " Wh", "0.00")),
            Metric("容量保持率", () => Num(_state.Health, "%", "0.0"), () => _state.Health),
            Metric("循环次数", () => Num(_state.Cycles)));
        var now = Sensors(Heading("当前状态"),
            Metric("剩余电量", () => Num(_state.Energy / 1e6, " Wh", "0.00")),
            Metric("充放电功率", () => Num(_state.WattsMicro / 1e6, " W", "0.0")),
            Metric("充电策略", () => Mapping.Label(_state.Charge ?? "—")),
            Metric("电源适配器", () => _state.Ac switch { true => "已连接", false => "未连接", _ => "—" }));
        page.Children.Add(Pair(info, now));
        page.Children.Add(Detail("长期接电时可使用养护模式。电池停止充电的阈值由固件管理，切换后电量不会立即下降。"));
        return page;
    }

    private Control ActionsPage()
    {
        var page = Section("自动化");
        page.Children.Add(Detail("断开电源时执行选中的操作。重新接入后恢复原设置，保留你在使用电池期间做出的手动调整。", 14));
        void Rule(string glyph, string label, string hint, Feature key, Func<bool> read, Action<bool> set)
        {
            page.Children.Add(Row(glyph, label, hint, Toggle(() => read(), enabled =>
            {
                set(enabled);
                if (!enabled) _rules.Forget(key);
                Save();
            })));
        }
        Rule("monitor", "降低刷新率", "从 165 Hz 切换到 60 Hz，保留内屏分辨率及 VRR 状态。",
            Feature.Rate, () => _options.AutoRate, v => _options.AutoRate = v);
        Rule("power", "切换到安静模式", "仅在均衡或野兽模式下执行，系统电源策略仍可能调整档位。",
            Feature.Power, () => _options.AutoQuiet, v => _options.AutoQuiet = v);
        Rule("keyboard", "关闭键盘背光", "使用电池时关闭键盘照明。",
            Feature.Backlight, () => _options.AutoLight, v => _options.AutoLight = v);
        page.Children.Add(Detail("规则只在应用运行期间响应新的电源变化。启动时不会修改当前设置，完全退出后将清除临时恢复记录。"));
        return page;
    }

    private Control CustomPage()
    {
        var page = Section("自定义模式");
        var button = new Button { Padding = new Thickness(18, 9), MinWidth = 130,
            HorizontalContentAlignment = HorizontalAlignment.Center };
        _bindings.Add(() =>
        {
            bool active = _state.Power == "custom";
            button.Content = active ? "回到均衡模式" : "启用自定义模式";
            button.IsEnabled = _hardware.Model == "83DG" && _state.SupportsCustom &&
                (active || _state.Ac == true) && _state.Power != null;
        });
        button.Click += (_, _) => Request(Feature.Power, _state.Power == "custom" ? "balanced" : "custom");
        var hero = GridOf("Auto,*,Auto");
        var gauge = IconFor("power", 34, ColorBrush(Dark ? "#B69BFF" : "#6334E3"));
        gauge.Margin = new Thickness(0, 0, 20, 0);
        Place(hero, gauge);
        var details = Stack(5);
        details.Children.Add(Live(() => "当前档位  ·  " + Mapping.Label(_state.Power ?? "—"), 20, true));
        details.Children.Add(Live(() => !_state.SupportsCustom ? "驱动未提供自定义档位" :
            _state.Power == "custom" ? "正在使用固件保存的自定义参数" :
            _state.Ac == true ? "已连接电源，可切换到固件保存的自定义档位" : "请接通电源后再启用", 14));
        Place(hero, details, 1);
        Place(hero, button, 2);
        page.Children.Add(Box(hero, 22));
        var limits = Section("CPU 功耗限制");
        Border Limit(string name, string code, Func<PowerLimit?> read)
        {
            var body = Stack(9);
            body.Children.Add(Heading(name, code));
            var value = Live(() => Num(read()?.Current, " W"), 29, true);
            value.Foreground = Accent;
            body.Children.Add(value);
            body.Children.Add(Detail("当前档位的功耗上限"));
            body.Children.Add(Divider());
            body.Children.Add(Metric("固件默认值", () => Num(read()?.Default, " W")));
            body.Children.Add(Metric("自定义范围", () => read() is { Minimum: int min, Maximum: int max }
                ? $"{min} – {max} W" : "—"));
            body.Children.Add(Metric("步进", () => Num(read()?.Increment, " W")));
            return Box(body, 20);
        }
        limits.Children.Add(Pair(Limit("持续功耗限制", "PL1", () => _tuning?.Pl1),
            Limit("短时功耗限制", "PL2", () => _tuning?.Pl2)));
        page.Children.Add(limits);
        page.Children.Add(Row("lock", "参数只读", "切换档位由固件应用对应的限制。本工具不会改写功耗、温度或风扇曲线。", Text("")));
        page.Children.Add(Detail("以上为驱动上报的限制值，实际耗电随负载变化。缺失参数显示为横线。切换自定义档位时系统可能要求身份验证。", 14));
        return page;
    }

    private static ComboBox PreferenceChoice(string[] labels, int selected, Action<int> changed)
    {
        var combo = new ComboBox { ItemsSource = labels, SelectedIndex = selected, MinWidth = 135,
            VerticalAlignment = VerticalAlignment.Center, MinHeight = 38 };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) changed(combo.SelectedIndex);
        };
        return combo;
    }

    private Control SettingsPage()
    {
        var page = Section("设置");
        page.Children.Add(Row("sun", "深色模式", "为应用窗口使用深色外观。", Toggle(() => Dark, enabled =>
        {
            _options.Theme = enabled ? "Dark" : "Light";
            Save();
            Dispatcher.UIThread.Post(Build);
        })));
        page.Children.Add(Row("rocket", "登录时启动", "登录 Ubuntu 后自动启动并最小化到托盘。", Toggle(
            () => _preferences.Startup, enabled =>
            {
                try { _preferences.SetStartup(enabled); }
                catch (Exception e) { Notice(e.Message, true); }
            })));
        page.Children.Add(Row("monitor", "关闭时最小化到托盘", "关闭主窗口后继续运行自动化。托盘不可用时直接退出。",
            Toggle(() => _options.Tray, v => { _options.Tray = v; Save(); })));
        page.Children.Add(Row("bell", "性能模式提示", "按 Fn + Q 或切换性能模式时显示当前档位。",
            PreferenceChoice(["Fn + Q 浮窗", "系统通知", "关闭"], _options.ModeOverlay ? 0 : _options.Notify ? 1 : 2,
                index =>
                {
                    _options.ModeOverlay = index == 0;
                    _options.Notify = index == 1;
                    if (!_options.ModeOverlay) _popup?.Dismiss();
                    Save();
                })));
        int[] durations = [500, 1000, 2500];
        var preview = new Button { Content = "预览", VerticalAlignment = VerticalAlignment.Center, MinHeight = 38 };
        preview.Click += (_, _) => ShowMode(_state.Power ?? "balanced");
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
        controls.Children.Add(PreferenceChoice(
            ["左上角", "顶部居中", "右上角", "左侧居中", "正中间", "右侧居中", "左下角", "底部居中", "右下角"],
            ModePopup.Position(_options), i => { _options.PopupPosition = i; Save(); }));
        controls.Children.Add(PreferenceChoice(["短 · 0.5 秒", "标准 · 1 秒", "长 · 2.5 秒"],
            Array.IndexOf(durations, ModePopup.Duration(_options)), i => { _options.PopupMilliseconds = durations[i]; Save(); }));
        controls.Children.Add(preview);
        page.Children.Add(Row("monitor", "浮窗位置与时长", "预览当前档位，不会切换性能模式。", controls));
        var quit = new Button { Content = "退出应用", Padding = new Thickness(18, 9) };
        quit.Click += (_, _) => ExitRequested?.Invoke();
        page.Children.Add(Row("power", "停止后台运行", "退出后将停止监控和自动化，保留当前硬件设置。", quit));
        return page;
    }

    private Control AboutPage()
    {
        var page = Section("关于");
        var info = Stack();
        info.Children.Add(Text("Lenovo Legion Toolkit", 23, true));
        info.Children.Add(Detail("Ubuntu 社区移植版  ·  0.2.0  ·  GPLv3", 15));
        info.Children.Add(Divider());
        info.Children.Add(Metric("机型", () => $"{_hardware.Product}  ({_hardware.Model})"));
        info.Children.Add(Metric("BIOS", () => _hardware.Bios ?? "—"));
        info.Children.Add(Metric("处理器", () => _cpu));
        info.Children.Add(Metric("显示适配器", () => _gpu ?? "—"));
        info.Children.Add(Metric("内屏", () => _panel == null ? "—" : $"{_panel.Width} × {_panel.Height}   {_panel.Rate} Hz"));
        info.Children.Add(Metric("硬件控制服务", () =>
            File.Exists("/usr/share/dbus-1/system-services/org.legionlinux.Toolkit.service") ? "已安装，按需启动" : "未安装"));
        page.Children.Add(Box(info, 22));
        page.Children.Add(Detail("本版本面向 Y7000P IRX9。风扇由固件管理，显卡与功耗参数仅供查看。自定义档位、充电、Fn 锁定和 USB 供电需要安装 deb 包中的授权服务。", 14));
        page.Children.Add(Detail("基于 LenovoLegionToolkit-Team / LenovoLegionToolkit 开发。该社区项目与联想公司无隶属关系。"));
        return page;
    }
}
