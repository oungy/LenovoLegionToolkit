using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Legion.Desktop;

public sealed partial class MainWindow
{
    private string _section = "cpu";
    private bool ShowGpu => _section is "gpu" or "clock" or "fan";
    private int _readGeneration;
    private bool _reading;
    private TuneState? _controls;
    private string? _readError;
    // An edit belongs to a setting, not to a particular rendering of a tab.
    // Only the first firmware read per section needs an explicit user action.
    private readonly Dictionary<string, int[]> _edits = [];
    private readonly HashSet<string> _loadedFirmware = [];

    private sealed record Field(string Key, string Title, string Unit, string Help,
        int Default, int[] Preview);

    private static readonly Dictionary<string, Field[]> Fields = new()
    {
        ["advanced"] = [
            new("cpu_cross", "CPU 联合负载功耗", "W", "CPU 和独显同时工作时的 CPU 功耗限制。", 55, Range(30, 65)),
            new("cpu_tau", "PL2 时间窗 · Tau", "秒", "短时功耗的时间参数，实际加速时长还受温度和负载影响。",
                56, [20, 24, 28, 32, 40, 48, 56]),
            new("cpu_temp", "CPU 温度上限", "°C", "处理器温度目标。达到上限时固件可能降低频率。", 97, Range(85, 97))
        ],
        ["gpu"] = [
            new("gpu_tgp", "独显基础功耗 · cTGP", "W", "独显可配置的基础功耗。仅提供固件公布的档位。", 60, [55, 60, 80, 90, 115]),
            new("gpu_boost", "动态加速 · Dynamic Boost", "W", "允许动态分配给独显的额外功耗预算。", 20, [10, 15, 20, 25]),
            new("gpu_temp", "GPU 温度上限", "°C", "独显的温度目标。达到上限时驱动可能降低频率。", 87, Range(75, 87)),
            new("gpu_tpp", "接电总功耗目标偏移 · TPP", "W", "联想固件的接电功耗目标偏移，不能当作独显单独的上限。",
                55, Range(10, 90))
        ],
        ["clock"] = [
            new("core_offset", "核心频偏", "MHz", "NVIDIA P0 图形核心频率偏移。正值超频，负值降频。", 0, []),
            new("memory_offset", "显存频偏", "MHz", "NVIDIA P0 显存频率偏移。按 NVML 的 MHz 计量。", 0, [])
        ]
    };

    private static int[] Range(int low, int high) => Enumerable.Range(low, high - low + 1).ToArray();

    private Control TuneTabs()
    {
        var bar = Line();
        bar.Spacing = 3;
        bar.Margin = new Thickness(11, 0, 0, 0);
        foreach (var (id, name) in new[] { ("cpu", "CPU 功耗"), ("advanced", "高级参数"),
                     ("gpu", "GPU 功耗"), ("fan", "双风扇"), ("clock", "独显频偏") })
        {
            var tab = ActionButton(name, () => SelectSection(id));
            tab.Padding = new Thickness(11, 6);
            tab.BorderThickness = default;
            tab.Background = id == _section ? CardColor : Brushes.Transparent;
            tab.Foreground = id == _section ? Accent : Muted;
            tab.FontWeight = id == _section ? FontWeight.SemiBold : FontWeight.Normal;
            bar.Children.Add(tab);
        }
        return bar;
    }

    private void InvalidateTuning(bool deviceChanged = false)
    {
        ++_readGeneration;
        _controls = null;
        _reading = false;
        _readError = null;
        if (deviceChanged) _loadedFirmware.Clear();
    }

    private void EditSetting(string key, int[] values)
    {
        if (_controls?.Items.GetValueOrDefault(key)?.Current.SequenceEqual(values) == true)
            _edits.Remove(key);
        else
            _edits[key] = values;
        Refresh();
    }

    private TextBlock DraftLabel(string key)
    {
        var label = Text("待应用", 13, true);
        label.Foreground = Accent;
        _bindings.Add(() => label.IsVisible = _edits.ContainsKey(key));
        return label;
    }

    private void SelectSection(string section, bool rebuild = true)
    {
        if (_section == section) return;
        InvalidateTuning();
        _section = section;
        if (!ShowGpu) _cpuOnly.ReleaseGpu();
        if (!rebuild) return;
        Build();
        _ = ReadSection(false);
        _ = SampleCpu();
    }

    private async Task ReadSection(bool load)
    {
        if (_section == "cpu" || _page != 5 || Quitting) return;
        var request = ++_readGeneration;
        var section = _section == "clock" || load ||
            (Ready && _hardware.HasBridge && _loadedFirmware.Contains(_section)) ? _section : "status";
        _reading = true;
        Refresh();
        try
        {
            var result = await CpuClient.Tuning(section);
            if (_readGeneration != request) return;
            if (section is not ("status" or "clock") && result.Items.Count > 0)
                _loadedFirmware.Add(section);
            foreach (var (key, item) in result.Items)
            {
                if (!_edits.TryGetValue(key, out var draft)) continue;
                if (draft.SequenceEqual(item.Current))
                    _edits.Remove(key);
                else if (key == "fan_curve" ? !Cooling.Valid(draft) : !item.Choices.Contains(draft[0]))
                {
                    _edits.Remove(key);
                    Notice($"“{NameOf(key)}”草稿超出设备当前范围，已取消该项草稿。", true);
                }
            }
            _controls = result;
            _readError = null;
        }
        catch (Exception ex)
        {
            if (_readGeneration != request) return;
            _controls = null;
            _readError = ex.Message;
        }
        finally
        {
            if (_readGeneration == request)
            {
                _reading = false;
                Build();
            }
        }
    }

    private bool Ready => !_reading && _hardware.Model == "83DG" &&
        _state is { Power: "custom", Ac: true, SupportsCustom: true };

    private bool CanChange(string key) => Ready && _controls?.Items.ContainsKey(key) == true &&
        _controls.Pending.Count == 0 && _backups != null && !Pending &&
        (_section == "clock" || _controls.Driver && _hardware.HasBridge);

    private string ExtensionStatus() => _hardware.Extension switch
    {
        BridgeStatus.Ready => "已加载，固件接口就绪",
        BridgeStatus.Unbound => "驱动已加载，但未匹配固件。请核对机型和 BIOS 版本。",
        BridgeStatus.EnrollmentPending => "驱动尚未加载。系统有待登记的 MOK，请在下次启动时核对证书。",
        BridgeStatus.Installed => "扩展包已安装，驱动尚未加载。请检查 DKMS 和 Secure Boot 密钥状态。",
        _ => "需要安装扩展驱动 legion-83dg-dkms 才能读取和应用固件参数。"
    };

    private static string RecoveryHint(string key)
    {
        var tab = key switch
        {
            "fan_full" or "fan_curve" => "双风扇",
            "core_offset" or "memory_offset" => "独显频偏",
            _ when Fields["gpu"].Any(f => f.Key == key) => "GPU 功耗",
            _ => "高级参数"
        };
        return $"调节中断。请接电、启用自定义模式，在“{tab}”读取并恢复“{NameOf(key)}”。";
    }

    private string Guidance()
    {
        if (_reading) return "正在读取当前参数…";
        if (Pending) return "请先在 CPU 功耗中恢复中断前的参数。";
        if (_controls?.Pending.Keys.FirstOrDefault() is string key)
            return RecoveryHint(key);
        if (_readError != null || _backupError != null) return "参数服务或调节记录不可用。请检查后刷新。";
        if (_section != "clock" && !_hardware.HasBridge)
            return "仅供预览 · " + ExtensionStatus();
        if (_section == "clock" && _controls?.Items.Count == 0)
            return "当前无法读取 NVIDIA 频偏。请确认驱动支持且独显处于活动状态。";
        if (_state.Ac != true) return "请连接电源，再启用自定义模式。当前只能编辑草稿。";
        if (!Ready) return $"当前为{Mapping.Label(_state.Power ?? "未知档位")}。请点右上角“启用自定义模式”。切页会保留草稿。";
        if (_controls?.Errors.Count > 0) return "部分参数无法回读，相关操作已停用。请检查驱动后重试。";
        if (_controls?.Items.Count is null or 0) return "点击“读取固件”载入当前值。固件首次读取时可能初始化空参数。";
        return _section == "fan" ? "拖动可编辑曲线。点击“应用”并开始试用后，请在 30 秒内保留或恢复。"
            : "切页会保留草稿。每行单独应用，开始试用后请在 30 秒内选择“保留更改”。";
    }

    private static string NameOf(string key) => key switch
    {
        "fan_full" => "双风扇全速",
        "fan_curve" => "双风扇曲线",
        _ => Fields.Values.SelectMany(x => x).FirstOrDefault(f => f.Key == key)?.Title ?? key
    };

    private void AdvancedPage(StackPanel page)
    {
        var heading = GridOf("*,Auto");
        var help = Detail("", 14);
        help.Margin = new Thickness(0, 0, 12, 0);
        Place(heading, help);
        var read = ActionButton(_section == "clock" ? "读取频偏" : "读取固件", () => _ = ReadSection(true));
        var actions = Line();
        if (Fields.TryGetValue(_section, out var fields))
        {
            var discard = ActionButton("放弃本页草稿", () =>
            {
                foreach (var field in fields) _edits.Remove(field.Key);
                Refresh();
            });
            _bindings.Add(() => discard.IsEnabled = fields.Any(f => _edits.ContainsKey(f.Key)));
            actions.Children.Add(discard);
        }
        actions.Children.Add(read);
        Place(heading, actions, 1);
        page.Children.Add(heading);
        _bindings.Add(() =>
        {
            help.Text = Guidance();
            ToolTip.SetTip(help, _readError ?? _backupError ?? _controls?.Errors.Values.FirstOrDefault());
            read.IsEnabled = !_reading && (_section == "clock" || Ready && _hardware.HasBridge);
            read.Classes.Set("accent", read.IsEnabled && _controls?.Items.Count == 0);
            help.Foreground = _readError != null || _backupError != null ||
                _controls?.Errors.Count > 0 || _controls?.Pending.Count > 0
                ? ColorBrush(Dark ? "#FFCB87" : "#974800") : Muted;
        });
        if (_section != "clock" && (_hardware.Model != "83DG" || _hardware.Bios != "NMCN28WW"))
        {
            page.Children.Add(Box(Detail("当前 BIOS 尚未验证此组控制项，已停用固件调节。")));
            return;
        }
        if (_controls == null && _readError == null && _loadedFirmware.Contains(_section))
        {
            // Do not flash example values while refreshing an already loaded tab.
            page.Children.Add(Box(Detail("正在核对固件当前值和本页草稿…")));
            return;
        }
        if (_section == "fan")
        {
            FanPage(page);
            return;
        }
        foreach (var field in Fields[_section]) page.Children.Add(TuneRow(field));
        var note = _section switch
        {
            "clock" => "频偏只作用于 P0。超频可能导致计算错误、黑屏或系统不稳定，请先保存开发工作。归零可撤销频偏，程序不会在启动时自动超频。",
            "gpu" => "上方显示 NVIDIA 实际功耗和生效上限。联想固件的设置值还会受驱动、温度及整机功耗分配影响。",
            _ => "联合负载限制适用于 CPU 与独显共同工作时。仅使用 CPU 编译时，请在“CPU 功耗”调节 PL1 和 PL2。"
        };
        page.Children.Add(Detail(note, 14));
    }

    private Border TuneRow(Field field)
    {
        var key = field.Key;
        var item = _controls?.Items.GetValueOrDefault(key);
        var choices = item?.Choices ?? field.Preview;
        var fallback = item?.Default[0] ?? field.Default;
        var live = item?.Current[0];
        bool available = choices.Length > 1;
        int Value() => _edits.GetValueOrDefault(key)?[0] ?? live ?? fallback;
        int Index() => Array.IndexOf(choices, Value());
        void Set(int index)
        {
            if (_sync || index < 0 || index >= choices.Length) return;
            EditSetting(key, [choices[index]]);
        }

        var grid = GridOf("*,Auto");
        var labels = Stack(4);
        labels.VerticalAlignment = VerticalAlignment.Center;
        labels.Children.Add(Line(Text(field.Title, 15, true), DraftLabel(key)));
        string Show(int n) => $"{n} {field.Unit}";
        var range = !available ? "不可用" : choices.Length <= 7
            ? string.Join(" / ", choices) + " " + field.Unit : $"{choices[0]} – {Show(choices[^1])}";
        var current = Detail(live.HasValue ? $"当前 {Show(live.Value)}　·　{range}" :
            available ? $"预览　·　{range}" : "未读取到可用范围");
        labels.Children.Add(current);
        ToolTip.SetTip(labels, _controls?.Errors.GetValueOrDefault(key) ?? field.Help);
        labels.Margin = new Thickness(0, 0, 10, 0);
        Place(grid, labels);

        var slider = new Slider
        {
            Minimum = 0, Maximum = Math.Max(1, choices.Length - 1), TickFrequency = 1,
            SmallChange = 1, LargeChange = choices.Length > 100 ? 10 : 1, IsSnapToTickEnabled = true,
            Width = 190, VerticalAlignment = VerticalAlignment.Center, IsEnabled = available
        };
        Avalonia.Automation.AutomationProperties.SetName(slider, field.Title);
        slider.ValueChanged += (_, e) => Set((int)Math.Round(e.NewValue));
        var value = Text("—", 16, true);
        value.Width = 88;
        value.TextAlignment = TextAlignment.Center;
        value.Foreground = Accent;
        var entry = DraftNumber(field.Title, value, () => Value(), () => range,
            n => choices.Contains(n), n => Set(Array.IndexOf(choices, n)));
        entry.IsEnabled = available;
        var less = IconButton("minus", "降低一个步进", () => Set(Index() - 1));
        var more = IconButton("plus", "增加一个步进", () => Set(Index() + 1));
        var reset = IconButton("reset", $"载入默认值 {Show(fallback)}", () => Set(Array.IndexOf(choices, fallback)));
        var previous = RestoreButton(key);
        var apply = ActionButton("应用", () => _ = ChangeTune("edit", key, [Value()]), true);
        Avalonia.Automation.AutomationProperties.SetName(apply, "应用" + field.Title);
        ToolTip.SetTip(apply, "只应用这一项，确认后试用 30 秒");
        Place(grid, Line(slider, less, entry, more, reset, previous, apply), 1);
        grid.MinHeight = 52;
        _bindings.Add(() =>
        {
            slider.Value = Math.Max(0, Index());
            value.Text = available ? Show(Value()) : "—";
            less.IsEnabled = available && Index() > 0;
            more.IsEnabled = available && Index() < choices.Length - 1;
            reset.IsEnabled = available && Value() != fallback;
            apply.IsEnabled = CanChange(key) && Value() != live;
        });
        return Box(grid, 15);
    }

    private Button RestoreButton(string key)
    {
        var recovery = _controls?.Pending.ContainsKey(key) == true;
        var prior = (recovery ? _controls?.Pending : _controls?.Previous)?.GetValueOrDefault(key);
        var button = ActionButton(recovery ? "恢复中断" : "还原", () =>
        {
            if (prior != null) _ = ChangeTune(recovery ? "pending" : "previous", key, prior);
        });
        ToolTip.SetTip(button, prior == null ? "尚无此项备份" : $"恢复到上次调整前　{DisplayTune(key, prior)}");
        _bindings.Add(() =>
        {
            var actual = _controls?.Items.GetValueOrDefault(key)?.Current;
            button.IsEnabled = Ready && prior != null && actual != null &&
                (recovery || CanChange(key) && !actual.SequenceEqual(prior));
        });
        return button;
    }

    private static string DisplayTune(string key, int[] values) => key switch
    {
        "fan_curve" => string.Join(" · ", values),
        "fan_full" => values[0] == 1 ? "全速" : "按曲线运行",
        _ => values[0] + " " + Fields.Values.SelectMany(x => x).Single(f => f.Key == key).Unit
    };

    private async Task ChangeTune(string source, string key, int[] target)
    {
        if (_busy || Quitting || _controls?.Items.GetValueOrDefault(key) is not { } item) return;
        var change = new TuneChange(source, key, item.Current, target);
        var generation = _readGeneration;
        try { change.Validate(_state, _controls); }
        catch (InvalidOperationException e) { Notice(e.Message, true); return; }
        var recovery = source == "pending";
        var compare = $"当前　{DisplayTune(key, item.Current)}\n目标　{DisplayTune(key, target)}";
        var risk = _section switch
        {
            "clock" => "超频可能导致计算出错、黑屏或死机。请先保存工作。系统失去响应时无法保证回退。",
            "fan" => "双风扇联动，可能改变温度和噪声。请留意实际转速与温度。",
            _ => "修改功耗或温度限制可能影响散热和系统稳定性。"
        };
        if (!await Prompt(NameOf(key), compare + "\n\n" + (recovery
            ? "将直接恢复中断前的记录。回读成功后清除中断标记。"
            : risk + "请保持接电及自定义模式。30 秒内未确认将尝试恢复。"),
            recovery ? "确认恢复" : "开始试用")) return;
        var completed = false;
        await CpuOperation(async () =>
        {
            if (_controls == null || generation != _readGeneration)
                throw new InvalidOperationException("参数已过期，请重新读取");
            change.Validate(_hardware.Read(), _controls);
            var result = await CpuClient.Apply(change, async () => !Quitting && Shown &&
                await Prompt("保留更改？", compare + "\n\n驱动已回读新值。关闭窗口或倒计时结束会尝试恢复。",
                    "保留更改", trial: true));
            completed = true;
            return result;
        });
        if (completed) _edits.Remove(key);
        if (generation != _readGeneration) return;
        if (Shown) await ReadSection(true);
        else
        {
            InvalidateTuning();
            Build();
        }
    }
}
