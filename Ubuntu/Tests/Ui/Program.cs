using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using Legion;
using Legion.Desktop;

if (args.Length != 1 || !File.Exists(Path.Combine(args[0], "private-ui")) ||
    Environment.GetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS") !=
        Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS") ||
    string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SYSTEM_BUS_ADDRESS")))
    throw new InvalidOperationException("Private X11, D-Bus, and test device required");
return AppBuilder.Configure<TestApp>().UseX11().UseSkia()
    .With(new X11PlatformOptions { RenderingMode = [X11RenderingMode.Software] })
    .StartWithClassicDesktopLifetime(args);

internal sealed class TestApp : Application
{
    public override void Initialize() => Styles.Add(new FluentTheme());

    public override void OnFrameworkInitializationCompleted()
    {
        var life = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        var root = Path.Combine(life.Args![0], "sys");
        var window = new MainWindow(hardware: new Hardware(root));
        life.MainWindow = window;
        window.Opened += async (_, _) =>
        {
            try
            {
                await Task.Delay(600);
                window.OpenPresets();
                await Task.Delay(400);
                await TestCustom(window, life);
                Console.WriteLine("PASS: real Avalonia controls on private firmware and D-Bus");
                window.Stop();
                life.Shutdown(0);
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                window.Stop();
                life.Shutdown(1);
            }
        };
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task TestCustom(MainWindow window, IClassicDesktopStyleApplicationLifetime life)
    {
        static IEnumerable<Button> Buttons(Window w, string name) =>
            w.GetVisualDescendants().OfType<Button>().Where(b => b.Content as string == name);
        static void Click(Window w, string name, int index = 0)
        {
            var b = Buttons(w, name).ElementAtOrDefault(index);
            if (b?.IsEffectivelyEnabled != true) throw new Exception($"Missing or disabled button {name}");
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        async Task Wait(Func<bool> ready, string action)
        {
            for (int i = 0; i < 130; i++)
            {
                if (ready()) return;
                await Task.Delay(60);
            }
            throw new Exception("Timeout: " + action);
        }
        async Task Tab(string name)
        {
            Click(window, name);
            if (name != "独显频偏")
            {
                await Wait(() => Buttons(window, "读取固件").Any(b => b.IsEffectivelyEnabled), name);
                Click(window, "读取固件");
            }
            await Wait(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t =>
                t.Text?.StartsWith(name == "双风扇" ? "联动曲线  ·  自定义模式" : "当前 ") == true) &&
                Buttons(window, "试用").Any(), name);
        }
        // The non-modal Fn+Q overlay may also exist after a profile switch.
        Window? Dialog() => life.Windows.SingleOrDefault(w => w.IsVisible && w.Owner == window);
        async Task EnterNumber(string label, string number)
        {
            var entry = window.GetVisualDescendants().OfType<Button>()
                .FirstOrDefault(b => AutomationProperties.GetName(b) == "输入" + label);
            if (entry?.IsEffectivelyEnabled != true) throw new Exception("Missing numeric entry for " + label);
            entry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Wait(() => Dialog()?.GetVisualDescendants().OfType<TextBox>().Any() == true, "number prompt");
            Dialog()!.GetVisualDescendants().OfType<TextBox>().Single().Text = number;
            Click(Dialog()!, "更新草稿");
            await Wait(() => Dialog() == null, "finish numeric input");
            await Task.Delay(100);
        }
        async Task Trial(bool keep)
        {
            Click(window, "试用");
            await Wait(() => Dialog() is { } w && Buttons(w, "开始试用").Any(), "preview");
            Click(Dialog()!, "开始试用");
            await Wait(() => Dialog() is { } w && Buttons(w, "保留更改").Any(), "readback");
            if (keep) Click(Dialog()!, "保留更改");
            else Dialog()!.Close(false);
            await Wait(() => Dialog() == null && Buttons(window, "CPU 功耗").Any(b => b.IsEffectivelyEnabled),
                "trial complete");
            await Task.Delay(350);
        }
        string Value(string key) => File.ReadAllText(Path.Combine(life.Args![0], "sys", FanPair.Bridge, key)).Trim();
        await EnterNumber("持续功耗限制  ·  PL1", "59");
        if (window.GetVisualDescendants().OfType<Slider>().First().Value != 59)
            throw new Exception("Exact CPU draft missing");
        await Tab("GPU 功耗");
        await EnterNumber("独显基础功耗 · cTGP", "70");
        var slider = window.GetVisualDescendants().OfType<Slider>().First();
        if (slider.Value != 1) throw new Exception("Unsupported discrete TGP accepted");
        slider.Value += 1;
        window.GetVisualDescendants().OfType<Slider>().ElementAt(1).Value -= 1;
        if (!Value("gpu_tgp").StartsWith("60 ")) throw new Exception("Draft wrote GPU limit");
        await Trial(true);
        if (!Value("gpu_tgp").StartsWith("80 ")) throw new Exception("Wrong GPU limit");
        if (!Value("gpu_boost").StartsWith("20 ") || !Buttons(window, "试用").ElementAt(1).IsEffectivelyEnabled)
            throw new Exception("Trying one item must neither apply nor discard an unrelated draft");
        var profile = Path.Combine(life.Args![0], "sys/class/platform-profile/platform-profile-0/profile");
        File.WriteAllText(profile, "balanced");
        await Wait(() => Buttons(window, "读取固件").Any(b => !b.IsEffectivelyEnabled), "mode exit");
        if (window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("当前 80 W") == true))
            throw new Exception("Old values presented as current after mode exit");
        File.WriteAllText(profile, "custom");
        await Wait(() => Buttons(window, "读取固件").Any(b => b.IsEffectivelyEnabled), "mode return");
        await Tab("双风扇");
        var points = window.GetVisualDescendants().OfType<Slider>().ToArray();
        if (points.Length != 10) throw new Exception("Missing fan curve");
        points[2].Value = 5;
        await Trial(false);
        if (Value("fan_curve") != "1 2 3 4 5 6 7 8 8 8") throw new Exception("Fan curve not restored");
        await Tab("高级参数");
        await Tab("独显频偏");
        await EnterNumber("核心频偏", "-25");
        if (window.GetVisualDescendants().OfType<Slider>().First().Value != 75)
            throw new Exception("Exact signed clock draft missing");
        await Trial(true);
        var saved = File.ReadAllText(Path.Combine(life.Args![0], "state/tuning.json"));
        if (!saved.Contains("core_offset") || saved.Contains("pending")) throw new Exception(saved);
        var journal = Path.Combine(life.Args![0], "state/tuning.json");
        File.WriteAllText(journal, """{"pending":{"gpu_tgp":[60]}}""");
        window.OpenPresets();
        await Wait(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t =>
            t.Text?.Contains("独显基础功耗") == true), "show pending GPU recovery on CPU page");
        window.GetVisualDescendants().OfType<Slider>().First().Value -= 1;
        if (Buttons(window, "应用").Single().IsEffectivelyEnabled)
            throw new Exception("Should not offer a CPU trial during interrupted GPU recovery");
        await Tab("GPU 功耗");
        Click(window, "恢复中断");
        await Wait(() => life.Windows.Any(w => Buttons(w, "确认恢复").Any()), "recovery prompt");
        Click(life.Windows.Single(w => Buttons(w, "确认恢复").Any()), "确认恢复");
        await Wait(() => !File.ReadAllText(journal).Contains("pending") && Value("gpu_tgp").StartsWith("60 "),
            "recover interrupted GPU setting");
    }
}
