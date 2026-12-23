namespace Legion;

public enum Feature { Power, Charge, Rate, Backlight, Usb, FnLock, Brightness }

public record Panel(string Rate, string[] Rates, int Width, int Height, bool Vrr,
    int? Brightness = null, int? Minimum = null, int? Maximum = null);

public record DeviceState(bool? Ac, string? Power, string? Charge, string[] Modes,
    int? Backlight, bool? Usb, bool? FnLock, int? Percent, long? Full, long? Design,
    long? Energy, int? Cycles, long? WattsMicro, string? Status)
{
    public double? Health => Full > 0 && Design > 0 ? 100.0 * Full.Value / Design.Value : null;
}

public record Options
{
    public bool AutoRate { get; set; }
    public bool AutoLight { get; set; }
    public bool AutoQuiet { get; set; }
    public bool Notify { get; set; } = true;
    public bool Tray { get; set; } = true;
    public string Theme { get; set; } = "Dark";
}
