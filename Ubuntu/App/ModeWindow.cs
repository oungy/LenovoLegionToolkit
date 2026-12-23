using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.Platform;

namespace Legion.Desktop;

internal sealed class ModeWindow : Window
{
    // Microsoft Fluent UI System Icons, Gauge 24 Regular (MIT). See NOTICES.md.
    private const string Gauge = "M7.93413 16.0659C8.22703 16.3588 8.22703 16.8336 7.93413 17.1265C7.64124 17.4194 7.16637 17.4194 6.87347 17.1265C4.04217 14.2952 4.04217 9.70478 6.87347 6.87348C8.71833 5.02862 11.3099 4.38674 13.6723 4.94459C14.0755 5.03978 14.3251 5.44375 14.2299 5.84687C14.1347 6.25 13.7308 6.49963 13.3276 6.40444C11.45 5.96106 9.39622 6.47205 7.93413 7.93414C5.68862 10.1797 5.68862 13.8203 7.93413 16.0659ZM17.8879 9.1415C18.2789 9.00477 18.7067 9.21089 18.8435 9.60189C19.7333 12.1463 19.1624 15.0907 17.1265 17.1265C16.8336 17.4194 16.3588 17.4194 16.0659 17.1265C15.773 16.8336 15.773 16.3588 16.0659 16.0659C17.6791 14.4526 18.1344 12.1183 17.4276 10.097C17.2908 9.70604 17.4969 9.27824 17.8879 9.1415ZM15.8791 6.66732C16.1062 6.47297 16.439 6.46653 16.6734 6.65195C16.9078 6.83738 16.9781 7.16278 16.8412 7.42842L16.7119 7.67862C16.6295 7.83801 16.5113 8.06624 16.3681 8.34179C16.0818 8.89278 15.6954 9.63339 15.2955 10.3912C14.8959 11.1485 14.4815 11.9253 14.1395 12.5479C13.9686 12.8589 13.8142 13.1344 13.6879 13.3509C13.5703 13.5524 13.4548 13.7421 13.3688 13.8508C12.7263 14.6629 11.5471 14.8004 10.735 14.1579C9.92288 13.5154 9.78538 12.3362 10.4279 11.5241C10.5139 11.4154 10.672 11.2593 10.8409 11.0986C11.0226 10.9258 11.2552 10.7121 11.5185 10.4744C12.0457 9.9983 12.7063 9.41631 13.3514 8.85315C13.9969 8.28961 14.6288 7.74321 15.0991 7.33783C15.3343 7.1351 15.5292 6.96755 15.6654 6.85065L15.8791 6.66732ZM22 12C22 17.5228 17.5228 22 12 22C6.47715 22 2 17.5228 2 12C2 6.47715 6.47715 2 12 2C17.5228 2 22 6.47715 22 12ZM3.5 12C3.5 16.6944 7.30558 20.5 12 20.5C16.6944 20.5 20.5 16.6944 20.5 12C20.5 7.30558 16.6944 3.5 12 3.5C7.30558 3.5 3.5 7.30558 3.5 12Z";

    private readonly DispatcherTimer _dismiss = new();
    private readonly TextBlock _label = new()
    {
        FontSize = 16, FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center,
        FontFamily = new FontFamily("Ubuntu, Noto Sans CJK SC, sans-serif")
    };
    private readonly Avalonia.Controls.Shapes.Path _icon = new()
    {
        Width = 32, Height = 32, Stretch = Stretch.Uniform,
        Data = StreamGeometry.Parse(Gauge), VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Border _panel = new()
    {
        Padding = new Thickness(16, 0, 16, 0), CornerRadius = new CornerRadius(9),
        BorderThickness = new Thickness(1)
    };

    public ModeWindow()
    {
        Title = "Legion Toolkit · Fn + Q";
        Width = ModePopup.Width;
        Height = ModePopup.Height;
        Background = Brushes.Transparent;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        WindowStartupLocation = WindowStartupLocation.Manual;
        SystemDecorations = SystemDecorations.None;
        CanResize = false;
        Topmost = true;
        Focusable = false;
        ShowActivated = false;
        ShowInTaskbar = false;
        _panel.Child = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 20, VerticalAlignment = VerticalAlignment.Center,
            Children = { _icon, _label }
        };
        Content = _panel;
        _dismiss.Tick += (_, _) => Dismiss();
        PointerPressed += (_, _) => Dismiss();
        Closed += (_, _) => _dismiss.Stop();
    }

    public void Present(string mode, Options options)
    {
        _dismiss.Stop();
        bool dark = options.Theme != "Light";
        _icon.Fill = Brush.Parse(ModePopup.Color(mode, dark));
        _label.Text = Mapping.Label(mode);
        _label.Foreground = Brush.Parse(dark ? "#FFFFFF" : "#202020");
        _panel.Background = Brush.Parse(dark ? "#F3262626" : "#F5F7F7F7");
        _panel.BorderBrush = Brush.Parse(dark ? "#505050" : "#CDCDCD");
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen == null) return;
        var rect = screen.WorkingArea;
        var pos = ModePopup.Origin(options, rect.X, rect.Y, rect.Width, rect.Height, screen.Scaling);
        Position = new PixelPoint(pos.X, pos.Y);
        if (!IsVisible) Show();
        _dismiss.Interval = TimeSpan.FromMilliseconds(ModePopup.Duration(options));
        _dismiss.Start();
    }

    public void Dismiss()
    {
        _dismiss.Stop();
        if (IsVisible) Hide();
    }
}
