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
        // These use independent services. A slow modeset must not block the other two.
        var results = await Task.WhenAll(
            Handle(Feature.Power, settings.AutoQuiet, "low-power"),
            Handle(Feature.Rate, settings.AutoRate, "60"),
            Handle(Feature.Backlight, settings.AutoLight, "0"));
        foreach (var result in results)
            if (result.Original != null)
                _changes[result.Key] = (result.Original, result.Target);
        var errors = results.Select(r => r.Error).OfType<string>().ToArray();
        if (errors.Length != 0) throw new InvalidOperationException(string.Join(" · ", errors));

        async Task<(Feature Key, string Target, string? Original, string? Error)> Handle(
            Feature key, bool enabled, string target)
        {
            var owned = _changes.Remove(key, out var saved);
            if (!enabled || (ac.Value && !owned)) return default;
            try
            {
                var current = await read(key);
                if (current == null) return default;
                if (ac.Value)
                {
                    if (current == saved.Applied) await apply(key, saved.Original);
                    return default;
                }
                if (current == target) return default;
                if (key == Feature.Power && current is not ("balanced" or "performance")) return default;
                if (key == Feature.Rate && current != "165") return default;
                await apply(key, target);
                return (key, target, current, null);
            }
            catch (Exception ex) { return (key, target, null, ex.Message); }
        }
    }
}
