using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Legion.Desktop;

public sealed partial class MainWindow
{
    private void FanPage(StackPanel page)
    {
        var full = _controls?.Items.GetValueOrDefault("fan_full")?.Current[0];
        var speed = ActionButton(full == 1 ? "退出全速" : "开启全速", () =>
            _ = ChangeTune("edit", "fan_full", [full == 1 ? 0 : 1]));
        _bindings.Add(() => speed.IsEnabled = CanChange("fan_full"));
        page.Children.Add(CpuRow("power", "双风扇全速", Detail(full switch
        {
            1 => "全速已开启。退出全速后可调整曲线。",
            0 => "当前由固件按曲线调节。全速会同时提高两把风扇的转速。",
            _ => "全速状态未读取。两把风扇共用一张温控表，转速分别回读。"
        }), Line(RestoreButton("fan_full"), speed)));

        const string curve = "fan_curve";
        var current = _controls?.Items.GetValueOrDefault(curve)?.Current;
        int[] reference = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        int[] Levels() => _edits.GetValueOrDefault(curve) ?? current ?? reference;
        var container = Stack(8);
        var heading = GridOf("*,Auto");
        Place(heading, Line(Text("联动曲线  ·  " + (current == null ? "参考预览" : "自定义模式"), 17, true),
            DraftLabel(curve)));
        var reset = ActionButton("参考曲线", () => EditSetting(curve, reference));
        var discard = ActionButton("放弃草稿", () => { _edits.Remove(curve); Refresh(); });
        var apply = ActionButton("应用", () => _ = ChangeTune("edit", curve, Levels()), true);
        Avalonia.Automation.AutomationProperties.SetName(apply, "应用双风扇曲线");
        Place(heading, Line(discard, reset, RestoreButton(curve), apply), 1);
        container.Children.Add(heading);
        var grid = GridOf("106,*,*,*,*,*,*,*,*,*,*", "28,145,26,25,25");
        foreach (var (text, row) in new[] { ("参考 RPM", 0), ("风扇等级", 1), ("档位", 2), ("CPU  °C", 3), ("GPU  °C", 4) })
            Place(grid, Detail(text), 0, row);

        for (int i = 0; i < 10; i++)
        {
            int index = i;
            var slider = new Slider
            {
                Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center,
                Width = 38, Minimum = 1, Maximum = 10, SmallChange = 1, LargeChange = 1,
                TickFrequency = 1, IsSnapToTickEnabled = true, IsEnabled = full != 1
            };
            Avalonia.Automation.AutomationProperties.SetName(slider, $"第 {i + 1} 个温度点的风扇等级");
            slider.ValueChanged += (_, e) =>
            {
                if (_sync) return;
                EditSetting(curve, Cooling.Adjust(Levels(), index, (int)Math.Round(e.NewValue)));
            };
            var rpm = Center("—", true);
            var level = Center("—", true);
            Place(grid, rpm, i + 1);
            Place(grid, slider, i + 1, 1);
            Place(grid, level, i + 1, 2);
            Place(grid, Center(Cooling.Cpu[i].ToString()), i + 1, 3);
            Place(grid, Center(Cooling.Gpu[i].ToString()), i + 1, 4);
            ToolTip.SetTip(slider, $"温度点 {i + 1}　·　最低等级 {Cooling.Minimum[i]}　·　原档位 {current?[i].ToString() ?? "—"}");
            _bindings.Add(() =>
            {
                var n = Levels()[index];
                slider.Value = n;
                rpm.Text = Cooling.Rpm(n).ToString();
                level.Text = n.ToString();
                level.Foreground = current != null && current[index] != n ? Accent : Muted;
            });
        }
        _bindings.Add(() =>
        {
            discard.IsEnabled = _edits.ContainsKey(curve);
            reset.IsEnabled = full != 1 && !Levels().SequenceEqual(reference);
            apply.IsEnabled = CanChange(curve) && full == 0 && current != null && !current.SequenceEqual(Levels());
        });
        container.Children.Add(grid);
        container.Children.Add(Detail("向上拖动可提高该温度点的风扇等级。相邻点会随之调整，保持曲线不下降。第 1 档对应 0 RPM，实际转速由固件决定。"));
        page.Children.Add(Box(container));

        TextBlock Center(string value, bool highlight = false)
        {
            var label = Text(value, highlight ? 15 : 14, highlight);
            label.Foreground = highlight ? Accent : Muted;
            label.HorizontalAlignment = HorizontalAlignment.Center;
            return label;
        }
    }
}
