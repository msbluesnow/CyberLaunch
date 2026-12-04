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
        result.Layout.OuterRadiusDip = Math.Clamp(result.Layout.OuterRadiusDip, 120, 320);
        result.Layout.InnerRadiusDip = Math.Clamp(result.Layout.InnerRadiusDip, 28, Math.Min(96, result.Layout.OuterRadiusDip - 24));
        result.Layout.NodeSizeDip = Math.Clamp(result.Layout.NodeSizeDip, 40, 104);
        result.Layout.ItemGapDip = Math.Clamp(result.Layout.ItemGapDip, 0, 32);
        result.Layout.AngularGapDeg = Math.Clamp(result.Layout.AngularGapDeg, 0, 14);
        result.Layout.CornerRadiusDip = Math.Clamp(result.Layout.CornerRadiusDip, 0, 32);
        result.Layout.EdgeOffsetDip = Math.Clamp(result.Layout.EdgeOffsetDip, 0, 48);
        result.Layout.ArcSweepDeg = Math.Clamp(result.Layout.ArcSweepDeg, 90, 200);

        result.Theme.BackgroundOpacity = Math.Clamp(result.Theme.BackgroundOpacity, 0.1, 1.0);
        result.Theme.GlowIntensity = Math.Clamp(result.Theme.GlowIntensity, 0.0, 1.0);
        result.Theme.BorderThicknessDip = Math.Clamp(result.Theme.BorderThicknessDip, 0.0, 6.0);
        result.Theme.FontSizeDip = Math.Clamp(result.Theme.FontSizeDip, 9.0, 22.0);
        result.Theme.BackdropDimOpacity = Math.Clamp(result.Theme.BackdropDimOpacity, 0.0, 0.60);

        result.RootMenu.Title = string.IsNullOrWhiteSpace(result.RootMenu.Title) ? "Main" : result.RootMenu.Title.Trim();
        result.RootMenu.Slices ??= [];

        return result;
    }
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

    public AppConfig Load()
    {
        if (!File.Exists(ConfigPath))
        {
            var created = ConfigValidator.Normalize(DefaultConfigFactory.CreateDefault());
            Save(created);
            return created;
        }

        var json = File.ReadAllText(ConfigPath);
        var loaded = JsonSerializer.Deserialize<AppConfig>(json, ConfigJsonOptions.Default);
        return ConfigValidator.Normalize(loaded);
    }

    public void Save(AppConfig config)
    {
        Directory.CreateDirectory(ConfigDirectory);
        var normalized = ConfigValidator.Normalize(config);
        var json = JsonSerializer.Serialize(normalized, ConfigJsonOptions.Default);
        File.WriteAllText(ConfigPath, json);
    }

    public void ExportTo(string destinationPath, AppConfig config)
    {
        var normalized = ConfigValidator.Normalize(config);
        var json = JsonSerializer.Serialize(normalized, ConfigJsonOptions.Default);
        File.WriteAllText(destinationPath, json);
    }

    public AppConfig ImportFrom(string sourcePath)
    {
        var json = File.ReadAllText(sourcePath);
        var loaded = JsonSerializer.Deserialize<AppConfig>(json, ConfigJsonOptions.Default);
        return ConfigValidator.Normalize(loaded);
    }
}
