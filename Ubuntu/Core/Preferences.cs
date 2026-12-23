using System.Text.Json;

namespace Legion;

public sealed class Preferences(string config, string executable)
{
    private readonly string _file = Path.Combine(config, "legion-toolkit", "settings.json");
    private readonly string _desktop = Path.Combine(config, "autostart", "legion-toolkit.desktop");

    public Options Load()
    {
        try { return JsonSerializer.Deserialize<Options>(File.ReadAllText(_file)) ?? new(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return new(); }
    }

    public void Save(Options options) => SaveFile(_file, JsonSerializer.Serialize(options));

    internal static void SaveFile(string path, string contents)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(tmp, contents);
            File.Move(tmp, path, true);
        }
        finally { File.Delete(tmp); }
    }

    public bool Startup => File.Exists(_desktop);
    public void SetStartup(bool enabled)
    {
        if (!enabled)
        {
            if (Startup) File.Delete(_desktop);
            return;
        }
        if (executable.IndexOfAny(['\r', '\n', '"', '\\', '$', (char)96]) >= 0)
            throw new InvalidOperationException("安装路径不适合登录时启动");
        var launch = executable.Replace("%", "%%");
        SaveFile(_desktop, $"""
            [Desktop Entry]
            Type=Application
            Name=Lenovo Legion Toolkit
            Exec="{launch}" --minimized
            Icon=legion-toolkit
            TryExec={executable}
            X-GNOME-Autostart-enabled=true

            """);
    }
}
