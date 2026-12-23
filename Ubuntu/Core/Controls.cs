using System.Diagnostics;
using System.Text.Json;
using LenovoLegionToolkit.Lib.Features;

namespace Legion;

public static class DesktopBus
{
    public static async Task<string> Run(params string[] args)
    {
        var info = new ProcessStartInfo(args[0])
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
        };
        foreach (var arg in args.Skip(1)) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new InvalidOperationException("系统服务无法启动");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(args.Contains("org.legionlinux.Toolkit") ? 80 : 12));
        try { await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw new InvalidOperationException("系统服务响应超时，请重试");
        }
        if (process.ExitCode != 0)
        {
            var reason = (await error).Trim();
            if (args.Contains("org.legionlinux.Toolkit") && (reason.Contains("not provided") ||
                !File.Exists("/usr/share/dbus-1/system-services/org.legionlinux.Toolkit.service")))
                throw new InvalidOperationException("此项需要系统授权服务，请先安装完整的 deb 软件包");
            throw new InvalidOperationException(reason.Length > 0 ? reason : "系统服务拒绝了请求");
        }
        return (await output).Trim();
    }

    public static string[] DisplayCommand(params string[] args) =>
        ["/usr/bin/python3", "-I", Path.Combine(AppContext.BaseDirectory, "display.py"), ..args];

    public static async Task<Panel?> Screen()
    {
        var screen = JsonSerializer.Deserialize<Panel>(await Run(DisplayCommand("get")), JsonSerializerOptions.Web);
        return new Hardware().WithActualBrightness(screen);
    }
}

public readonly record struct Choice(string Value);

public sealed class LinuxFeature(Feature key, Func<DeviceState> read, Func<string[],Task<string>> execute,
    Func<Task<Panel?>> display) : IFeature<Choice>
{
    const string Helper = "org.legionlinux.Toolkit";
    const string UPower = "org.freedesktop.UPower";


    public async Task<bool> IsSupportedAsync() => (await GetAllStatesAsync()).Length > 0;
    public async Task<Choice[]> GetAllStatesAsync()
    {
        var state = read();
        var screen = key is Feature.Rate or Feature.Brightness ? await display() : null;
        string[] modes = key switch
        {
            Feature.Power when state.Power != null => state.Ac == true
                ? ["low-power", "balanced", "performance"] : ["low-power", "balanced"],
            Feature.Charge when state.Charge != null => state.Modes,
            Feature.Backlight when state.Backlight != null => ["0", "1", "2"],
            Feature.Rate when screen != null => screen.Rates,
            Feature.Usb when state.Usb != null => ["0", "1"],
            Feature.FnLock when state.FnLock != null => ["0", "1"],
            Feature.Brightness when screen is { Minimum: int min, Maximum: int max }
                && max >= min && max - min <= 1000 =>
                Enumerable.Range(min, max - min + 1).Select(i => i.ToString()).ToArray(),
            _ => []
        };
        return modes.Select(m => new Choice(m)).ToArray();
    }

    public static string? Current(Feature feature, DeviceState state, Panel? screen) => feature switch
    {
        Feature.Power => state.Power,
        Feature.Charge => state.Charge,
        Feature.Backlight => state.Backlight?.ToString(),
        Feature.Usb => state.Usb.HasValue ? state.Usb.Value ? "1" : "0" : null,
        Feature.FnLock => state.FnLock.HasValue ? state.FnLock.Value ? "1" : "0" : null,
        Feature.Rate => screen?.Rate,
        Feature.Brightness => screen?.Brightness?.ToString(),
        _ => null
    };

    public async Task<Choice> GetStateAsync() => new(Current(key, read(),
        key is Feature.Rate or Feature.Brightness ? await display() : null) ?? "");

    public async Task SetStateAsync(Choice state)
    {
        if (!(await GetAllStatesAsync()).Contains(state))
            throw new InvalidOperationException("当前供电或设备状态不支持这个选项");
        if (await GetStateAsync() == state) return;
        var value = state.Value;
        switch (key)
        {
            case Feature.Power:
                await execute(["/usr/bin/powerprofilesctl", "set", Mapping.Profile(value, read().Ac)]);
                break;
            case Feature.Rate:
            case Feature.Brightness:
                await execute(DesktopBus.DisplayCommand(key == Feature.Rate ? "set" : "brightness", value));
                break;
            case Feature.Backlight:
                var devices = await execute(["/usr/bin/busctl", "--system", "call", UPower,
                    "/org/freedesktop/UPower", UPower, "EnumerateKbdBacklights"]);
                var path = devices.Split('"').FirstOrDefault(s => s.StartsWith("/org/freedesktop/UPower/KbdBacklight/"))
                    ?? "/org/freedesktop/UPower/KbdBacklight";
                await execute(["/usr/bin/busctl", "--system", "call", UPower, path,
                    UPower + ".KbdBacklight", "SetBrightness", "i", value]);
                break;
            default:
                var method = key switch
                {
                    Feature.Usb => "SetUsb", Feature.FnLock => "SetFnLock",
                    Feature.Charge => "SetCharge", _ => throw new InvalidOperationException()
                };
                await execute(["/usr/bin/busctl", "--system", "--timeout=75s", "call", Helper,
                    "/org/legionlinux/Toolkit", Helper, method, key == Feature.Charge ? "s" : "b",
                    key == Feature.Charge ? value : value == "1" ? "true" : "false"]);
                break;
        }
        var observed = new Choice("");
        for (int i = 0; i < 4; i++)
        {
            await Task.Delay(120 * (i + 1));
            observed = await GetStateAsync();
            if (observed == state) return;
        }
        if (key == Feature.Brightness && observed.Value.Length > 0)
            throw new InvalidOperationException($"所选亮度为 {value}，系统回读为 {observed.Value}，已显示实际亮度");
        throw new InvalidOperationException("设备回读与所选值不一致，已保留设备实际状态");
    }
}
