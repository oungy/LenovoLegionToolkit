namespace Legion;

/// Runs only on an observed power transition. No writes on launch or on an unknown reading.
public sealed class PowerRules
{
    private bool? _last;
    private readonly Dictionary<Feature, (string Original, string Applied)> _changes = [];

    public void Forget(Feature feature) => _changes.Remove(feature);

    public async Task Observe(bool? ac, Options settings, Func<Feature, Task<string?>> read,
        Func<Feature, string, Task> apply)
    {
        if (ac == null || _last == ac) return;
        var initial = _last == null;
        _last = ac;
        if (initial) return;
        var errors = new List<string>();
        await Handle(Feature.Power, settings.AutoQuiet, "low-power");
        await Handle(Feature.Rate, settings.AutoRate, "60");
        await Handle(Feature.Backlight, settings.AutoLight, "0");
        if (errors.Count != 0) throw new InvalidOperationException(string.Join(" · ", errors));

        async Task Handle(Feature key, bool enabled, string target)
        {
            var owned = _changes.Remove(key, out var saved);
            if (!enabled || (ac.Value && !owned)) return;
            try
            {
                var current = await read(key);
                if (current == null) return;
                if (ac.Value)
                {
                    if (current == saved.Applied) await apply(key, saved.Original);
                    return;
                }
                if (current == target) return;
                if (key == Feature.Power && current is not ("balanced" or "performance")) return;
                if (key == Feature.Rate && current != "165") return;
                await apply(key, target);
                _changes[key] = (current, target);
            }
            catch (Exception ex) { errors.Add(ex.Message); }
        }
    }
}
