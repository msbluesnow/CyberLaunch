using System.Text;
using System.Text.Json;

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
    public const int MinSlices = 4;
    public const int MaxSlices = 12;

    public static AppConfig Normalize(AppConfig? config)
    {
        var result = config ?? DefaultConfigFactory.CreateDefault();
        result.SchemaVersion = 2;
        result.Activation ??= new ActivationConfig();
        result.Display ??= new DisplayConfig();
        result.Layout ??= new LayoutConfig();
        result.Theme ??= new ThemeConfig();
        result.Taskbar ??= new TaskbarConfig();
        result.RootMenu ??= DefaultConfigFactory.CreateDefault().RootMenu;
        result.CustomLayoutPresets ??= [];
        result.CustomThemePresets ??= [];

        result.Activation.HoverDwellMs = Math.Clamp(result.Activation.HoverDwellMs, 0, 2000);
        result.Activation.FallbackHotkey ??= "Ctrl+Space";

        NormalizeLayout(result.Layout);
        NormalizeTheme(result.Theme);

        result.Taskbar.HeightDip = ClampFinite(result.Taskbar.HeightDip, 28, 72, 42);

        NormalizeMenuNode(result.RootMenu, padToMinimum: true);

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

    private static void NormalizeLayout(LayoutConfig layout)
    {
        layout.OuterRadiusDip = ClampFinite(layout.OuterRadiusDip, 120, 320, 188);
        layout.InnerRadiusDip = ClampFinite(layout.InnerRadiusDip, 28, Math.Min(96, layout.OuterRadiusDip - 24), 50);
        layout.NodeSizeDip = ClampFinite(layout.NodeSizeDip, 40, 104, 64);
        layout.ItemGapDip = ClampFinite(layout.ItemGapDip, 0, 32, 10);
        layout.AngularGapDeg = ClampFinite(layout.AngularGapDeg, 0, 14, 4.0);
        layout.CornerRadiusDip = ClampFinite(layout.CornerRadiusDip, 0, 32, 14);
        layout.StartAngleOffsetDeg = double.IsFinite(layout.StartAngleOffsetDeg) ? layout.StartAngleOffsetDeg : 0;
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

    private static void NormalizeMenuNode(MenuNode node, bool padToMinimum)
    {
        node.Title = string.IsNullOrWhiteSpace(node.Title) ? "Main" : node.Title.Trim();
        node.Slices ??= [];

        if (node.Slices.Count > MaxSlices)
        {
            node.Slices.RemoveRange(MaxSlices, node.Slices.Count - MaxSlices);
        }

        if (padToMinimum)
        {
            while (node.Slices.Count < MinSlices)
            {
                node.Slices.Add(DefaultConfigFactory.CreateEmptySlot());
            }
        }

        for (var i = 0; i < node.Slices.Count; i++)
        {
            var slice = node.Slices[i] ?? DefaultConfigFactory.CreateEmptySlot();
            NormalizeSlice(slice);
            node.Slices[i] = slice;
        }
    }

    private static void NormalizeSlice(SliceItem slice)
    {
        slice.Id = string.IsNullOrWhiteSpace(slice.Id) ? Guid.NewGuid().ToString("N") : slice.Id;
        slice.Target ??= string.Empty;
        slice.Arguments ??= string.Empty;
        slice.WorkingDirectory ??= string.Empty;

        if (slice.ActionType == ActionType.Empty)
        {
            slice.Label = string.IsNullOrWhiteSpace(slice.Label) ? "+ Добавить" : slice.Label;
            slice.Target = string.Empty;
            slice.Arguments = string.Empty;
            slice.WorkingDirectory = string.Empty;
            slice.Children = null;
            return;
        }

        slice.Label = string.IsNullOrWhiteSpace(slice.Label) ? "Без названия" : slice.Label;

        if (slice.ActionType == ActionType.Submenu)
        {
            slice.Children ??= [];
            if (slice.Children.Count > MaxSlices)
            {
                slice.Children.RemoveRange(MaxSlices, slice.Children.Count - MaxSlices);
            }

            for (var i = 0; i < slice.Children.Count; i++)
            {
                var child = slice.Children[i] ?? DefaultConfigFactory.CreateEmptySlot();
                NormalizeSlice(child);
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
        var loaded = JsonSerializer.Deserialize<AppConfig>(json, ConfigJsonOptions.Default)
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
