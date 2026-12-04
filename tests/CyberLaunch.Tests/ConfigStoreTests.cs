using CyberLaunch.Core.Config;

namespace CyberLaunch.Tests;

public sealed class ConfigStoreTests : IDisposable
{
    private readonly string _tempDir;

    public ConfigStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"CyberLaunchTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SaveAndLoad_RoundTripsConfigAndCreatesBackupOnOverwrite()
    {
        var store = new ConfigStore(_tempDir);
        var config = DefaultConfigFactory.CreateDefault("chrome.exe", "Chrome");
        config.Layout.Mode = LayoutMode.AdaptivePolygon;
        config.Layout.EdgeSide = EdgeSide.Left;
        config.Theme.AccentColor = "#C084FC";
        config.Theme.BackdropDimOpacity = 0.25;

        store.Save(config);
        Assert.True(File.Exists(store.ConfigPath));

        // Second save should create config.json.bak via File.Replace
        config.Layout.OuterRadiusDip = 240;
        store.Save(config);
        Assert.True(File.Exists(store.BackupPath));

        var loaded = store.Load();
        Assert.Equal(LayoutMode.AdaptivePolygon, loaded.Layout.Mode);
        Assert.Equal(EdgeSide.Left, loaded.Layout.EdgeSide);
        Assert.Equal(240, loaded.Layout.OuterRadiusDip);
        Assert.Equal("#C084FC", loaded.Theme.AccentColor);
        Assert.Equal(0.25, loaded.Theme.BackdropDimOpacity, 4);
    }

    [Fact]
    public void Load_CorruptJsonQuarantinesFileAndRecoversFromBackup()
    {
        var store = new ConfigStore(_tempDir);

        var initial = DefaultConfigFactory.CreateDefault();
        initial.Layout.ActivePresetName = "Good v1";
        store.Save(initial);

        var updated = initial.DeepClone();
        updated.Layout.ActivePresetName = "Good v2";
        store.Save(updated);

        // Corrupt the primary config.json; .bak still holds Good v1
        File.WriteAllText(store.ConfigPath, "{ invalid json !!!");

        var recovered = store.Load();
        Assert.Equal("Good v1", recovered.Layout.ActivePresetName);

        var corruptFiles = Directory.GetFiles(_tempDir, "config.corrupt.*.json");
        Assert.Single(corruptFiles);
        Assert.True(File.Exists(store.ConfigPath));
    }

    [Fact]
    public void Load_CorruptPrimaryAndCorruptBackup_FallsBackToDefault()
    {
        var store = new ConfigStore(_tempDir);
        File.WriteAllText(store.ConfigPath, "{ bad primary");
        File.WriteAllText(store.BackupPath, "{ bad backup");

        var loaded = store.Load();
        Assert.Equal(4, loaded.SchemaVersion);
        Assert.Equal(8, loaded.RootMenu.Slices.Count);
        Assert.Equal(4, loaded.RootMenu.Slices.Count(s => s.ActionType == ActionType.Empty));
    }

    [Fact]
    public void ExportAndImport_RoundTripsValidConfigAndRejectsInvalidJson()
    {
        var store = new ConfigStore(_tempDir);
        var exportPath = Path.Combine(_tempDir, "nested", "exported.json");

        var config = DefaultConfigFactory.CreateDefault();
        config.Theme.PresetName = "Tactical Amber";
        store.ExportTo(exportPath, config);

        var imported = store.ImportFrom(exportPath);
        Assert.Equal("Tactical Amber", imported.Theme.PresetName);

        var badImport = Path.Combine(_tempDir, "bad.json");
        File.WriteAllText(badImport, "not json");
        Assert.ThrowsAny<Exception>(() => store.ImportFrom(badImport));
    }

    [Fact]
    public void ConfigValidator_Normalize_ClampsBoundsAndNormalizesSlices()
    {
        var config = new AppConfig
        {
            Activation = new ActivationConfig { HoverDwellMs = 9999 },
            Search = new SearchConfig
            {
                Hotkeys = ["alt+space", "Alt+Space", "Ctrl+Shift+K", "garbage"],
                FileSearchPrefix = "invalid",
                MaxResults = 99
            },
            Layout = new LayoutConfig
            {
                Mode = LayoutMode.EdgeArc,
                OuterRadiusDip = 999,
                InnerRadiusDip = 5,
                NodeSizeDip = double.NaN,
                ItemGapDip = -10,
                AngularGapDeg = 50,
                CornerRadiusDip = 100,
                StartAngleOffsetDeg = 400,
                EdgeOffsetDip = 200,
                ArcSweepDeg = 30
            },
            Theme = new ThemeConfig
            {
                BackgroundOpacity = 0.01,
                GlowIntensity = 5.0,
                BorderThicknessDip = -1.0,
                FontSizeDip = 4.0,
                BackdropDimOpacity = 0.99
            },
            RootMenu = new MenuNode
            {
                Title = "   ",
                Slices =
                [
                    new SliceItem { Id = "", ActionType = ActionType.Empty, Target = "leftover", Label = "" }
                ]
            }
        };

        var normalized = ConfigValidator.Normalize(config);

        Assert.Equal(4, normalized.SchemaVersion);
        Assert.Equal(2000, normalized.Activation.HoverDwellMs);
        Assert.Equal(new[] { "Alt+Space", "Ctrl+Shift+K" }, normalized.Search.Hotkeys);
        Assert.Equal("/", normalized.Search.FileSearchPrefix);
        Assert.Equal(15, normalized.Search.MaxResults);

        Assert.Equal(LayoutMode.CircularWheel, normalized.Layout.Mode);
        Assert.Equal(320, normalized.Layout.OuterRadiusDip);
        Assert.Equal(36, normalized.Layout.InnerRadiusDip);
        Assert.Equal(64, normalized.Layout.NodeSizeDip);
        Assert.Equal(0, normalized.Layout.ItemGapDip);
        Assert.Equal(14, normalized.Layout.AngularGapDeg);
        Assert.Equal(24, normalized.Layout.CornerRadiusDip);
        Assert.Equal(180, normalized.Layout.StartAngleOffsetDeg);
        Assert.Equal(48, normalized.Layout.EdgeOffsetDip);
        Assert.Equal(90, normalized.Layout.ArcSweepDeg);

        Assert.Equal(0.1, normalized.Theme.BackgroundOpacity);
        Assert.Equal(1.0, normalized.Theme.GlowIntensity);
        Assert.Equal(0.0, normalized.Theme.BorderThicknessDip);
        Assert.Equal(9.0, normalized.Theme.FontSizeDip);
        Assert.Equal(0.60, normalized.Theme.BackdropDimOpacity);

        Assert.Equal("Main", normalized.RootMenu.Title);
        Assert.Equal(3, normalized.RootMenu.Slices.Count);
        Assert.Equal("+ Add", normalized.RootMenu.Slices[0].Label);
        Assert.Equal(string.Empty, normalized.RootMenu.Slices[0].Target);
        Assert.False(string.IsNullOrWhiteSpace(normalized.RootMenu.Slices[0].Id));
    }

    [Theory]
    [InlineData(LayoutMode.RadialWheel)]
    [InlineData(LayoutMode.EdgeArc)]
    [InlineData(LayoutMode.EdgeBar)]
    public void ConfigValidator_MigratesLegacyLayoutModesToCircularWheel(LayoutMode legacyMode)
    {
        var config = new AppConfig
        {
            SchemaVersion = 3,
            Layout = new LayoutConfig { Mode = legacyMode }
        };

        var normalized = ConfigValidator.Normalize(config);

        Assert.Equal(4, normalized.SchemaVersion);
        Assert.Equal(LayoutMode.CircularWheel, normalized.Layout.Mode);
    }

    [Fact]
    public void ConfigValidator_NormalizesSearchPrefixAndMaxResultsBounds()
    {
        var spaceConfig = new AppConfig
        {
            Search = new SearchConfig { FileSearchPrefix = " ", MaxResults = 1 }
        };
        var normalizedSpace = ConfigValidator.Normalize(spaceConfig);
        Assert.Equal(" ", normalizedSpace.Search.FileSearchPrefix);
        Assert.Equal(4, normalizedSpace.Search.MaxResults);

        var slashConfig = new AppConfig
        {
            Search = new SearchConfig { FileSearchPrefix = "/", MaxResults = 10 }
        };
        var normalizedSlash = ConfigValidator.Normalize(slashConfig);
        Assert.Equal("/", normalizedSlash.Search.FileSearchPrefix);
        Assert.Equal(10, normalizedSlash.Search.MaxResults);
    }

    [Fact]
    public void BuiltInPresets_ContainsExactFiveV11LayoutPresets()
    {
        Assert.Equal(5, BuiltInPresets.LayoutPresets.Count);
        Assert.Equal(
            new[]
            {
                "Cyber Wheel",
                "Adaptive Cyber Poly",
                "Sharp Honeycomb & Grid",
                "Soft Glass Poly",
                "Compact Wheel"
            },
            BuiltInPresets.LayoutPresets.Select(p => p.Name).ToArray());

        Assert.Equal(LayoutMode.CircularWheel, BuiltInPresets.LayoutPresets[0].Layout.Mode);
        Assert.Equal(LayoutMode.AdaptivePolygon, BuiltInPresets.LayoutPresets[1].Layout.Mode);
        Assert.Equal(0, BuiltInPresets.LayoutPresets[2].Layout.CornerRadiusDip);
        Assert.Equal(16, BuiltInPresets.LayoutPresets[3].Layout.CornerRadiusDip);
        Assert.Equal(LayoutMode.CircularWheel, BuiltInPresets.LayoutPresets[4].Layout.Mode);
    }

    [Fact]
    public void DefaultConfigFactory_HasFourPopulatedPlusFourEmptyAndSystemSubmenu()
    {
        var config = DefaultConfigFactory.CreateDefault();

        Assert.Equal(8, config.RootMenu.Slices.Count);
        Assert.Equal(string.Empty, config.Activation.FallbackHotkey);
        Assert.Equal(4, config.RootMenu.Slices.Count(s => s.ActionType != ActionType.Empty));
        Assert.Equal(4, config.RootMenu.Slices.Count(s => s.ActionType == ActionType.Empty));

        var systemSubmenu = config.RootMenu.Slices.Single(s => s.ActionType == ActionType.Submenu);
        Assert.Equal("System", systemSubmenu.Label);
        Assert.NotNull(systemSubmenu.Children);
        Assert.Equal(5, systemSubmenu.Children!.Count);
        Assert.All(systemSubmenu.Children, c => Assert.Equal(ActionType.SystemCommand, c.ActionType));
    }
}
