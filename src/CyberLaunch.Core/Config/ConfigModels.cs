using System.Text.Json;
using System.Text.Json.Serialization;

namespace CyberLaunch.Core.Config;

public static class ConfigJsonOptions
{
    public static JsonSerializerOptions Default { get; } = CreateDefault();

    private static JsonSerializerOptions CreateDefault()
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}

public sealed class AppConfig
{
    public int SchemaVersion { get; set; } = 4;
    public string UiLanguage { get; set; } = "auto";
    public ActivationConfig Activation { get; set; } = new();
    public SearchConfig Search { get; set; } = new();
    public DisplayConfig Display { get; set; } = new();
    public LayoutConfig Layout { get; set; } = new();
    public ThemeConfig Theme { get; set; } = new();
    public TaskbarConfig Taskbar { get; set; } = new();
    public MenuNode RootMenu { get; set; } = new();
    public List<LayoutPreset> CustomLayoutPresets { get; set; } = [];
    public List<ThemePreset> CustomThemePresets { get; set; } = [];

    public AppConfig DeepClone()
    {
        var json = JsonSerializer.Serialize(this, ConfigJsonOptions.Default);
        return JsonSerializer.Deserialize<AppConfig>(json, ConfigJsonOptions.Default) ?? new AppConfig();
    }
}

public sealed class ActivationConfig
{
    public bool InterceptWinKey { get; set; } = true;
    public List<string> CustomHotkeys { get; set; } = [];

    /// <summary>
    /// Legacy v2 single hotkey field. Migrated into CustomHotkeys by ConfigValidator.Normalize.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public string FallbackHotkey { get; set; } = string.Empty;

    public MouseSideButton MouseSideButton { get; set; } = MouseSideButton.None;
    public SelectionMode SelectionMode { get; set; } = SelectionMode.HoverClick;
    public int HoverDwellMs { get; set; } = 0;
    public bool AutoStartWithWindows { get; set; } = false;
    public bool DismissOnDeactivate { get; set; } = true;
}

public sealed class SearchConfig
{
    public bool Enabled { get; set; } = true;
    public List<string> Hotkeys { get; set; } = [];
    public string FileSearchPrefix { get; set; } = "/";
    public bool UseEverythingIpc { get; set; } = true;
    public bool UseWindowsSearchFallback { get; set; } = true;
    public int MaxResults { get; set; } = 8;
    public bool SaveHistory { get; set; } = true;

    public SearchConfig Clone() => new()
    {
        Enabled = Enabled,
        Hotkeys = [.. Hotkeys],
        FileSearchPrefix = FileSearchPrefix,
        UseEverythingIpc = UseEverythingIpc,
        UseWindowsSearchFallback = UseWindowsSearchFallback,
        MaxResults = MaxResults,
        SaveHistory = SaveHistory
    };
}

public sealed class DisplayConfig
{
    private bool _disableAllAnimations;

    public MonitorMode MonitorMode { get; set; } = MonitorMode.CursorMonitor;
    public string? PinnedMonitorDevice { get; set; }
    public OverlayPlacement Placement { get; set; } = OverlayPlacement.AtCursor;
    public bool WarpCursorToCenter { get; set; } = false;

    public bool DisableAllAnimations
    {
        get => _disableAllAnimations;
        set => _disableAllAnimations = value;
    }

    /// <summary>
    /// Backward-compatible alias for v2 configs ("reducedMotion").
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ReducedMotion
    {
        get => _disableAllAnimations;
        set => _disableAllAnimations = value;
    }
}

public sealed class LayoutConfig
{
    public LayoutMode Mode { get; set; } = LayoutMode.CircularWheel;
    public ItemShape ItemShape { get; set; } = ItemShape.Sector;
    public double OuterRadiusDip { get; set; } = 190;
    public double InnerRadiusDip { get; set; } = 52;
    public double NodeSizeDip { get; set; } = 64;
    public double ItemGapDip { get; set; } = 8;
    public double AngularGapDeg { get; set; } = 4.0;
    public double CornerRadiusDip { get; set; } = 10;
    public double StartAngleOffsetDeg { get; set; } = 0;
    public EdgeSide EdgeSide { get; set; } = EdgeSide.Bottom;
    public EdgeAlignment EdgeAlignment { get; set; } = EdgeAlignment.Center;
    public double EdgeOffsetDip { get; set; } = 16;
    public double ArcSweepDeg { get; set; } = 160;
    public string ActivePresetName { get; set; } = "Cyber Wheel";

    public LayoutConfig Clone() => new()
    {
        Mode = Mode,
        ItemShape = ItemShape,
        OuterRadiusDip = OuterRadiusDip,
        InnerRadiusDip = InnerRadiusDip,
        NodeSizeDip = NodeSizeDip,
        ItemGapDip = ItemGapDip,
        AngularGapDeg = AngularGapDeg,
        CornerRadiusDip = CornerRadiusDip,
        StartAngleOffsetDeg = StartAngleOffsetDeg,
        EdgeSide = EdgeSide,
        EdgeAlignment = EdgeAlignment,
        EdgeOffsetDip = EdgeOffsetDip,
        ArcSweepDeg = ArcSweepDeg,
        ActivePresetName = ActivePresetName
    };
}

public sealed class ThemeConfig
{
    public string PresetName { get; set; } = "Cyber Cyan";
    public string AccentColor { get; set; } = "#00E5FF";
    public string BackgroundColor { get; set; } = "#E00E1420";
    public string HoverBackgroundColor { get; set; } = "#F2152438";
    public string TextColor { get; set; } = "#F1F5F9";
    public double BackgroundOpacity { get; set; } = 0.88;
    public double GlowIntensity { get; set; } = 0.65;
    public double BorderThicknessDip { get; set; } = 1.25;
    public string FontFamily { get; set; } = "Segoe UI";
    public double FontSizeDip { get; set; } = 12;
    public LabelMode LabelMode { get; set; } = LabelMode.IconAndLabel;
    public double BackdropDimOpacity { get; set; } = 0.0;
    public bool ShowDigitBadges { get; set; } = true;

    public ThemeConfig Clone() => new()
    {
        PresetName = PresetName,
        AccentColor = AccentColor,
        BackgroundColor = BackgroundColor,
        HoverBackgroundColor = HoverBackgroundColor,
        TextColor = TextColor,
        BackgroundOpacity = BackgroundOpacity,
        GlowIntensity = GlowIntensity,
        BorderThicknessDip = BorderThicknessDip,
        FontFamily = FontFamily,
        FontSizeDip = FontSizeDip,
        LabelMode = LabelMode,
        BackdropDimOpacity = BackdropDimOpacity,
        ShowDigitBadges = ShowDigitBadges
    };
}

public sealed class TaskbarConfig
{
    public bool Enabled { get; set; } = false;
    public EdgeSide Edge { get; set; } = EdgeSide.Bottom;
    public double HeightDip { get; set; } = 42;
    public bool AutoHide { get; set; } = false;
    public bool HideNativeTaskbar { get; set; } = false;
}

public sealed class MenuNode
{
    public string Title { get; set; } = "Main";
    public List<SliceItem> Slices { get; set; } = [];
}

public sealed class SliceItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = "+ Add";
    public ActionType ActionType { get; set; } = ActionType.Empty;
    public string Target { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
    public string WorkingDirectory { get; set; } = string.Empty;
    public string? IconPath { get; set; }
    public string? VectorIconKey { get; set; }
    public string? AccentOverride { get; set; }
    public List<SliceItem>? Children { get; set; }

    public SliceItem Clone() => new()
    {
        Id = Id,
        Label = Label,
        ActionType = ActionType,
        Target = Target,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        IconPath = IconPath,
        VectorIconKey = VectorIconKey,
        AccentOverride = AccentOverride,
        Children = Children?.Select(c => c.Clone()).ToList()
    };
}

public sealed class LayoutPreset
{
    public string Name { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    public LayoutConfig Layout { get; set; } = new();

    public override string ToString() => Name;
}

public sealed class ThemePreset
{
    public string Name { get; set; } = string.Empty;
    public bool IsBuiltIn { get; set; }
    public ThemeConfig Theme { get; set; } = new();

    public override string ToString() => Name;
}
