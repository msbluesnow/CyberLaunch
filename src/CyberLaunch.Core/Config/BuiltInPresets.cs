namespace CyberLaunch.Core.Config;

public static class BuiltInPresets
{
    public static IReadOnlyList<LayoutPreset> LayoutPresets { get; } =
    [
        new LayoutPreset
        {
            Name = "Cyber Wheel",
            IsBuiltIn = true,
            Layout = new LayoutConfig
            {
                Mode = LayoutMode.RadialWheel,
                ItemShape = ItemShape.Sector,
                OuterRadiusDip = 188,
                InnerRadiusDip = 50,
                NodeSizeDip = 64,
                ItemGapDip = 10,
                AngularGapDeg = 4.0,
                CornerRadiusDip = 14,
                StartAngleOffsetDeg = 0,
                EdgeSide = EdgeSide.Bottom,
                EdgeAlignment = EdgeAlignment.Center,
                EdgeOffsetDip = 16,
                ArcSweepDeg = 160,
                ActivePresetName = "Cyber Wheel"
            }
        },
        new LayoutPreset
        {
            Name = "Floating Circles",
            IsBuiltIn = true,
            Layout = new LayoutConfig
            {
                Mode = LayoutMode.RadialWheel,
                ItemShape = ItemShape.Circle,
                OuterRadiusDip = 196,
                InnerRadiusDip = 52,
                NodeSizeDip = 68,
                ItemGapDip = 12,
                AngularGapDeg = 4.0,
                CornerRadiusDip = 16,
                StartAngleOffsetDeg = 0,
                EdgeSide = EdgeSide.Bottom,
                EdgeAlignment = EdgeAlignment.Center,
                EdgeOffsetDip = 16,
                ArcSweepDeg = 160,
                ActivePresetName = "Floating Circles"
            }
        },
        new LayoutPreset
        {
            Name = "Left Edge Fan",
            IsBuiltIn = true,
            Layout = new LayoutConfig
            {
                Mode = LayoutMode.EdgeArc,
                ItemShape = ItemShape.Sector,
                OuterRadiusDip = 220,
                InnerRadiusDip = 56,
                NodeSizeDip = 64,
                ItemGapDip = 10,
                AngularGapDeg = 4.0,
                CornerRadiusDip = 14,
                StartAngleOffsetDeg = 0,
                EdgeSide = EdgeSide.Left,
                EdgeAlignment = EdgeAlignment.Center,
                EdgeOffsetDip = 16,
                ArcSweepDeg = 160,
                ActivePresetName = "Left Edge Fan"
            }
        },
        new LayoutPreset
        {
            Name = "Bottom Circle Bar",
            IsBuiltIn = true,
            Layout = new LayoutConfig
            {
                Mode = LayoutMode.EdgeBar,
                ItemShape = ItemShape.Circle,
                OuterRadiusDip = 188,
                InnerRadiusDip = 48,
                NodeSizeDip = 62,
                ItemGapDip = 12,
                AngularGapDeg = 4.0,
                CornerRadiusDip = 14,
                StartAngleOffsetDeg = 0,
                EdgeSide = EdgeSide.Bottom,
                EdgeAlignment = EdgeAlignment.Center,
                EdgeOffsetDip = 18,
                ArcSweepDeg = 160,
                ActivePresetName = "Bottom Circle Bar"
            }
        },
        new LayoutPreset
        {
            Name = "Right Hex Bar",
            IsBuiltIn = true,
            Layout = new LayoutConfig
            {
                Mode = LayoutMode.EdgeBar,
                ItemShape = ItemShape.Hexagon,
                OuterRadiusDip = 188,
                InnerRadiusDip = 48,
                NodeSizeDip = 64,
                ItemGapDip = 10,
                AngularGapDeg = 4.0,
                CornerRadiusDip = 12,
                StartAngleOffsetDeg = 0,
                EdgeSide = EdgeSide.Right,
                EdgeAlignment = EdgeAlignment.Center,
                EdgeOffsetDip = 18,
                ArcSweepDeg = 160,
                ActivePresetName = "Right Hex Bar"
            }
        }
    ];

    public static IReadOnlyList<ThemePreset> ThemePresets { get; } =
    [
        new ThemePreset
        {
            Name = "Cyber Cyan",
            IsBuiltIn = true,
            Theme = new ThemeConfig
            {
                PresetName = "Cyber Cyan",
                AccentColor = "#00E5FF",
                BackgroundColor = "#E00E1420",
                HoverBackgroundColor = "#F2152438",
                TextColor = "#F1F5F9",
                BackgroundOpacity = 0.88,
                GlowIntensity = 0.65,
                BorderThicknessDip = 1.25,
                FontFamily = "Segoe UI",
                FontSizeDip = 12,
                LabelMode = LabelMode.IconAndLabel,
                BackdropDimOpacity = 0.0
            }
        },
        new ThemePreset
        {
            Name = "Neon Violet",
            IsBuiltIn = true,
            Theme = new ThemeConfig
            {
                PresetName = "Neon Violet",
                AccentColor = "#C084FC",
                BackgroundColor = "#E0130E24",
                HoverBackgroundColor = "#F2211640",
                TextColor = "#F5F3FF",
                BackgroundOpacity = 0.88,
                GlowIntensity = 0.72,
                BorderThicknessDip = 1.25,
                FontFamily = "Segoe UI",
                FontSizeDip = 12,
                LabelMode = LabelMode.IconAndLabel,
                BackdropDimOpacity = 0.0
            }
        },
        new ThemePreset
        {
            Name = "Fluent Dark",
            IsBuiltIn = true,
            Theme = new ThemeConfig
            {
                PresetName = "Fluent Dark",
                AccentColor = "#60CDFF",
                BackgroundColor = "#EB1E1E1E",
                HoverBackgroundColor = "#F52D2D30",
                TextColor = "#FFFFFF",
                BackgroundOpacity = 0.92,
                GlowIntensity = 0.25,
                BorderThicknessDip = 1.0,
                FontFamily = "Segoe UI Variable",
                FontSizeDip = 12,
                LabelMode = LabelMode.IconAndLabel,
                BackdropDimOpacity = 0.0
            }
        },
        new ThemePreset
        {
            Name = "Tactical Amber",
            IsBuiltIn = true,
            Theme = new ThemeConfig
            {
                PresetName = "Tactical Amber",
                AccentColor = "#FFB020",
                BackgroundColor = "#E6161410",
                HoverBackgroundColor = "#F2262014",
                TextColor = "#FEF3C7",
                BackgroundOpacity = 0.90,
                GlowIntensity = 0.60,
                BorderThicknessDip = 1.4,
                FontFamily = "Segoe UI",
                FontSizeDip = 12,
                LabelMode = LabelMode.IconAndLabel,
                BackdropDimOpacity = 0.0
            }
        },
        new ThemePreset
        {
            Name = "Ghost Minimal",
            IsBuiltIn = true,
            Theme = new ThemeConfig
            {
                PresetName = "Ghost Minimal",
                AccentColor = "#E2E8F0",
                BackgroundColor = "#B80B0F17",
                HoverBackgroundColor = "#D91E293B",
                TextColor = "#F8FAFC",
                BackgroundOpacity = 0.72,
                GlowIntensity = 0.15,
                BorderThicknessDip = 0.9,
                FontFamily = "Segoe UI",
                FontSizeDip = 12,
                LabelMode = LabelMode.IconAndLabel,
                BackdropDimOpacity = 0.0
            }
        }
    ];
}

public static class DefaultConfigFactory
{
    public static AppConfig CreateDefault(string? detectedBrowserTarget = null, string? detectedBrowserLabel = null)
    {
        var browserTarget = string.IsNullOrWhiteSpace(detectedBrowserTarget)
            ? "AUTO_DEFAULT_BROWSER"
            : detectedBrowserTarget;
        var browserLabel = string.IsNullOrWhiteSpace(detectedBrowserLabel)
            ? "Браузер"
            : detectedBrowserLabel;

        return new AppConfig
        {
            SchemaVersion = 2,
            Activation = new ActivationConfig(),
            Display = new DisplayConfig(),
            Layout = BuiltInPresets.LayoutPresets[0].Layout.Clone(),
            Theme = BuiltInPresets.ThemePresets[0].Theme.Clone(),
            Taskbar = new TaskbarConfig(),
            RootMenu = new MenuNode
            {
                Title = "Main",
                Slices =
                [
                    new SliceItem
                    {
                        Id = "slot-browser",
                        Label = browserLabel,
                        ActionType = ActionType.LaunchApp,
                        Target = browserTarget
                    },
                    new SliceItem
                    {
                        Id = "slot-explorer",
                        Label = "Проводник",
                        ActionType = ActionType.OpenFolder,
                        Target = "shell:MyComputerFolder"
                    },
                    new SliceItem
                    {
                        Id = "slot-terminal",
                        Label = "Терминал",
                        ActionType = ActionType.LaunchApp,
                        Target = "wt.exe"
                    },
                    new SliceItem
                    {
                        Id = "slot-system",
                        Label = "Система",
                        ActionType = ActionType.Submenu,
                        Children =
                        [
                            new SliceItem
                            {
                                Id = "sys-lock",
                                Label = "Блокировка",
                                ActionType = ActionType.SystemCommand,
                                Target = nameof(SystemCommandKind.Lock)
                            },
                            new SliceItem
                            {
                                Id = "sys-sleep",
                                Label = "Сон",
                                ActionType = ActionType.SystemCommand,
                                Target = nameof(SystemCommandKind.Sleep)
                            },
                            new SliceItem
                            {
                                Id = "sys-taskmgr",
                                Label = "Диспетчер",
                                ActionType = ActionType.SystemCommand,
                                Target = nameof(SystemCommandKind.TaskManager)
                            },
                            new SliceItem
                            {
                                Id = "sys-run",
                                Label = "Выполнить",
                                ActionType = ActionType.SystemCommand,
                                Target = nameof(SystemCommandKind.RunDialog)
                            },
                            new SliceItem
                            {
                                Id = "sys-restart-explorer",
                                Label = "Explorer ↻",
                                ActionType = ActionType.SystemCommand,
                                Target = nameof(SystemCommandKind.RestartExplorer)
                            }
                        ]
                    },
                    CreateEmptySlot("slot-empty-1"),
                    CreateEmptySlot("slot-empty-2"),
                    CreateEmptySlot("slot-empty-3"),
                    CreateEmptySlot("slot-empty-4")
                ]
            }
        };
    }

    public static SliceItem CreateEmptySlot(string? id = null) => new()
    {
        Id = id ?? Guid.NewGuid().ToString("N"),
        Label = "+ Добавить",
        ActionType = ActionType.Empty
    };
}
