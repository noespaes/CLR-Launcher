using System.IO;
using System.Text.Json;

namespace CLR.Launcher.Visuals;

public sealed class ClrVisualsConfig
{
    public string Theme { get; set; } = "Violet";
    public bool Rainbow { get; set; }
    public string AccentHex { get; set; } = "#7D5CFF";
    public double GlobalIntensity { get; set; } = 0.8;
    public double AnimSpeed { get; set; } = 1.0;
    public bool Animations { get; set; } = true;
    public Dictionary<string, bool> Modules { get; set; } = new();
    public Dictionary<string, bool> Favorites { get; set; } = new();
    public Dictionary<string, double> Sliders { get; set; } = new();
    public Dictionary<string, string> Combos { get; set; } = new();
    public Dictionary<string, WidgetLayout> Widgets { get; set; } = new();
    public List<ClrVisualsProfile> Profiles { get; set; } = new();

    public bool IsOn(string id) => Modules.TryGetValue(id, out bool v) && v;
    public void SetOn(string id, bool v) => Modules[id] = v;
    public double Slider(string key, double fallback) => Sliders.TryGetValue(key, out double v) ? v : fallback;
    public string Combo(string key, string fallback) => Combos.TryGetValue(key, out string? v) ? v : fallback;

    public WidgetLayout Layout(string id)
        => Widgets.TryGetValue(id, out var l) ? l : Widgets[id] = ClrVisualsCatalog.DefaultLayouts.TryGetValue(id, out var d) ? d.Clone() : new WidgetLayout();

    public static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CLRLauncher", "clr-visuals.json");

    public static ClrVisualsConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                var cfg = JsonSerializer.Deserialize<ClrVisualsConfig>(File.ReadAllText(ConfigPath));
                if (cfg != null)
                {
                    cfg.Modules ??= new();
                    cfg.Favorites ??= new();
                    cfg.Sliders ??= new();
                    cfg.Combos ??= new();
                    cfg.Widgets ??= new();
                    cfg.Profiles ??= new();
                    foreach (var m in ClrVisualsCatalog.Modules)
                        if (!cfg.Modules.ContainsKey(m.Id)) cfg.Modules[m.Id] = m.DefaultOn;
                    return cfg;
                }
            }
        }
        catch { }
        var fresh = new ClrVisualsConfig();
        foreach (var m in ClrVisualsCatalog.Modules) fresh.Modules[m.Id] = m.DefaultOn;
        return fresh;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath)!);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this));
        }
        catch { }
    }

    public string SnapshotJson()
    {
        var copy = new ClrVisualsConfig
        {
            Theme = Theme, Rainbow = Rainbow, AccentHex = AccentHex,
            GlobalIntensity = GlobalIntensity, AnimSpeed = AnimSpeed, Animations = Animations,
            Modules = new(Modules), Favorites = new(Favorites), Sliders = new(Sliders),
            Combos = new(Combos), Widgets = Widgets.ToDictionary(k => k.Key, v => v.Value.Clone()),
            Profiles = new()
        };
        return JsonSerializer.Serialize(copy);
    }

    public void ApplySnapshot(string json)
    {
        try
        {
            var s = JsonSerializer.Deserialize<ClrVisualsConfig>(json);
            if (s == null) return;
            Theme = s.Theme; Rainbow = s.Rainbow; AccentHex = s.AccentHex;
            GlobalIntensity = s.GlobalIntensity; AnimSpeed = s.AnimSpeed; Animations = s.Animations;
            Modules = new(s.Modules); Favorites = new(s.Favorites); Sliders = new(s.Sliders);
            Combos = new(s.Combos);
            Widgets = s.Widgets.ToDictionary(k => k.Key, v => v.Value.Clone());
            foreach (var m in ClrVisualsCatalog.Modules)
                if (!Modules.ContainsKey(m.Id)) Modules[m.Id] = m.DefaultOn;
        }
        catch { }
    }
}

public sealed class WidgetLayout
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Scale { get; set; } = 1.0;
    public WidgetLayout Clone() => new() { X = X, Y = Y, Scale = Scale };
}

public sealed class ClrVisualsProfile
{
    public string Name { get; set; } = "";
    public string Data { get; set; } = "";
    public string CreatedAt { get; set; } = "";
}
