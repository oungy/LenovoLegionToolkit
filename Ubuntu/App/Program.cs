using Avalonia;
using System.IO.Pipes;
using System.Text.Json;
using Legion;

namespace Legion.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--status"])
        {
            var h = new Hardware();
            using var telemetry = new Telemetry();
            var state = h.Read();
            _ = telemetry.Read();
            Panel? panel = null;
            try { panel = DesktopBus.Screen().GetAwaiter().GetResult(); }
            catch (Exception e) { Console.Error.WriteLine(e.Message); }
            var sensors = telemetry.Read();
            Console.WriteLine(JsonSerializer.Serialize(new { h.Model, h.Product, h.Bios, state, panel, sensors,
                tuning = h.ReadTuning(), firmwareBridge = h.Extension.ToString() },
                new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true }));
            return 0;
        }
        if (args.Length > 0 && args is not ["--minimized"])
        {
            Console.WriteLine("legion-toolkit [--minimized | --status]");
            return args is ["--help"] ? 0 : 2;
        }
        using var mutex = new Mutex(true, App.InstanceId, out var first);
        if (!first)
        {
            if (args.Length == 0)
            {
                try
                {
                    using var pipe = new NamedPipeClientStream(".", App.InstanceId, PipeDirection.Out,
                        PipeOptions.CurrentUserOnly);
                    pipe.Connect(3000);
                    pipe.WriteByte(1);
                }
                catch (Exception e) { Console.Error.WriteLine(e.Message); return 1; }
            }
            return 0;
        }
        // Use XIM for preset names. The IBus D-Bus disconnect callback can
        // otherwise outlive the X11 dispatcher during GNOME tray shutdown.
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AVALONIA_IM_MODULE")))
            Environment.SetEnvironmentVariable("AVALONIA_IM_MODULE", "xim");
        return AppBuilder.Configure<App>().UseX11().UseSkia()
            .With(new X11PlatformOptions
            {
                EnableIme = true,
                // A hidden GLX context can pin the laptop GPU even after closing NVML.
                RenderingMode = [X11RenderingMode.Software]
            })
            .StartWithClassicDesktopLifetime(args);
    }
}
