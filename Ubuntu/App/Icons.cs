using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Legion.Desktop;

public sealed partial class MainWindow
{
    private Viewbox IconFor(string key, double size, IBrush? ink = null)
    {
        string data = key switch
        {
            "tune" => "M3 5 H8 M12 5 H21 M8 3 H12 V7 H8 Z M3 12 H14 M18 12 H21 M14 10 H18 V14 H14 Z M3 19 H6 M10 19 H21 M6 17 H10 V21 H6 Z",
            "home" => "M3 10 L12 2 L21 10 V21 H15 V14 H9 V21 H3 Z",
            "battery" => "M2 7 H20 V19 H2 Z M22 11 V15 M5 4 H9 M12 4 H16 M6 12 H11 M8.5 9.5 V14.5 M14 12 H17",
            "rocket" => "M6 14 Q10 3 21 3 Q21 14 10 18 Z M8 10 L4 10 L2 14 H6 M14 16 V20 L10 22 V18 M6 18 L3 21 M15 7 A2 2 0 1 1 14.99 7",
            "settings" => "M10 2 H14 L15 5 L17 6 L20 5 L22 9 L20 11 V13 L22 15 L20 19 L17 18 L15 19 L14 22 H10 L9 19 L7 18 L4 19 L2 15 L4 13 V11 L2 9 L4 5 L7 6 L9 5 Z M12 8.5 A3.5 3.5 0 1 1 11.99 8.5",
            "power" => "M12 2 A10 10 0 1 1 11.99 2 M12 14 L17 7 M6 13 L5 12 M8 8 L7 7 M12 6 V5 M18 13 L19 12",
            "monitor" => "M2 4 H22 V18 H2 Z M12 18 V21 M7 21 H17 M8 11 A4 4 0 0 1 15 8 L16 10 M16 7 V10 H13 M16 12 A4 4 0 0 1 9 15 L8 13 M8 16 V13 H11",
            "chip" => "M5 5 H19 V19 H5 Z M9 9 H15 V15 H9 Z M9 2 V5 M15 2 V5 M9 19 V22 M15 19 V22 M2 9 H5 M2 15 H5 M19 9 H22 M19 15 H22",
            "usb" => "M7 9 V2 H17 V9 M5 9 H19 V19 H5 Z M10 19 V22 M14 19 V22 M10 5 V6 M14 5 V6",
            "keyboard" => "M1 6 H23 V19 H1 Z M5 10 H5.5 M9 10 H9.5 M13 10 H13.5 M17 10 H19 M5 13 H5.5 M9 13 H9.5 M13 13 H13.5 M17 13 H19 M8 16 H16",
            "lock" => "M5 10 H19 V21 H5 Z M8 10 V7 A4 4 0 1 1 16 7 V10 M12 14 V17",
            "sun" => "M12 7 A5 5 0 1 1 11.99 7 M12 1 V4 M12 20 V23 M1 12 H4 M20 12 H23 M4 4 L6 6 M18 18 L20 20 M4 20 L6 18 M18 6 L20 4",
            "bell" => "M4 17 H20 L18 14 V9 A6 6 0 1 0 6 9 V14 Z M10 20 Q12 23 14 20 M12 2 V3",
            "edit" => "M4 16 L16 4 L20 8 L8 20 L3 21 Z M14 6 L18 10",
            "trash" => "M3 6 H21 M9 6 V3 H15 V6 M5 6 L6 21 H18 L19 6 M10 10 V17 M14 10 V17",
            "reset" => "M20 4 V10 H14 M20 10 A8 8 0 1 0 19 17",
            "plus" => "M3 12 H21 M12 3 V21",
            "backup" => "M4 4 H17 L21 8 V20 H4 Z M8 4 V10 H16 V4 M8 20 V14 H16 V20",
            "minus" => "M3 12 H21",
            "max" => "M4 4 H20 V20 H4 Z",
            "close" => "M4 4 L20 20 M20 4 L4 20",
            _ => "M12 2 A10 10 0 1 1 11.99 2 M12 11 V17 M12 7 V7.5"
        };
        var path = new Avalonia.Controls.Shapes.Path
        {
            Data = StreamGeometry.Parse(data), Width = 24, Height = 24, Stroke = ink ?? Foreground,
            StrokeThickness = 1.65, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
            Fill = key == "home" ? ink : null
        };
        return new Viewbox { Child = path, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };
    }
}
