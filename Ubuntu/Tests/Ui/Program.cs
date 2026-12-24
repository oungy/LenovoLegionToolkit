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
                Buttons(window, "应用").Any() &&
                Buttons(window, name == "独显频偏" ? "读取频偏" : "读取固件").Any(b => b.IsEffectivelyEnabled), name);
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
            Click(window, "应用");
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
        Slider[] Sliders() => window.GetVisualDescendants().OfType<Slider>().ToArray();
        bool HasText(string s) => window.GetVisualDescendants().OfType<TextBlock>()
            .Any(t => t.IsVisible && t.Text?.Contains(s) == true);
        void Nav(string name) => window.GetVisualDescendants().OfType<TextBlock>()
            .Single(t => t.Text == name).GetVisualAncestors().OfType<Button>().First()
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await EnterNumber("持续功耗限制  ·  PL1", "59");
        if (window.GetVisualDescendants().OfType<Slider>().First().Value != 59)
            throw new Exception("Exact CPU draft missing");
        Click(window, "GPU 功耗");
        await Wait(() => HasText("启用自定义模式") && Sliders().Length == 4, "guide for balanced profile");
        Sliders()[0].Value = 3;
        if (Buttons(window, "应用").Count() != 4 || Buttons(window, "应用").Any(b => b.IsEffectivelyEnabled))
            throw new Exception("Each GPU row needs a disabled Apply button before reading");
        Click(window, "启用自定义模式");
        await Wait(() => Buttons(window, "读取固件").Any(b => b.IsEffectivelyEnabled), "custom profile");
        if (HasText("当前 60 W") || Sliders()[0].Value != 3)
            throw new Exception("Profile switch read firmware without consent or erased preview draft");
        await Tab("GPU 功耗");
        if (!HasText("待应用") || Sliders()[0].Value != 3 || !Buttons(window, "应用").First().IsEffectivelyEnabled)
            throw new Exception("Read firmware discarded a valid preview edit");
        Click(window, "放弃本页草稿");
        await EnterNumber("独显基础功耗 · cTGP", "70");
        var slider = window.GetVisualDescendants().OfType<Slider>().First();
        if (slider.Value != 1) throw new Exception("Unsupported discrete TGP accepted");
        slider.Value += 1;
        window.GetVisualDescendants().OfType<Slider>().ElementAt(1).Value -= 1;
        if (!Value("gpu_tgp").StartsWith("60 ")) throw new Exception("Draft wrote GPU limit");
        Click(window, "CPU 功耗");
        await Wait(() => Buttons(window, "载入当前值").Any(), "CPU tab");
        if (Sliders()[0].Value != 59) throw new Exception("CPU draft lost");
        Click(window, "GPU 功耗");
        await Wait(() => Buttons(window, "读取固件").Any(b => b.IsEffectivelyEnabled), "return to GPU");
        if (Sliders()[0].Value != 2 || Sliders()[1].Value != 1)
            throw new Exception("GPU drafts lost after tab change");
        await Wait(() => HasText("当前 60 W"), "refresh the last GPU readback");
        var tgp = Path.Combine(life.Args![0], "sys", FanPair.Bridge, "gpu_tgp");
        Click(window, "应用");
        await Wait(() => Dialog() is { } w && Buttons(w, "开始试用").Any(), "preview before external change");
        File.WriteAllText(tgp, "90 60 55 115 0");
        Click(Dialog()!, "开始试用");
        await Wait(() => Dialog() == null && HasText("当前 90 W"), "reject stale trial and update readback");
        if (!Value("gpu_tgp").StartsWith("90 ") || Sliders()[0].Value != 2 || Sliders()[1].Value != 1 ||
            !Buttons(window, "应用").First().IsEffectivelyEnabled)
            throw new Exception("Rejected trial overwrote an external change or discarded edits");
        await Trial(true);
        if (!Value("gpu_tgp").StartsWith("80 ")) throw new Exception("Wrong GPU limit");
        if (!Value("gpu_boost").StartsWith("20 ") || !Buttons(window, "应用").ElementAt(1).IsEffectivelyEnabled)
            throw new Exception("Trying one item must neither apply nor discard an unrelated draft");
        Nav("主页");
        await Wait(() => HasText("管理预设") || Buttons(window, "管理预设").Any(), "home");
        Nav("自定义");
        await Wait(() => HasText("当前 80 W"), "confirmed value is not the 60 W preview after navigation");
        if (Sliders()[0].Value != 2 || Sliders()[1].Value != 1)
            throw new Exception("Confirmed value or separate draft lost on dashboard");
        Click(window, "CPU 功耗");
        File.WriteAllText(tgp, "115 60 55 115 0");
        await Wait(() => Buttons(window, "载入当前值").Any(), "leave GPU page");
        Click(window, "GPU 功耗");
        await Wait(() => HasText("当前 115 W") && Sliders()[0].Value == 4, "fresh read, not cached or default TGP");
        Sliders()[0].Value = 3;
        File.WriteAllText(tgp, "80 60 55 80 0");
        Click(window, "读取固件");
        await Wait(() => HasText("当前 80 W") && Sliders()[0].Maximum == 2, "narrower GPU range");
        if (Sliders()[0].Value != 2 || Buttons(window, "应用").First().IsEffectivelyEnabled ||
            Sliders()[1].Value != 1 || !Buttons(window, "应用").ElementAt(1).IsEffectivelyEnabled)
            throw new Exception("A range change must drop only the incompatible edit");
        Click(window, "放弃本页草稿");
        if (Sliders()[1].Value != 2 || HasText("待应用") || Buttons(window, "应用").Any(b => b.IsEffectivelyEnabled))
            throw new Exception("Discard must return to current values");
        var profile = Path.Combine(life.Args![0], "sys/class/platform-profile/platform-profile-0/profile");
        File.WriteAllText(profile, "balanced");
        await Wait(() => Buttons(window, "读取固件").Any(b => !b.IsEffectivelyEnabled), "mode exit");
        if (HasText("当前 80 W"))
            throw new Exception("Old values presented as current after mode exit");
        File.WriteAllText(profile, "custom");
        await Wait(() => Buttons(window, "读取固件").Any(b => b.IsEffectivelyEnabled), "mode return");
        const string curve = "3 3 4 5 6 7 8 9 10 10";
        File.WriteAllText(Path.Combine(life.Args![0], "sys", FanPair.Bridge, "fan_curve"), curve);
        await Tab("双风扇");
        var points = Sliders();
        if (string.Join(" ", points.Select(s => (int)s.Value)) != curve)
            throw new Exception("Fan points must match the current firmware curve");
        points[2].Value = 5;
        await Tab("高级参数");
        Sliders()[0].Value -= 1;
        await Tab("独显频偏");
        await EnterNumber("核心频偏", "-25");
        await EnterNumber("显存频偏", "50");
        Click(window, "双风扇");
        await Wait(() => Buttons(window, "应用").Any(b => b.IsEffectivelyEnabled) &&
            Sliders().Length == 10 && Sliders()[2].Value == 5, "fan curve draft after tab change");
        await Trial(false);
        if (Value("fan_curve") != curve) throw new Exception("Fan curve not restored");
        await Tab("高级参数");
        if (Sliders()[0].Value != 24 || !Buttons(window, "应用").First().IsEffectivelyEnabled)
            throw new Exception("Advanced CPU draft lost after fan cancellation");
        Click(window, "放弃本页草稿");
        await Tab("独显频偏");
        if (Sliders()[0].Value != 75 || Sliders()[1].Value != 1050)
            throw new Exception("Exact signed clock drafts missing");
        await Trial(true);
        var saved = File.ReadAllText(Path.Combine(life.Args![0], "state/tuning.json"));
        if (!saved.Contains("core_offset") || saved.Contains("memory_offset") || saved.Contains("pending") ||
            Sliders()[1].Value != 1050 || !Buttons(window, "应用").ElementAt(1).IsEffectivelyEnabled)
            throw new Exception("Core trial affected the memory offset draft: " + saved);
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
