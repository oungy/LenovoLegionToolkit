using System.Diagnostics;
using System.Text.Json;

namespace Legion;

public sealed record CpuPair(int Pl1, int Pl2)
{
    public static CpuPair? Current(Tuning? t) =>
        t?.Pl1?.Current is int a && t.Pl2?.Current is int b ? new(a, b) : null;
    public static CpuPair? Defaults(Tuning? t) =>
        t?.Pl1?.Default is int a && t.Pl2?.Default is int b ? new(a, b) : null;

    public static bool Valid(int value, PowerLimit? p) =>
        p is { Minimum: int min, Maximum: int max, Increment: int step } &&
        min > 0 && min <= value && value <= max && max <= 1000 &&
        step > 0 && (value - min) % step == 0;

    public bool Fits(Tuning? t) => Pl1 <= Pl2 && Valid(Pl1, t?.Pl1) && Valid(Pl2, t?.Pl2);
    public override string ToString() => $"{Pl1} W / {Pl2} W";
}

public sealed record CpuPreset(string Name, CpuPair Limits);

public sealed class CpuPresets(string config)
{
    private readonly string _path = Path.Combine(config, "legion-toolkit", "cpu-presets.json");
    public List<CpuPreset> Load()
    {
        try
        {
            var records = JsonSerializer.Deserialize<List<CpuPreset>>(File.ReadAllText(_path));
            if (records == null || records.Any(p => p?.Limits == null || !ValidName(p.Name)) ||
                records.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != records.Count)
                throw new JsonException();
            return records;
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (JsonException) { throw new InvalidOperationException("预设文件损坏，已保留原文件"); }
    }

    internal static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= 32 && !name.Any(char.IsControl);

    public void Save(string? original, string name, CpuPair limits)
    {
        name = name.Trim();
        if (!ValidName(name)) throw new InvalidOperationException("请输入 1 至 32 个字符的预设名称");
        var records = Load();
        if (records.Any(p => p.Name != original && name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("已有同名预设");
        if (original == null) records.Add(new(name, limits));
        else
        {
            var index = records.FindIndex(p => p.Name == original);
            if (index < 0) throw new InvalidOperationException("预设已变更，请重新加载");
            records[index] = new(name, limits);
        }
        Preferences.SaveFile(_path, JsonSerializer.Serialize(records));
    }

    public void WriteArchive(string destination, string json)
    {
        var full = Path.GetFullPath(destination);
        if (full == _path || full == Path.Combine(Path.GetDirectoryName(_path)!, "settings.json"))
            throw new InvalidOperationException("请选择应用配置以外的导出文件");
        Preferences.SaveFile(full, json);
    }

    public void Import(PresetImport plan, Tuning? bounds)
    {
        var records = Load();
        if (!records.SequenceEqual(plan.Before))
            throw new InvalidOperationException("预设列表已变化，请重新导入");
        PresetArchive.Validate(plan.Added, bounds);
        if (plan.Added.Any(p => records.Any(r => r.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))))
            throw new InvalidOperationException("存在同名预设，请重新导入");
        records.AddRange(plan.Added);
        Preferences.SaveFile(_path, JsonSerializer.Serialize(records));
    }

    public void Delete(string name)
    {
        var records = Load();
        if (records.RemoveAll(p => p.Name == name) == 1)
            Preferences.SaveFile(_path, JsonSerializer.Serialize(records));
    }
}

public sealed record CpuBackup(int Pl1, int Pl2, long Time)
{
    public CpuPair Limits => new(Pl1, Pl2);
    public string DisplayTime => DateTimeOffset.FromUnixTimeSeconds(Time).ToLocalTime().ToString("MM-dd HH:mm");
}

public sealed record CpuChange(string Source, CpuPair Original, CpuPair Target)
{
    public void Validate(DeviceState device, Tuning? limits)
    {
        if (!device.SupportsCustom || device.Power != "custom" || device.Ac != true)
            throw new InvalidOperationException("请接通电源并切换到自定义模式");
        if (Source is not ("edit" or "previous" or "manual" or "pending") ||
            !Original.Fits(limits) || !Target.Fits(limits) || Source != "pending" && Target == Original)
            throw new InvalidOperationException("请检查功耗范围、步进以及 PL1 和 PL2 的大小关系");
        if (CpuPair.Current(limits) != Original)
            throw new InvalidOperationException("当前值已变化，请刷新后重新确认");
    }
}

public sealed record AdjustmentRecords(Dictionary<string, CpuBackup> Cpu, string? Interrupted);

public static class CpuClient
{
    private static string[] Command(params string[] args) =>
        ["/usr/bin/python3", "-I", "-B", Path.Combine(AppContext.BaseDirectory, "cpu_client.py"), ..args];

    public static async Task<AdjustmentRecords> Records() =>
        JsonSerializer.Deserialize<AdjustmentRecords>(await DesktopBus.Run(Command("records")),
            JsonSerializerOptions.Web) ?? throw new InvalidOperationException("无法读取调节记录");

    public static Task Backup(CpuPair current) =>
        DesktopBus.Run(Command("backup", current.Pl1.ToString(), current.Pl2.ToString()));

    // The Python child owns one unique bus connection. EOF, a dead child or a
    // timeout all revoke the trial. Only an explicit Keep commits the change.
    public static Task<string> Apply(CpuChange change, Func<Task<bool>> confirm) =>
        Trial(Command(change.Source, change.Original.Pl1.ToString(), change.Original.Pl2.ToString(),
            change.Target.Pl1.ToString(), change.Target.Pl2.ToString()), confirm);

    public static async Task<TuneState> Tuning(string section) =>
        JsonSerializer.Deserialize<TuneState>(await DesktopBus.Run(Command("tuning", section)),
            JsonSerializerOptions.Web) ?? throw new InvalidOperationException("无法读取自定义参数");

    public static Task<string> Apply(TuneChange change, Func<Task<bool>> confirm) =>
        Trial(Command("tune", change.Source, change.Key, string.Join(',', change.Original),
            string.Join(',', change.Target)), confirm);

    private static async Task<string> Trial(string[] args, Func<Task<bool>> confirm)
    {
        var start = new ProcessStartInfo(args[0])
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in args.Skip(1)) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("无法启动功耗服务");
        var error = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(125));
        try
        {
            var status = await process.StandardOutput.ReadLineAsync(limit.Token);
            if (status == "trial")
            {
                var keep = await confirm();
                if (!process.HasExited)
                {
                    await process.StandardInput.WriteLineAsync(keep ? "keep" : "revert");
                    process.StandardInput.Close();
                }
                status = await process.StandardOutput.ReadLineAsync(limit.Token);
            }
            await process.WaitForExitAsync(limit.Token);
            if (process.ExitCode != 0)
                throw new InvalidOperationException((await error).Trim());
            return status switch
            {
                "kept" => "已保留新参数，原值已自动备份",
                "reverted" => "已恢复试用前的参数",
                "recovered" => "已恢复中断前的参数",
                _ => throw new InvalidOperationException("未收到确认，请检查备份与回读值")
            };
        }
        finally
        {
            if (!process.HasExited) process.Kill();
        }
    }
}
