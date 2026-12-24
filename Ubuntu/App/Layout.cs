using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Interactivity;

namespace Legion.Desktop;

public sealed partial class MainWindow
{
    private bool Dark => _options.Theme != "Light";
    private static IBrush ColorBrush(string hex) => new SolidColorBrush(Color.Parse(hex));
    private IBrush Accent => ColorBrush(Dark ? "#50C5FF" : "#006BA5");
    private IBrush Muted => ColorBrush(Dark ? "#D2D2D2" : "#505050");
    private IBrush CanvasColor => ColorBrush(Dark ? "#2C2C2C" : "#F3F3F3");
    private IBrush CardColor => ColorBrush(Dark ? "#393939" : "#FEFEFE");
    private IBrush Outline => ColorBrush(Dark ? "#474747" : "#E4E4E4");
    private static Grid GridOf(string columns = "*", string rows = "*") => new()
    {
        ColumnDefinitions = new ColumnDefinitions(columns),
        RowDefinitions = new RowDefinitions(rows)
    };

    private static void Place(Grid grid, Control child, int column = 0, int row = 0)
    {
        Grid.SetColumn(child, column);
        Grid.SetRow(child, row);
        grid.Children.Add(child);
    }

    private static TextBlock Text(string label, double size = 14, bool bold = false) => new()
    {
        Text = label, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis
    };

    private TextBlock Detail(string label, double size = 13) => new()
    {
        Text = label, FontSize = size, Foreground = Muted, TextWrapping = TextWrapping.Wrap,
        LineHeight = size + 7, VerticalAlignment = VerticalAlignment.Center
    };

    private Border Box(Control content, int padding = 16) => new()
    {
        Background = CardColor, CornerRadius = new CornerRadius(6),
        BorderThickness = new Thickness(1), BorderBrush = Outline,
        Padding = new Thickness(padding), Child = content
    };

    private static StackPanel Stack(int space = 10) => new() { Spacing = space };
    private static Button Flat(Control child, Action action)
    {
        var button = new Button
        {
            Content = child, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, Padding = default,
            BorderThickness = default, Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            CornerRadius = new CornerRadius(5)
        };
        button.Click += (_, _) => action();
        return button;
    }

    private void Build()
    {
        Application.Current!.RequestedThemeVariant = Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        Background = ColorBrush(Dark ? "#202020" : "#EAEAEA");
        Foreground = Dark ? Brushes.White : ColorBrush("#202020");
        var layout = GridOf("92,*", "44,*");
        var title = GridOf("Auto,*,Auto,46,46,46");
        Grid.SetColumnSpan(title, 2);
        var caption = Text("Lenovo Legion Toolkit   0.5.0", 14);
        caption.Margin = new Thickness(16, 0);
        Place(title, caption);
        var drag = new Border { Background = Brushes.Transparent };
        drag.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2) ToggleMaximized();
            else BeginMoveDrag(e);
        };
        Place(title, drag, 1);
        var host = new Border
        {
            CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), BorderBrush = Outline,
            VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 4),
            Margin = new Thickness(0, 0, 12, 0), Child = Text(_hardware.Product ?? "Lenovo Legion", 13)
        };
        Place(title, host, 2);
        void WindowButton(int col, string icon, string tip, Action action)
        {
            var b = Flat(IconFor(icon, 15), action);
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            b.VerticalContentAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(b, tip);
            Place(title, b, col);
        }
        WindowButton(3, "minus", "最小化", () => WindowState = WindowState.Minimized);
        WindowButton(4, "max", "最大化 / 还原", ToggleMaximized);
        WindowButton(5, "close", "关闭", Close);
        Place(layout, title);
        var nav = GridOf("*", "78,78,78,78,*,78,78");
        nav.Margin = new Thickness(10, 1, 10, 12);
        Place(layout, nav, 0, 1);
        var panel = GridOf("*", "*,36");
        _body = new Border { IsEnabled = !_busy };
        Place(panel, _body);
        var footer = GridOf("Auto,*,Auto");
        footer.Margin = new Thickness(24, 0);
        Place(footer, new Border
        {
            Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = Accent,
            Margin = new Thickness(0, 0, 8, 0)
        });
        _status = Text("", 12);
        Place(footer, _status, 1);
        var refresh = Flat(Text("刷新", 12), () => _ = Poll(true));
        refresh.Padding = new Thickness(10, 0);
        refresh.VerticalContentAlignment = VerticalAlignment.Center;
        Place(footer, refresh, 2);
        Place(panel, footer, 0, 1);
        Place(layout, new Border
        {
            Background = CanvasColor, CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, 0, 12, 12), Child = panel
        }, 1, 1);
        void Nav(int index, int row, string glyph, string label)
        {
            var active = _page == index;
            var group = GridOf();
            var stack = Stack(5);
            stack.VerticalAlignment = VerticalAlignment.Center;
            stack.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(IconFor(glyph, 24, active ? Accent : Muted));
            var text = Text(label, 12);
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.Foreground = active ? Accent : Muted;
            stack.Children.Add(text);
            Place(group, stack);
            if (active) Place(group, new Border
            {
                Background = Accent, Width = 4, Height = 30, CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Left
            });
            var button = Flat(group, () =>
            {
                if (index != 5) InvalidateTuning();
                _page = index;
                Build();
                UpdateActivity();
                _ = Poll(true);
            });
            button.Margin = new Thickness(0, 1);
            if (active) button.Background = CanvasColor;
            Place(nav, button, 0, row);
        }
        Nav(0, 0, "home", "主页");
        Nav(1, 1, "battery", "电池");
        Nav(2, 2, "rocket", "自动化");
        Nav(5, 3, "tune", "自定义");
        Nav(3, 5, "settings", "设置");
        Nav(4, 6, "info", "关于");

        _bindings.Clear();
        var content = _page switch
        {
            1 => BatteryPage(), 2 => ActionsPage(), 3 => SettingsPage(),
            4 => AboutPage(), 5 => CustomPage(), _ => Dashboard()
        };
        content.Margin = new Thickness(24, 20, 24, 8);
        _body.Child = new ScrollViewer { Content = content };
        Content = layout;
        Refresh();
    }

    private void ToggleMaximized() => WindowState = WindowState == WindowState.Maximized
        ? WindowState.Normal : WindowState.Maximized;

    private static Grid Pair(Control a, Control b, int gap = 16)
    {
        var grid = GridOf($"*,{gap},*");
        Place(grid, a);
        Place(grid, b, 2);
        return grid;
    }

    private Border Row(string glyph, string title, string description, Control widget)
    {
        var row = GridOf("Auto,*,Auto");
        var icon = IconFor(glyph, 22);
        icon.Margin = new Thickness(1, 0, 16, 0);
        Place(row, icon);
        var text = Stack(3);
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new Thickness(0, 0, 15, 0);
        text.Children.Add(Text(title, 15, true));
        text.Children.Add(Detail(description));
        Place(row, text, 1);
        widget.VerticalAlignment = VerticalAlignment.Center;
        Place(row, widget, 2);
        row.MinHeight = 54;
        return Box(row);
    }

    private sealed record Option(string Code, string Label)
    {
        public override string ToString() => Label;
    }

    private Control Select(Feature key)
    {
        var combo = new ComboBox { Width = 145, MinHeight = 38, FontSize = 14,
            Background = ColorBrush(Dark ? "#454545" : "#F5F5F5"), BorderBrush = Outline };
        combo.SelectionChanged += (_, _) =>
        {
            if (_sync || combo.SelectedItem is not Option item) return;
            Request(key, item.Code);
        };
        string? last = null;
        _bindings.Add(() =>
        {
            if (combo.IsDropDownOpen) return;
            var current = LinuxFeature.Current(key, _state, _panel);
            string[] values = key switch
            {
                Feature.Power => _state.PowerModes,
                Feature.Charge => _state.Modes,
                Feature.Rate => _panel?.Rates ?? [],
                Feature.Backlight => ["0", "1", "2"],
                _ => []
            };
            var tag = string.Join(',', values);
            if (last != tag)
            {
                combo.ItemsSource = values.Select(v => new Option(v, Mapping.Label(v))).ToList();
                last = tag;
            }
            combo.IsEnabled = current != null && values.Length > 0 && _hardware.Model == "83DG";
            combo.PlaceholderText = current != null ? Mapping.Label(current) : "不可用";
            if ((combo.SelectedItem as Option)?.Code != current)
                combo.SelectedIndex = Array.IndexOf(values, current);
        });
        return combo;
    }

    private ToggleSwitch Toggle(Func<bool?> read, Action<bool> write)
    {
        var toggle = new ToggleSwitch { OnContent = "", OffContent = "", MinWidth = 0, Width = 52 };
        toggle.IsCheckedChanged += (_, _) => { if (!_sync) write(toggle.IsChecked == true); };
        _bindings.Add(() =>
        {
            var value = read();
            toggle.IsEnabled = value.HasValue;
            toggle.IsChecked = value == true;
        });
        return toggle;
    }

    private ToggleSwitch Switch(Feature key) => Toggle(
        () => LinuxFeature.Current(key, _state, _panel) switch { "1" => true, "0" => false, _ => null },
        enabled => Request(key, enabled ? "1" : "0"));

    private Control Brightness()
    {
        var slider = new Slider { Minimum = 1, Maximum = 100, Width = 145,
            IsSnapToTickEnabled = true, TickFrequency = 1 };
        // A binding, style or attachment can change Value. Commit only real input gestures.
        bool dragging = false;
        void Commit()
        {
            if (_sync || _busy || !slider.IsEnabled || !IsVisible || _page != 0) return;
            int level = (int)Math.Round(slider.Value);
            if (_panel?.Brightness is int old && old != level)
                Request(Feature.Brightness, level.ToString());
        }
        slider.AddHandler(PointerPressedEvent, (_, e) =>
            dragging = e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed, RoutingStrategies.Tunnel, true);
        slider.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            if (dragging) Commit();
            dragging = false;
        }, RoutingStrategies.Bubble, true);
        slider.AddHandler(KeyUpEvent, (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
                Commit();
        }, RoutingStrategies.Bubble, true);
        _bindings.Add(() =>
        {
            if (dragging) return;
            slider.IsEnabled = _panel?.Brightness != null;
            if (_panel?.Brightness is not int brightness) return;
            slider.Maximum = _panel.Maximum ?? 100;
            slider.Minimum = _panel.Minimum ?? 1;
            slider.Value = brightness;
        });
        return slider;
    }
}
