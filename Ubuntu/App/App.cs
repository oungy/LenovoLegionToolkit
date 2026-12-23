using System.IO.Pipes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Themes.Fluent;
using Avalonia.Styling;
using Avalonia.Media;
using Avalonia.Threading;

namespace Legion.Desktop;

public sealed class App : Application
{
    internal static string InstanceId => "legion-toolkit-" + Environment.UserName + "-" +
        (Environment.GetEnvironmentVariable("DISPLAY") ?? "desktop").Replace('/', '_');
    public override void Initialize()
    {
        var fluent = new FluentTheme();
        fluent.Palettes[ThemeVariant.Dark] = new ColorPaletteResources { Accent = Color.Parse("#30AEEC") };
        fluent.Palettes[ThemeVariant.Light] = new ColorPaletteResources { Accent = Color.Parse("#0074B6") };
        Styles.Add(fluent);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        var life = (IClassicDesktopStyleApplicationLifetime)ApplicationLifetime!;
        life.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var startHidden = life.Args?.Contains("--minimized") == true;
        var window = new MainWindow(startHidden);
        var tray = new TrayIcon { Icon = window.Icon, ToolTipText = "Lenovo Legion Toolkit", IsVisible = true };
        var menu = new NativeMenu();
        void Item(string title, Action action)
        {
            var item = new NativeMenuItem(title);
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }
        void Show()
        {
            if (window.Quitting) return;
            window.Prepare();
            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }
        void Quit()
        {
            window.Quitting = true;
            tray.Dispose();
            life.Shutdown();
        }
        Item("打开 Legion Toolkit", Show);
        menu.Items.Add(new NativeMenuItemSeparator());
        foreach (string mode in new[] { "low-power", "balanced", "performance" })
            Item(Mapping.Label(mode), () => window.Request(Feature.Power, mode));
        menu.Items.Add(new NativeMenuItemSeparator());
        var presetMenu = new NativeMenu();
        menu.Items.Add(new NativeMenuItem("自定义预设") { Menu = presetMenu });
        void RefreshPresets()
        {
            presetMenu.Items.Clear();
            foreach (var item in window.SavedPresets())
            {
                var shortcut = new NativeMenuItem($"{item.Name}  ·  {item.Limits}");
                shortcut.Click += (_, _) => { Show(); _ = window.QuickSelect(item); };
                presetMenu.Items.Add(shortcut);
            }
            if (presetMenu.Items.Count > 0) presetMenu.Items.Add(new NativeMenuItemSeparator());
            var manage = new NativeMenuItem("管理预设…");
            manage.Click += (_, _) => { Show(); window.OpenPresets(); };
            presetMenu.Items.Add(manage);
        }
        window.PresetsChanged = RefreshPresets;
        RefreshPresets();
        menu.Items.Add(new NativeMenuItemSeparator());
        Item("退出", Quit);
        tray.Menu = menu;
        tray.Clicked += (_, _) => Show();
        TrayIcon.SetIcons(this, new TrayIcons { tray });
        window.ExitRequested = Quit;
        window.ProfileChanged = text => tray.ToolTipText = "Lenovo Legion Toolkit · " + text;
        var cancel = new CancellationTokenSource();
        life.Exit += (_, _) => { cancel.Cancel(); window.Stop(); };
        _ = Listen(Show, cancel.Token);
        if (!startHidden) life.MainWindow = window;
        else _ = ShowIfTrayMissing(window, Show);
        base.OnFrameworkInitializationCompleted();
    }

    private static async Task ShowIfTrayMissing(MainWindow window, Action show)
    {
        await Task.Delay(3000);
        if (!window.HasTray) show();
    }

    private static async Task Listen(Action activate, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(InstanceId, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(token);
                var data = new byte[1];
                if (await pipe.ReadAsync(data, token) == 1 && data[0] == 1)
                    Dispatcher.UIThread.Post(activate);
            }
            catch (OperationCanceledException) { break; }
            catch (IOException) { await Task.Delay(500); }
        }
    }
}
