using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform.Storage;

namespace Legion.Desktop;

public sealed partial class MainWindow
{
    private static readonly FilePickerFileType PresetType = new("Legion Toolkit CPU 预设")
    {
        Patterns = ["*.json"], MimeTypes = ["application/json"]
    };
    public Action? PresetsChanged { get; set; }
    private bool _quickStarting;

    public List<CpuPreset> SavedPresets()
    {
        try { return _presets.Load(); }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            Notice(e.Message, true);
            return [];
        }
    }

    private async Task ImportPresets()
    {
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new()
            {
                Title = "导入 CPU 预设", FileTypeFilter = [PresetType], AllowMultiple = false
            });
            if (files.Count == 0) return;
            using var file = files[0];
            await using var stream = await file.OpenReadAsync();
            byte[] bytes = new byte[PresetArchive.MaxBytes + 1];
            int count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false);
            if (count > PresetArchive.MaxBytes) throw new InvalidOperationException("预设文件不能超过 256 KiB");
            var json = new UTF8Encoding(false, true).GetString(bytes, 0, count).TrimStart('\uFEFF');
            var entries = PresetArchive.Parse(json, _hardware.ReadTuning());
            var plan = PresetArchive.Preview(_presets.Load(), entries);
            if (plan.Added.Count == 0) { Notice("这些预设已存在，无需重复导入"); return; }
            string summary = $"新增 {plan.Added.Count} 套，重名另存 {plan.Renamed} 套，跳过重复 {plan.Skipped} 套。" +
                "\n\n" + string.Join("\n", plan.Added.Take(5).Select(p => $"{p.Name}　 {p.Limits}")) +
                (plan.Added.Count > 5 ? $"\n还有 {plan.Added.Count - 5} 套" : "") +
                "\n\n只保存到本机，现有预设和硬件参数保持不变。";
            if (!await Prompt("导入功耗预设", summary, "导入")) return;
            _presets.Import(plan, _hardware.ReadTuning());
            PresetsChanged?.Invoke();
            Build();
            Notice($"已导入 {plan.Added.Count} 套预设，可从主页或托盘选择");
        }
        catch (Exception e) { Notice(e.Message, true); }
    }

    private Button ExportButton(bool any)
    {
        var button = ActionButton("导出  ▾", () => { });
        button.IsEnabled = any;
        var selected = new MenuItem { Header = "导出选中预设" };
        selected.Click += (_, _) => _ = ExportPresets(_selected);
        var all = new MenuItem { Header = "导出全部预设" };
        all.Click += (_, _) => _ = ExportPresets(null);
        button.Flyout = new MenuFlyout { Items = { selected, all } };
        _bindings.Add(() => selected.IsEnabled = _selected != null);
        return button;
    }

    private async Task ExportPresets(string? selected)
    {
        try
        {
            var items = _presets.Load().Where(p => selected == null || p.Name == selected).ToArray();
            var json = PresetArchive.Export(items, _hardware.ReadTuning());
            using var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "导出已保存的 CPU 预设", FileTypeChoices = [PresetType],
                SuggestedFileName = selected == null ? "legion-cpu-presets.json" : "legion-cpu-preset.json",
                DefaultExtension = "json", ShowOverwritePrompt = true
            });
            if (file == null) return;
            var path = file.TryGetLocalPath();
            if (path == null || !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("请选择本机上的 .json 文件");
            _presets.WriteArchive(path, json);
            Notice($"已导出 {items.Length} 套已保存的预设");
        }
        catch (Exception e) { Notice(e.Message, true); }
    }

    public void OpenPresets()
    {
        if (Quitting || _busy) return;
        SelectSection("cpu", false);
        _page = 5;
        Build();
        UpdateActivity();
        _ = Poll(true);
    }

    private Control HomePresets()
    {
        var items = SavedPresets();
        var row = GridOf("Auto,*,Auto");
        var icon = IconFor("tune", 20);
        icon.Margin = new Thickness(3, 0, 16, 0);
        Place(row, icon);
        var description = Text("自定义预设", 15, true);
        Place(row, description, 1);
        var picker = new ComboBox
        {
            Width = 285, MinHeight = 36, VerticalAlignment = VerticalAlignment.Center,
            PlaceholderText = "暂无预设", IsEnabled = items.Count > 0,
            ItemsSource = items.Select(item => $"{item.Name}　·　{item.Limits}").ToArray(),
            SelectedIndex = items.Count == 0 ? -1 : 0
        };
        var use = ActionButton("切换预设", () =>
        {
            if (picker.SelectedIndex >= 0) _ = QuickSelect(items[picker.SelectedIndex]);
        }, true);
        _bindings.Add(() =>
        {
            use.IsEnabled = items.Count > 0 && _state is { Ac: true, SupportsCustom: true };
            ToolTip.SetTip(use, items.Count == 0 ? "请先新增或导入预设" : "接电后可试用，写入前将再次确认");
        });
        Place(row, Line(picker, use, ActionButton("管理预设", OpenPresets)), 2);
        return Box(row, 8);
    }

    public async Task QuickSelect(CpuPreset preset)
    {
        if (Quitting || _busy || _quickStarting) return;
        _quickStarting = true;
        try
        {
            if (_hardware.Model != "83DG") throw new InvalidOperationException("仅支持 83DG");
            async Task<QuickAction> Check()
            {
                var records = await CpuClient.Records();
                return QuickPreset.Check(_hardware.Read(), _hardware.ReadTuning(), preset, _presets.Load(),
                    records.Cpu.ContainsKey("pending") || records.Interrupted != null);
            }
            var action = await Check();
            if (action == QuickAction.Switch)
            {
                if (!await Prompt("切换到自定义模式？",
                    $"预设“{preset.Name}”　{preset.Limits}\n\n先切换固件档位，再核对实际参数。功耗写入需要单独确认。", "切换档位")) return;
                if (await Check() == QuickAction.Switch)
                {
                    if (_busy || Quitting) return;
                    _busy = true;
                    _body.IsEnabled = false;
                    try
                    {
                        await Apply(Feature.Power, "custom");
                        _rules.Forget(Feature.Power);
                    }
                    finally { _busy = false; _body.IsEnabled = true; await Poll(true); }
                }
                action = await Check();
            }
            if (Quitting || !Shown || _busy || action == QuickAction.Switch) return;
            UpdateState(_hardware.Read());
            _selected = preset.Name;
            _draft = preset.Limits;
            OpenPresets();
            if (action == QuickAction.Matched)
            {
                Notice($"当前功耗限制已匹配“{preset.Name}”，无需写入");
                return;
            }
            await ChangeCpu("edit", preset.Limits);
        }
        catch (Exception e) { Notice(e.Message, true); }
        finally { _quickStarting = false; }
    }
}
