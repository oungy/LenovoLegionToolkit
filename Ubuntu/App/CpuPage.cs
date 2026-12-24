using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace Legion.Desktop;

public sealed partial class MainWindow
{
    private readonly CpuPresets _presets = new(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
    private CpuPair? _draft;
    private string? _selected;
    private Dictionary<string, CpuBackup>? _backups;
    private string? _interrupted;
    private string? _backupError;
    private bool CanTune => _hardware.Model == "83DG" && _state.SupportsCustom &&
        _state is { Power: "custom", Ac: true } && CpuPair.Current(_tuning)?.Fits(_tuning) == true;
    private bool Pending => _backups?.ContainsKey("pending") == true;

    private static StackPanel Line(params Control[] children)
    {
        var line = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 9
        };
        foreach (var control in children) line.Children.Add(control);
        return line;
    }

    private static Button ActionButton(string text, Action action, bool primary = false)
    {
        var button = new Button
        {
            Content = text, MinHeight = 37, Padding = new Thickness(15, 6),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        if (primary) button.Classes.Add("accent");
        button.Click += (_, _) => action();
        return button;
    }

    private Button IconButton(string icon, string hint, Action action)
    {
        var b = ActionButton("", action);
        b.Width = 37;
        b.Padding = default;
        b.Content = IconFor(icon, 17);
        Avalonia.Automation.AutomationProperties.SetName(b, hint);
        ToolTip.SetTip(b, hint);
        return b;
    }

    private async Task ReadBackups()
    {
        try
        {
            (_backups, _interrupted) = await CpuClient.Records();
            _backupError = null;
        }
        catch (Exception e)
        {
            _backups = null;
            _interrupted = null;
            _backupError = string.IsNullOrEmpty(e.Message) ? "请检查系统授权服务" : e.Message;
        }
    }

    private void ReadCpu()
    {
        bool follow = _selected == null && _draft == CpuPair.Current(_tuning);
        _tuning = _hardware.ReadTuning();
        if (follow || _draft == null) _draft = CpuPair.Current(_tuning);
    }

    private Control CustomPage()
    {
        ReadCpu();
        var page = Stack(10);
        var top = GridOf("*,Auto");
        var title = Text("自定义模式", 24, true);
        Place(top, Line(title, TuneTabs()));
        var mode = ActionButton("", () => Request(Feature.Power, _state.Power == "custom" ? "balanced" : "custom"));
        var modeLabel = Live(() => Mapping.Label(_state.Power ?? "—"), 14, true);
        var controls = Line(IconFor("power", 22, ColorBrush(Dark ? "#B69BFF" : "#6334E3")), modeLabel, mode);
        mode.Margin = new Thickness(12, 0, 0, 0);
        Place(top, controls, 1);
        _bindings.Add(() =>
        {
            bool active = _state.Power == "custom";
            mode.Content = active ? "回到均衡模式" : "启用自定义模式";
            mode.IsEnabled = _hardware.Model == "83DG" && _state.SupportsCustom &&
                (active || _state.Ac == true) && _state.Power != null;
            mode.Classes.Set("accent", !active && mode.IsEnabled);
        });
        page.Children.Add(top);
        if (_section != "cpu")
        {
            page.Children.Add(MonitorStrip());
            AdvancedPage(page);
            return page;
        }
        page.Children.Add(PresetRow());
        page.Children.Add(MonitorStrip());
        var heading = GridOf("*,Auto");
        heading.Margin = new Thickness(0, 7, 0, 0);
        Place(heading, Text("CPU 功耗限制", 18, true));
        Place(heading, Detail("滑块只修改草稿，点击“应用”后可试用 30 秒。"), 1);
        page.Children.Add(heading);
        page.Children.Add(LimitRow(true));
        page.Children.Add(LimitRow(false));
        var backupTitle = Text("备份与恢复", 18, true);
        backupTitle.Margin = new Thickness(0, 7, 0, 0);
        page.Children.Add(backupTitle);
        page.Children.Add(BackupRow());

        var actions = GridOf("*,Auto");
        var hint = Detail("", 14);
        hint.Margin = new Thickness(0, 0, 15, 0);
        Place(actions, hint);
        var load = ActionButton("载入当前值", () =>
        {
            _draft = CpuPair.Current(_tuning);
            _selected = null;
            Build();
        });
        var save = ActionButton("保存预设", () => _ = EditPreset("save"));
        var apply = ActionButton("应用", () => _ = ChangeCpu("edit", _draft), true);
        apply.MinWidth = 112;
        Place(actions, Line(load, save, apply), 1);
        actions.Margin = new Thickness(0, 8, 0, 0);
        page.Children.Add(actions);
        _bindings.Add(() =>
        {
            var current = CpuPair.Current(_tuning);
            var valid = _draft?.Fits(_tuning) == true;
            load.IsEnabled = current != null;
            save.IsEnabled = valid;
            apply.IsEnabled = valid && CanTune && current != _draft && _backups != null && !Pending && _interrupted == null;
            hint.Text = Pending ? "上次调整未完成。请接电、启用自定义模式，再恢复中断前的参数。" :
                _interrupted != null ? RecoveryHint(_interrupted) :
                !_state.SupportsCustom ? "驱动未提供自定义模式。" :
                _draft?.Pl1 > _draft?.Pl2 ? "持续功耗限制 PL1 不能高于短时功耗限制 PL2。" :
                !valid ? "请检查设备可用性、功耗范围及步进。" :
                _backupError != null ? "无法读取功耗备份，已暂停应用。请检查授权服务后刷新。" :
                _state.Ac != true ? "请连接电源，再启用自定义模式。现在可以编辑、保存预设。" :
                !CanTune ? "请点右上角“启用自定义模式”。现在可以编辑、保存预设。" :
                current == _draft ? "草稿与当前硬件读数一致。" : $"待应用　{current}  →  {_draft}";
            hint.Foreground = !valid || Pending || _interrupted != null || _backupError != null
                ? ColorBrush(Dark ? "#FFCB87" : "#974800") : Muted;
        });
        return page;
    }

    private Border PresetRow()
    {
        List<CpuPreset> items;
        try { items = _presets.Load(); }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            items = [];
            _message = e.Message;
            _messageUntil = DateTime.UtcNow.AddSeconds(12);
            _error = true;
        }
        var selected = items.FindIndex(p => p.Name == _selected);
        if (selected < 0) _selected = null;
        var combo = new ComboBox
        {
            ItemsSource = items.Select(p => p.Name).ToList(), SelectedIndex = selected, Width = 226,
            PlaceholderText = items.Count > 0 ? "选择已保存的预设" : "尚无预设", MinHeight = 38,
            IsEnabled = items.Count > 0, VerticalAlignment = VerticalAlignment.Center
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (_sync || combo.SelectedIndex < 0) return;
            var preset = items[combo.SelectedIndex];
            _selected = preset.Name;
            _draft = preset.Limits;
            Refresh();
        };
        var edit = IconButton("edit", "重命名", () => _ = EditPreset("rename"));
        var remove = IconButton("trash", "删除预设", () => _ = EditPreset("delete"));
        var add = ActionButton("＋  新增", () => _ = EditPreset("add"));
        var description = Detail("");
        _bindings.Add(() =>
        {
            var preset = items.FirstOrDefault(p => p.Name == _selected);
            edit.IsEnabled = remove.IsEnabled = preset != null;
            add.IsEnabled = _draft?.Fits(_tuning) == true;
            description.Text = preset == null ? "将当前草稿另存为预设。切换预设不会写入硬件。" :
                $"已保存　{preset.Limits}" + (preset.Limits != _draft ? "　·　草稿已修改" : "");
        });
        var import = ActionButton("导入", () => _ = ImportPresets());
        return CpuRow("tune", "功耗预设", description,
            Line(import, ExportButton(items.Count > 0), combo, edit, remove, add));
    }

    private Border CpuRow(string icon, string name, TextBlock description, Control controls)
    {
        var row = GridOf("Auto,*,Auto");
        var symbol = IconFor(icon, 22);
        symbol.Margin = new Thickness(0, 0, 16, 0);
        Place(row, symbol);
        var labels = Stack(3);
        labels.Margin = new Thickness(0, 0, 12, 0);
        labels.VerticalAlignment = VerticalAlignment.Center;
        labels.Children.Add(Text(name, 15, true));
        labels.Children.Add(description);
        Place(row, labels, 1);
        Place(row, controls, 2);
        row.MinHeight = 50;
        return Box(row, 15);
    }

    private Border LimitRow(bool first)
    {
        PowerLimit? Limit() => first ? _tuning?.Pl1 : _tuning?.Pl2;
        var name = first ? "持续功耗限制  ·  PL1" : "短时功耗限制  ·  PL2";
        var label = Detail("");
        var slider = new Slider { Width = 232, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
        Avalonia.Automation.AutomationProperties.SetName(slider, name);
        var watts = Text("—", 17, true);
        watts.Foreground = Accent;
        watts.Width = 67;
        watts.TextAlignment = TextAlignment.Center;
        int? Value() => first ? _draft?.Pl1 : _draft?.Pl2;
        void Set(int? next)
        {
            if (_sync || _draft == null || next is not int n || !CpuPair.Valid(n, Limit())) return;
            _draft = first ? _draft with { Pl1 = n } : _draft with { Pl2 = n };
            Refresh();
        }
        slider.ValueChanged += (_, e) => Set((int)Math.Round(e.NewValue));
        var entry = DraftNumber(name, watts, Value,
            () => $"{Limit()?.Minimum} – {Limit()?.Maximum} W，步进 {Limit()?.Increment} W",
            n => CpuPair.Valid(n, Limit()), n => Set(n));
        var less = IconButton("minus", "降低一个步进", () => Set(Value() - Limit()?.Increment));
        var more = IconButton("plus", "增加一个步进", () => Set(Value() + Limit()?.Increment));
        var reset = IconButton("reset", "载入此项的固件默认值", () => Set(Limit()?.Default));
        reset.Margin = new Thickness(7, 0, 0, 0);
        _bindings.Add(() =>
        {
            var lim = Limit();
            label.Text = $"当前 {Num(lim?.Current, " W")}　·　范围 {Num(lim?.Minimum)} – {Num(lim?.Maximum, " W")}" +
                $"　·　默认 {Num(lim?.Default, " W")}　·　步进 {Num(lim?.Increment, " W")}";
            var value = Value();
            watts.Text = Num(value, " W");
            var usable = lim is { Minimum: > 0, Maximum: <= 1000, Increment: > 0 } && lim.Minimum < lim.Maximum && value.HasValue;
            slider.IsEnabled = entry.IsEnabled = usable;
            less.IsEnabled = usable && value - lim?.Increment >= lim?.Minimum;
            more.IsEnabled = usable && value + lim?.Increment <= lim?.Maximum;
            reset.IsEnabled = usable && lim?.Default is int d && d != value && CpuPair.Valid(d, lim);
            if (!usable) return;
            slider.Maximum = lim!.Maximum!.Value;
            slider.Minimum = lim.Minimum!.Value;
            slider.TickFrequency = slider.SmallChange = lim.Increment!.Value;
            slider.Value = value!.Value;
        });
        return CpuRow("chip", name, label, Line(slider, less, entry, more, reset));
    }

    private Border BackupRow()
    {
        var list = new ComboBox
        {
            MinHeight = 38, Width = 300, VerticalAlignment = VerticalAlignment.Center, PlaceholderText = "尚无备份"
        };
        var info = Detail("");
        var save = ActionButton("备份当前值", () => _ = SaveCpuBackup());
        var restore = ActionButton("恢复", () =>
        {
            if (list.SelectedItem is Option slot && _backups?.TryGetValue(slot.Code, out var b) == true)
                _ = ChangeCpu(slot.Code, b.Limits);
        });
        Dictionary<string, CpuBackup>? shown = null;
        _bindings.Add(() =>
        {
            if (shown != _backups && !list.IsDropDownOpen)
            {
                var old = (list.SelectedItem as Option)?.Code;
                shown = _backups;
                var options = new List<Option>();
                foreach (var (key, text) in new[] { ("pending", "中断前"), ("manual", "手动备份"), ("previous", "上次应用前") })
                    if (shown?.TryGetValue(key, out var b) == true && (!Pending || key == "pending"))
                        options.Add(new(key, $"{text}　{b.Limits}　{b.DisplayTime}"));
                list.ItemsSource = options;
                list.SelectedItem = options.FirstOrDefault(x => x.Code == old) ?? options.FirstOrDefault();
            }
            list.IsEnabled = _backups?.Count > 0;
            save.IsEnabled = CanTune && _backups != null && !Pending;
            restore.IsEnabled = CanTune && _interrupted == null && list.SelectedItem is Option item &&
                _backups?.TryGetValue(item.Code, out var backup) == true &&
                (Pending || backup.Limits != CpuPair.Current(_tuning));
            info.Text = Pending ? "检测到未完成的调整，恢复后才能再次应用。" :
                _backupError != null ? "备份服务不可用。请安装最新版本后刷新。" :
                "手动备份独立保存。每次应用前自动记录原值。";
            ToolTip.SetTip(info, _backupError);
        });
        list.SelectionChanged += (_, _) => { if (!_sync) Refresh(); };
        return CpuRow("backup", "参数备份", info, Line(list, save, restore));
    }
}
