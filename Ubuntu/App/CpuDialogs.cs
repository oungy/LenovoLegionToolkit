using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;

namespace Legion.Desktop;

public sealed partial class MainWindow
{
    private Button DraftNumber(string title, TextBlock display, Func<int?> value, Func<string> range,
        Func<int, bool> allowed, Action<int> update)
    {
        var button = Flat(display, () => _ = Edit());
        button.Height = 37;
        button.VerticalAlignment = VerticalAlignment.Center;
        button.BorderBrush = Outline;
        button.BorderThickness = new Thickness(1);
        Avalonia.Automation.AutomationProperties.SetName(button, "输入" + title);
        ToolTip.SetTip(button, "点击输入精确数值，只修改草稿");
        async Task Edit()
        {
            if (_busy || Quitting || value() is not int original) return;
            var generation = _readGeneration;
            var input = new TextBox { Text = original.ToString(), MaxLength = 6 };
            if (!await Prompt(title, $"可选值　{range()}\n请输入整数。确认后只修改草稿。", "更新草稿", input))
                return;
            if (generation != _readGeneration || _page != 5 || Quitting || _busy) return;
            if (!int.TryParse(input.Text, out var n) || !allowed(n))
            {
                Notice($"未更改草稿，请按可选范围和步进输入　{range()}", true);
                return;
            }
            update(n);
        }
        return button;
    }

    private async Task<bool> Prompt(string title, string description, string ok, TextBox? input = null,
        CpuChange? change = null, bool trial = false)
    {
        var dialog = new Window
        {
            Title = "Legion Toolkit · " + title, Width = 524, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, CanResize = false, ShowInTaskbar = false,
            SystemDecorations = SystemDecorations.BorderOnly, Background = CanvasColor, Foreground = Foreground,
            FontFamily = FontFamily, FontSize = 14
        };
        var body = Stack(16);
        body.Margin = new Thickness(24);
        body.Children.Add(Text(title, 21, true));
        if (change != null)
        {
            var group = Stack(10);
            // Modal content is fixed to the exact values being authorized.
            Grid Compare(string label, int before, int after)
            {
                var row = GridOf("*,Auto");
                Place(row, Text(label));
                var values = Text($"{before} W    →    {after} W", 15, true);
                if (before != after) values.Foreground = Accent;
                Place(row, values, 1);
                return row;
            }
            group.Children.Add(Compare("持续功耗限制  ·  PL1", change.Original.Pl1, change.Target.Pl1));
            group.Children.Add(Compare("短时功耗限制  ·  PL2", change.Original.Pl2, change.Target.Pl2));
            body.Children.Add(Box(group));
        }
        var live = Text("", 14, true);
        if (trial) body.Children.Add(live);
        body.Children.Add(Detail(description, 14));
        if (input != null)
        {
            body.Children.Add(input);
            dialog.Opened += (_, _) => { input.Focus(); input.SelectAll(); };
        }
        var cancel = ActionButton(trial ? "立即恢复" : "取消", () => dialog.Close(false));
        var accept = ActionButton(ok, () => dialog.Close(true), true);
        if (input != null)
        {
            accept.IsDefault = true;
            input.TextChanged += (_, _) => accept.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        }
        cancel.MinWidth = accept.MinWidth = 106;
        var actions = Line(cancel, accept);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        body.Children.Add(actions);
        dialog.Content = body;
        dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(false); };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        if (trial)
        {
            // Leave headroom for the round trip before the service's 30-second deadline.
            long deadline = Environment.TickCount64 + 29_000;
            void Tick()
            {
                live.Text = LiveSummary();
                var left = (deadline - Environment.TickCount64 + 999) / 1000;
                if (left <= 0) dialog.Close(false);
                else cancel.Content = $"立即恢复 ({left})";
            }
            Tick();
            timer.Tick += (_, _) => Tick();
            timer.Start();
        }
        try { return await dialog.ShowDialog<bool>(this); }
        finally { timer.Stop(); }
    }

    private async Task EditPreset(string action)
    {
        var pair = _draft;
        if (_busy || Quitting) return;
        try
        {
            var original = action == "add" ? null : _selected;
            if (action == "delete" && original != null)
            {
                if (!await Prompt("删除预设", $"删除“{original}”？当前硬件参数和备份将保持不变。", "删除")) return;
                _presets.Delete(original);
                PresetsChanged?.Invoke();
                _selected = null;
                Build();
                Notice("已删除预设");
                return;
            }
            if (action == "rename")
                pair = _presets.Load().Single(p => p.Name == original).Limits;
            if (pair == null || action != "rename" && !pair.Fits(_tuning)) return;
            var name = original;
            if (name == null || action == "rename")
            {
                var input = new TextBox { Text = name ?? $"预设 {_presets.Load().Count + 1}", MaxLength = 32 };
                if (!await Prompt(name == null ? "新增预设" : "重命名预设",
                    $"PL1 / PL2　{pair}　·　预设仅保存在本机。", "保存", input)) return;
                name = input.Text?.Trim() ?? "";
            }
            _presets.Save(original, name, pair);
            PresetsChanged?.Invoke();
            _selected = name;
            Build();
            Notice("已保存预设，硬件参数未改变");
        }
        catch (Exception e) { Notice(e.Message, true); }
    }

    private async Task SaveCpuBackup()
    {
        if (_busy || !CanTune || Pending || CpuPair.Current(_tuning) is not { } current) return;
        var previous = _backups?.GetValueOrDefault("manual");
        var verb = previous == null ? "这会创建独立的手动备份。" : $"将替换手动备份 {previous.Limits}。";
        if (!await Prompt("备份当前参数", $"PL1 / PL2　{current}。{verb}不会写入功耗值。", "备份")) return;
        await CpuOperation(async () =>
        {
            await CpuClient.Backup(current);
            return "已备份当前硬件参数";
        });
    }

    private async Task ChangeCpu(string source, CpuPair? target)
    {
        if (_busy || !CanTune || target == null || CpuPair.Current(_tuning) is not { } original) return;
        var change = new CpuChange(source, original, target);
        bool recovery = source == "pending";
        if (!await Prompt(recovery ? "恢复中断前的功耗限制" : "应用 CPU 功耗限制",
            recovery ? "将恢复上次未完成操作之前的数值，并在回读通过后清除中断记录。" :
            "修改功耗可能影响温度、噪声和稳定性。请保持接电和自定义模式。开始前将备份原值，30 秒内未确认会尝试恢复。",
            recovery ? "确认恢复" : "开始试用", change: change)) return;

        await CpuOperation(async () =>
        {
            change.Validate(_hardware.Read(), _hardware.ReadTuning());
            var result = await CpuClient.Apply(change, async () =>
            {
                if (Quitting || !Shown) return false;
                ReadCpu();
                Refresh();
                return await Prompt("保留新的功耗限制？", "驱动已回读新值。如有异常，请立即恢复。倒计时结束或关闭此窗口将恢复原值。",
                    "保留更改", change: change, trial: true);
            });
            return result;
        });
    }

    private async Task CpuOperation(Func<Task<string>> operation)
    {
        if (_busy || Quitting) return;
        _busy = true;
        _body.IsEnabled = false;
        try
        {
            Notice("正在等待系统授权和设备回读…");
            Notice(await operation());
        }
        catch (Exception e) { Notice(e.Message, true); }
        finally
        {
            _busy = false;
            _body.IsEnabled = true;
            await Poll(true);
        }
    }
}
