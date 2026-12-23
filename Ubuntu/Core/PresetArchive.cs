using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Unicode;

namespace Legion;

public sealed record PresetImport(List<CpuPreset> Before, List<CpuPreset> Added, int Skipped, int Renamed);

public static class PresetArchive
{
    public const int MaxBytes = 256 * 1024;
    private const string Kind = "legion-toolkit-cpu";
    private sealed record Archive(string Format, int Version, string Model, CpuPreset[] Presets);

    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true, MaxDepth = 8, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All)
    };
    private static readonly JsonSerializerOptions Legacy = new(Format) { PropertyNamingPolicy = null };

    internal static void Validate(IReadOnlyList<CpuPreset>? presets, Tuning? bounds)
    {
        if (presets == null || presets.Count is 0 or > 256)
            throw new InvalidOperationException("一次可交换 1 至 256 套预设");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in presets)
        {
            if (entry?.Limits == null || !CpuPresets.ValidName(entry.Name) || entry.Name.Trim() != entry.Name ||
                !names.Add(entry.Name))
                throw new InvalidOperationException("预设名称无效或重复");
            if (!entry.Limits.Fits(bounds))
                throw new InvalidOperationException($"“{entry.Name}”不符合当前设备的功耗范围或步进");
        }
    }

    public static string Export(CpuPreset[] presets, Tuning? bounds)
    {
        Validate(presets, bounds);
        return JsonSerializer.Serialize(new Archive(Kind, 1, "83DG", presets), Format);
    }

    public static CpuPreset[] Parse(string text, Tuning? bounds)
    {
        if (Encoding.UTF8.GetByteCount(text) > MaxBytes)
            throw new InvalidOperationException("预设文件不能超过 256 KiB");
        try
        {
            CpuPreset[]? entries;
            if (text.AsSpan().TrimStart().StartsWith("["))
                entries = JsonSerializer.Deserialize<CpuPreset[]>(text, Legacy);
            else
            {
                var file = JsonSerializer.Deserialize<Archive>(text, Format);
                if (file is not { Format: Kind, Version: 1, Model: "83DG" })
                    throw new InvalidOperationException("不是支持的 83DG CPU 预设文件或版本");
                entries = file.Presets;
            }
            Validate(entries, bounds);
            return entries!;
        }
        catch (JsonException) { throw new InvalidOperationException("预设 JSON 格式有误，未导入任何内容"); }
    }

    public static PresetImport Preview(List<CpuPreset> current, CpuPreset[] incoming)
    {
        var names = current.ToDictionary(p => p.Name, p => p.Limits, StringComparer.OrdinalIgnoreCase);
        List<CpuPreset> added = [];
        int renamed = 0;
        foreach (var item in incoming)
        {
            var name = item.Name;
            int number = 1;
            while (names.TryGetValue(name, out var existing) && existing != item.Limits)
            {
                var suffix = $" ({++number})";
                var count = Math.Min(item.Name.Length, 32 - suffix.Length);
                if (char.IsHighSurrogate(item.Name[count - 1])) count--;
                name = item.Name[..count].TrimEnd() + suffix;
            }
            if (!names.TryAdd(name, item.Limits)) continue;
            if (name != item.Name) renamed++;
            added.Add(item with { Name = name });
        }
        return new([..current], added, incoming.Length - added.Count, renamed);
    }
}

public enum QuickAction { Switch, Trial, Matched }

public static class QuickPreset
{
    public static QuickAction Check(DeviceState state, Tuning? tuning, CpuPreset selected,
        IEnumerable<CpuPreset> saved, bool pending)
    {
        if (pending) throw new InvalidOperationException("请在自定义页面先恢复中断的操作");
        if (state.Ac != true || !state.SupportsCustom || state.Power == null)
            throw new InvalidOperationException("请接电并确认设备支持自定义模式");
        if (!saved.Contains(selected) || !selected.Limits.Fits(tuning))
            throw new InvalidOperationException("预设已修改或不符合当前设备的参数范围，请重新选择");
        if (state.Power != "custom") return QuickAction.Switch;
        if (CpuPair.Current(tuning) is not { } actual || !actual.Fits(tuning))
            throw new InvalidOperationException("无法验证当前功耗限制");
        return selected.Limits == actual ? QuickAction.Matched : QuickAction.Trial;
    }
}
