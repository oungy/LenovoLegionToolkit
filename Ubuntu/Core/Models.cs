namespace Legion;

public enum Feature { Power, Charge, Rate, Backlight, Usb, FnLock, Brightness }

public record Panel(string Rate, string[] Rates, int Width, int Height, bool Vrr,
    int? Brightness = null, int? Minimum = null, int? Maximum = null);

public record DeviceState(bool? Ac, string? Power, string? Charge, string[] Modes,
    int? Backlight, bool? Usb, bool? FnLock, int? Percent, long? Full, long? Design,
    long? Energy, int? Cycles, long? WattsMicro, string? Status, bool SupportsCustom = false)
{
    public double? Health => Full > 0 && Design > 0 ? 100.0 * Full.Value / Design.Value : null;
    public string[] PowerModes => (Ac, SupportsCustom) switch
    {
        (true, true) => ["low-power", "balanced", "performance", "custom"],
        (true, _) => ["low-power", "balanced", "performance"],
        _ => ["low-power", "balanced"]
    };
}

public record PowerLimit(int? Current, int? Default, int? Minimum, int? Maximum, int? Increment);
public record Tuning(PowerLimit? Pl1, PowerLimit? Pl2);

public record Options
{
    public bool AutoRate { get; set; }
    public bool AutoLight { get; set; }
    public bool AutoQuiet { get; set; }
    public bool ModeOverlay { get; set; } = true;
    public int PopupPosition { get; set; } = 7;
    public int PopupMilliseconds { get; set; } = 1000;
    public bool Notify { get; set; } = true;
    public bool Tray { get; set; } = true;
    public string Theme { get; set; } = "Dark";
}
