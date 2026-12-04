using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Navigation;
using CyberLaunch.Core.Platform;
using Microsoft.Win32;

namespace CyberLaunch.App.Settings;

public sealed record EnumOption<T>(T Value, string DisplayName) where T : struct, Enum
{
    public override string ToString() => DisplayName;
}

public sealed record MonitorOption(string? DeviceName, string DisplayText)
{
    public override string ToString() => DisplayText;
}

public sealed class SliceSlotItemViewModel : INotifyPropertyChanged
{
    public SliceSlotItemViewModel(int index, SliceItem item)
    {
        Index = index;
        Item = item;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Index { get; private set; }
    public SliceItem Item { get; }
    public int DisplayNumber => Index + 1;
    public string Label => string.IsNullOrWhiteSpace(Item.Label) ? "(без названия)" : Item.Label;
    public ActionType ActionType => Item.ActionType;
    public bool IsSubmenu => Item.ActionType == ActionType.Submenu;
    public bool IsEmpty => Item.ActionType == ActionType.Empty;

    public string BadgeText => Item.ActionType switch
    {
        ActionType.LaunchApp => "APP",
        ActionType.OpenFolder => "DIR",
        ActionType.OpenUrl => "URL",
        ActionType.Submenu => $"SUB ({Item.Children?.Count ?? 0})",
        ActionType.SystemCommand => "SYS",
        ActionType.SendShortcut => "KEY",
        _ => "ПУСТО"
    };

    public void Refresh(int index)
    {
        Index = index;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }
}

public enum TaskbarAppFilter
{
    All,
    Running,
    Pinned
}

public sealed class TaskbarAppCandidateViewModel
{
    public required string DeduplicationKey { get; init; }
    public required string DisplayName { get; init; }
    public required string Target { get; init; }
    public required string Arguments { get; init; }
    public required string WorkingDirectory { get; init; }
    public required ActionType ActionType { get; init; }
    public required bool IsRunning { get; set; }
    public required bool IsPinned { get; set; }
    public string Subtitle { get; set; } = string.Empty;
    public ImageSource? Icon { get; init; }
    public bool HasIcon => Icon is not null;

    public string SourceBadge => (IsRunning, IsPinned) switch
    {
        (true, true) => "ОТКР • ЗАКР",
        (true, false) => "ОТКРЫТО",
        _ => "ЗАКРЕПЛЕНО"
    };

    public string BadgeForeground => (IsRunning, IsPinned) switch
    {
        (true, true) => "#D8B4FE",
        (true, false) => "#6EE7B7",
        _ => "#67F2FF"
    };

    public string BadgeBackground => (IsRunning, IsPinned) switch
    {
        (true, true) => "#2B1D47",
        (true, false) => "#13352F",
        _ => "#172236"
    };

    public string BadgeBorder => (IsRunning, IsPinned) switch
    {
        (true, true) => "#6D28D9",
        (true, false) => "#10B981",
        _ => "#2E3F5B"
    };
}

public sealed class SettingsViewModel : INotifyPropertyChanged
{
    public const int MinSlicesPerMenu = 4;
    public const int MaxSlicesPerMenu = 12;

    private readonly IParametricLayoutEngine _layoutEngine;
    private readonly IMonitorService _monitorService;
    private readonly IConfigStore _configStore;
    private readonly ITaskbarAppsDiscoveryService? _taskbarAppsDiscovery;
    private readonly Action<AppConfig>? _onConfigChanged;
    private readonly Action? _onShowPreviewOnDesktop;
    private readonly Action<AppConfig>? _onConfigReloaded;
    private readonly MenuSession _menuSession = new();
    private readonly List<TaskbarAppCandidateViewModel> _allTaskbarApps = [];

    private AppConfig _config;
    private LayoutGeometryResult _geometry = null!;
    private int _selectedSlotIndex;
    private int _activeTabIndex;
    private string _newLayoutPresetName = string.Empty;
    private string _newThemePresetName = string.Empty;
    private string _statusMessage = "Готово к настройке";
    private LayoutPreset? _selectedLayoutPreset;
    private ThemePreset? _selectedThemePreset;
    private bool _suppressPresetAutoApply;
    private TaskbarAppFilter _selectedTaskbarFilter = TaskbarAppFilter.All;
    private string _taskbarSearchQuery = string.Empty;

    public SettingsViewModel(
        AppConfig config,
        IParametricLayoutEngine layoutEngine,
        IMonitorService monitorService,
        IConfigStore configStore,
        Func<SliceItem, ImageSource?>? iconResolver = null,
        Action<AppConfig>? onConfigChanged = null,
        Action? onShowPreviewOnDesktop = null,
        Action<AppConfig>? onConfigReloaded = null,
        ITaskbarAppsDiscoveryService? taskbarAppsDiscovery = null)
    {
        _config = ConfigValidator.Normalize(config ?? throw new ArgumentNullException(nameof(config)));
        _layoutEngine = layoutEngine ?? throw new ArgumentNullException(nameof(layoutEngine));
        _monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
        _configStore = configStore ?? throw new ArgumentNullException(nameof(configStore));
        _taskbarAppsDiscovery = taskbarAppsDiscovery;
        IconResolver = iconResolver;
        _onConfigChanged = onConfigChanged;
        _onShowPreviewOnDesktop = onShowPreviewOnDesktop;
        _onConfigReloaded = onConfigReloaded;

        _menuSession.ResetToRoot(_config.RootMenu);
        RefreshAllCollections();
        RefreshTaskbarApps(updateStatus: false);
        RecomputeGeometry(notifyCanvas: false);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event EventHandler? VisualPreviewChanged;

    public Func<SliceItem, ImageSource?>? IconResolver { get; }

    public AppConfig Config => _config;
    public MenuNode CurrentMenuNode => _menuSession.CurrentNode;
    public IReadOnlyList<string> Breadcrumbs => _menuSession.Breadcrumbs;
    public string BreadcrumbText => _menuSession.BreadcrumbText;
    public bool CanGoBack => _menuSession.CanGoBack;
    public LayoutConfig Layout => _config.Layout;
    public ThemeConfig Theme => _config.Theme;
    public LayoutGeometryResult Geometry => _geometry;

    public ObservableCollection<SliceSlotItemViewModel> Slices { get; } = [];
    public ObservableCollection<LayoutPreset> LayoutPresets { get; } = [];
    public ObservableCollection<ThemePreset> ThemePresets { get; } = [];
    public ObservableCollection<ThemePreset> BuiltInThemePresets { get; } = [];
    public ObservableCollection<MonitorOption> AvailableMonitors { get; } = [];
    public ObservableCollection<TaskbarAppCandidateViewModel> FilteredTaskbarApps { get; } = [];

    public TaskbarAppFilter SelectedTaskbarFilter
    {
        get => _selectedTaskbarFilter;
        set
        {
            if (_selectedTaskbarFilter != value)
            {
                _selectedTaskbarFilter = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsTaskbarFilterAll));
                OnPropertyChanged(nameof(IsTaskbarFilterRunning));
                OnPropertyChanged(nameof(IsTaskbarFilterPinned));
                ApplyTaskbarAppsFilter();
            }
        }
    }

    public bool IsTaskbarFilterAll => _selectedTaskbarFilter == TaskbarAppFilter.All;
    public bool IsTaskbarFilterRunning => _selectedTaskbarFilter == TaskbarAppFilter.Running;
    public bool IsTaskbarFilterPinned => _selectedTaskbarFilter == TaskbarAppFilter.Pinned;

    public string TaskbarSearchQuery
    {
        get => _taskbarSearchQuery;
        set
        {
            var next = value ?? string.Empty;
            if (!string.Equals(_taskbarSearchQuery, next, StringComparison.Ordinal))
            {
                _taskbarSearchQuery = next;
                OnPropertyChanged();
                ApplyTaskbarAppsFilter();
            }
        }
    }

    public int TaskbarAllCount => _allTaskbarApps.Count;
    public int TaskbarRunningCount => _allTaskbarApps.Count(a => a.IsRunning);
    public int TaskbarPinnedCount => _allTaskbarApps.Count(a => a.IsPinned);
    public string TaskbarFilterAllLabel => $"Все ({TaskbarAllCount})";
    public string TaskbarFilterRunningLabel => $"Открытые ({TaskbarRunningCount})";
    public string TaskbarFilterPinnedLabel => $"Закреплённые ({TaskbarPinnedCount})";
    public bool HasFilteredTaskbarApps => FilteredTaskbarApps.Count > 0;
    public string TaskbarEmptyMessage => string.IsNullOrWhiteSpace(_taskbarSearchQuery)
        ? "Приложения на панели задач не найдены — нажмите «↻ Обновить»."
        : $"По запросу «{_taskbarSearchQuery}» ничего не найдено.";

    public IReadOnlyList<EnumOption<ActionType>> ActionTypeOptions { get; } =
    [
        new(ActionType.LaunchApp, "Запуск приложения"),
        new(ActionType.OpenFolder, "Открыть папку"),
        new(ActionType.OpenUrl, "Открыть ссылку (URL)"),
        new(ActionType.Submenu, "Вложенное подменю"),
        new(ActionType.SystemCommand, "Системная команда"),
        new(ActionType.SendShortcut, "Клавишное сочетание"),
        new(ActionType.Empty, "Пустой слот (+ Добавить)")
    ];

    public IReadOnlyList<EnumOption<SystemCommandKind>> SystemCommandOptions { get; } =
    [
        new(SystemCommandKind.Lock, "Блокировка экрана"),
        new(SystemCommandKind.Sleep, "Спящий режим"),
        new(SystemCommandKind.TaskManager, "Диспетчер задач"),
        new(SystemCommandKind.OpenWindowsSettings, "Параметры Windows"),
        new(SystemCommandKind.RunDialog, "Диалог «Выполнить»"),
        new(SystemCommandKind.RestartExplorer, "Перезапуск Explorer")
    ];

    public IReadOnlyList<EnumOption<LayoutMode>> LayoutModeOptions { get; } =
    [
        new(LayoutMode.RadialWheel, "Радиальное колесо (RadialWheel)"),
        new(LayoutMode.EdgeArc, "Краевая дуга (EdgeArc)"),
        new(LayoutMode.EdgeBar, "Краевая полоса (EdgeBar)")
    ];

    public IReadOnlyList<EnumOption<ItemShape>> ItemShapeOptions { get; } =
    [
        new(ItemShape.Sector, "Сектор (Sector)"),
        new(ItemShape.Circle, "Круг (Circle)"),
        new(ItemShape.RoundedSquare, "Скруглённый квадрат"),
        new(ItemShape.Hexagon, "Шестиугольник (Hexagon)"),
        new(ItemShape.Pill, "Капсула (Pill)")
    ];

    public IReadOnlyList<EnumOption<EdgeSide>> EdgeSideOptions { get; } =
    [
        new(EdgeSide.Bottom, "Нижний край (Bottom)"),
        new(EdgeSide.Left, "Левый край (Left)"),
        new(EdgeSide.Right, "Правый край (Right)"),
        new(EdgeSide.Top, "Верхний край (Top)")
    ];

    public IReadOnlyList<EnumOption<EdgeAlignment>> EdgeAlignmentOptions { get; } =
    [
        new(EdgeAlignment.Center, "По центру"),
        new(EdgeAlignment.Start, "В начале"),
        new(EdgeAlignment.End, "В конце"),
        new(EdgeAlignment.FollowCursor, "Следовать за курсором")
    ];

    public IReadOnlyList<EnumOption<LabelMode>> LabelModeOptions { get; } =
    [
        new(LabelMode.IconAndLabel, "Иконка и подпись"),
        new(LabelMode.IconOnly, "Только иконка"),
        new(LabelMode.HoverOnly, "Подпись при наведении")
    ];

    public IReadOnlyList<EnumOption<MouseSideButton>> MouseSideButtonOptions { get; } =
    [
        new(MouseSideButton.None, "Отключено"),
        new(MouseSideButton.XButton1, "Боковая кнопка 4 (Назад)"),
        new(MouseSideButton.XButton2, "Боковая кнопка 5 (Вперёд)")
    ];

    public IReadOnlyList<EnumOption<SelectionMode>> SelectionModeOptions { get; } =
    [
        new(SelectionMode.HoverClick, "Наведение + клик (HoverClick)"),
        new(SelectionMode.FlickRelease, "Рывок и отпускание (FlickRelease)"),
        new(SelectionMode.HoverDwell, "Удержание курсора (HoverDwell)")
    ];

    public IReadOnlyList<EnumOption<MonitorMode>> MonitorModeOptions { get; } =
    [
        new(MonitorMode.CursorMonitor, "Монитор под курсором"),
        new(MonitorMode.PinnedMonitor, "Закреплённый монитор"),
        new(MonitorMode.AllMonitors, "Все мониторы одновременно")
    ];

    public IReadOnlyList<EnumOption<OverlayPlacement>> PlacementOptions { get; } =
    [
        new(OverlayPlacement.AtCursor, "Открывать под курсором"),
        new(OverlayPlacement.CenteredOnMonitor, "По центру монитора")
    ];

    public IReadOnlyList<string> FontFamilyOptions { get; } =
    [
        "Segoe UI",
        "Segoe UI Variable",
        "Bahnschrift",
        "Consolas",
        "Cascadia Code",
        "Calibri"
    ];

    public IReadOnlyList<string> AccentSwatches { get; } =
    [
        "#00E5FF",
        "#C084FC",
        "#60CDFF",
        "#FFB020",
        "#10B981",
        "#F43F5E",
        "#E2E8F0"
    ];

    public IReadOnlyList<string> BackgroundSwatches { get; } =
    [
        "#E00E1420",
        "#E0130E24",
        "#EB1E1E1E",
        "#E6161410",
        "#B80B0F17"
    ];

    public IReadOnlyList<string> HoverBackgroundSwatches { get; } =
    [
        "#F2152438",
        "#F2211640",
        "#F52D2D30",
        "#F2262014",
        "#D91E293B"
    ];

    public IReadOnlyList<string> TextSwatches { get; } =
    [
        "#F1F5F9",
        "#F5F3FF",
        "#FFFFFF",
        "#FEF3C7",
        "#CBD5E1"
    ];

    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            if (_activeTabIndex != value)
            {
                _activeTabIndex = value;
                OnPropertyChanged();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (_statusMessage != value)
            {
                _statusMessage = value;
                OnPropertyChanged();
            }
        }
    }

    public int SelectedSlotIndex
    {
        get => _selectedSlotIndex;
        set
        {
            var slices = _menuSession.CurrentSlices;
            var normalized = slices.Count == 0 ? -1 : Math.Clamp(value, 0, slices.Count - 1);
            if (_selectedSlotIndex != normalized)
            {
                _selectedSlotIndex = normalized;
                NotifySlotSelectionChanged();
                VisualPreviewChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public SliceItem? SelectedSlot =>
        _selectedSlotIndex >= 0 && _selectedSlotIndex < _menuSession.CurrentSlices.Count
            ? _menuSession.CurrentSlices[_selectedSlotIndex]
            : null;

    public bool HasSelectedSlot => SelectedSlot is not null;
    public bool CanAddSlot => _menuSession.CurrentNode.Slices.Count < MaxSlicesPerMenu;
    public bool CanRemoveSlot => HasSelectedSlot && _menuSession.CurrentNode.Slices.Count > MinSlicesPerMenu;
    public bool CanMoveSlotUp => _selectedSlotIndex > 0;
    public bool CanMoveSlotDown => _selectedSlotIndex >= 0 && _selectedSlotIndex < _menuSession.CurrentNode.Slices.Count - 1;
    public bool IsSubmenuSelected => SelectedSlot?.ActionType == ActionType.Submenu;
    public bool IsSystemCommandSelected => SelectedSlot?.ActionType == ActionType.SystemCommand;
    public bool IsEmptySlotSelected => SelectedSlot is null || SelectedSlot.ActionType == ActionType.Empty;
    public bool ShowTargetFields => SelectedSlot is not null && SelectedSlot.ActionType is not ActionType.Empty and not ActionType.Submenu and not ActionType.SystemCommand;
    public bool ShowBrowseTargetButtons => SelectedSlot is not null && SelectedSlot.ActionType is ActionType.LaunchApp or ActionType.OpenFolder;
    public bool ShowLaunchArgsFields => SelectedSlot is not null && SelectedSlot.ActionType == ActionType.LaunchApp;

    public string SelectedSlotLabel
    {
        get => SelectedSlot?.Label ?? string.Empty;
        set
        {
            if (SelectedSlot is null || SelectedSlot.Label == value)
            {
                return;
            }

            SelectedSlot.Label = value;
            RefreshSlotRow(_selectedSlotIndex);
            OnPropertyChanged();
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    public ActionType SelectedSlotActionType
    {
        get => SelectedSlot?.ActionType ?? ActionType.Empty;
        set
        {
            if (SelectedSlot is null || SelectedSlot.ActionType == value)
            {
                return;
            }

            ApplyActionTypeChange(SelectedSlot, value);
            RefreshSlotRow(_selectedSlotIndex);
            NotifySelectedSlotFields();
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    public string SelectedSlotTarget
    {
        get => SelectedSlot?.Target ?? string.Empty;
        set
        {
            if (SelectedSlot is null || SelectedSlot.Target == value)
            {
                return;
            }

            SelectedSlot.Target = value;
            RefreshSlotRow(_selectedSlotIndex);
            OnPropertyChanged();
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    public string SelectedSlotArguments
    {
        get => SelectedSlot?.Arguments ?? string.Empty;
        set
        {
            if (SelectedSlot is null || SelectedSlot.Arguments == value)
            {
                return;
            }

            SelectedSlot.Arguments = value;
            OnPropertyChanged();
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    public string SelectedSlotWorkingDirectory
    {
        get => SelectedSlot?.WorkingDirectory ?? string.Empty;
        set
        {
            if (SelectedSlot is null || SelectedSlot.WorkingDirectory == value)
            {
                return;
            }

            SelectedSlot.WorkingDirectory = value;
            OnPropertyChanged();
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    public string? SelectedSlotIconPath
    {
        get => SelectedSlot?.IconPath;
        set
        {
            if (SelectedSlot is null || SelectedSlot.IconPath == value)
            {
                return;
            }

            SelectedSlot.IconPath = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            OnPropertyChanged();
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    public SystemCommandKind SelectedSystemCommandKind
    {
        get => SelectedSlot is not null && Enum.TryParse<SystemCommandKind>(SelectedSlot.Target, true, out var parsed)
            ? parsed
            : SystemCommandKind.Lock;
        set
        {
            if (SelectedSlot is null)
            {
                return;
            }

            var target = value.ToString();
            if (SelectedSlot.Target == target)
            {
                return;
            }

            SelectedSlot.Target = target;
            if (string.IsNullOrWhiteSpace(SelectedSlot.Label) || SelectedSlot.Label == "+ Добавить")
            {
                SelectedSlot.Label = GetDefaultSystemCommandLabel(value);
            }

            RefreshSlotRow(_selectedSlotIndex);
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedSlotTarget));
            OnPropertyChanged(nameof(SelectedSlotLabel));
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    // --- Tab 2: Layout properties ---

    public LayoutMode LayoutMode
    {
        get => _config.Layout.Mode;
        set
        {
            if (_config.Layout.Mode != value)
            {
                _config.Layout.Mode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsEdgeLayout));
                OnPropertyChanged(nameof(IsEdgeArc));
                OnPropertyChanged(nameof(IsRadialOrArc));
                CommitConfigEdit(recomputeLayout: true);
            }
        }
    }

    public ItemShape ItemShape
    {
        get => _config.Layout.ItemShape;
        set
        {
            if (_config.Layout.ItemShape != value)
            {
                _config.Layout.ItemShape = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsSectorShape));
                OnPropertyChanged(nameof(IsRoundedSquareShape));
                CommitConfigEdit(recomputeLayout: true);
            }
        }
    }

    public bool IsEdgeLayout => _config.Layout.Mode != LayoutMode.RadialWheel;
    public bool IsEdgeArc => _config.Layout.Mode == LayoutMode.EdgeArc;
    public bool IsRadialOrArc => _config.Layout.Mode != LayoutMode.EdgeBar;
    public bool IsSectorShape => _config.Layout.ItemShape == ItemShape.Sector;
    public bool IsRoundedSquareShape => _config.Layout.ItemShape == ItemShape.RoundedSquare || _config.Layout.Mode == LayoutMode.EdgeBar;

    public double OuterRadiusDip
    {
        get => _config.Layout.OuterRadiusDip;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 120, 320);
            if (Math.Abs(_config.Layout.OuterRadiusDip - clamped) > 0.01)
            {
                _config.Layout.OuterRadiusDip = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
                OnPropertyChanged(nameof(InnerRadiusDip));
            }
        }
    }

    public double InnerRadiusDip
    {
        get => _config.Layout.InnerRadiusDip;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 28, 96);
            if (Math.Abs(_config.Layout.InnerRadiusDip - clamped) > 0.01)
            {
                _config.Layout.InnerRadiusDip = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public double NodeSizeDip
    {
        get => _config.Layout.NodeSizeDip;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 40, 104);
            if (Math.Abs(_config.Layout.NodeSizeDip - clamped) > 0.01)
            {
                _config.Layout.NodeSizeDip = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public double ItemGapDip
    {
        get => _config.Layout.ItemGapDip;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 0, 32);
            if (Math.Abs(_config.Layout.ItemGapDip - clamped) > 0.01)
            {
                _config.Layout.ItemGapDip = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public double AngularGapDeg
    {
        get => _config.Layout.AngularGapDeg;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 0, 14);
            if (Math.Abs(_config.Layout.AngularGapDeg - clamped) > 0.01)
            {
                _config.Layout.AngularGapDeg = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public double CornerRadiusDip
    {
        get => _config.Layout.CornerRadiusDip;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 0, 32);
            if (Math.Abs(_config.Layout.CornerRadiusDip - clamped) > 0.01)
            {
                _config.Layout.CornerRadiusDip = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public double StartAngleOffsetDeg
    {
        get => _config.Layout.StartAngleOffsetDeg;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), -180, 180);
            if (Math.Abs(_config.Layout.StartAngleOffsetDeg - clamped) > 0.01)
            {
                _config.Layout.StartAngleOffsetDeg = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public EdgeSide EdgeSide
    {
        get => _config.Layout.EdgeSide;
        set
        {
            if (_config.Layout.EdgeSide != value)
            {
                _config.Layout.EdgeSide = value;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public EdgeAlignment EdgeAlignment
    {
        get => _config.Layout.EdgeAlignment;
        set
        {
            if (_config.Layout.EdgeAlignment != value)
            {
                _config.Layout.EdgeAlignment = value;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public double EdgeOffsetDip
    {
        get => _config.Layout.EdgeOffsetDip;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 0, 48);
            if (Math.Abs(_config.Layout.EdgeOffsetDip - clamped) > 0.01)
            {
                _config.Layout.EdgeOffsetDip = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public double ArcSweepDeg
    {
        get => _config.Layout.ArcSweepDeg;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 90, 200);
            if (Math.Abs(_config.Layout.ArcSweepDeg - clamped) > 0.01)
            {
                _config.Layout.ArcSweepDeg = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public LayoutPreset? SelectedLayoutPreset
    {
        get => _selectedLayoutPreset;
        set
        {
            if (!ReferenceEquals(_selectedLayoutPreset, value))
            {
                _selectedLayoutPreset = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanDeleteSelectedLayoutPreset));
                if (!_suppressPresetAutoApply && value is not null)
                {
                    ApplyLayoutPreset(value);
                }
            }
        }
    }

    public bool CanDeleteSelectedLayoutPreset => _selectedLayoutPreset is { IsBuiltIn: false };

    public string NewLayoutPresetName
    {
        get => _newLayoutPresetName;
        set
        {
            if (_newLayoutPresetName != value)
            {
                _newLayoutPresetName = value;
                OnPropertyChanged();
            }
        }
    }

    // --- Tab 3: Style & Effects properties ---

    public ThemePreset? SelectedThemePreset
    {
        get => _selectedThemePreset;
        set
        {
            if (!ReferenceEquals(_selectedThemePreset, value))
            {
                _selectedThemePreset = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanDeleteSelectedThemePreset));
                if (!_suppressPresetAutoApply && value is not null)
                {
                    ApplyThemePreset(value);
                }
            }
        }
    }

    public bool CanDeleteSelectedThemePreset => _selectedThemePreset is { IsBuiltIn: false };

    public string NewThemePresetName
    {
        get => _newThemePresetName;
        set
        {
            if (_newThemePresetName != value)
            {
                _newThemePresetName = value;
                OnPropertyChanged();
            }
        }
    }

    public string AccentColor
    {
        get => _config.Theme.AccentColor;
        set
        {
            if (_config.Theme.AccentColor != value)
            {
                _config.Theme.AccentColor = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public string BackgroundColor
    {
        get => _config.Theme.BackgroundColor;
        set
        {
            if (_config.Theme.BackgroundColor != value)
            {
                _config.Theme.BackgroundColor = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public string HoverBackgroundColor
    {
        get => _config.Theme.HoverBackgroundColor;
        set
        {
            if (_config.Theme.HoverBackgroundColor != value)
            {
                _config.Theme.HoverBackgroundColor = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public string TextColor
    {
        get => _config.Theme.TextColor;
        set
        {
            if (_config.Theme.TextColor != value)
            {
                _config.Theme.TextColor = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public double BackgroundOpacity
    {
        get => _config.Theme.BackgroundOpacity;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 2), 0.10, 1.0);
            if (Math.Abs(_config.Theme.BackgroundOpacity - clamped) > 0.005)
            {
                _config.Theme.BackgroundOpacity = clamped;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public double GlowIntensity
    {
        get => _config.Theme.GlowIntensity;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 2), 0.0, 1.0);
            if (Math.Abs(_config.Theme.GlowIntensity - clamped) > 0.005)
            {
                _config.Theme.GlowIntensity = clamped;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public double BorderThicknessDip
    {
        get => _config.Theme.BorderThicknessDip;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 2), 0.0, 6.0);
            if (Math.Abs(_config.Theme.BorderThicknessDip - clamped) > 0.005)
            {
                _config.Theme.BorderThicknessDip = clamped;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public string FontFamily
    {
        get => _config.Theme.FontFamily;
        set
        {
            var sanitized = string.IsNullOrWhiteSpace(value) ? "Segoe UI" : value.Trim();
            if (_config.Theme.FontFamily != sanitized)
            {
                _config.Theme.FontFamily = sanitized;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public double FontSizeDip
    {
        get => _config.Theme.FontSizeDip;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 9.0, 22.0);
            if (Math.Abs(_config.Theme.FontSizeDip - clamped) > 0.05)
            {
                _config.Theme.FontSizeDip = clamped;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public LabelMode LabelMode
    {
        get => _config.Theme.LabelMode;
        set
        {
            if (_config.Theme.LabelMode != value)
            {
                _config.Theme.LabelMode = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public double BackdropDimOpacity => _config.Theme.BackdropDimOpacity;

    public double BackdropDimPercent
    {
        get => Math.Round(_config.Theme.BackdropDimOpacity * 100.0, 0);
        set
        {
            var normalized = Math.Clamp(Math.Round(value, 0) / 100.0, 0.0, 0.60);
            if (Math.Abs(_config.Theme.BackdropDimOpacity - normalized) > 0.001)
            {
                _config.Theme.BackdropDimOpacity = normalized;
                OnPropertyChanged();
                OnPropertyChanged(nameof(BackdropDimOpacity));
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public bool ReducedMotion
    {
        get => _config.Display.ReducedMotion;
        set
        {
            if (_config.Display.ReducedMotion != value)
            {
                _config.Display.ReducedMotion = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    // --- Tab 4: Triggers & System properties ---

    public bool InterceptWinKey
    {
        get => _config.Activation.InterceptWinKey;
        set
        {
            if (_config.Activation.InterceptWinKey != value)
            {
                _config.Activation.InterceptWinKey = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public string FallbackHotkey
    {
        get => _config.Activation.FallbackHotkey;
        set
        {
            if (_config.Activation.FallbackHotkey != value)
            {
                _config.Activation.FallbackHotkey = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsFallbackHotkeyValid));
                OnPropertyChanged(nameof(FallbackHotkeyStatus));
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public bool IsFallbackHotkeyValid =>
        string.IsNullOrWhiteSpace(_config.Activation.FallbackHotkey) ||
        HotkeyParser.TryParse(_config.Activation.FallbackHotkey, out _);

    public string FallbackHotkeyStatus =>
        string.IsNullOrWhiteSpace(_config.Activation.FallbackHotkey)
            ? "Резервный хоткей отключён"
            : HotkeyParser.TryParse(_config.Activation.FallbackHotkey, out var desc)
                ? $"Распознан: {desc.CanonicalText}"
                : "Неверный формат (пример: Alt+Space, Alt+Q, Ctrl+Shift+F1)";

    public MouseSideButton MouseSideButton
    {
        get => _config.Activation.MouseSideButton;
        set
        {
            if (_config.Activation.MouseSideButton != value)
            {
                _config.Activation.MouseSideButton = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public SelectionMode SelectionMode
    {
        get => _config.Activation.SelectionMode;
        set
        {
            if (_config.Activation.SelectionMode != value)
            {
                _config.Activation.SelectionMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsHoverDwellMode));
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public bool IsHoverDwellMode => _config.Activation.SelectionMode == SelectionMode.HoverDwell;

    public int HoverDwellMs
    {
        get => _config.Activation.HoverDwellMs;
        set
        {
            var clamped = Math.Clamp(value, 0, 2000);
            if (_config.Activation.HoverDwellMs != clamped)
            {
                _config.Activation.HoverDwellMs = clamped;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public bool DismissOnDeactivate
    {
        get => _config.Activation.DismissOnDeactivate;
        set
        {
            if (_config.Activation.DismissOnDeactivate != value)
            {
                _config.Activation.DismissOnDeactivate = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public MonitorMode MonitorMode
    {
        get => _config.Display.MonitorMode;
        set
        {
            if (_config.Display.MonitorMode != value)
            {
                _config.Display.MonitorMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsPinnedMonitorMode));
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public bool IsPinnedMonitorMode => _config.Display.MonitorMode == MonitorMode.PinnedMonitor;

    public string? PinnedMonitorDevice
    {
        get => _config.Display.PinnedMonitorDevice;
        set
        {
            if (_config.Display.PinnedMonitorDevice != value)
            {
                _config.Display.PinnedMonitorDevice = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public OverlayPlacement Placement
    {
        get => _config.Display.Placement;
        set
        {
            if (_config.Display.Placement != value)
            {
                _config.Display.Placement = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public bool WarpCursorToCenter
    {
        get => _config.Display.WarpCursorToCenter;
        set
        {
            if (_config.Display.WarpCursorToCenter != value)
            {
                _config.Display.WarpCursorToCenter = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public bool AutoStartWithWindows
    {
        get => _config.Activation.AutoStartWithWindows;
        set
        {
            if (_config.Activation.AutoStartWithWindows != value)
            {
                _config.Activation.AutoStartWithWindows = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public string ConfigDirectoryPath => _configStore.ConfigDirectory;

    // --- Navigation & Live Overlay Focus ---

    public void FocusSlot(IReadOnlyList<int>? menuPath, int slotIndex)
    {
        if (!_menuSession.NavigateByPath(_config.RootMenu, menuPath))
        {
            _menuSession.ResetToRoot(_config.RootMenu);
        }

        RebuildSliceRows();
        SelectedSlotIndex = slotIndex >= 0 && slotIndex < Slices.Count ? slotIndex : 0;
        ActiveTabIndex = 0;

        OnPropertyChanged(nameof(CurrentMenuNode));
        OnPropertyChanged(nameof(Breadcrumbs));
        OnPropertyChanged(nameof(BreadcrumbText));
        OnPropertyChanged(nameof(CanGoBack));
        RecomputeGeometry(notifyCanvas: true);
    }

    public void ShowPreviewOnDesktop() => _onShowPreviewOnDesktop?.Invoke();

    public bool DrillIntoSlot(int index)
    {
        var slices = _menuSession.CurrentSlices;
        if (index < 0 || index >= slices.Count || slices[index].ActionType != ActionType.Submenu)
        {
            return false;
        }

        var result = _menuSession.SelectIndex(index);
        if (result.Outcome != SelectionOutcome.NavigatedIntoSubmenu)
        {
            return false;
        }

        if (_menuSession.CurrentNode.Slices.Count == 0)
        {
            for (var i = 0; i < MinSlicesPerMenu; i++)
            {
                _menuSession.CurrentNode.Slices.Add(DefaultConfigFactory.CreateEmptySlot());
            }
            CommitConfigEdit(recomputeLayout: false);
        }

        RebuildSliceRows();
        _selectedSlotIndex = Slices.Count > 0 ? 0 : -1;
        OnPropertyChanged(nameof(CurrentMenuNode));
        OnPropertyChanged(nameof(Breadcrumbs));
        OnPropertyChanged(nameof(BreadcrumbText));
        OnPropertyChanged(nameof(CanGoBack));
        NotifySlotSelectionChanged();
        RecomputeGeometry(notifyCanvas: true);
        return true;
    }

    public bool DrillIntoSelectedSlot() => DrillIntoSlot(_selectedSlotIndex);

    public bool GoBack()
    {
        if (!_menuSession.GoBack())
        {
            return false;
        }

        RebuildSliceRows();
        _selectedSlotIndex = Slices.Count > 0 ? 0 : -1;
        OnPropertyChanged(nameof(CurrentMenuNode));
        OnPropertyChanged(nameof(Breadcrumbs));
        OnPropertyChanged(nameof(BreadcrumbText));
        OnPropertyChanged(nameof(CanGoBack));
        NotifySlotSelectionChanged();
        RecomputeGeometry(notifyCanvas: true);
        return true;
    }

    // --- Slot Operations ---

    public bool AddSlot()
    {
        var slices = _menuSession.CurrentNode.Slices;
        if (slices.Count >= MaxSlicesPerMenu)
        {
            return false;
        }

        slices.Add(DefaultConfigFactory.CreateEmptySlot());
        RebuildSliceRows();
        _selectedSlotIndex = slices.Count - 1;
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: true);
        StatusMessage = $"Добавлен слот #{_selectedSlotIndex + 1}";
        return true;
    }

    public bool RemoveSelectedSlot()
    {
        var slices = _menuSession.CurrentNode.Slices;
        if (slices.Count <= MinSlicesPerMenu || _selectedSlotIndex < 0 || _selectedSlotIndex >= slices.Count)
        {
            return false;
        }

        var removedIndex = _selectedSlotIndex;
        slices.RemoveAt(removedIndex);
        RebuildSliceRows();
        _selectedSlotIndex = Math.Clamp(removedIndex, 0, slices.Count - 1);
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: true);
        StatusMessage = $"Удалён слот #{removedIndex + 1}";
        return true;
    }

    public bool MoveSelectedSlotUp() => MoveSelectedSlot(-1);

    public bool MoveSelectedSlotDown() => MoveSelectedSlot(1);

    private bool MoveSelectedSlot(int delta)
    {
        var slices = _menuSession.CurrentNode.Slices;
        var targetIndex = _selectedSlotIndex + delta;
        if (_selectedSlotIndex < 0 || _selectedSlotIndex >= slices.Count || targetIndex < 0 || targetIndex >= slices.Count)
        {
            return false;
        }

        (slices[_selectedSlotIndex], slices[targetIndex]) = (slices[targetIndex], slices[_selectedSlotIndex]);
        RebuildSliceRows();
        _selectedSlotIndex = targetIndex;
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: true);
        return true;
    }

    public void ConvertSelectedToSubmenu()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        SelectedSlotActionType = ActionType.Submenu;
        StatusMessage = $"Слот «{SelectedSlot.Label}» преобразован в подменю";
    }

    public void ClearSelectedToEmpty()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        SelectedSlotActionType = ActionType.Empty;
        StatusMessage = $"Слот #{_selectedSlotIndex + 1} очищен";
    }

    public void BrowseTargetFile()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Выберите приложение, ярлык или скрипт",
            Filter = "Приложения и ярлыки (*.exe;*.lnk;*.bat;*.cmd;*.url)|*.exe;*.lnk;*.bat;*.cmd;*.url|Все файлы (*.*)|*.*",
            CheckFileExists = true,
            DereferenceLinks = false
        };

        if (dialog.ShowDialog() == true)
        {
            ConfigureSliceFromPath(SelectedSlot, dialog.FileName);
            RefreshSlotRow(_selectedSlotIndex);
            NotifySelectedSlotFields();
            CommitConfigEdit(recomputeLayout: false);
            StatusMessage = $"Назначен файл: {SelectedSlot.Label}";
        }
    }

    public void BrowseTargetFolder()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Выберите папку для открытия"
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            ConfigureSliceFromPath(SelectedSlot, dialog.FolderName);
            RefreshSlotRow(_selectedSlotIndex);
            NotifySelectedSlotFields();
            CommitConfigEdit(recomputeLayout: false);
            StatusMessage = $"Назначена папка: {SelectedSlot.Label}";
        }
    }

    public void BrowseIconFile()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Выберите пользовательскую иконку",
            Filter = "Иконки и изображения (*.png;*.ico)|*.png;*.ico|Все файлы (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true)
        {
            SelectedSlotIconPath = dialog.FileName;
            StatusMessage = "Пользовательская иконка обновлена";
        }
    }

    public void ClearCustomIcon()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        SelectedSlotIconPath = null;
        StatusMessage = "Пользовательская иконка сброшена";
    }

    // --- Taskbar Apps Picker (Running + Pinned) ---

    public void SetTaskbarFilter(TaskbarAppFilter filter) => SelectedTaskbarFilter = filter;

    public void RefreshTaskbarApps(bool updateStatus = true)
    {
        _allTaskbarApps.Clear();

        if (_taskbarAppsDiscovery is not null)
        {
            var discovered = _taskbarAppsDiscovery.GetTaskbarApps();
            var merged = new Dictionary<string, TaskbarAppCandidateViewModel>(StringComparer.OrdinalIgnoreCase);

            foreach (var app in discovered)
            {
                var key = TaskbandFavoritesParser.BuildDeduplicationKey(app.ActionType, app.Target, app.Arguments);
                if (merged.TryGetValue(key, out var existing))
                {
                    if (app.Source == TaskbarAppSource.Running)
                    {
                        existing.IsRunning = true;
                        if (!string.IsNullOrWhiteSpace(app.Subtitle))
                        {
                            existing.Subtitle = app.Subtitle;
                        }
                    }
                    else
                    {
                        existing.IsPinned = true;
                    }
                }
                else
                {
                    var probeSlice = new SliceItem
                    {
                        ActionType = app.ActionType,
                        Target = app.IconTarget ?? app.Target,
                        Label = app.DisplayName
                    };
                    var candidate = new TaskbarAppCandidateViewModel
                    {
                        DeduplicationKey = key,
                        DisplayName = app.DisplayName,
                        Target = app.Target,
                        Arguments = app.Arguments,
                        WorkingDirectory = app.WorkingDirectory,
                        ActionType = app.ActionType,
                        IsRunning = app.Source == TaskbarAppSource.Running,
                        IsPinned = app.Source == TaskbarAppSource.Pinned,
                        Subtitle = app.Subtitle ?? (app.Source == TaskbarAppSource.Pinned ? "Закреплено на панели задач" : string.Empty),
                        Icon = IconResolver?.Invoke(probeSlice)
                    };
                    merged[key] = candidate;
                    _allTaskbarApps.Add(candidate);
                }
            }
        }

        ApplyTaskbarAppsFilter();
        OnPropertyChanged(nameof(TaskbarAllCount));
        OnPropertyChanged(nameof(TaskbarRunningCount));
        OnPropertyChanged(nameof(TaskbarPinnedCount));
        OnPropertyChanged(nameof(TaskbarFilterAllLabel));
        OnPropertyChanged(nameof(TaskbarFilterRunningLabel));
        OnPropertyChanged(nameof(TaskbarFilterPinnedLabel));

        if (updateStatus)
        {
            StatusMessage = $"Панель задач обновлена: открытых {TaskbarRunningCount}, закреплённых {TaskbarPinnedCount}";
        }
    }

    public void AssignTaskbarAppToSelectedSlot(TaskbarAppCandidateViewModel? candidate)
    {
        if (candidate is null || SelectedSlot is null)
        {
            return;
        }

        ApplyTaskbarCandidateToSlice(SelectedSlot, candidate);
        RefreshSlotRow(_selectedSlotIndex);
        NotifySelectedSlotFields();
        CommitConfigEdit(recomputeLayout: false);
        StatusMessage = $"В слот #{_selectedSlotIndex + 1} назначено: {candidate.DisplayName}";
    }

    public bool AddTaskbarAppToNextSlot(TaskbarAppCandidateViewModel? candidate)
    {
        if (candidate is null)
        {
            return false;
        }

        var slices = _menuSession.CurrentNode.Slices;
        var targetIndex = -1;

        if (_selectedSlotIndex >= 0 && _selectedSlotIndex < slices.Count && slices[_selectedSlotIndex].ActionType == ActionType.Empty)
        {
            targetIndex = _selectedSlotIndex;
        }
        else
        {
            for (var i = 0; i < slices.Count; i++)
            {
                if (slices[i].ActionType == ActionType.Empty)
                {
                    targetIndex = i;
                    break;
                }
            }
        }

        var addedNewSlot = false;
        if (targetIndex < 0)
        {
            if (slices.Count >= MaxSlicesPerMenu)
            {
                StatusMessage = $"Достигнут максимум слотов ({MaxSlicesPerMenu}) — выберите слот и нажмите «В слот»";
                return false;
            }

            slices.Add(DefaultConfigFactory.CreateEmptySlot());
            targetIndex = slices.Count - 1;
            addedNewSlot = true;
        }

        ApplyTaskbarCandidateToSlice(slices[targetIndex], candidate);
        RebuildSliceRows();
        _selectedSlotIndex = targetIndex;
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: addedNewSlot);
        StatusMessage = $"Добавлено в слот #{targetIndex + 1}: {candidate.DisplayName}";
        return true;
    }

    private static void ApplyTaskbarCandidateToSlice(SliceItem slice, TaskbarAppCandidateViewModel candidate)
    {
        slice.Label = candidate.DisplayName;
        slice.ActionType = candidate.ActionType;
        slice.Target = candidate.Target;
        slice.Arguments = candidate.Arguments;
        slice.WorkingDirectory = candidate.WorkingDirectory;
        slice.IconPath = null;
        slice.Children = null;
    }

    private void ApplyTaskbarAppsFilter()
    {
        FilteredTaskbarApps.Clear();
        var query = _taskbarSearchQuery.Trim();

        foreach (var app in _allTaskbarApps)
        {
            if (_selectedTaskbarFilter == TaskbarAppFilter.Running && !app.IsRunning)
            {
                continue;
            }

            if (_selectedTaskbarFilter == TaskbarAppFilter.Pinned && !app.IsPinned)
            {
                continue;
            }

            if (!string.IsNullOrEmpty(query) &&
                !app.DisplayName.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
                !app.Subtitle.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
                !app.Target.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            {
                continue;
            }

            FilteredTaskbarApps.Add(app);
        }

        OnPropertyChanged(nameof(HasFilteredTaskbarApps));
        OnPropertyChanged(nameof(TaskbarEmptyMessage));
    }

    // --- Drag & Drop ---

    public void ApplyDroppedPathsToSlot(int slotIndex, string[] paths)
    {
        if (paths is null || paths.Length == 0)
        {
            return;
        }

        var slices = _menuSession.CurrentNode.Slices;
        if (slotIndex < 0 || slotIndex >= slices.Count)
        {
            return;
        }

        var validPaths = paths
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Trim())
            .ToArray();

        if (validPaths.Length == 0)
        {
            return;
        }

        ConfigureSliceFromPath(slices[slotIndex], validPaths[0]);
        var assignedCount = 1;

        for (var i = 1; i < validPaths.Length; i++)
        {
            var nextEmptyIndex = FindNextEmptySlotIndex(slices, slotIndex);
            if (nextEmptyIndex < 0)
            {
                break;
            }

            ConfigureSliceFromPath(slices[nextEmptyIndex], validPaths[i]);
            assignedCount++;
        }

        RebuildSliceRows();
        _selectedSlotIndex = slotIndex;
        ActiveTabIndex = 0;
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: false);
        StatusMessage = assignedCount == 1
            ? $"Назначено на слот #{slotIndex + 1}: {slices[slotIndex].Label}"
            : $"Назначено объектов: {assignedCount}";
    }

    private static int FindNextEmptySlotIndex(IReadOnlyList<SliceItem> slices, int originIndex)
    {
        for (var offset = 1; offset < slices.Count; offset++)
        {
            var idx = (originIndex + offset) % slices.Count;
            if (slices[idx].ActionType == ActionType.Empty)
            {
                return idx;
            }
        }

        return -1;
    }

    private static void ConfigureSliceFromPath(SliceItem slice, string path)
    {
        slice.Arguments = string.Empty;
        slice.WorkingDirectory = string.Empty;
        slice.IconPath = null;
        slice.Children = null;

        if (Directory.Exists(path))
        {
            var dirInfo = new DirectoryInfo(path);
            slice.ActionType = ActionType.OpenFolder;
            slice.Target = path;
            slice.Label = string.IsNullOrWhiteSpace(dirInfo.Name) ? path : dirInfo.Name;
            return;
        }

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".url")
        {
            slice.ActionType = ActionType.OpenUrl;
            slice.Target = TryExtractUrlFromShortcut(path) ?? path;
            slice.Label = CleanFileLabel(path);
            return;
        }

        // .exe, .lnk, .bat, .cmd and general files -> LaunchApp
        slice.ActionType = ActionType.LaunchApp;
        slice.Target = path;
        slice.Label = CleanFileLabel(path);
        if (ext is ".exe" or ".bat" or ".cmd")
        {
            slice.WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty;
        }
    }

    private static string CleanFileLabel(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return string.IsNullOrWhiteSpace(name) ? Path.GetFileName(path) : name;
    }

    private static string? TryExtractUrlFromShortcut(string filePath)
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return null;
            }

            foreach (var line in File.ReadLines(filePath))
            {
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase))
                {
                    var url = line[4..].Trim();
                    return string.IsNullOrWhiteSpace(url) ? null : url;
                }
            }
        }
        catch
        {
            // Ignore unreadable .url file and fall back to file path.
        }

        return null;
    }

    // --- Presets ---

    public void ApplyLayoutPreset(LayoutPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        PresetLibrary.ApplyLayoutPreset(_config, preset);
        SyncSelectedPresets();
        NotifyLayoutProperties();
        CommitConfigEdit(recomputeLayout: true);
        StatusMessage = $"Применён пресет раскладки «{preset.Name}»";
    }

    public void SaveCustomLayoutPreset(string? name = null)
    {
        var targetName = string.IsNullOrWhiteSpace(name) ? NewLayoutPresetName : name;
        if (string.IsNullOrWhiteSpace(targetName))
        {
            targetName = $"Custom {_config.CustomLayoutPresets.Count + 1}";
        }

        var saved = PresetLibrary.SaveCustomLayoutPreset(_config, targetName, _config.Layout);
        _config.Layout.ActivePresetName = saved.Name;
        NewLayoutPresetName = string.Empty;
        RefreshPresetCollections();
        CommitConfigEdit(recomputeLayout: false);
        StatusMessage = $"Сохранён пресет раскладки «{saved.Name}»";
    }

    public bool DeleteSelectedCustomLayoutPreset()
    {
        if (_selectedLayoutPreset is null || _selectedLayoutPreset.IsBuiltIn)
        {
            return false;
        }

        var name = _selectedLayoutPreset.Name;
        if (!PresetLibrary.RemoveCustomLayoutPreset(_config, name))
        {
            return false;
        }

        _config.Layout.ActivePresetName = "Custom";
        RefreshPresetCollections();
        CommitConfigEdit(recomputeLayout: false);
        StatusMessage = $"Удалён пресет раскладки «{name}»";
        return true;
    }

    public void ApplyThemePreset(ThemePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        PresetLibrary.ApplyThemePreset(_config, preset);
        SyncSelectedPresets();
        NotifyThemeProperties();
        CommitConfigEdit(recomputeLayout: false);
        StatusMessage = $"Применена тема «{preset.Name}»";
    }

    public void SaveCustomThemePreset(string? name = null)
    {
        var targetName = string.IsNullOrWhiteSpace(name) ? NewThemePresetName : name;
        if (string.IsNullOrWhiteSpace(targetName))
        {
            targetName = $"Theme {_config.CustomThemePresets.Count + 1}";
        }

        var saved = PresetLibrary.SaveCustomThemePreset(_config, targetName, _config.Theme);
        _config.Theme.PresetName = saved.Name;
        NewThemePresetName = string.Empty;
        RefreshPresetCollections();
        CommitConfigEdit(recomputeLayout: false);
        StatusMessage = $"Сохранена тема «{saved.Name}»";
    }

    public bool DeleteSelectedCustomThemePreset()
    {
        if (_selectedThemePreset is null || _selectedThemePreset.IsBuiltIn)
        {
            return false;
        }

        var name = _selectedThemePreset.Name;
        if (!PresetLibrary.RemoveCustomThemePreset(_config, name))
        {
            return false;
        }

        _config.Theme.PresetName = "Custom";
        RefreshPresetCollections();
        CommitConfigEdit(recomputeLayout: false);
        StatusMessage = $"Удалена тема «{name}»";
        return true;
    }

    // --- System / Config Operations ---

    public void RefreshMonitors()
    {
        AvailableMonitors.Clear();
        IReadOnlyList<MonitorInfo> monitors;
        try
        {
            monitors = _monitorService.GetMonitors();
        }
        catch
        {
            monitors = [];
        }

        foreach (var monitor in monitors)
        {
            var scalePercent = (int)Math.Round(monitor.ScaleX * 100.0);
            var primarySuffix = monitor.IsPrimary ? " [Основной]" : string.Empty;
            var name = string.IsNullOrWhiteSpace(monitor.FriendlyName) ? monitor.DeviceName : monitor.FriendlyName;
            var text = $"{name} ({monitor.BoundsPx.Width}×{monitor.BoundsPx.Height} @ {scalePercent}%){primarySuffix}";
            AvailableMonitors.Add(new MonitorOption(monitor.DeviceName, text));
        }

        if (!string.IsNullOrWhiteSpace(_config.Display.PinnedMonitorDevice) &&
            AvailableMonitors.All(m => !string.Equals(m.DeviceName, _config.Display.PinnedMonitorDevice, StringComparison.OrdinalIgnoreCase)))
        {
            AvailableMonitors.Add(new MonitorOption(
                _config.Display.PinnedMonitorDevice,
                $"{_config.Display.PinnedMonitorDevice} (отключён)"));
        }

        OnPropertyChanged(nameof(PinnedMonitorDevice));
    }

    public bool ExportConfig()
    {
        var dialog = new SaveFileDialog
        {
            Title = "Экспорт конфигурации Cyber Launch",
            Filter = "JSON конфиг (*.json)|*.json|Все файлы (*.*)|*.*",
            FileName = "cyberlaunch-config.json",
            DefaultExt = ".json"
        };

        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        _configStore.ExportTo(dialog.FileName, _config);
        StatusMessage = $"Конфиг экспортирован: {Path.GetFileName(dialog.FileName)}";
        return true;
    }

    public bool ImportConfig()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Импорт конфигурации Cyber Launch",
            Filter = "JSON конфиг (*.json)|*.json|Все файлы (*.*)|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        var imported = _configStore.ImportFrom(dialog.FileName);
        ReplaceEntireConfig(imported);
        StatusMessage = $"Конфиг импортирован: {Path.GetFileName(dialog.FileName)}";
        return true;
    }

    public void OpenConfigFolder()
    {
        Directory.CreateDirectory(_configStore.ConfigDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", _configStore.ConfigDirectory)
        {
            UseShellExecute = true
        });
        StatusMessage = "Папка конфигурации открыта";
    }

    public void ResetToDefaults()
    {
        var defaults = ConfigValidator.Normalize(DefaultConfigFactory.CreateDefault());
        ReplaceEntireConfig(defaults);
        StatusMessage = "Настройки сброшены по умолчанию";
    }

    private void ReplaceEntireConfig(AppConfig nextConfig)
    {
        _config = ConfigValidator.Normalize(nextConfig);
        _configStore.Save(_config);
        _menuSession.ResetToRoot(_config.RootMenu);
        RefreshAllCollections();
        RecomputeGeometry(notifyCanvas: true);

        OnPropertyChanged(string.Empty);
        _onConfigReloaded?.Invoke(_config);
        _onConfigChanged?.Invoke(_config);
        VisualPreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RefreshAllCollections()
    {
        RebuildSliceRows();
        _selectedSlotIndex = Slices.Count > 0 ? Math.Clamp(_selectedSlotIndex, 0, Slices.Count - 1) : -1;
        RefreshPresetCollections();
        RefreshMonitors();
    }

    private void RebuildSliceRows()
    {
        Slices.Clear();
        var items = _menuSession.CurrentNode.Slices;
        for (var i = 0; i < items.Count; i++)
        {
            Slices.Add(new SliceSlotItemViewModel(i, items[i]));
        }
    }

    private void RefreshSlotRow(int index)
    {
        if (index >= 0 && index < Slices.Count)
        {
            Slices[index].Refresh(index);
        }
    }

    private void RefreshPresetCollections()
    {
        _suppressPresetAutoApply = true;
        try
        {
            LayoutPresets.Clear();
            foreach (var preset in PresetLibrary.GetAllLayoutPresets(_config))
            {
                LayoutPresets.Add(preset);
            }

            ThemePresets.Clear();
            foreach (var preset in PresetLibrary.GetAllThemePresets(_config))
            {
                ThemePresets.Add(preset);
            }

            BuiltInThemePresets.Clear();
            foreach (var preset in PresetLibrary.BuiltInThemePresets)
            {
                BuiltInThemePresets.Add(preset);
            }

            SyncSelectedPresets();
        }
        finally
        {
            _suppressPresetAutoApply = false;
        }
    }

    private void SyncSelectedPresets()
    {
        _suppressPresetAutoApply = true;
        try
        {
            _selectedLayoutPreset = LayoutPresets.FirstOrDefault(
                p => string.Equals(p.Name, _config.Layout.ActivePresetName, StringComparison.OrdinalIgnoreCase));
            _selectedThemePreset = ThemePresets.FirstOrDefault(
                p => string.Equals(p.Name, _config.Theme.PresetName, StringComparison.OrdinalIgnoreCase));

            OnPropertyChanged(nameof(SelectedLayoutPreset));
            OnPropertyChanged(nameof(CanDeleteSelectedLayoutPreset));
            OnPropertyChanged(nameof(SelectedThemePreset));
            OnPropertyChanged(nameof(CanDeleteSelectedThemePreset));
        }
        finally
        {
            _suppressPresetAutoApply = false;
        }
    }

    private void CommitConfigEdit(bool recomputeLayout)
    {
        _config = ConfigValidator.Normalize(_config);
        _configStore.Save(_config);

        if (recomputeLayout)
        {
            RecomputeGeometry(notifyCanvas: false);
        }

        _onConfigChanged?.Invoke(_config);
        VisualPreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RecomputeGeometry(bool notifyCanvas)
    {
        _geometry = _layoutEngine.ComputeLayout(_menuSession.CurrentSlices, _config.Layout);
        OnPropertyChanged(nameof(Geometry));
        OnPropertyChanged(nameof(Layout));
        OnPropertyChanged(nameof(Theme));
        if (notifyCanvas)
        {
            VisualPreviewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ApplyActionTypeChange(SliceItem item, ActionType nextType)
    {
        item.ActionType = nextType;
        switch (nextType)
        {
            case ActionType.Empty:
                item.Label = "+ Добавить";
                item.Target = string.Empty;
                item.Arguments = string.Empty;
                item.WorkingDirectory = string.Empty;
                item.IconPath = null;
                item.Children = null;
                break;

            case ActionType.Submenu:
                if (string.IsNullOrWhiteSpace(item.Label) || item.Label == "+ Добавить")
                {
                    item.Label = "Подменю";
                }
                item.Target = string.Empty;
                item.Arguments = string.Empty;
                item.WorkingDirectory = string.Empty;
                item.Children ??= [];
                while (item.Children.Count < MinSlicesPerMenu)
                {
                    item.Children.Add(DefaultConfigFactory.CreateEmptySlot());
                }
                break;

            case ActionType.SystemCommand:
                item.Children = null;
                item.Arguments = string.Empty;
                item.WorkingDirectory = string.Empty;
                if (!Enum.TryParse<SystemCommandKind>(item.Target, true, out var cmd))
                {
                    cmd = SystemCommandKind.Lock;
                    item.Target = cmd.ToString();
                }
                if (string.IsNullOrWhiteSpace(item.Label) || item.Label == "+ Добавить")
                {
                    item.Label = GetDefaultSystemCommandLabel(cmd);
                }
                break;

            default:
                item.Children = null;
                if (item.Label == "+ Добавить")
                {
                    item.Label = nextType switch
                    {
                        ActionType.OpenFolder => "Папка",
                        ActionType.OpenUrl => "Ссылка",
                        ActionType.SendShortcut => "Хоткей",
                        _ => "Приложение"
                    };
                }
                break;
        }
    }

    private static string GetDefaultSystemCommandLabel(SystemCommandKind command) => command switch
    {
        SystemCommandKind.Lock => "Блокировка",
        SystemCommandKind.Sleep => "Сон",
        SystemCommandKind.TaskManager => "Диспетчер",
        SystemCommandKind.OpenWindowsSettings => "Параметры",
        SystemCommandKind.RunDialog => "Выполнить",
        SystemCommandKind.RestartExplorer => "Explorer ↻",
        _ => command.ToString()
    };

    private void NotifySlotSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedSlotIndex));
        NotifySelectedSlotFields();
    }

    private void NotifySelectedSlotFields()
    {
        OnPropertyChanged(nameof(SelectedSlot));
        OnPropertyChanged(nameof(HasSelectedSlot));
        OnPropertyChanged(nameof(CanAddSlot));
        OnPropertyChanged(nameof(CanRemoveSlot));
        OnPropertyChanged(nameof(CanMoveSlotUp));
        OnPropertyChanged(nameof(CanMoveSlotDown));
        OnPropertyChanged(nameof(IsSubmenuSelected));
        OnPropertyChanged(nameof(IsSystemCommandSelected));
        OnPropertyChanged(nameof(IsEmptySlotSelected));
        OnPropertyChanged(nameof(ShowTargetFields));
        OnPropertyChanged(nameof(ShowBrowseTargetButtons));
        OnPropertyChanged(nameof(ShowLaunchArgsFields));
        OnPropertyChanged(nameof(SelectedSlotLabel));
        OnPropertyChanged(nameof(SelectedSlotActionType));
        OnPropertyChanged(nameof(SelectedSlotTarget));
        OnPropertyChanged(nameof(SelectedSlotArguments));
        OnPropertyChanged(nameof(SelectedSlotWorkingDirectory));
        OnPropertyChanged(nameof(SelectedSlotIconPath));
        OnPropertyChanged(nameof(SelectedSystemCommandKind));
    }

    private void NotifyLayoutProperties()
    {
        OnPropertyChanged(nameof(Layout));
        OnPropertyChanged(nameof(LayoutMode));
        OnPropertyChanged(nameof(ItemShape));
        OnPropertyChanged(nameof(IsEdgeLayout));
        OnPropertyChanged(nameof(IsEdgeArc));
        OnPropertyChanged(nameof(IsRadialOrArc));
        OnPropertyChanged(nameof(IsSectorShape));
        OnPropertyChanged(nameof(IsRoundedSquareShape));
        OnPropertyChanged(nameof(OuterRadiusDip));
        OnPropertyChanged(nameof(InnerRadiusDip));
        OnPropertyChanged(nameof(NodeSizeDip));
        OnPropertyChanged(nameof(ItemGapDip));
        OnPropertyChanged(nameof(AngularGapDeg));
        OnPropertyChanged(nameof(CornerRadiusDip));
        OnPropertyChanged(nameof(StartAngleOffsetDeg));
        OnPropertyChanged(nameof(EdgeSide));
        OnPropertyChanged(nameof(EdgeAlignment));
        OnPropertyChanged(nameof(EdgeOffsetDip));
        OnPropertyChanged(nameof(ArcSweepDeg));
    }

    private void NotifyThemeProperties()
    {
        OnPropertyChanged(nameof(Theme));
        OnPropertyChanged(nameof(AccentColor));
        OnPropertyChanged(nameof(BackgroundColor));
        OnPropertyChanged(nameof(HoverBackgroundColor));
        OnPropertyChanged(nameof(TextColor));
        OnPropertyChanged(nameof(BackgroundOpacity));
        OnPropertyChanged(nameof(GlowIntensity));
        OnPropertyChanged(nameof(BorderThicknessDip));
        OnPropertyChanged(nameof(FontFamily));
        OnPropertyChanged(nameof(FontSizeDip));
        OnPropertyChanged(nameof(LabelMode));
        OnPropertyChanged(nameof(BackdropDimOpacity));
        OnPropertyChanged(nameof(BackdropDimPercent));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
