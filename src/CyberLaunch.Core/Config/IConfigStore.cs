using System.Text;
using System.Text.Json;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Localization;

namespace CyberLaunch.Core.Config;

public interface IConfigStore
{
    string ConfigPath { get; }
    string ConfigDirectory { get; }
    AppConfig Load();
    void Save(AppConfig config);
    void ExportTo(string destinationPath, AppConfig config);
    AppConfig ImportFrom(string sourcePath);
}

public static class ConfigValidator
{
    public const int MinSlices = 3;
    public const int MaxSlices = 12;
    public const int CurrentSchemaVersion = 4;
    public const int MaxCustomHotkeys = 16;
    public const int MinSearchResults = 4;
    public const int MaxSearchResults = 15;
    public const string DefaultFileSearchPrefix = "/";

    public static AppConfig Normalize(AppConfig? config) => Normalize(config, loc: null);

    /// <summary>
    /// Normalizes and migrates a configuration in place (v2/v3 -> v4), clamping all numeric bounds and mapping legacy
    /// layout modes (RadialWheel / EdgeArc / EdgeBar) onto <see cref="LayoutMode.CircularWheel"/>.
    /// When <paramref name="loc"/> is supplied, placeholder labels for empty/untitled slots are localized;
    /// otherwise clean English defaults are used.
    /// </summary>
    public static AppConfig Normalize(AppConfig? config, ILocalizationService? loc)
    {
        var result = config ?? DefaultConfigFactory.CreateDefault(loc: loc);
        result.SchemaVersion = CurrentSchemaVersion;
        result.UiLanguage = string.IsNullOrWhiteSpace(result.UiLanguage) ? "auto" : result.UiLanguage.Trim();
        result.Activation ??= new ActivationConfig();
        result.Search ??= new SearchConfig();
        result.Display ??= new DisplayConfig();
        result.Layout ??= new LayoutConfig();
        result.Theme ??= new ThemeConfig();
        result.Taskbar ??= new TaskbarConfig();
        result.RootMenu ??= DefaultConfigFactory.CreateDefault(loc: loc).RootMenu;
        result.CustomLayoutPresets ??= [];
        result.CustomThemePresets ??= [];

        result.Activation.HoverDwellMs = Math.Clamp(result.Activation.HoverDwellMs, 0, 2000);
        NormalizeHotkeys(result.Activation);
        NormalizeSearch(result.Search);
        NormalizeDisplay(result.Display);

        NormalizeLayout(result.Layout);
        NormalizeTheme(result.Theme);

        result.Taskbar.HeightDip = ClampFinite(result.Taskbar.HeightDip, 28, 72, 42);

        NormalizeMenuNode(result.RootMenu, padToMinimum: true, loc);

        foreach (var preset in result.CustomLayoutPresets)
        {
            preset.Layout ??= new LayoutConfig();
            NormalizeLayout(preset.Layout);
        }

        foreach (var preset in result.CustomThemePresets)
        {
            preset.Theme ??= new ThemeConfig();
            NormalizeTheme(preset.Theme);
        }

        return result;
    }

    /// <summary>
    /// Migrates the legacy v2 <see cref="ActivationConfig.FallbackHotkey"/> into <see cref="ActivationConfig.CustomHotkeys"/>
    /// and canonicalizes/deduplicates the list. Unparseable entries are dropped.
    /// </summary>
    private static void NormalizeHotkeys(ActivationConfig activation)
    {
        activation.CustomHotkeys = CanonicalizeHotkeys(activation.CustomHotkeys, activation.FallbackHotkey);
        activation.FallbackHotkey = string.Empty;
    }

    /// <summary>
    /// Canonicalizes/deduplicates search hotkeys, constrains the file-search prefix to "/" or " " and clamps MaxResults.
    /// </summary>
    private static void NormalizeSearch(SearchConfig search)
    {
        search.Hotkeys = CanonicalizeHotkeys(search.Hotkeys, extra: null);

        var prefix = search.FileSearchPrefix;
        search.FileSearchPrefix = prefix switch
        {
            " " => " ",
            null or "" => DefaultFileSearchPrefix,
            _ when prefix.Trim() == "/" => "/",
            _ when prefix.Length > 0 && string.IsNullOrWhiteSpace(prefix) => " ",
            _ => DefaultFileSearchPrefix
        };

        search.MaxResults = Math.Clamp(search.MaxResults, MinSearchResults, MaxSearchResults);
    }

    private static List<string> CanonicalizeHotkeys(IEnumerable<string>? source, string? extra)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var normalized = new List<string>();

        void AddHotkey(string? text)
        {
            if (normalized.Count >= MaxCustomHotkeys || !HotkeyParser.TryParse(text, out var descriptor))
            {
                return;
            }

            if (seen.Add(descriptor.CanonicalText))
            {
                normalized.Add(descriptor.CanonicalText);
            }
        }

        foreach (var hotkey in source ?? [])
        {
            AddHotkey(hotkey);
        }

        if (!string.IsNullOrWhiteSpace(extra))
        {
            AddHotkey(extra);
        }

        return normalized;
    }

    /// <summary>Maps legacy v1–v3 layout modes onto the two v4 primary modes.</summary>
    public static LayoutMode NormalizeLayoutMode(LayoutMode mode) =>
        mode == LayoutMode.AdaptivePolygon ? LayoutMode.AdaptivePolygon : LayoutMode.CircularWheel;

    private static void NormalizeDisplay(DisplayConfig display)
    {
        // DisableAllAnimations and the legacy v2 "reducedMotion" alias share one backing field;
        // re-assigning keeps both views explicitly in sync after deserialization.
        display.DisableAllAnimations = display.DisableAllAnimations || display.ReducedMotion;
        display.PinnedMonitorDevice = string.IsNullOrWhiteSpace(display.PinnedMonitorDevice)
            ? null
            : display.PinnedMonitorDevice.Trim();
    }

    private static void NormalizeLayout(LayoutConfig layout)
    {
        layout.Mode = NormalizeLayoutMode(layout.Mode);
        layout.OuterRadiusDip = ClampFinite(layout.OuterRadiusDip, 120, 320, 190);
        layout.InnerRadiusDip = ClampFinite(layout.InnerRadiusDip, 36, Math.Min(96, layout.OuterRadiusDip - 32), 52);
        layout.NodeSizeDip = ClampFinite(layout.NodeSizeDip, 40, 104, 64);
        layout.ItemGapDip = ClampFinite(layout.ItemGapDip, 0, 24, 8);
        layout.AngularGapDeg = ClampFinite(layout.AngularGapDeg, 0, 14, 4.0);
        layout.CornerRadiusDip = ClampFinite(layout.CornerRadiusDip, 0, 24, 10);
        layout.StartAngleOffsetDeg = ClampFinite(layout.StartAngleOffsetDeg, -180, 180, 0);
        layout.EdgeOffsetDip = ClampFinite(layout.EdgeOffsetDip, 0, 48, 16);
        layout.ArcSweepDeg = ClampFinite(layout.ArcSweepDeg, 90, 200, 160);
        layout.ActivePresetName = string.IsNullOrWhiteSpace(layout.ActivePresetName) ? "Custom" : layout.ActivePresetName;
    }

    private static void NormalizeTheme(ThemeConfig theme)
    {
        theme.PresetName = string.IsNullOrWhiteSpace(theme.PresetName) ? "Custom" : theme.PresetName;
        theme.AccentColor = string.IsNullOrWhiteSpace(theme.AccentColor) ? "#00E5FF" : theme.AccentColor;
        theme.BackgroundColor = string.IsNullOrWhiteSpace(theme.BackgroundColor) ? "#E00E1420" : theme.BackgroundColor;
        theme.HoverBackgroundColor = string.IsNullOrWhiteSpace(theme.HoverBackgroundColor) ? "#F2152438" : theme.HoverBackgroundColor;
        theme.TextColor = string.IsNullOrWhiteSpace(theme.TextColor) ? "#F1F5F9" : theme.TextColor;
        theme.BackgroundOpacity = ClampFinite(theme.BackgroundOpacity, 0.1, 1.0, 0.88);
        theme.GlowIntensity = ClampFinite(theme.GlowIntensity, 0.0, 1.0, 0.65);
        theme.BorderThicknessDip = ClampFinite(theme.BorderThicknessDip, 0.0, 6.0, 1.25);
        theme.FontFamily = string.IsNullOrWhiteSpace(theme.FontFamily) ? "Segoe UI" : theme.FontFamily;
        theme.FontSizeDip = ClampFinite(theme.FontSizeDip, 9.0, 22.0, 12);
        theme.BackdropDimOpacity = ClampFinite(theme.BackdropDimOpacity, 0.0, 0.60, 0.0);
    }

    private static void NormalizeMenuNode(MenuNode node, bool padToMinimum, ILocalizationService? loc)
    {
        node.Title = string.IsNullOrWhiteSpace(node.Title)
            ? DefaultConfigFactory.Localize(loc, "defaults.rootTitle", "Main")
            : node.Title.Trim();
        node.Slices ??= [];

        if (node.Slices.Count > MaxSlices)
        {
            node.Slices.RemoveRange(MaxSlices, node.Slices.Count - MaxSlices);
        }

        if (padToMinimum)
        {
            while (node.Slices.Count < MinSlices)
            {
                node.Slices.Add(DefaultConfigFactory.CreateEmptySlot(loc: loc));
            }
        }

        for (var i = 0; i < node.Slices.Count; i++)
        {
            var slice = node.Slices[i] ?? DefaultConfigFactory.CreateEmptySlot(loc: loc);
            NormalizeSlice(slice, loc);
            node.Slices[i] = slice;
        }
    }

    /// <summary>
    /// Normalizes a single slice (and its submenu children recursively).
    /// </summary>
    public static void NormalizeSlice(SliceItem slice, ILocalizationService? loc = null)
    {
        ArgumentNullException.ThrowIfNull(slice);

        slice.Id = string.IsNullOrWhiteSpace(slice.Id) ? Guid.NewGuid().ToString("N") : slice.Id;
        slice.Target ??= string.Empty;
        slice.Arguments ??= string.Empty;
        slice.WorkingDirectory ??= string.Empty;
        slice.VectorIconKey = string.IsNullOrWhiteSpace(slice.VectorIconKey) ? null : slice.VectorIconKey.Trim();
        slice.AccentOverride = string.IsNullOrWhiteSpace(slice.AccentOverride) ? null : slice.AccentOverride.Trim();

        if (slice.ActionType == ActionType.Empty)
        {
            slice.Label = string.IsNullOrWhiteSpace(slice.Label)
                ? DefaultConfigFactory.Localize(loc, "defaults.emptySlot", "+ Add")
                : slice.Label;
            slice.Target = string.Empty;
            slice.Arguments = string.Empty;
            slice.WorkingDirectory = string.Empty;
            slice.VectorIconKey = null;
            slice.AccentOverride = null;
            slice.Children = null;
            return;
        }

        slice.Label = string.IsNullOrWhiteSpace(slice.Label)
            ? DefaultConfigFactory.Localize(loc, "defaults.untitled", "Untitled")
            : slice.Label;

        if (slice.ActionType == ActionType.Submenu)
        {
            slice.Children ??= [];
            if (slice.Children.Count > MaxSlices)
            {
                slice.Children.RemoveRange(MaxSlices, slice.Children.Count - MaxSlices);
            }

            for (var i = 0; i < slice.Children.Count; i++)
            {
                var child = slice.Children[i] ?? DefaultConfigFactory.CreateEmptySlot(loc: loc);
                NormalizeSlice(child, loc);
                slice.Children[i] = child;
            }
        }
    }

    private static double ClampFinite(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;
}

public sealed class ConfigStore : IConfigStore
{
    public ConfigStore(string? configDirectory = null)
    {
        ConfigDirectory = string.IsNullOrWhiteSpace(configDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CyberLaunch")
            : configDirectory;
        ConfigPath = Path.Combine(ConfigDirectory, "config.json");
    }

    public string ConfigPath { get; }
    public string ConfigDirectory { get; }
    public string BackupPath => Path.Combine(ConfigDirectory, "config.json.bak");

    public AppConfig Load()
    {
        if (!File.Exists(ConfigPath))
        {
            if (TryDeserializeFile(BackupPath, out var recoveredFromMissing))
            {
                var normalizedBackup = ConfigValidator.Normalize(recoveredFromMissing);
                Save(normalizedBackup);
                return normalizedBackup;
            }

            var created = ConfigValidator.Normalize(DefaultConfigFactory.CreateDefault());
            Save(created);
            return created;
        }

        if (TryDeserializeFile(ConfigPath, out var loaded))
        {
            return ConfigValidator.Normalize(loaded);
        }

        QuarantineCorruptConfig();

        if (TryDeserializeFile(BackupPath, out var backup))
        {
            var recovered = ConfigValidator.Normalize(backup);
            Save(recovered);
            return recovered;
        }

        var fallback = ConfigValidator.Normalize(DefaultConfigFactory.CreateDefault());
        Save(fallback);
        return fallback;
    }

    public void Save(AppConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        Directory.CreateDirectory(ConfigDirectory);
        var normalized = ConfigValidator.Normalize(config);
        var json = JsonSerializer.Serialize(normalized, ConfigJsonOptions.Default);

        var tempPath = Path.Combine(ConfigDirectory, $"config.json.tmp.{Guid.NewGuid():N}");
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(ConfigPath))
            {
                File.Replace(tempPath, ConfigPath, BackupPath, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, ConfigPath, overwrite: true);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }

    public void ExportTo(string destinationPath, AppConfig config)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(config);

        var dir = Path.GetDirectoryName(destinationPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var normalized = ConfigValidator.Normalize(config);
        var json = JsonSerializer.Serialize(normalized, ConfigJsonOptions.Default);
        var tempPath = Path.Combine(string.IsNullOrEmpty(dir) ? "." : dir, $".export.tmp.{Guid.NewGuid():N}");
        try
        {
            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, destinationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup.
                }
            }
        }
    }

    public AppConfig ImportFrom(string sourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var json = File.ReadAllText(sourcePath);
        var loaded = ConfigPortabilityService.DeserializeAnyConfig(json, out _)
            ?? throw new InvalidDataException("Configuration file is empty or null.");
        return ConfigValidator.Normalize(loaded);
    }

    private static bool TryDeserializeFile(string path, out AppConfig? config)
    {
        config = null;
        if (!File.Exists(path))
        {
            return false;
        }

        try
        {
            var json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            config = JsonSerializer.Deserialize<AppConfig>(json, ConfigJsonOptions.Default);
            return config is not null;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private void QuarantineCorruptConfig()
    {
        if (!File.Exists(ConfigPath))
        {
            return;
        }

        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff");
        var quarantinePath = Path.Combine(ConfigDirectory, $"config.corrupt.{stamp}.json");
        var suffix = 1;
        while (File.Exists(quarantinePath))
        {
            quarantinePath = Path.Combine(ConfigDirectory, $"config.corrupt.{stamp}.{suffix}.json");
            suffix++;
        }

        File.Move(ConfigPath, quarantinePath, overwrite: false);
    }
}
