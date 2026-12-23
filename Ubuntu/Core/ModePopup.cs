namespace Legion;

// Match NotificationWindow and NotificationsManager in the Windows application.
public static class ModePopup
{
    public const int Width = 300, Height = 64, Margin = 16;
    public static int Duration(Options o) => o.PopupMilliseconds is 500 or 2500 ? o.PopupMilliseconds : 1000;
    public static int Position(Options o) => o.PopupPosition is >= 0 and < 9 ? o.PopupPosition : 7;

    public static (int X, int Y) Origin(Options o, int left, int top, int width, int height, double scale)
    {
        int Offset(int slot, int extent, int size)
        {
            int free = Math.Max(0, extent - (int)Math.Round(size * scale));
            int margin = Math.Min(free / 2, (int)Math.Round(Margin * scale));
            return slot switch { 0 => margin, 1 => free / 2, _ => free - margin };
        }
        return (left + Offset(Position(o) % 3, width, Width), top + Offset(Position(o) / 3, height, Height));
    }

    public static string Color(string mode, bool dark) => mode switch
    {
        "low-power" => "#357BF2",
        "performance" => "#D43333",
        "custom" or "max-power" => "#6334E3",
        _ => dark ? "#FFFFFF" : "#202020"
    };
}
