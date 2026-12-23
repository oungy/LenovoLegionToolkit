using System.Runtime.InteropServices;

namespace Legion;

public static class Monitoring
{
    public static bool Custom(bool visible, bool minimized, int page) => visible && !minimized && page == 5;
    public static bool Dashboard(bool visible, bool minimized, int page) => visible && !minimized && page == 0;
    public static int Interval(bool shown, bool hasEvents, bool dashboard) =>
        !hasEvents || dashboard ? 2 : shown ? 5 : 90;
}

// udev signals are hints only. Never take a power setting or a path from an event.
// Re-read the actual mains and Lenovo profile attributes on the UI thread.
public sealed class DeviceEvents : IDisposable
{
    private const string Udev = "libudev.so.1";
    private const string Libc = "libc.so.6";
    [DllImport(Udev)] private static extern nint udev_new();
    [DllImport(Udev)] private static extern nint udev_unref(nint context);
    [DllImport(Udev)] private static extern nint udev_monitor_new_from_netlink(nint context, string name);
    [DllImport(Udev)] private static extern int udev_monitor_filter_add_match_subsystem_devtype(
        nint monitor, string subsystem, nint deviceType);
    [DllImport(Udev)] private static extern int udev_monitor_enable_receiving(nint monitor);
    [DllImport(Udev)] private static extern int udev_monitor_get_fd(nint monitor);
    [DllImport(Udev)] private static extern nint udev_monitor_receive_device(nint monitor);
    [DllImport(Udev)] private static extern nint udev_device_get_subsystem(nint device);
    [DllImport(Udev)] private static extern nint udev_device_get_property_value(nint device, string key);
    [DllImport(Udev)] private static extern nint udev_device_unref(nint device);
    [DllImport(Udev)] private static extern nint udev_monitor_unref(nint monitor);
    [DllImport(Libc)] private static extern int eventfd(uint initial, int flags);
    [DllImport(Libc)] private static extern int eventfd_write(int fd, ulong value);
    [DllImport(Libc)] private static extern int close(int fd);
    [DllImport(Libc, SetLastError = true)]
    private static extern int poll([In, Out] PollFd[] fds, nuint count, int timeout);

    [StructLayout(LayoutKind.Sequential)]
    private struct PollFd(int fd)
    {
        public int Descriptor = fd;
        public short Events = 1; // POLLIN
        public short Result = 0;
    }

    private readonly Action _changed;
    private readonly Thread _thread;
    private readonly int _stop;
    private volatile bool _available;
    private volatile bool _disposed;
    public bool Available => _available;

    public DeviceEvents(Action changed)
    {
        _changed = changed;
        _stop = eventfd(0, 0x80000); // EFD_CLOEXEC
        _thread = new Thread(Run) { IsBackground = true, Name = "Legion power events" };
        if (_stop >= 0) _thread.Start();
    }

    private void Run()
    {
        nint context = 0, monitor = 0;
        try
        {
            context = udev_new();
            if (context == 0) return;
            monitor = udev_monitor_new_from_netlink(context, "udev");
            if (monitor == 0 ||
                udev_monitor_filter_add_match_subsystem_devtype(monitor, "power_supply", 0) < 0 ||
                udev_monitor_filter_add_match_subsystem_devtype(monitor, "platform-profile", 0) < 0 ||
                udev_monitor_enable_receiving(monitor) < 0) return;

            var deviceFd = udev_monitor_get_fd(monitor);
            if (deviceFd < 0) return;
            PollFd[] fds = [new(deviceFd), new(_stop)];
            _available = true;
            _changed(); // reconcile changes between the initial read and subscription
            while (!_disposed)
            {
                if (poll(fds, 2, -1) < 0)
                {
                    if (Marshal.GetLastPInvokeError() == 4) continue; // EINTR
                    break;
                }
                if (fds[1].Result != 0 || fds[0].Result != 1) break;
                var device = udev_monitor_receive_device(monitor);
                if (device == 0) continue;
                try
                {
                    var subsystem = Marshal.PtrToStringUTF8(udev_device_get_subsystem(device));
                    if (subsystem == "platform-profile" ||
                        (subsystem == "power_supply" &&
                         Marshal.PtrToStringUTF8(udev_device_get_property_value(device, "POWER_SUPPLY_TYPE")) == "Mains"))
                        _changed();
                }
                finally { udev_device_unref(device); }
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // The normal timer remains active if this installation has no event source.
        }
        finally
        {
            if (monitor != 0) udev_monitor_unref(monitor);
            if (context != 0) udev_unref(context);
            _available = false;
            if (!_disposed) _changed();
        }
    }

    public void Dispose()
    {
        if (_disposed || _stop < 0) return;
        _disposed = true;
        eventfd_write(_stop, 1);
        _thread.Join();
        close(_stop);
    }
}
