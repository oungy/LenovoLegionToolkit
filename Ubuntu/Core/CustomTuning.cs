namespace Legion;

public sealed record FanPair(int? Cpu, int? Gpu)
{
    public const string Bridge = "bus/wmi/devices/92549549-4BDE-4F06-AC04-CE8BF898DBAA/llt";
    public static FanPair Read(string root = "/sys")
    {
        var dir = Path.Combine(root, Bridge);
        if (!Directory.Exists(dir)) return new(null, null);
        int? ReadOne(string key) => Hardware.Number(dir, key) is int n and >= 0 and <= 10000 ? n : null;
        return new(ReadOne("fan1_input"), ReadOne("fan2_input"));
    }
}

// NMCN28WW custom rows (fan 1 / sensor 4 and fan 2 / sensor 5).
// The EC chooses the active point. A level is an index, not a percentage.
public static class Cooling
{
    private static readonly int[] Speeds = [0, 1600, 1800, 2200, 2400, 3000, 3300, 3600, 4500, 5600];
    public static ReadOnlySpan<int> Cpu => [48, 55, 55, 60, 65, 83, 85, 94, 99, 100];
    public static ReadOnlySpan<int> Gpu => [48, 55, 55, 60, 65, 83, 85, 87, 89, 100];
    public static ReadOnlySpan<int> Minimum => [1, 2, 2, 3, 4, 5, 6, 8, 8, 8];
    public static int Rpm(int level) => Speeds[level - 1];
    public static bool Valid(int[] values) => values.Length == 10 &&
        values.Select((level, i) => level >= Minimum[i] && level <= 10 &&
            (i == 0 || level >= values[i - 1])).All(valid => valid);

    public static int[] Adjust(int[] levels, int index, int value)
    {
        if (!Valid(levels)) throw new InvalidOperationException("风扇曲线超出限制");
        var changed = (int[])levels.Clone();
        changed[index] = Math.Clamp(value, Minimum[index], 10);
        for (var i = index - 1; i >= 0; --i) changed[i] = Math.Min(changed[i], changed[i + 1]);
        for (var i = index + 1; i < changed.Length; ++i) changed[i] = Math.Max(changed[i], changed[i - 1]);
        return changed;
    }
}

public sealed record TuneItem(int[] Current, int[] Choices, int[] Default);
public sealed record TuneState(bool Driver, Dictionary<string, TuneItem> Items,
    Dictionary<string, string> Errors, Dictionary<string, int[]> Previous, Dictionary<string, int[]> Pending);

public sealed record TuneChange(string Source, string Key, int[] Original, int[] Target)
{
    public void Validate(DeviceState device, TuneState data)
    {
        if (device is not { SupportsCustom: true, Power: "custom", Ac: true })
            throw new InvalidOperationException("请接通电源并进入自定义模式");
        if (!data.Driver && Key is not ("core_offset" or "memory_offset") ||
            !data.Items.TryGetValue(Key, out var item) || !item.Current.SequenceEqual(Original))
            throw new InvalidOperationException("设备不可用或参数已变化，请重新读取");
        if (Source is not ("edit" or "previous" or "pending") ||
            Source != "pending" && (data.Pending.Count > 0 || Original.SequenceEqual(Target)) ||
            Source == "previous" && data.Previous.GetValueOrDefault(Key)?.SequenceEqual(Target) != true ||
            Source == "pending" && data.Pending.GetValueOrDefault(Key)?.SequenceEqual(Target) != true)
            throw new InvalidOperationException("请检查备份或恢复中断前的数值");
        if (Key == "fan_curve")
        {
            if (!Cooling.Valid(Original) || !Cooling.Valid(Target) ||
                data.Items.GetValueOrDefault("fan_full")?.Current is not [0])
                throw new InvalidOperationException("请检查风扇曲线并先关闭全速");
        }
        else if (Original.Length != 1 || Target.Length != 1 ||
                 !item.Choices.Contains(Original[0]) || !item.Choices.Contains(Target[0]))
            throw new InvalidOperationException("数值不在可选范围内");
    }
}
