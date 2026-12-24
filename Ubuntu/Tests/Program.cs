using Legion;

int passed = 0, failed = 0;
void Equal<T>(T expected, T actual)
{
    if (!Equals(expected, actual)) throw new Exception($"expected [{expected}], got [{actual}]");
}
void Reject(Action act)
{
    try { act(); }
    catch (InvalidOperationException) { return; }
    throw new Exception("accepted an invalid or unsafe request");
}
async Task Test(string title, Func<Task> check)
{
    try { await check(); Console.WriteLine("PASS " + title); passed++; }
    catch (Exception e) { Console.WriteLine($"FAIL {title}: {e.Message}"); failed++; }
}
await Test("GNOME profile mapping and AC guard", () =>
{
    Equal("power-saver", Mapping.Profile("low-power", false));
    Equal("performance", Mapping.Profile("performance", true));
    Equal("balanced", Mapping.Profile("balanced", null));
    Reject(() => Mapping.Profile("performance", false));
    Reject(() => Mapping.Profile("performance", null));
    Reject(() => Mapping.Profile("custom", true));
    Reject(() => Mapping.Profile("max-power", true));
    return Task.CompletedTask;
});
await Test("LLT Simplified Chinese labels", () =>
{
    Equal("野兽模式", Mapping.Label("performance"));
    Equal("养护", Mapping.Label("Long_Life"));
    Equal("快充", Mapping.Label("Fast"));
    return Task.CompletedTask;
});

var dir = Directory.CreateTempSubdirectory("llt-tests-");
await Test("original mode overlay duration, palette and scaled work area placement", () =>
{
    var options = new Options();
    Equal(true, options.ModeOverlay);
    Equal(1000, ModePopup.Duration(options));
    Equal((1450, 2016), ModePopup.Origin(options, 0, 16, 3500, 2160, 2));
    options.PopupPosition = 4;
    options.PopupMilliseconds = 2500;
    Equal((750, 408), ModePopup.Origin(options, 100, 40, 1600, 800, 1));
    Equal(2500, ModePopup.Duration(options));
    options.PopupPosition = -1;
    options.PopupMilliseconds = 50;
    Equal((650, 920), ModePopup.Origin(options, 0, 0, 1600, 1000, 1));
    Equal(1000, ModePopup.Duration(options));
    Equal("#357BF2", ModePopup.Color("low-power", true));
    Equal("#D43333", ModePopup.Color("performance", false));
    Equal("#6334E3", ModePopup.Color("custom", true));
    Equal("#FFFFFF", ModePopup.Color("balanced", true));
    return Task.CompletedTask;
});
void Put(string name, string value)
{
    var path = Path.Combine(dir.FullName, name);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, value + "\n");
}
try
{
    var hardware = new Hardware(dir.FullName);
    await Test("missing hardware stays unknown", () =>
    {
        var state = hardware.Read();
        Equal<string?>(null, state.Power);
        Equal<bool?>(null, state.Ac);
        Equal<double?>(null, state.Health);
        return Task.CompletedTask;
    });
    await Test("panel brightness uses hardware when GNOME cache is stale, only with matching scale", () =>
    {
        var p = new Panel("165", ["165"], 2560, 1600, false, 59, 1, 100);
        Put("class/backlight/nvidia_0/actual_brightness", "65");
        Put("class/backlight/nvidia_0/max_brightness", "100");
        Equal(65, hardware.WithActualBrightness(p)?.Brightness);
        Put("class/backlight/nvidia_0/max_brightness", "255");
        Equal(59, hardware.WithActualBrightness(p)?.Brightness);
        Equal<int?>(null, hardware.WithActualBrightness(p with { Brightness = null })?.Brightness);
        return Task.CompletedTask;
    });
    Put("class/platform-profile/platform-profile-1/name", "other");
    Put("class/platform-profile/platform-profile-1/profile", "low-power");
    Put("class/platform-profile/platform-profile-7/name", "lenovo-wmi-gamezone");
    Put("class/platform-profile/platform-profile-7/profile", "balanced");
    Put("class/power_supply/AC/type", "Mains");
    Put("class/power_supply/AC/online", "1");
    Put("class/power_supply/BAT3/type", "Battery");
    Put("class/power_supply/BAT3/charge_types", "Fast [Standard] Long_Life");
    Put("class/power_supply/BAT3/energy_full", "74000000");
    Put("class/power_supply/BAT3/energy_full_design", "80000000");
    Put("class/leds/platform::kbd_backlight/brightness", "2");
    Put("bus/platform/drivers/ideapad_acpi/VPC2004:00/usb_charging", "1");
    await Test("background sync touches only the profile and mains state", () =>
    {
        var initial = hardware.Read();
        Put("class/platform-profile/platform-profile-7/profile", "low-power");
        Put("class/power_supply/AC/online", "0");
        Put("class/power_supply/BAT3/charge_types", "Fast Standard [Long_Life]");
        Equal(initial with { Power = "low-power", Ac = false }, hardware.ReadSignals(initial));
        Put("class/platform-profile/platform-profile-7/profile", "balanced");
        Put("class/power_supply/AC/online", "1");
        Put("class/power_supply/BAT3/charge_types", "Fast [Standard] Long_Life");
        return Task.CompletedTask;
    });
    await Test("no dashboard polling in tray or minimized and fail over if udev stops", () =>
    {
        Equal(false, Monitoring.Dashboard(false, false, 0));
        Equal(false, Monitoring.Dashboard(true, true, 0));
        Equal(false, Monitoring.Dashboard(true, false, 1));
        Equal(true, Monitoring.Dashboard(true, false, 0));
        Equal(90, Monitoring.Interval(false, true, false));
        Equal(2, Monitoring.Interval(false, false, false));
        Equal(2, Monitoring.Interval(true, true, true));
        return Task.CompletedTask;
    });
    await Test("discover by provider name, not device number", () =>
    {
        var state = hardware.Read();
        Equal("balanced", state.Power);
        Equal(true, state.Ac);
        Equal(2, state.Backlight);
        Equal(true, state.Usb);
        return Task.CompletedTask;
    });
    await Test("custom support and limits read from the actual provider", () =>
    {
        Equal(false, hardware.Read().SupportsCustom);
        Put("class/platform-profile/platform-profile-7/choices", "balanced custom");
        var path = "class/firmware-attributes/lenovo-wmi-other-3/attributes/ppt_pl1_spl/";
        Put(path + "current_value", "60");
        Put(path + "min_value", "50");
        Put(path + "max_value", "115");
        Equal(true, hardware.Read().SupportsCustom);
        var tuning = hardware.ReadTuning();
        Equal(60, tuning.Pl1?.Current);
        Equal(115, tuning.Pl1?.Maximum);
        Equal<PowerLimit?>(null, tuning.Pl2);
        return Task.CompletedTask;
    });
    await Test("bracketed charge mode, transitions and health", () =>
    {
        var state = hardware.Read();
        Equal("Standard", state.Charge);
        Equal("Fast,Standard,Long_Life", string.Join(",", state.Modes));
        Equal(92.5, state.Health);
        Put("class/power_supply/BAT3/charge_types", "Standard [Long_Life]");
        Put("class/power_supply/BAT3/energy_full_design", "0");
        var now = hardware.Read();
        Equal("Long_Life", now.Charge);
        Equal(2, now.Modes.Length);
        Equal<double?>(null, now.Health);
        return Task.CompletedTask;
    });
}
finally { dir.Delete(true); }

var settings = new Options { AutoRate = true, AutoQuiet = true, AutoLight = true };
var device = new Dictionary<Feature,string> {
    [Feature.Rate] = "165", [Feature.Power] = "balanced", [Feature.Backlight] = "2"
};
var operations = new List<string>();
Task<string?> Read(Feature feature) => Task.FromResult(device.GetValueOrDefault(feature));
Task Set(Feature f, string v)
{
    operations.Add($"{f}={v}");
    device[f] = v;
    return Task.CompletedTask;
}
await Test("AC transitions are idempotent and restore only owned changes", async () =>
{
    var rules = new PowerRules();
    async Task Observe(bool? ac) => await rules.Observe(ac, settings, Read, Set);
    await Observe(true);
    await Observe(null);
    Equal(0, operations.Count);
    await Observe(false);
    await Observe(false);
    Equal(3, operations.Count);
    Equal("60", device[Feature.Rate]);
    Equal("low-power", device[Feature.Power]);
    Equal("0", device[Feature.Backlight]);
    device[Feature.Backlight] = "1";
    await Observe(true);
    Equal("165", device[Feature.Rate]);
    Equal("balanced", device[Feature.Power]);
    Equal("1", device[Feature.Backlight]);
    Equal(5, operations.Count);
});
await Test("no reapply after a failed or disabled action", async () =>
{
    operations.Clear();
    var rules = new PowerRules();
    var options = new Options { AutoRate = true };
    await rules.Observe(true, options, Read, Set);
    var caught = false;
    try
    {
        await rules.Observe(false, options, Read, (_, _) => throw new IOException("Mutter refused"));
    }
    catch (InvalidOperationException) { caught = true; }
    Equal(true, caught);
    await rules.Observe(true, options, Read, Set);
    Equal(0, operations.Count);
    await rules.Observe(false, options, Read, Set);
    options.AutoRate = false;
    await rules.Observe(true, options, Read, Set);
    Equal(1, operations.Count);
});
var active = new DeviceState(true, "balanced", "Standard", ["Standard","Long_Life"],
    1, true, false, 70, null, null, null, null, null, null);
await Test("blocked profile switch cannot delay refresh rate or keyboard on a power event", async () =>
{
    var rules = new PowerRules();
    var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var started = new HashSet<Feature>();
    Task<string?> Original(Feature k) => Task.FromResult<string?>(k switch {
        Feature.Power => "balanced", Feature.Rate => "165", _ => "1"
    });
    Task Apply(Feature k, string v)
    {
        started.Add(k);
        return k == Feature.Power ? release.Task : Task.CompletedTask;
    }
    await rules.Observe(true, settings, Original, Apply);
    var change = rules.Observe(false, settings, Original, Apply);
    var count = started.Count;
    release.SetResult();
    await change;
    Equal(3, count);
});
await Test("checking panel before and after a switch needs no unrelated hardware queries", async () =>
{
    int screens = 0, reads = 0;
    var p = new Panel("165", ["60","165"], 2560, 1600, false);
    var rate = new LinuxFeature(Feature.Rate, () => { reads++; return active; },
        args => { p = p with { Rate = args[^1] }; return Task.FromResult(""); },
        () => { screens++; return Task.FromResult<Panel?>(p); });
    await rate.SetStateAsync(new("60"));
    Equal(0, reads);
    Equal(2, screens);
});
var requests = new List<string[]>();
var panel = new Panel("165", ["60","165"], 2560, 1600, false, 65, 1, 100);
Task<Panel?> PanelState() => Task.FromResult<Panel?>(panel);
Task<string> Dispatch(string[] args)
{
    requests.Add(args);
    if (args.Contains("SetCharge")) active = active with { Charge = args[^1] };
    if (args.Contains("SetBrightness")) active = active with { Backlight = int.Parse(args[^1]) };
    if (args.Contains("EnumerateKbdBacklights")) return Task.FromResult("ao 1 \"/org/freedesktop/UPower/KbdBacklight/light0\"");
    if (args.Contains("set")) panel = panel with { Rate = args[^1] };
    return Task.FromResult("");
}
LinuxFeature For(Feature key) => new(key, () => active, Dispatch, PanelState);
async Task Denied(Func<Task> action)
{
    try { await action(); }
    catch (InvalidOperationException) { return; }
    throw new Exception("invalid operation accepted");
}
await Test("unavailable charge and brightness blocked before dispatch", async () =>
{
    await Denied(() => For(Feature.Charge).SetStateAsync(new("Fast")));
    await Denied(() => For(Feature.Brightness).SetStateAsync(new("101")));
    Equal(0, requests.Count);
});
await Test("custom requires support, mains and a boolean helper call", async () =>
{
    var local = active;
    var names = new List<string>();
    var profile = new LinuxFeature(Feature.Power, () => local, args =>
    {
        names.Add(string.Join(" ", args.TakeLast(3)));
        if (args.Contains("SetCustom")) local = local with { Power = args[^1] == "true" ? "custom" : "balanced" };
        return Task.FromResult("");
    }, PanelState);
    await Denied(() => profile.SetStateAsync(new("custom")));
    local = local with { Ac = false, SupportsCustom = true };
    await Denied(() => profile.SetStateAsync(new("custom")));
    Equal(0, names.Count);
    local = local with { Ac = true };
    await profile.SetStateAsync(new("custom"));
    Equal("SetCustom b true", names.Single());
    local = local with { Ac = false };
    await profile.SetStateAsync(new("balanced"));
    Equal("SetCustom b false", names.Last());
    Equal("balanced", local.Power);
});
await Test("writes use typed helper, skip unchanged and verify firmware response", async () =>
{
    await For(Feature.Charge).SetStateAsync(new("Long_Life"));
    Equal("Long_Life", (await For(Feature.Charge).GetStateAsync()).Value);
    await For(Feature.Charge).SetStateAsync(new("Long_Life"));
    Equal(1, requests.Count);
    await Denied(() => For(Feature.Usb).SetStateAsync(new("0")));
});
await Test("per-device UPower light and screen change", async () =>
{
    await For(Feature.Backlight).SetStateAsync(new("2"));
    Equal(2, active.Backlight);
    await For(Feature.Rate).SetStateAsync(new("60"));
    Equal("60", panel.Rate);
});
await Test("report GNOME brightness rounding without a second write", async () =>
{
    var levels = panel with { Brightness = 65 };
    int writes = 0;
    var brightness = new LinuxFeature(Feature.Brightness, () => active, args =>
    {
        Equal("brightness", args[^2]);
        Equal("60", args[^1]);
        writes++;
        levels = levels with { Brightness = 59 };
        return Task.FromResult("");
    }, () => Task.FromResult<Panel?>(levels));
    try { await brightness.SetStateAsync(new("60")); }
    catch (InvalidOperationException ex)
    {
        Equal(1, writes);
        Equal(true, ex.Message.Contains("60") && ex.Message.Contains("59"));
        Equal("59", (await brightness.GetStateAsync()).Value);
        return;
    }
    throw new Exception("reported an exact match for rounded brightness");
});
await Test("refresh rate change never forces a backlight value", async () =>
{
    var screen = panel with { Rate = "165", Brightness = 60 };
    int writes = 0;
    var rate = new LinuxFeature(Feature.Rate, () => active, args =>
    {
        Equal("set", args[^2]);
        Equal("60", args[^1]);
        writes++;
        screen = screen with { Rate = "60", Brightness = 59 };
        return Task.FromResult("");
    }, () => Task.FromResult<Panel?>(screen));
    await rate.SetStateAsync(new("60"));
    Equal(1, writes);
    Equal("60", (await rate.GetStateAsync()).Value);
    Equal(59, screen.Brightness);
});
var temp = Directory.CreateTempSubdirectory("llt-settings-");
try
{
    var store = new Preferences(temp.FullName, "/opt/my toolkit/bin/legion-toolkit");
    await Test("opt-in rules persist and corrupt settings cannot enable writes", () =>
    {
        Equal(false, store.Load().AutoRate);
        store.Save(new Options { AutoRate = true, Theme = "Light" });
        Equal(true, store.Load().AutoRate);
        Equal("Light", store.Load().Theme);
        File.WriteAllText(Directory.GetFiles(temp.FullName, "*.json", SearchOption.AllDirectories).Single(), "{");
        Equal(false, store.Load().AutoRate);
        return Task.CompletedTask;
    });
    await Test("startup entry handles spaces, disabled removes only own desktop entry", () =>
    {
        store.SetStartup(true);
        Equal(true, store.Startup);
        var launcher = Directory.GetFiles(temp.FullName, "*.desktop", SearchOption.AllDirectories).Single();
        Equal(true, File.ReadAllText(launcher).Contains("Exec=\"/opt/my toolkit/bin/legion-toolkit\" --minimized"));
        store.SetStartup(false);
        Equal(false, File.Exists(launcher));
        return Task.CompletedTask;
    });
}
finally { temp.Delete(true); }
await Test("CPU draft requires usable, ordered, stepped limits", () =>
{
    var bounds = new Tuning(new(60, 70, 50, 115, 2), new(85, 119, 60, 167, 1));
    Equal(new CpuPair(60, 85), CpuPair.Current(bounds));
    Equal(new CpuPair(70, 119), CpuPair.Defaults(bounds));
    Equal(true, new CpuPair(60, 85).Fits(bounds));
    Equal(false, new CpuPair(61, 85).Fits(bounds));
    Equal(false, new CpuPair(90, 85).Fits(bounds));
    Equal(false, new CpuPair(60, 168).Fits(bounds));
    Equal(false, new CpuPair(60, 85).Fits(new(null, null)));
    Equal(false, new CpuPair(60, 85).Fits(new(new(60, 70, 50, 115, 0), bounds.Pl2)));
    return Task.CompletedTask;
});
await Test("CPU presets add, rename, change, and delete without changing preferences", () =>
{
    var temp = Directory.CreateTempSubdirectory("cpu-presets-");
    try
    {
        var saved = new CpuPresets(temp.FullName);
        var first = new CpuPair(60, 85);
        saved.Save(null, "日常", first);
        saved.Save(null, "工作", new(70, 95));
        Reject(() => saved.Save(null, " 工作 ", first));
        Reject(() => saved.Save(null, "  ", first));
        Reject(() => saved.Save("日常", "工作", first));
        saved.Save("日常", "节能", new(54, 75));
        saved.Save("工作", "工作", new(64, 96));
        var other = new CpuPresets(temp.FullName);
        Equal(new CpuPair(54, 75), other.Load()[0].Limits);
        Equal("节能", other.Load()[0].Name);
        Equal(new CpuPair(64, 96), other.Load()[1].Limits);
        other.Delete("工作");
        Equal("节能", saved.Load().Single().Name);
        var file = Directory.GetFiles(temp.FullName, "*.json", SearchOption.AllDirectories).Single();
        File.WriteAllText(file, "{");
        Reject(() => saved.Save(null, "new", first));
        Equal("{", File.ReadAllText(file));
    }
    finally { temp.Delete(true); }
    return Task.CompletedTask;
});
await Test("CPU trial requests require AC, custom, expected values and correct source", () =>
{
    var before = new CpuPair(60, 85);
    var after = new CpuPair(59, 84);
    var limits = new Tuning(new(60, 70, 50, 115, 1), new(85, 119, 60, 167, 1));
    var plan = new CpuChange("edit", before, after);
    Reject(() => plan.Validate(active, limits));
    var custom = active with { Power = "custom", SupportsCustom = true };
    plan.Validate(custom, limits);
    Reject(() => plan.Validate(custom with { Ac = false }, limits));
    Reject(() => (plan with { Source = "x" }).Validate(custom, limits));
    Reject(() => (plan with { Original = new(61, 85) }).Validate(custom, limits));
    Reject(() => (plan with { Target = before }).Validate(custom, limits));
    (plan with { Source = "pending", Target = before }).Validate(custom, limits);
    return Task.CompletedTask;
});
var cpuBounds = new Tuning(new(60, 70, 50, 115, 1), new(85, 119, 60, 167, 1));
CpuPreset[] examples = [new("日常", new(60, 85)), new("Quiet", new(55, 71))];
await Test("preset archive round trip, including v0.3, and no machine/user data", () =>
{
    var json = PresetArchive.Export(examples, cpuBounds);
    Equal(false, json.Contains("serial") || json.Contains("backup") || json.Contains("username"));
    Equal(true, examples.SequenceEqual(PresetArchive.Parse(json, cpuBounds)));
    var legacy = """[{"Name":"日常","Limits":{"Pl1":60,"Pl2":85}}]""";
    Equal(examples[0], PresetArchive.Parse(legacy, cpuBounds).Single());
    return Task.CompletedTask;
});
await Test("reject entire archive on bad schema, duplicate names, wrong limits or foreign machine", () =>
{
    var json = PresetArchive.Export(examples, cpuBounds);
    foreach (string bad in new[] { "{}", "[]", "{", new string(' ', 300000) + json,
        json.Replace("83DG", "XYZ"), json.Replace("71", "40"),
        json.Replace("\"version\": 1", "\"version\": 2"),
        json.Replace("\"pl1\": 55", "\"pl1\": 55,\"extra\": true"),
        json.Replace("\"pl1\": 55", "\"pl1\": 55,\"pl1\": 58"),
        json.Replace("Quiet", "日常"), json.Replace("Quiet", "   ") })
        Reject(() => PresetArchive.Parse(bad, cpuBounds));
    Reject(() => PresetArchive.Parse(json, new(null, null)));
    Reject(() => PresetArchive.Parse(json, cpuBounds with { Pl1 = new(60, 70, 50, 115, 2) }));
    return Task.CompletedTask;
});
await Test("import preview never overwrites, repeat imports are idempotent, stale preview refused", () =>
{
    var tmp = Directory.CreateTempSubdirectory("legion-import-");
    try
    {
        var saved = new CpuPresets(tmp.FullName);
        saved.Save(null, "日常", new(59, 84));
        var ownFile = Path.Combine(tmp.FullName, "legion-toolkit", "cpu-presets.json");
        Reject(() => saved.WriteArchive(ownFile, "{}"));
        Reject(() => saved.WriteArchive(Path.Combine(tmp.FullName, "legion-toolkit", "settings.json"), "{}"));
        var plan = PresetArchive.Preview(saved.Load(), examples);
        Equal("日常 (2)", plan.Added.First().Name);
        Equal(1, saved.Load().Count);
        saved.Import(plan, cpuBounds);
        Equal(3, saved.Load().Count);
        Equal(new CpuPair(59, 84), saved.Load().First().Limits);
        Equal(0, PresetArchive.Preview(saved.Load(), examples).Added.Count);
        Reject(() => saved.Import(plan, cpuBounds));
        Equal(3, saved.Load().Count);
    }
    finally { tmp.Delete(true); }
    return Task.CompletedTask;
});
await Test("quick selection refuses invalid or stale data, lost AC and interrupted transactions", () =>
{
    var custom = active with { Power = "custom", SupportsCustom = true };
    Equal(QuickAction.Trial, QuickPreset.Check(custom, cpuBounds, examples[1], examples, false));
    Equal(QuickAction.Matched, QuickPreset.Check(custom, cpuBounds, examples[0], examples, false));
    Equal(QuickAction.Switch, QuickPreset.Check(custom with { Power = "balanced" }, cpuBounds, examples[0], examples, false));
    Reject(() => QuickPreset.Check(custom with { Ac = false }, cpuBounds, examples[1], examples, false));
    Reject(() => QuickPreset.Check(custom, cpuBounds, examples[1], examples, true));
    Reject(() => QuickPreset.Check(custom, cpuBounds, examples[1], [examples[0]], false));
    Reject(() => QuickPreset.Check(custom, new(null, null), examples[0], examples, false));
    return Task.CompletedTask;
});
await Test("custom monitoring is visible-only, bounded and discards samples after a gap", () =>
{
    Equal(false, Monitoring.Custom(false, false, 5));
    Equal(false, Monitoring.Custom(true, true, 5));
    Equal(false, Monitoring.Custom(true, false, 0));
    Equal(true, Monitoring.Custom(true, false, 5));
    var trend = new CpuTrend();
    for (int n = 0; n <= 40; n++)
        trend.Add(new(n * 2000, n, 50, 2.4, 1700, 30));
    Equal(30, trend.Samples.Count);
    Equal(11d, trend.Samples[0].Watts);
    trend.Add(new(120000, null, 60, 2.5, 1900, 20));
    Equal(1, trend.Samples.Count);
    Equal<double?>(null, trend.Samples[0].Watts);
    return Task.CompletedTask;
});
await Test("fan channels stay distinct, ACPI fallback is never duplicated", () =>
{
    var fans = Directory.CreateTempSubdirectory("llt-fans-");
    try
    {
        var d = Path.Combine(fans.FullName, "bus/wmi/devices/92549549-4BDE-4F06-AC04-CE8BF898DBAA/llt");
        Equal(new FanPair(null, null), FanPair.Read(fans.FullName));
        Directory.CreateDirectory(d);
        File.WriteAllText(Path.Combine(d, "fan1_input"), "1700");
        Equal(new FanPair(1700, null), FanPair.Read(fans.FullName));
        File.WriteAllText(Path.Combine(d, "fan2_input"), "0");
        Equal(new FanPair(1700, 0), FanPair.Read(fans.FullName));
        File.WriteAllText(Path.Combine(d, "fan1_input"), "99999");
        File.WriteAllText(Path.Combine(d, "fan2_input"), "2100");
        Equal(new FanPair(null, 2100), FanPair.Read(fans.FullName));
    }
    finally { fans.Delete(true); }
    return Task.CompletedTask;
});
await Test("an installed or pending module is distinct from a usable firmware bridge", () =>
{
    var test = Directory.CreateTempSubdirectory("llt-driver-");
    try
    {
        var list = Path.Combine(test.FullName, "legion-83dg-dkms.list");
        var h = new Hardware(test.FullName, list);
        Equal(BridgeStatus.Missing, h.Extension);
        File.WriteAllText(list, "");
        Equal(BridgeStatus.Installed, h.Extension);
        var efi = Directory.CreateDirectory(Path.Combine(test.FullName, "firmware/efi/efivars"));
        File.WriteAllText(Path.Combine(efi.FullName, "MokNew-605dab50-e046-4300-abb6-3dd810dd8b23"), "");
        Equal(BridgeStatus.EnrollmentPending, h.Extension);
        Directory.CreateDirectory(Path.Combine(test.FullName, "module/legion_83dg"));
        Equal(BridgeStatus.Unbound, h.Extension);
        Directory.CreateDirectory(Path.Combine(test.FullName, FanPair.Bridge));
        Equal(BridgeStatus.Ready, h.Extension);
    }
    finally { test.Delete(true); }
    return Task.CompletedTask;
});
await Test("fan editor honours ordered levels, hot end and calibrated RPMs", () =>
{
    int[] levels = [1, 2, 3, 4, 5, 6, 7, 8, 8, 8];
    Equal(0, Cooling.Rpm(1));
    Equal(5600, Cooling.Rpm(10));
    Equal(3600, Cooling.Rpm(8));
    Equal(true, Cooling.Valid(levels));
    Equal(false, Cooling.Valid([1, 2, 3, 4, 5, 6, 7, 7, 8, 8]));
    Equal(false, Cooling.Valid([1, 3, 2, 4, 5, 6, 7, 8, 9, 10]));
    Equal(false, Cooling.Valid([1, 2, 3, 4, 5, 6, 7, 8, 9, 110]));
    Equal("1,2,3,7,7,7,7,8,8,8", string.Join(',', Cooling.Adjust(levels, 3, 7)));
    Equal("1,2,3,4,5,6,7,8,8,8", string.Join(',', levels));
    Equal("1,2,3,4,5,6,7,8,8,8", string.Join(',', Cooling.Adjust(levels, 9, 1)));
    return Task.CompletedTask;
});
await Test("drafts cannot authorize offline, unsupported, stale or out-of-range tuning", () =>
{
    var connected = active with { Power = "custom", SupportsCustom = true };
    var data = new TuneState(true, new() { ["gpu_tgp"] = new([60], [55, 60, 80, 90, 115], [60]) },
        new(), new(), new());
    var change = new TuneChange("edit", "gpu_tgp", [60], [80]);
    change.Validate(connected, data);
    Reject(() => change.Validate(connected with { Ac = false }, data));
    Reject(() => change.Validate(connected with { Power = "balanced" }, data));
    Reject(() => change.Validate(connected, data with { Driver = false }));
    Reject(() => (change with { Key = "cpu_cross" }).Validate(connected, data));
    Reject(() => (change with { Original = [90] }).Validate(connected, data));
    Reject(() => (change with { Target = [75] }).Validate(connected, data));
    Reject(() => (change with { Source = "previous" }).Validate(connected, data));
    data.Pending["gpu_tgp"] = [55];
    Reject(() => change.Validate(connected, data));
    (change with { Source = "pending", Target = [55] }).Validate(connected, data);
    return Task.CompletedTask;
});
await Test("signed clock offsets are independent of the WMI bridge", () =>
{
    var data = new TuneState(false, new() { ["core_offset"] = new([0], [-1, 0, 1], [0]) },
        new(), new(), new());
    new TuneChange("edit", "core_offset", [0], [-1]).Validate(
        active with { Power = "custom", SupportsCustom = true }, data);
    return Task.CompletedTask;
});
Console.WriteLine($"{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;
