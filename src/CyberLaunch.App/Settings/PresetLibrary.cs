using CyberLaunch.Core.Config;

namespace CyberLaunch.App.Settings;

public static class PresetLibrary
{
    public static IReadOnlyList<LayoutPreset> BuiltInLayoutPresets => BuiltInPresets.LayoutPresets;

    public static IReadOnlyList<ThemePreset> BuiltInThemePresets => BuiltInPresets.ThemePresets;

    public static IReadOnlyList<LayoutPreset> GetAllLayoutPresets(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return BuiltInPresets.LayoutPresets
            .Concat(config.CustomLayoutPresets)
            .ToArray();
    }

    public static IReadOnlyList<ThemePreset> GetAllThemePresets(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return BuiltInPresets.ThemePresets
            .Concat(config.CustomThemePresets)
            .ToArray();
    }

    public static bool IsBuiltInLayoutPreset(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        BuiltInPresets.LayoutPresets.Any(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsBuiltInThemePreset(string? name) =>
        !string.IsNullOrWhiteSpace(name) &&
        BuiltInPresets.ThemePresets.Any(p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    public static LayoutPreset SaveCustomLayoutPreset(AppConfig config, string name, LayoutConfig sourceLayout)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(sourceLayout);

        var normalizedName = string.IsNullOrWhiteSpace(name) ? "Custom Layout" : name.Trim();
        if (IsBuiltInLayoutPreset(normalizedName))
        {
            normalizedName = $"{normalizedName} (Custom)";
        }

        var clonedLayout = sourceLayout.Clone();
        clonedLayout.ActivePresetName = normalizedName;

        var existing = config.CustomLayoutPresets
            .FirstOrDefault(p => string.Equals(p.Name, normalizedName, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Name = normalizedName;
            existing.IsBuiltIn = false;
            existing.Layout = clonedLayout;
            return existing;
        }

        var created = new LayoutPreset
        {
            Name = normalizedName,
            IsBuiltIn = false,
            Layout = clonedLayout
        };
        config.CustomLayoutPresets.Add(created);
        return created;
    }

    public static bool RemoveCustomLayoutPreset(AppConfig config, string? name)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(name) || IsBuiltInLayoutPreset(name))
        {
            return false;
        }

        var removed = config.CustomLayoutPresets.RemoveAll(
            p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        return removed > 0;
    }

    public static ThemePreset SaveCustomThemePreset(AppConfig config, string name, ThemeConfig sourceTheme)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(sourceTheme);

        var normalizedName = string.IsNullOrWhiteSpace(name) ? "Custom Theme" : name.Trim();
        if (IsBuiltInThemePreset(normalizedName))
        {
            normalizedName = $"{normalizedName} (Custom)";
        }

        var clonedTheme = sourceTheme.Clone();
        clonedTheme.PresetName = normalizedName;

        var existing = config.CustomThemePresets
            .FirstOrDefault(p => string.Equals(p.Name, normalizedName, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.Name = normalizedName;
            existing.IsBuiltIn = false;
            existing.Theme = clonedTheme;
            return existing;
        }

        var created = new ThemePreset
        {
            Name = normalizedName,
            IsBuiltIn = false,
            Theme = clonedTheme
        };
        config.CustomThemePresets.Add(created);
        return created;
    }

    public static bool RemoveCustomThemePreset(AppConfig config, string? name)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (string.IsNullOrWhiteSpace(name) || IsBuiltInThemePreset(name))
        {
            return false;
        }

        var removed = config.CustomThemePresets.RemoveAll(
            p => string.Equals(p.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));
        return removed > 0;
    }

    public static void ApplyLayoutPreset(AppConfig config, LayoutPreset preset)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(preset);

        config.Layout = preset.Layout.Clone();
        config.Layout.ActivePresetName = preset.Name;
    }

    public static void ApplyThemePreset(AppConfig config, ThemePreset preset)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(preset);

        config.Theme = preset.Theme.Clone();
        config.Theme.PresetName = preset.Name;
    }
}
