using System.Resources;

namespace Legion;

public static class Mapping
{
    private static readonly ResourceManager Chinese = new("LLT.zh", typeof(Mapping).Assembly);

    public static string Profile(string mode, bool? ac) => mode switch
    {
        "low-power" => "power-saver",
        "balanced" => "balanced",
        "performance" when ac == true => "performance",
        "performance" => throw new InvalidOperationException("野兽模式需要连接电源"),
        _ => throw new InvalidOperationException("此硬件模式仅供查看")
    };

    public static string Label(string raw)
    {
        var key = raw switch
        {
            "low-power" => "PowerModeState_Quiet",
            "balanced" => "PowerModeState_Balance",
            "performance" => "PowerModeState_Performance",
            "max-power" => "PowerModeState_Extreme",
            "custom" => "PowerModeState_GodMode",
            "Standard" => "BatteryState_Normal",
            "Fast" => "BatteryState_RapidCharge",
            "Long_Life" => "BatteryState_Conservation",
            _ => null
        };
        if (key != null) return Chinese.GetString(key) ?? raw;
        return raw switch
        {
            "0" => "关闭", "1" => "低亮度", "2" => "高亮度",
            "60" or "165" => raw + " Hz",
            "Charging" => "充电中", "Not charging" => "已暂停充电",
            "Discharging" => "正在放电", "Full" => "已充满", _ => raw
        };
    }
}

public enum BridgeStatus { Missing, Installed, EnrollmentPending, Unbound, Ready }

public sealed class Hardware(string root = "/sys", string packageList = "/var/lib/dpkg/info/legion-83dg-dkms.list")
{
    private string? _mains;
    private string? _profile;
    private string? FindProfile() => Folders(root + "/class/platform-profile", "platform-profile-*")
        .FirstOrDefault(p => Text(p, "name") == "lenovo-wmi-gamezone");

    public DeviceState ReadSignals(DeviceState previous)
    {
        var power = Text(_profile, "profile");
        var ac = Flag(_mains, "online");
        if (power == null || ac == null) return Read();
        return previous with { Power = power, Ac = ac };
    }

    public static string? Text(string? folder, string name)
    {
        if (folder == null) return null;
        try { return File.ReadAllText(Path.Combine(folder, name)).Trim(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static string[] Folders(string path, string glob)
    {
        try { return Directory.GetDirectories(path, glob); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    internal static int? Number(string? dir, string name) => int.TryParse(Text(dir, name), out var n) ? n : null;
    private static long? Long(string? dir, string name) => long.TryParse(Text(dir, name), out var n) ? n : null;
    private static bool? Flag(string? dir, string name) => Text(dir, name) switch
    {
        "1" => true, "0" => false, _ => null
    };

    public Panel? WithActualBrightness(Panel? panel)
    {
        if (panel is not { Brightness: not null, Minimum: int min, Maximum: int max }) return panel;
        var devices = Folders(root + "/class/backlight", "*");
        if (devices.Length != 1 || Path.GetFileName(devices[0]) != "nvidia_0"
            || Number(devices[0], "max_brightness") != max) return panel;
        var actual = Number(devices[0], "actual_brightness");
        return actual >= min && actual <= max ? panel with { Brightness = actual } : panel;
    }

    public bool HasBridge => Directory.Exists(Path.Combine(root, FanPair.Bridge));
    public BridgeStatus Extension
    {
        get
        {
            if (HasBridge) return BridgeStatus.Ready;
            if (Directory.Exists(Path.Combine(root, "module/legion_83dg"))) return BridgeStatus.Unbound;
            if (!File.Exists(packageList)) return BridgeStatus.Missing;
            // The pending EFI variable is private to root. Only report its
            // presence. It can belong to a different module-signing key.
            return File.Exists(Path.Combine(root, "firmware/efi/efivars/MokNew-605dab50-e046-4300-abb6-3dd810dd8b23"))
                ? BridgeStatus.EnrollmentPending : BridgeStatus.Installed;
        }
    }
    public FanPair ReadFans() => FanPair.Read(root);
    public string? Model => Text(root, "class/dmi/id/product_name");
    public string? Product => Text(root, "class/dmi/id/product_version");
    public string? Bios => Text(root, "class/dmi/id/bios_version");

    public Tuning ReadTuning()
    {
        var drivers = Folders(root + "/class/firmware-attributes", "lenovo-wmi-other-*");
        PowerLimit? Limit(string key)
        {
            if (drivers.Length != 1) return null;
            var path = Path.Combine(drivers[0], "attributes", key);
            if (!Directory.Exists(path)) return null;
            return new(Number(path, "current_value"), Number(path, "default_value"),
                Number(path, "min_value"), Number(path, "max_value"), Number(path, "scalar_increment"));
        }
        return new(Limit("ppt_pl1_spl"), Limit("ppt_pl2_sppt"));
    }

    public DeviceState Read()
    {
        var supplies = Folders(root + "/class/power_supply", "*");
        var battery = supplies.FirstOrDefault(p => Path.GetFileName(p).StartsWith("BAT")
            && Text(p, "type") == "Battery");
        _mains = supplies.FirstOrDefault(p => Text(p, "type") == "Mains");
        _profile = FindProfile();
        var ideapad = Folders(root + "/bus/platform/drivers/ideapad_acpi", "VPC2004:*").FirstOrDefault();
        var modes = Text(battery, "charge_types")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var current = modes.FirstOrDefault(m => m.StartsWith('[') && m.EndsWith(']'))?.Trim('[', ']');
        return new DeviceState(Flag(_mains, "online"), Text(_profile, "profile"), current,
            modes.Select(m => m.Trim('[', ']')).Where(m => m is "Standard" or "Fast" or "Long_Life").ToArray(),
            Number(root, "class/leds/platform::kbd_backlight/brightness"),
            Flag(ideapad, "usb_charging"), Flag(ideapad, "fn_lock"), Number(battery, "capacity"),
            Long(battery, "energy_full"), Long(battery, "energy_full_design"), Long(battery, "energy_now"),
            Number(battery, "cycle_count"), Long(battery, "power_now"), Text(battery, "status"),
            Text(_profile, "choices")?.Split(' ').Contains("custom") == true);
    }
}
