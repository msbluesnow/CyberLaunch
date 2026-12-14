using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Threading;
using CyberLaunch.App.Localization;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.App.Settings.Controls;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Localization;
using CyberLaunch.Core.Navigation;
using CyberLaunch.Core.Platform;
using Microsoft.Win32;

namespace CyberLaunch.App.Settings;

public sealed class SettingsViewModel : INotifyPropertyChanged, IDisposable
{
    public const int MinSlicesPerMenu = 3;
    public const int MinSearchResults = 4;
    public const int MaxSearchResults = 15;
    public const int MaxSlicesPerMenu = 12;

    private static readonly string[] SectionTitleKeys =
    [
        "studio.wheel.title",
        "studio.layout.title",
        "studio.appearance.title",
        "studio.triggers.title",
        "studio.system.title"
    ];

    private static readonly string[] SectionSubtitleKeys =
    [
        "studio.wheel.subtitle",
        "studio.layout.subtitle",
        "studio.appearance.subtitle",
        "studio.triggers.subtitle",
        "studio.system.subtitle"
    ];

    private static readonly string[] LegacyEmptyLabels = ["+ Add", "+ Добавить"];

    private readonly IParametricLayoutEngine _layoutEngine;
    private readonly IMonitorService _monitorService;
    private readonly IConfigStore _configStore;
    private readonly ITaskbarAppsDiscoveryService? _taskbarAppsDiscovery;
    private readonly Action<AppConfig>? _onConfigChanged;
    private readonly Action? _onShowPreviewOnDesktop;
    private readonly Action<AppConfig>? _onConfigReloaded;
    private readonly ILocalizationService? _localization;
    private readonly ISliceTargetValidator? _sliceValidator;
    private readonly IConfigPortabilityService? _portabilityService;
    private readonly Func<IReadOnlyList<HotkeyRegistrationResult>>? _getHotkeyStatuses;
    private readonly Func<IReadOnlyList<HotkeyRegistrationResult>>? _getSearchHotkeyStatuses;
    private readonly Func<bool>? _isEverythingAvailable;
    private readonly Action<bool>? _setHotkeyRecordingPaused;
    private readonly IWindowPositioner? _windowPositioner;
    private readonly string? _logFilePath;
    private readonly bool _subscribedToLocalService;
    private readonly MenuSession _menuSession = new();
    private readonly List<TaskbarAppCandidateViewModel> _allTaskbarApps = [];

    private AppConfig _config;
    private LayoutGeometryResult _geometry = null!;
    private int _selectedSlotIndex;
    private int _activeTabIndex;
    private string _newLayoutPresetName = string.Empty;
    private string _newThemePresetName = string.Empty;
    private string _statusMessage;
    private LayoutPreset? _selectedLayoutPreset;
    private ThemePreset? _selectedThemePreset;
    private bool _suppressPresetAutoApply;
    private bool _suppressLanguageSelection;
    private bool _suppressMonitorSelection;
    private TaskbarAppFilter _selectedTaskbarFilter = TaskbarAppFilter.All;
    private string _taskbarSearchQuery = string.Empty;
    private string _pendingHotkeyText = string.Empty;
    private string _hotkeyFeedbackText = string.Empty;
    private string _pendingSearchHotkeyText = string.Empty;
    private string _searchHotkeyFeedbackText = string.Empty;
    private string _selectedSlotAccentText = string.Empty;
    private bool _isEverythingRunning;
    private bool _isRecordingHotkey;
    private bool _isBackDropTargetHighlighted;
    private bool _disposed;

    public SettingsViewModel(
        AppConfig config,
        IParametricLayoutEngine layoutEngine,
        IMonitorService monitorService,
        IConfigStore configStore,
        Func<SliceItem, ImageSource?>? iconResolver = null,
        Action<AppConfig>? onConfigChanged = null,
        Action? onShowPreviewOnDesktop = null,
        Action<AppConfig>? onConfigReloaded = null,
        ITaskbarAppsDiscoveryService? taskbarAppsDiscovery = null,
        ILocalizationService? localization = null,
        ISliceTargetValidator? sliceValidator = null,
        IConfigPortabilityService? portabilityService = null,
        Func<IReadOnlyList<HotkeyRegistrationResult>>? getHotkeyStatuses = null,
        Action<bool>? setHotkeyRecordingPaused = null,
        IWindowPositioner? windowPositioner = null,
        string? logFilePath = null,
        Func<IReadOnlyList<HotkeyRegistrationResult>>? getSearchHotkeyStatuses = null,
        Func<bool>? isEverythingAvailable = null)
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
        _localization = localization;
        _sliceValidator = sliceValidator;
        _portabilityService = portabilityService;
        _getHotkeyStatuses = getHotkeyStatuses;
        _setHotkeyRecordingPaused = setHotkeyRecordingPaused;
        _windowPositioner = windowPositioner;
        _logFilePath = logFilePath;
        _getSearchHotkeyStatuses = getSearchHotkeyStatuses;
        _isEverythingAvailable = isEverythingAvailable;
        _statusMessage = T("studio.ready");

        ActionTypeOptions = CreateOptions(
            ActionType.LaunchApp, ActionType.OpenFolder, ActionType.OpenUrl, ActionType.Submenu,
            ActionType.SystemCommand, ActionType.SendShortcut, ActionType.Empty);
        SystemCommandOptions = CreateOptions(Enum.GetValues<SystemCommandKind>());
        LayoutModeOptions = CreateOptions(LayoutMode.CircularWheel, LayoutMode.AdaptivePolygon);
        LabelModeOptions = CreateOptions(Enum.GetValues<LabelMode>());
        MouseSideButtonOptions = CreateOptions(Enum.GetValues<MouseSideButton>());
        SelectionModeOptions = CreateOptions(Enum.GetValues<SelectionMode>());
        MonitorModeOptions = CreateOptions(Enum.GetValues<MonitorMode>());
        PlacementOptions = CreateOptions(Enum.GetValues<OverlayPlacement>());
        VectorIconOptions = BuiltInVectorIcons.SlotIcons
            .Select(e => new VectorIconOptionViewModel(e.Key, e.LocalizationKey, e.Geometry, T(e.LocalizationKey)))
            .ToList();

        LocalizationManager.Instance.LanguageChanged += OnLanguageChanged;
        if (_localization is not null && !ReferenceEquals(_localization, LocalizationManager.Instance.Service))
        {
            _localization.LanguageChanged += OnLanguageChanged;
            _subscribedToLocalService = true;
        }

        _menuSession.ResetToRoot(_config.RootMenu);
        RefreshAllCollections();
        RebuildLanguageOptions();
        RefreshHotkeyStatuses();
        RefreshEverythingAvailability();
        RecomputeGeometry(notifyCanvas: false);
        SyncSelectedSlotAccentText();
        SyncVectorIconSelection();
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
    public ObservableCollection<BreadcrumbSegmentViewModel> BreadcrumbSegments { get; } = [];
    public ObservableCollection<LayoutPreset> LayoutPresets { get; } = [];
    public ObservableCollection<ThemePreset> ThemePresets { get; } = [];
    public ObservableCollection<ThemePreset> BuiltInThemePresets { get; } = [];
    public ObservableCollection<ThemeCardViewModel> ThemeCards { get; } = [];
    public ObservableCollection<MonitorOption> AvailableMonitors { get; } = [];
    public ObservableCollection<TaskbarAppCandidateViewModel> FilteredTaskbarApps { get; } = [];
    public ObservableCollection<CustomHotkeyItemViewModel> CustomHotkeys { get; } = [];
    public ObservableCollection<CustomHotkeyItemViewModel> SearchHotkeys { get; } = [];
    public ObservableCollection<LanguageOption> LanguageOptions { get; } = [];

    // --- Localization helpers ---

    private string T(string key) =>
        _localization is not null ? _localization.Get(key) : LocalizationManager.Instance.Get(key);

    private string F(string key, params object[] args) =>
        _localization is not null ? _localization.Format(key, args) : LocalizationManager.Instance.Format(key, args);

    private IReadOnlyList<EnumOption<TEnum>> CreateOptions<TEnum>(params TEnum[] values) where TEnum : struct, Enum
    {
        var list = new List<EnumOption<TEnum>>(values.Length);
        foreach (var value in values)
        {
            var option = new EnumOption<TEnum>(value, string.Empty);
            option.Refresh(T);
            list.Add(option);
        }

        return list;
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        RefreshLocalizedText();
    }

    private void RefreshLocalizedText()
    {
        foreach (var option in ActionTypeOptions) option.Refresh(T);
        foreach (var option in SystemCommandOptions) option.Refresh(T);
        foreach (var option in LayoutModeOptions) option.Refresh(T);
        foreach (var option in LabelModeOptions) option.Refresh(T);
        foreach (var option in MouseSideButtonOptions) option.Refresh(T);
        foreach (var option in SelectionModeOptions) option.Refresh(T);
        foreach (var option in MonitorModeOptions) option.Refresh(T);
        foreach (var option in PlacementOptions) option.Refresh(T);
        foreach (var option in VectorIconOptions) option.Refresh(T);

        for (var i = 0; i < Slices.Count; i++)
        {
            Slices[i].Refresh(i);
        }

        foreach (var app in _allTaskbarApps)
        {
            app.RefreshBadge(T);
        }

        RebuildLanguageOptions();
        RefreshMonitors();
        RefreshHotkeyStatuses();
        RebuildBreadcrumbSegments();
        HotkeyFeedbackText = string.Empty;
        SearchHotkeyFeedbackText = string.Empty;
        StatusMessage = T("studio.ready");

        OnPropertyChanged(nameof(ActiveSectionTitle));
        OnPropertyChanged(nameof(ActiveSectionSubtitle));
        OnPropertyChanged(nameof(TaskbarFilterAllLabel));
        OnPropertyChanged(nameof(TaskbarFilterRunningLabel));
        OnPropertyChanged(nameof(TaskbarFilterPinnedLabel));
        OnPropertyChanged(nameof(TaskbarEmptyMessage));
        OnPropertyChanged(nameof(SelectedSlotLabel));
        OnPropertyChanged(nameof(SelectedLanguageCode));
        OnPropertyChanged(nameof(ActivePatternName));
        OnPropertyChanged(nameof(ActivePatternText));
        OnPropertyChanged(nameof(EverythingStatusText));
    }

    // --- Enum option lists (live-localized) ---

    public IReadOnlyList<EnumOption<ActionType>> ActionTypeOptions { get; }
    public IReadOnlyList<EnumOption<SystemCommandKind>> SystemCommandOptions { get; }
    public IReadOnlyList<EnumOption<LayoutMode>> LayoutModeOptions { get; }
    public IReadOnlyList<EnumOption<LabelMode>> LabelModeOptions { get; }
    public IReadOnlyList<EnumOption<MouseSideButton>> MouseSideButtonOptions { get; }
    public IReadOnlyList<EnumOption<SelectionMode>> SelectionModeOptions { get; }
    public IReadOnlyList<EnumOption<MonitorMode>> MonitorModeOptions { get; }
    public IReadOnlyList<EnumOption<OverlayPlacement>> PlacementOptions { get; }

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

    /// <summary>Quick neon swatches for per-slice accent overrides.</summary>
    public IReadOnlyList<string> SliceAccentSwatches { get; } =
    [
        "#00E5FF",
        "#60A5FA",
        "#C084FC",
        "#F472B6",
        "#F43F5E",
        "#FFB020",
        "#A3E635",
        "#10B981"
    ];

    /// <summary>The 12 curated built-in vector icons (live-localized tooltips).</summary>
    public IReadOnlyList<VectorIconOptionViewModel> VectorIconOptions { get; }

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

    // --- Shell / navigation ---

    public string AppVersion
    {
        get
        {
            var version = typeof(SettingsViewModel).Assembly.GetName().Version;
            return version is null ? "1.2.2" : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        }
    }

    public string AppVersionText => $"v{AppVersion}";
    public string VersionBadgeText => AppVersionText;
    public string AboutVersionText => $"Cyber Launch v{AppVersion}";

    public bool IsWheelSettingsActive => _activeTabIndex == 0;

    public bool IsBackDropTargetHighlighted
    {
        get => _isBackDropTargetHighlighted;
        set
        {
            if (_isBackDropTargetHighlighted != value)
            {
                _isBackDropTargetHighlighted = value;
                OnPropertyChanged();
            }
        }
    }

    public int ActiveTabIndex
    {
        get => _activeTabIndex;
        set
        {
            var normalized = Math.Clamp(value, 0, SectionTitleKeys.Length - 1);
            if (_activeTabIndex != normalized)
            {
                _activeTabIndex = normalized;
                if (normalized != 0)
                {
                    ClearExternalDropHighlights();
                }

                OnPropertyChanged();
                OnPropertyChanged(nameof(IsWheelSettingsActive));
                OnPropertyChanged(nameof(ActiveSectionTitle));
                OnPropertyChanged(nameof(ActiveSectionSubtitle));
                if (normalized == 3)
                {
                    // On-demand probe only (never polled) to keep idle CPU at zero.
                    RefreshEverythingAvailability();
                }
            }
        }
    }

    public string ActiveSectionTitle => T(SectionTitleKeys[_activeTabIndex]);
    public string ActiveSectionSubtitle => T(SectionSubtitleKeys[_activeTabIndex]);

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

    public bool DisableAllAnimations
    {
        get => _config.Display.DisableAllAnimations;
        set
        {
            if (_config.Display.DisableAllAnimations != value)
            {
                _config.Display.DisableAllAnimations = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(ReducedMotion));
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    /// <summary>
    /// Legacy alias kept for older bindings; mirrors <see cref="DisableAllAnimations"/>.
    /// </summary>
    public bool ReducedMotion
    {
        get => DisableAllAnimations;
        set => DisableAllAnimations = value;
    }

    public void ApplyWindowTransitions(nint hwnd)
    {
        if (hwnd == nint.Zero || _windowPositioner is null)
        {
            return;
        }

        try
        {
            _windowPositioner.SetDwmTransitionsDisabled(hwnd, DisableAllAnimations);
        }
        catch
        {
            // DWM attribute failures are cosmetic only.
        }
    }

    // --- Taskbar picker ---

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
    public string TaskbarFilterAllLabel => F("studio.taskbar.filterAll", TaskbarAllCount);
    public string TaskbarFilterRunningLabel => F("studio.taskbar.filterRunning", TaskbarRunningCount);
    public string TaskbarFilterPinnedLabel => F("studio.taskbar.filterPinned", TaskbarPinnedCount);
    public bool HasFilteredTaskbarApps => FilteredTaskbarApps.Count > 0;

    public string TaskbarEmptyMessage
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_taskbarSearchQuery))
            {
                return F("studio.taskbar.emptySearch", _taskbarSearchQuery.Trim());
            }

            return _selectedTaskbarFilter switch
            {
                TaskbarAppFilter.Running => T("studio.taskbar.emptyRunning"),
                TaskbarAppFilter.Pinned => T("studio.taskbar.emptyPinned"),
                _ => T("studio.taskbar.emptyAll")
            };
        }
    }

    // --- Wheel section: slots ---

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

    private SliceSlotItemViewModel? SelectedSlotRow =>
        _selectedSlotIndex >= 0 && _selectedSlotIndex < Slices.Count ? Slices[_selectedSlotIndex] : null;

    public bool HasSelectedSlot => SelectedSlot is not null;
    public bool CanAddSlot => _menuSession.CurrentNode.Slices.Count < MaxSlicesPerMenu;
    public bool CanRemoveSlot => HasSelectedSlot && _menuSession.CurrentNode.Slices.Count > MinSlicesPerMenu;
    public bool CanMoveSlotUp => _selectedSlotIndex > 0;
    public bool CanMoveSlotDown => _selectedSlotIndex >= 0 && _selectedSlotIndex < _menuSession.CurrentNode.Slices.Count - 1;
    public bool IsSubmenuSelected => SelectedSlot?.ActionType == ActionType.Submenu;
    public bool CanConvertToSubmenu => SelectedSlot is not null && SelectedSlot.ActionType != ActionType.Submenu;
    public bool IsSystemCommandSelected => SelectedSlot?.ActionType == ActionType.SystemCommand;
    public bool IsEmptySlotSelected => SelectedSlot is null || SelectedSlot.ActionType == ActionType.Empty;
    public bool CanClearSlot => SelectedSlot is not null && SelectedSlot.ActionType != ActionType.Empty;
    public bool ShowTargetFields => SelectedSlot is not null && SelectedSlot.ActionType is not ActionType.Empty and not ActionType.Submenu and not ActionType.SystemCommand;
    public bool ShowBrowseTargetButtons => SelectedSlot is not null && SelectedSlot.ActionType is ActionType.LaunchApp or ActionType.OpenFolder;
    public bool ShowLaunchArgsFields => SelectedSlot is not null && SelectedSlot.ActionType == ActionType.LaunchApp;
    public bool ShowAdvancedSlotOptions => SelectedSlot is not null && SelectedSlot.ActionType is not ActionType.Empty;
    public bool SelectedSlotIsTargetMissing => SelectedSlotRow?.IsTargetMissing ?? false;
    public string SelectedSlotNumberText => _selectedSlotIndex >= 0 ? $"#{_selectedSlotIndex + 1}" : string.Empty;

    public ImageSource? SelectedSlotIcon
    {
        get
        {
            var slot = SelectedSlot;
            if (slot is null || slot.ActionType == ActionType.Empty || IconResolver is null)
            {
                return null;
            }

            try
            {
                return IconResolver(slot);
            }
            catch
            {
                return null;
            }
        }
    }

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
            OnPropertyChanged(nameof(SelectedSlotIcon));
            OnPropertyChanged(nameof(SelectedSlotIsTargetMissing));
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
            RefreshSlotRow(_selectedSlotIndex);
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedSlotIcon));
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

            var previousDefault = Enum.TryParse<SystemCommandKind>(SelectedSlot.Target, true, out var previous)
                ? GetDefaultSystemCommandLabel(previous)
                : null;

            SelectedSlot.Target = target;
            if (IsPlaceholderLabel(SelectedSlot.Label) ||
                (previousDefault is not null && string.Equals(SelectedSlot.Label, previousDefault, StringComparison.Ordinal)))
            {
                SelectedSlot.Label = GetDefaultSystemCommandLabel(value);
            }

            RefreshSlotRow(_selectedSlotIndex);
            OnPropertyChanged();
            OnPropertyChanged(nameof(SelectedSlotTarget));
            OnPropertyChanged(nameof(SelectedSlotLabel));
            OnPropertyChanged(nameof(SelectedSlotIcon));
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    // --- Selected slice appearance (accent + built-in vector icon) ---

    public string? SelectedSlotAccentOverride
    {
        get => SelectedSlot?.AccentOverride;
        set
        {
            if (SelectedSlot is null)
            {
                return;
            }

            var candidate = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (candidate is not null && !IsValidColor(candidate))
            {
                return;
            }

            if (string.Equals(SelectedSlot.AccentOverride, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            SelectedSlot.AccentOverride = candidate;
            RefreshSlotRow(_selectedSlotIndex);
            SyncSelectedSlotAccentText();
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasSelectedSlotAccent));
            OnPropertyChanged(nameof(SelectedSlotAccentPreview));
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    public bool HasSelectedSlotAccent => !string.IsNullOrWhiteSpace(SelectedSlot?.AccentOverride);

    /// <summary>Accent shown in the inspector chip: the slice override or the theme accent.</summary>
    public string SelectedSlotAccentPreview =>
        string.IsNullOrWhiteSpace(SelectedSlot?.AccentOverride) ? _config.Theme.AccentColor : SelectedSlot!.AccentOverride!;

    /// <summary>
    /// Raw HEX text box value. Partial input is kept as typed; only valid colors (or empty = theme default) are applied.
    /// </summary>
    public string SelectedSlotAccentText
    {
        get => _selectedSlotAccentText;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_selectedSlotAccentText, next, StringComparison.Ordinal))
            {
                return;
            }

            _selectedSlotAccentText = next;
            OnPropertyChanged();

            var trimmed = next.Trim();
            if (trimmed.Length == 0)
            {
                ClearSelectedSlotAccent();
            }
            else if (IsValidColor(trimmed))
            {
                SelectedSlotAccentOverride = trimmed;
            }
        }
    }

    public void ApplySelectedSlotAccent(string? color) => SelectedSlotAccentOverride = color;

    public void ClearSelectedSlotAccent() => SelectedSlotAccentOverride = null;

    private void SyncSelectedSlotAccentText()
    {
        var text = SelectedSlot?.AccentOverride ?? string.Empty;
        if (!string.Equals(_selectedSlotAccentText, text, StringComparison.Ordinal))
        {
            _selectedSlotAccentText = text;
            OnPropertyChanged(nameof(SelectedSlotAccentText));
        }
    }

    public string? SelectedSlotVectorIconKey
    {
        get => SelectedSlot?.VectorIconKey;
        set
        {
            if (SelectedSlot is null)
            {
                return;
            }

            var candidate = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            if (candidate is not null && !BuiltInVectorIcons.TryGetByKey(candidate, out _))
            {
                return;
            }

            if (string.Equals(SelectedSlot.VectorIconKey, candidate, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            SelectedSlot.VectorIconKey = candidate;
            RefreshSlotRow(_selectedSlotIndex);
            SyncVectorIconSelection();
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsVectorIconAuto));
            OnPropertyChanged(nameof(SelectedSlotVectorGeometry));
            OnPropertyChanged(nameof(HasSelectedSlotVectorIcon));
            OnPropertyChanged(nameof(SelectedSlotIcon));
            CommitConfigEdit(recomputeLayout: false);
        }
    }

    public bool IsVectorIconAuto => string.IsNullOrWhiteSpace(SelectedSlot?.VectorIconKey);

    public bool HasSelectedSlotVectorIcon =>
        SelectedSlot is not null && BuiltInVectorIcons.TryGetByKey(SelectedSlot.VectorIconKey, out _);

    public bool ShowSelectedSlotImage => !HasSelectedSlotVectorIcon && SelectedSlotIcon is not null;

    public bool ShowSelectedSlotPlaceholder => !HasSelectedSlotVectorIcon && SelectedSlotIcon is null;

    public System.Windows.Media.Geometry? SelectedSlotVectorGeometry =>
        SelectedSlot is not null && BuiltInVectorIcons.TryGetByKey(SelectedSlot.VectorIconKey, out var geometry) ? geometry : null;

    private void SyncVectorIconSelection()
    {
        var key = SelectedSlot?.VectorIconKey;
        foreach (var option in VectorIconOptions)
        {
            option.IsSelected = !string.IsNullOrWhiteSpace(key) &&
                                string.Equals(option.Key, key.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    // --- Layout section (v1.1: CircularWheel + AdaptivePolygon) ---

    /// <summary>Effective v1.1 mode; legacy RadialWheel/EdgeArc/EdgeBar values display as CircularWheel.</summary>
    public LayoutMode LayoutMode
    {
        get => _config.Layout.Mode == LayoutMode.AdaptivePolygon ? LayoutMode.AdaptivePolygon : LayoutMode.CircularWheel;
        set
        {
            var next = value == LayoutMode.AdaptivePolygon ? LayoutMode.AdaptivePolygon : LayoutMode.CircularWheel;
            if (_config.Layout.Mode != next)
            {
                _config.Layout.Mode = next;
                OnPropertyChanged();
                NotifyContextualLayoutFlags();
                CommitConfigEdit(recomputeLayout: true);
            }
        }
    }

    public bool IsCircularWheelMode
    {
        get => LayoutMode == LayoutMode.CircularWheel;
        set
        {
            if (value)
            {
                LayoutMode = LayoutMode.CircularWheel;
            }
        }
    }

    public bool IsAdaptivePolygonMode
    {
        get => LayoutMode == LayoutMode.AdaptivePolygon;
        set
        {
            if (value)
            {
                LayoutMode = LayoutMode.AdaptivePolygon;
            }
        }
    }

    public bool ShowAngularGap => IsCircularWheelMode;
    public bool ShowItemGap => IsAdaptivePolygonMode;

    /// <summary>Geometric pattern for the current menu level (engine result with a deterministic fallback).</summary>
    public PolygonPatternKind ActivePatternKind
    {
        get
        {
            if (!IsAdaptivePolygonMode)
            {
                return PolygonPatternKind.Circular;
            }

            var fromEngine = _geometry?.PatternKind ?? PolygonPatternKind.Circular;
            return fromEngine != PolygonPatternKind.Circular
                ? fromEngine
                : ResolvePolygonPattern(_menuSession.CurrentSlices.Count);
        }
    }

    public static PolygonPatternKind ResolvePolygonPattern(int sliceCount) => sliceCount switch
    {
        3 => PolygonPatternKind.TriangleShields,
        4 => PolygonPatternKind.SquareGrid2x2,
        5 => PolygonPatternKind.PentagonShields,
        6 => PolygonPatternKind.HexHoneycomb,
        8 => PolygonPatternKind.SquareGrid3x3,
        10 => PolygonPatternKind.RectGrid4x3,
        12 => PolygonPatternKind.SquareGrid4x4,
        _ => PolygonPatternKind.RegularPolygonTrapezoids
    };

    public string ActivePatternName
    {
        get
        {
            var kind = ActivePatternKind;
            var key = $"studio.layout.pattern.{kind}";
            return kind == PolygonPatternKind.RegularPolygonTrapezoids
                ? F(key, _menuSession.CurrentSlices.Count)
                : T(key);
        }
    }

    public string ActivePatternText => F("studio.layout.activePatternLabel", _menuSession.CurrentSlices.Count, ActivePatternName);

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

    public double ItemGapDip
    {
        get => _config.Layout.ItemGapDip;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 0, 24);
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
            var clamped = Math.Clamp(Math.Round(value, 1), 0, 24);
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
            if (Math.Abs(clamped) < 0.001)
            {
                clamped = 0;
            }
            if (Math.Abs(_config.Layout.StartAngleOffsetDeg - clamped) > 0.01)
            {
                _config.Layout.StartAngleOffsetDeg = clamped;
                CommitConfigEdit(recomputeLayout: true);
                OnPropertyChanged();
            }
        }
    }

    public void SnapRotation(double degrees) => StartAngleOffsetDeg = degrees;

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

    // --- Appearance section ---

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
            SetThemeColor(value, () => _config.Theme.AccentColor, v => _config.Theme.AccentColor = v);
            OnPropertyChanged(nameof(SelectedSlotAccentPreview));
        }
    }

    public string BackgroundColor
    {
        get => _config.Theme.BackgroundColor;
        set => SetThemeColor(value, () => _config.Theme.BackgroundColor, v => _config.Theme.BackgroundColor = v);
    }

    public string HoverBackgroundColor
    {
        get => _config.Theme.HoverBackgroundColor;
        set => SetThemeColor(value, () => _config.Theme.HoverBackgroundColor, v => _config.Theme.HoverBackgroundColor = v);
    }

    public string TextColor
    {
        get => _config.Theme.TextColor;
        set => SetThemeColor(value, () => _config.Theme.TextColor, v => _config.Theme.TextColor = v);
    }

    private void SetThemeColor(string? value, Func<string> getter, Action<string> setter, [CallerMemberName] string? propertyName = null)
    {
        var candidate = value?.Trim() ?? string.Empty;
        if (string.Equals(getter(), candidate, StringComparison.OrdinalIgnoreCase) || !IsValidColor(candidate))
        {
            return;
        }

        setter(candidate);
        OnPropertyChanged(propertyName);
        CommitConfigEdit(recomputeLayout: false);
    }

    private static bool IsValidColor(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.StartsWith('#'))
        {
            return false;
        }

        try
        {
            return ColorConverter.ConvertFromString(text) is Color;
        }
        catch
        {
            return false;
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

    public bool ShowDigitBadges
    {
        get => _config.Theme.ShowDigitBadges;
        set
        {
            if (_config.Theme.ShowDigitBadges != value)
            {
                _config.Theme.ShowDigitBadges = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    // --- Triggers section ---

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

    public bool HasCustomHotkeys => CustomHotkeys.Count > 0;

    public string PendingHotkeyText
    {
        get => _pendingHotkeyText;
        set
        {
            var next = value ?? string.Empty;
            if (!string.Equals(_pendingHotkeyText, next, StringComparison.Ordinal))
            {
                _pendingHotkeyText = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanAddPendingHotkey));
                if (next.Length > 0)
                {
                    HotkeyFeedbackText = string.Empty;
                }
            }
        }
    }

    public bool CanAddPendingHotkey => !string.IsNullOrWhiteSpace(_pendingHotkeyText);

    public string HotkeyFeedbackText
    {
        get => _hotkeyFeedbackText;
        private set
        {
            if (!string.Equals(_hotkeyFeedbackText, value, StringComparison.Ordinal))
            {
                _hotkeyFeedbackText = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasHotkeyFeedback));
            }
        }
    }

    public bool HasHotkeyFeedback => !string.IsNullOrEmpty(_hotkeyFeedbackText);

    public bool IsRecordingHotkey => _isRecordingHotkey;

    /// <summary>
    /// Called by the hotkey recorder: pauses global hotkeys / Win hook while the user records a shortcut.
    /// </summary>
    public void SetHotkeyRecording(bool isRecording)
    {
        if (_isRecordingHotkey == isRecording)
        {
            return;
        }

        _isRecordingHotkey = isRecording;
        OnPropertyChanged(nameof(IsRecordingHotkey));
        try
        {
            _setHotkeyRecordingPaused?.Invoke(isRecording);
        }
        catch
        {
            // Pausing hotkeys is best-effort.
        }
    }

    public void ShowHotkeyValidationMessage(string message) => HotkeyFeedbackText = message ?? string.Empty;

    public bool AddPendingHotkey() => AddCustomHotkey(_pendingHotkeyText);

    public bool AddCustomHotkey(string? hotkeyText)
    {
        var canonical = NormalizeHotkeyText(hotkeyText);
        if (canonical is null)
        {
            HotkeyFeedbackText = T("studio.triggers.hotkeyInvalid");
            return false;
        }

        var list = _config.Activation.CustomHotkeys ??= [];
        if (ContainsHotkey(list, canonical) || ContainsHotkey(SearchConfig.Hotkeys, canonical))
        {
            HotkeyFeedbackText = T("studio.triggers.hotkeyDuplicate");
            return false;
        }

        list.Add(canonical);
        CommitConfigEdit(recomputeLayout: false);
        PendingHotkeyText = string.Empty;
        HotkeyFeedbackText = string.Empty;
        RefreshHotkeyStatuses();
        ScheduleHotkeyStatusRefresh();
        return true;
    }

    public bool RemoveCustomHotkey(string? hotkeyText)
    {
        if (string.IsNullOrWhiteSpace(hotkeyText) || _config.Activation.CustomHotkeys is null)
        {
            return false;
        }

        var removed = _config.Activation.CustomHotkeys.RemoveAll(h => string.Equals(h, hotkeyText, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return false;
        }

        CommitConfigEdit(recomputeLayout: false);
        HotkeyFeedbackText = string.Empty;
        RefreshHotkeyStatuses();
        ScheduleHotkeyStatusRefresh();
        return true;
    }

    public void RefreshHotkeyStatuses()
    {
        IReadOnlyList<HotkeyRegistrationResult> statuses;
        try
        {
            statuses = _getHotkeyStatuses?.Invoke() ?? [];
        }
        catch
        {
            statuses = [];
        }

        CustomHotkeys.Clear();
        foreach (var hotkey in _config.Activation.CustomHotkeys ?? [])
        {
            if (string.IsNullOrWhiteSpace(hotkey))
            {
                continue;
            }

            CustomHotkeys.Add(CreateHotkeyItem(hotkey, statuses));
        }

        OnPropertyChanged(nameof(HasCustomHotkeys));
        RefreshSearchHotkeyStatuses();
    }

    private CustomHotkeyItemViewModel CreateHotkeyItem(string hotkey, IReadOnlyList<HotkeyRegistrationResult> statuses)
    {
        var canonical = NormalizeHotkeyText(hotkey) ?? hotkey;
        var status = statuses.FirstOrDefault(s =>
            string.Equals(s.HotkeyText, hotkey, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(NormalizeHotkeyText(s.HotkeyText) ?? s.HotkeyText, canonical, StringComparison.OrdinalIgnoreCase));

        var isRegistered = status?.IsRegistered ?? true;
        var statusText = isRegistered ? T("common.active") : T("common.conflict");
        var tooltip = isRegistered
            ? T("common.active")
            : !string.IsNullOrWhiteSpace(status?.ErrorReasonKey)
                ? T(status.ErrorReasonKey!)
                : T("studio.triggers.hotkeyConflictTooltip");

        return new CustomHotkeyItemViewModel(hotkey, isRegistered, statusText, tooltip);
    }

    private void RefreshSearchHotkeyStatuses()
    {
        IReadOnlyList<HotkeyRegistrationResult> statuses;
        try
        {
            statuses = _getSearchHotkeyStatuses?.Invoke() ?? [];
        }
        catch
        {
            statuses = [];
        }

        SearchHotkeys.Clear();
        foreach (var hotkey in SearchConfig.Hotkeys ?? [])
        {
            if (!string.IsNullOrWhiteSpace(hotkey))
            {
                SearchHotkeys.Add(CreateHotkeyItem(hotkey, statuses));
            }
        }

        OnPropertyChanged(nameof(HasSearchHotkeys));
    }

    private void ScheduleHotkeyStatusRefresh()
    {
        if (_getHotkeyStatuses is null && _getSearchHotkeyStatuses is null)
        {
            return;
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        dispatcher?.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (!_disposed)
            {
                RefreshHotkeyStatuses();
            }
        }));
    }

    private static string? NormalizeHotkeyText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (HotkeyTextFormatter.TryCanonicalize(text, out var canonical))
        {
            return canonical;
        }

        if (HotkeyParser.TryParse(text, out var descriptor) &&
            (HotkeyTextFormatter.IsFunctionKey(descriptor.VirtualKey) || descriptor.Ctrl || descriptor.Alt || descriptor.Shift || descriptor.Win))
        {
            return descriptor.CanonicalText;
        }

        return null;
    }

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
            if (_suppressMonitorSelection)
            {
                return;
            }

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

    // --- Quick Search ---

    private SearchConfig SearchConfig => _config.Search ??= new SearchConfig();

    public bool SearchEnabled
    {
        get => SearchConfig.Enabled;
        set
        {
            if (SearchConfig.Enabled != value)
            {
                SearchConfig.Enabled = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
                ScheduleHotkeyStatusRefresh();
            }
        }
    }

    public bool HasSearchHotkeys => SearchHotkeys.Count > 0;

    public string PendingSearchHotkeyText
    {
        get => _pendingSearchHotkeyText;
        set
        {
            var next = value ?? string.Empty;
            if (!string.Equals(_pendingSearchHotkeyText, next, StringComparison.Ordinal))
            {
                _pendingSearchHotkeyText = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CanAddPendingSearchHotkey));
                if (next.Length > 0)
                {
                    SearchHotkeyFeedbackText = string.Empty;
                }
            }
        }
    }

    public bool CanAddPendingSearchHotkey => !string.IsNullOrWhiteSpace(_pendingSearchHotkeyText);

    public string SearchHotkeyFeedbackText
    {
        get => _searchHotkeyFeedbackText;
        private set
        {
            if (!string.Equals(_searchHotkeyFeedbackText, value, StringComparison.Ordinal))
            {
                _searchHotkeyFeedbackText = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSearchHotkeyFeedback));
            }
        }
    }

    public bool HasSearchHotkeyFeedback => !string.IsNullOrEmpty(_searchHotkeyFeedbackText);

    public bool AddPendingSearchHotkey() => AddSearchHotkey(_pendingSearchHotkeyText);

    public bool AddSearchHotkey(string? hotkeyText)
    {
        var canonical = NormalizeHotkeyText(hotkeyText);
        if (canonical is null)
        {
            SearchHotkeyFeedbackText = T("studio.triggers.hotkeyInvalid");
            return false;
        }

        var list = SearchConfig.Hotkeys ??= [];
        if (ContainsHotkey(list, canonical) || ContainsHotkey(_config.Activation.CustomHotkeys, canonical))
        {
            SearchHotkeyFeedbackText = T("studio.triggers.hotkeyDuplicate");
            return false;
        }

        list.Add(canonical);
        CommitConfigEdit(recomputeLayout: false);
        PendingSearchHotkeyText = string.Empty;
        SearchHotkeyFeedbackText = string.Empty;
        RefreshSearchHotkeyStatuses();
        ScheduleHotkeyStatusRefresh();
        return true;
    }

    public bool RemoveSearchHotkey(string? hotkeyText)
    {
        if (string.IsNullOrWhiteSpace(hotkeyText) || SearchConfig.Hotkeys is null)
        {
            return false;
        }

        var removed = SearchConfig.Hotkeys.RemoveAll(h => string.Equals(h, hotkeyText, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return false;
        }

        CommitConfigEdit(recomputeLayout: false);
        SearchHotkeyFeedbackText = string.Empty;
        RefreshSearchHotkeyStatuses();
        ScheduleHotkeyStatusRefresh();
        return true;
    }

    public string FileSearchPrefix
    {
        get => SearchConfig.FileSearchPrefix == " " ? " " : "/";
        set
        {
            var next = value == " " ? " " : "/";
            if (!string.Equals(SearchConfig.FileSearchPrefix, next, StringComparison.Ordinal))
            {
                SearchConfig.FileSearchPrefix = next;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsFilePrefixSlash));
                OnPropertyChanged(nameof(IsFilePrefixSpace));
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public bool IsFilePrefixSlash
    {
        get => FileSearchPrefix == "/";
        set
        {
            if (value)
            {
                FileSearchPrefix = "/";
            }
        }
    }

    public bool IsFilePrefixSpace
    {
        get => FileSearchPrefix == " ";
        set
        {
            if (value)
            {
                FileSearchPrefix = " ";
            }
        }
    }

    public bool UseEverythingIpc
    {
        get => SearchConfig.UseEverythingIpc;
        set
        {
            if (SearchConfig.UseEverythingIpc != value)
            {
                SearchConfig.UseEverythingIpc = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
                RefreshEverythingAvailability();
            }
        }
    }

    public bool UseWindowsSearchFallback
    {
        get => SearchConfig.UseWindowsSearchFallback;
        set
        {
            if (SearchConfig.UseWindowsSearchFallback != value)
            {
                SearchConfig.UseWindowsSearchFallback = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public bool SaveSearchHistory
    {
        get => SearchConfig.SaveHistory;
        set
        {
            if (SearchConfig.SaveHistory != value)
            {
                SearchConfig.SaveHistory = value;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    public int SearchMaxResults
    {
        get => Math.Clamp(SearchConfig.MaxResults, MinSearchResults, MaxSearchResults);
        set
        {
            var clamped = Math.Clamp(value, MinSearchResults, MaxSearchResults);
            if (SearchConfig.MaxResults != clamped)
            {
                SearchConfig.MaxResults = clamped;
                OnPropertyChanged();
                CommitConfigEdit(recomputeLayout: false);
            }
        }
    }

    /// <summary>Last on-demand Everything probe result (refreshed when the Triggers tab opens or the toggle changes).</summary>
    public bool IsEverythingAvailable => _isEverythingRunning;

    public string EverythingStatusText =>
        _isEverythingRunning ? T("studio.triggers.everythingDetected") : T("studio.triggers.everythingNotRunning");

    public void RefreshEverythingAvailability()
    {
        bool available;
        try
        {
            available = _isEverythingAvailable?.Invoke() ?? false;
        }
        catch
        {
            available = false;
        }

        if (_isEverythingRunning != available)
        {
            _isEverythingRunning = available;
            OnPropertyChanged(nameof(IsEverythingAvailable));
        }

        OnPropertyChanged(nameof(EverythingStatusText));
    }

    // --- System section ---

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

    public string SelectedLanguageCode
    {
        get => string.IsNullOrWhiteSpace(_config.UiLanguage) ? "auto" : _config.UiLanguage.Trim();
        set
        {
            if (_suppressLanguageSelection || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var next = value.Trim();
            if (string.Equals(SelectedLanguageCode, next, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _config.UiLanguage = next;
            OnPropertyChanged();
            CommitConfigEdit(recomputeLayout: false);
            ApplyUiLanguage(next);
        }
    }

    private void ApplyUiLanguage(string languageSetting)
    {
        try
        {
            if (_localization is not null && !ReferenceEquals(_localization, LocalizationManager.Instance.Service))
            {
                _localization.SetLanguage(languageSetting);
            }

            LocalizationManager.Instance.SetLanguage(languageSetting);
        }
        catch
        {
            // Language switching must never crash Studio.
        }
    }

    private IReadOnlyList<LocaleInfo> GetAvailableLocales()
    {
        try
        {
            var locales = _localization?.AvailableLocales ?? LocalizationManager.Instance.AvailableLocales;
            return locales ?? [];
        }
        catch
        {
            return [];
        }
    }

    private void RebuildLanguageOptions()
    {
        var locales = GetAvailableLocales();
        var desired = new List<(string Code, string Name)>
        {
            ("auto", F("studio.system.languageAuto", ResolveAutoLanguageName(locales)))
        };

        foreach (var locale in locales)
        {
            if (!string.IsNullOrWhiteSpace(locale.Code) && desired.All(d => !string.Equals(d.Code, locale.Code, StringComparison.OrdinalIgnoreCase)))
            {
                desired.Add((locale.Code, locale.DisplayName));
            }
        }

        var sameCodes = desired.Count == LanguageOptions.Count &&
                        desired.Select(d => d.Code).SequenceEqual(LanguageOptions.Select(o => o.Code), StringComparer.OrdinalIgnoreCase);

        if (sameCodes)
        {
            for (var i = 0; i < desired.Count; i++)
            {
                LanguageOptions[i].DisplayName = desired[i].Name;
            }

            return;
        }

        _suppressLanguageSelection = true;
        try
        {
            LanguageOptions.Clear();
            foreach (var (code, name) in desired)
            {
                LanguageOptions.Add(new LanguageOption(code, name));
            }
        }
        finally
        {
            _suppressLanguageSelection = false;
        }

        OnPropertyChanged(nameof(SelectedLanguageCode));
    }

    private static string ResolveAutoLanguageName(IReadOnlyList<LocaleInfo> locales)
    {
        var culture = CultureInfo.CurrentUICulture;
        var match = locales.FirstOrDefault(l => string.Equals(l.Code, culture.Name, StringComparison.OrdinalIgnoreCase)) ??
                    locales.FirstOrDefault(l => string.Equals(l.Code, culture.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase)) ??
                    locales.FirstOrDefault(l => string.Equals(l.Code, "en", StringComparison.OrdinalIgnoreCase));
        return match?.NativeName ?? "English";
    }

    public void OpenLocalesFolder()
    {
        var directory = _localization?.UserLocalesDirectory ?? LocalizationManager.Instance.UserLocalesDirectory;
        Directory.CreateDirectory(directory);
        OpenInExplorer(directory);
    }

    public void ReloadLocales()
    {
        if (_localization is not null && !ReferenceEquals(_localization, LocalizationManager.Instance.Service))
        {
            _localization.ReloadLocales();
        }

        LocalizationManager.Instance.ReloadLocales();
        RebuildLanguageOptions();
    }

    public void OpenLogFile()
    {
        if (!string.IsNullOrWhiteSpace(_logFilePath) && File.Exists(_logFilePath))
        {
            Process.Start(new ProcessStartInfo(_logFilePath) { UseShellExecute = true });
            return;
        }

        var directory = !string.IsNullOrWhiteSpace(_logFilePath)
            ? Path.GetDirectoryName(_logFilePath)
            : null;
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            directory = _configStore.ConfigDirectory;
        }

        Directory.CreateDirectory(directory);
        OpenInExplorer(directory);
    }

    private static void OpenInExplorer(string directory)
    {
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{directory}\"") { UseShellExecute = true });
    }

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

        NotifyMenuLevelChanged();
        NotifySlotSelectionChanged();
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
                _menuSession.CurrentNode.Slices.Add(CreateLocalizedEmptySlot());
            }
            CommitConfigEdit(recomputeLayout: false);
        }

        RebuildSliceRows();
        _selectedSlotIndex = Slices.Count > 0 ? 0 : -1;
        NotifyMenuLevelChanged();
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
        NotifyMenuLevelChanged();
        NotifySlotSelectionChanged();
        RecomputeGeometry(notifyCanvas: true);
        return true;
    }

    public bool NavigateToDepth(int depth)
    {
        if (!_menuSession.NavigateToDepth(depth))
        {
            return false;
        }

        RebuildSliceRows();
        _selectedSlotIndex = Slices.Count > 0 ? 0 : -1;
        NotifyMenuLevelChanged();
        NotifySlotSelectionChanged();
        RecomputeGeometry(notifyCanvas: true);
        return true;
    }

    public void ClearExternalDropHighlights()
    {
        IsBackDropTargetHighlighted = false;
        foreach (var segment in BreadcrumbSegments)
        {
            segment.IsDropTargetHighlighted = false;
        }
    }

    private void RebuildBreadcrumbSegments()
    {
        BreadcrumbSegments.Clear();
        var crumbs = _menuSession.Breadcrumbs;
        for (var i = 0; i < crumbs.Count; i++)
        {
            BreadcrumbSegments.Add(new BreadcrumbSegmentViewModel(
                depth: i,
                title: crumbs[i],
                isCurrent: i == crumbs.Count - 1,
                showSeparator: i > 0));
        }
    }

    private void NotifyMenuLevelChanged()
    {
        RebuildBreadcrumbSegments();
        OnPropertyChanged(nameof(CurrentMenuNode));
        OnPropertyChanged(nameof(Breadcrumbs));
        OnPropertyChanged(nameof(BreadcrumbText));
        OnPropertyChanged(nameof(CanGoBack));
    }

    // --- Slot Operations ---

    public bool AddSlot()
    {
        var slices = _menuSession.CurrentNode.Slices;
        if (slices.Count >= MaxSlicesPerMenu)
        {
            return false;
        }

        slices.Add(CreateLocalizedEmptySlot());
        RebuildSliceRows();
        _selectedSlotIndex = slices.Count - 1;
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: true);
        StatusMessage = T("studio.wheel.statusAdded");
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
        StatusMessage = T("studio.wheel.statusRemoved");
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

    /// <summary>
    /// Moves a slice from one position to another on the current menu level (Wheel Settings only).
    /// </summary>
    public bool ReorderSlot(int fromIndex, int toIndex)
    {
        if (!IsWheelSettingsActive)
        {
            return false;
        }

        var slices = _menuSession.CurrentNode.Slices;
        if (!MenuTreeOperations.ReorderSlice(slices, fromIndex, toIndex))
        {
            return false;
        }

        RebuildSliceRows();
        _selectedSlotIndex = toIndex;
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: true);
        StatusMessage = F("studio.wheel.statusReordered", fromIndex + 1, toIndex + 1);
        return true;
    }

    /// <summary>
    /// Moves a non-empty slice into a submenu on the current menu level (Wheel Settings only).
    /// </summary>
    public bool MoveSlotIntoSubmenu(int fromIndex, int targetSubmenuIndex)
    {
        if (!IsWheelSettingsActive)
        {
            return false;
        }

        var slices = _menuSession.CurrentNode.Slices;
        if (fromIndex < 0 || fromIndex >= slices.Count ||
            targetSubmenuIndex < 0 || targetSubmenuIndex >= slices.Count)
        {
            return false;
        }

        var movedLabel = ResolveDisplayLabel(slices[fromIndex]);
        var targetLabel = ResolveDisplayLabel(slices[targetSubmenuIndex]);
        var result = MenuTreeOperations.MoveSliceIntoSubmenu(
            slices,
            fromIndex,
            targetSubmenuIndex,
            CreateLocalizedEmptySlot,
            MinSlicesPerMenu,
            MaxSlicesPerMenu);

        if (result.Outcome == MenuMoveOutcome.TargetFull)
        {
            StatusMessage = F("studio.wheel.statusSubmenuFull", targetLabel, MaxSlicesPerMenu);
            return false;
        }

        if (result.Outcome != MenuMoveOutcome.Moved)
        {
            return false;
        }

        RebuildSliceRows();
        _selectedSlotIndex = result.RemainingSelectedIndex;
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: true);
        StatusMessage = F("studio.wheel.statusMovedToSubmenu", movedLabel, targetLabel);
        return true;
    }

    /// <summary>
    /// Moves a non-empty slice from the current submenu up to an ancestor level (Wheel Settings only).
    /// </summary>
    public bool MoveSlotToDepth(int fromIndex, int targetDepth)
    {
        if (!IsWheelSettingsActive)
        {
            return false;
        }

        var slices = _menuSession.CurrentNode.Slices;
        if (fromIndex < 0 || fromIndex >= slices.Count)
        {
            return false;
        }

        var movedLabel = ResolveDisplayLabel(slices[fromIndex]);
        var targetTitle = _menuSession.GetNodeAtDepth(targetDepth)?.Title;
        if (string.IsNullOrWhiteSpace(targetTitle))
        {
            targetTitle = T("defaults.rootTitle");
        }

        var result = MenuTreeOperations.MoveSliceToAncestor(
            _menuSession,
            fromIndex,
            targetDepth,
            CreateLocalizedEmptySlot,
            MinSlicesPerMenu,
            MaxSlicesPerMenu);

        if (result.Outcome == MenuMoveOutcome.TargetFull)
        {
            StatusMessage = F("studio.wheel.statusTargetLevelFull", targetTitle, MaxSlicesPerMenu);
            return false;
        }

        if (result.Outcome != MenuMoveOutcome.Moved)
        {
            return false;
        }

        RebuildSliceRows();
        _selectedSlotIndex = result.RemainingSelectedIndex;
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: true);
        StatusMessage = F("studio.wheel.statusMovedToParent", movedLabel, targetTitle);
        return true;
    }

    /// <summary>
    /// Moves a non-empty slice from the current submenu up to its immediate parent menu (Wheel Settings only).
    /// </summary>
    public bool MoveSlotToParent(int fromIndex) => MoveSlotToDepth(fromIndex, _menuSession.Depth - 1);

    private string ResolveDisplayLabel(SliceItem item) =>
        string.IsNullOrWhiteSpace(item.Label) ? T("defaults.untitled") : item.Label;

    public void ConvertSelectedToSubmenu()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        SelectedSlotActionType = ActionType.Submenu;
        StatusMessage = T("studio.wheel.statusSubmenuCreated");
    }

    public void ClearSelectedToEmpty()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        SelectedSlotActionType = ActionType.Empty;
        StatusMessage = T("studio.wheel.statusCleared");
    }

    public void BrowseTargetFile()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = TrimEllipsis(T("studio.wheel.browseFile")),
            Filter = "*.exe;*.lnk;*.bat;*.cmd;*.url|*.exe;*.lnk;*.bat;*.cmd;*.url|*.*|*.*",
            CheckFileExists = true,
            DereferenceLinks = false
        };

        if (dialog.ShowDialog() == true)
        {
            ConfigureSliceFromPath(SelectedSlot, dialog.FileName);
            RefreshSlotRow(_selectedSlotIndex);
            NotifySelectedSlotFields();
            CommitConfigEdit(recomputeLayout: false);
            StatusMessage = F("studio.wheel.statusTaskbarAssigned", SelectedSlot.Label, _selectedSlotIndex + 1);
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
            Title = TrimEllipsis(T("studio.wheel.browseFolder"))
        };

        if (dialog.ShowDialog() == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            ConfigureSliceFromPath(SelectedSlot, dialog.FolderName);
            RefreshSlotRow(_selectedSlotIndex);
            NotifySelectedSlotFields();
            CommitConfigEdit(recomputeLayout: false);
            StatusMessage = F("studio.wheel.statusTaskbarAssigned", SelectedSlot.Label, _selectedSlotIndex + 1);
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
            Title = T("studio.wheel.customIcon"),
            Filter = "*.png;*.ico|*.png;*.ico|*.*|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() == true)
        {
            SelectedSlotIconPath = dialog.FileName;
        }
    }

    public void ClearCustomIcon()
    {
        if (SelectedSlot is null)
        {
            return;
        }

        SelectedSlotIconPath = null;
    }

    private static string TrimEllipsis(string text) => text.TrimEnd('.', '…', ' ');

    // --- Taskbar Apps Picker (Running + Pinned) ---

    public void SetTaskbarFilter(TaskbarAppFilter filter) => SelectedTaskbarFilter = filter;

    public void RefreshTaskbarApps(bool updateStatus = true)
    {
        _allTaskbarApps.Clear();

        if (_taskbarAppsDiscovery is not null)
        {
            IReadOnlyList<DiscoveredTaskbarApp> discovered;
            try
            {
                discovered = _taskbarAppsDiscovery.GetTaskbarApps();
            }
            catch
            {
                discovered = [];
            }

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

                    ImageSource? icon = null;
                    try
                    {
                        icon = IconResolver?.Invoke(probeSlice);
                    }
                    catch
                    {
                        icon = null;
                    }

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
                        Subtitle = string.IsNullOrWhiteSpace(app.Subtitle) ? app.Target : app.Subtitle,
                        Icon = icon
                    };
                    merged[key] = candidate;
                    _allTaskbarApps.Add(candidate);
                }
            }

            foreach (var candidate in _allTaskbarApps)
            {
                candidate.RefreshBadge(T);
            }
        }

        ApplyTaskbarAppsFilter();
        OnPropertyChanged(nameof(TaskbarAllCount));
        OnPropertyChanged(nameof(TaskbarRunningCount));
        OnPropertyChanged(nameof(TaskbarPinnedCount));
        OnPropertyChanged(nameof(TaskbarFilterAllLabel));
        OnPropertyChanged(nameof(TaskbarFilterRunningLabel));
        OnPropertyChanged(nameof(TaskbarFilterPinnedLabel));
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
        StatusMessage = F("studio.wheel.statusTaskbarAssigned", candidate.DisplayName, _selectedSlotIndex + 1);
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
                return false;
            }

            slices.Add(CreateLocalizedEmptySlot());
            targetIndex = slices.Count - 1;
            addedNewSlot = true;
        }

        ApplyTaskbarCandidateToSlice(slices[targetIndex], candidate);
        RebuildSliceRows();
        _selectedSlotIndex = targetIndex;
        NotifySlotSelectionChanged();
        CommitConfigEdit(recomputeLayout: addedNewSlot);
        StatusMessage = F("studio.wheel.statusTaskbarAdded", candidate.DisplayName);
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
        slice.VectorIconKey = null;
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
            ? F("studio.wheel.statusTaskbarAssigned", slices[slotIndex].Label, slotIndex + 1)
            : F("studio.wheel.statusDropped", assignedCount);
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

    private static bool ContainsHotkey(IEnumerable<string>? hotkeys, string canonical) =>
        hotkeys is not null &&
        hotkeys.Any(h => string.Equals(NormalizeHotkeyText(h) ?? h, canonical, StringComparison.OrdinalIgnoreCase));

    private static void ConfigureSliceFromPath(SliceItem slice, string path)
    {
        slice.Arguments = string.Empty;
        slice.WorkingDirectory = string.Empty;
        slice.IconPath = null;
        slice.VectorIconKey = null;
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
    }

    public void SaveCustomLayoutPreset(string? name = null)
    {
        var targetName = string.IsNullOrWhiteSpace(name) ? NewLayoutPresetName : name;
        if (string.IsNullOrWhiteSpace(targetName))
        {
            targetName = $"{T("common.custom")} {_config.CustomLayoutPresets.Count + 1}";
        }

        var saved = PresetLibrary.SaveCustomLayoutPreset(_config, targetName.Trim(), _config.Layout);
        _config.Layout.ActivePresetName = saved.Name;
        NewLayoutPresetName = string.Empty;
        RefreshPresetCollections();
        CommitConfigEdit(recomputeLayout: false);
        StatusMessage = F("studio.layout.statusPresetSaved", saved.Name);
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
        StatusMessage = T("studio.layout.statusPresetDeleted");
        return true;
    }

    public void ApplyThemePreset(ThemePreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        PresetLibrary.ApplyThemePreset(_config, preset);
        SyncSelectedPresets();
        NotifyThemeProperties();
        CommitConfigEdit(recomputeLayout: false);
    }

    public void SaveCustomThemePreset(string? name = null)
    {
        var targetName = string.IsNullOrWhiteSpace(name) ? NewThemePresetName : name;
        if (string.IsNullOrWhiteSpace(targetName))
        {
            targetName = $"{T("common.custom")} {_config.CustomThemePresets.Count + 1}";
        }

        var saved = PresetLibrary.SaveCustomThemePreset(_config, targetName.Trim(), _config.Theme);
        _config.Theme.PresetName = saved.Name;
        NewThemePresetName = string.Empty;
        RefreshPresetCollections();
        CommitConfigEdit(recomputeLayout: false);
        StatusMessage = F("studio.appearance.statusThemeSaved", saved.Name);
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
        StatusMessage = T("studio.appearance.statusThemeDeleted");
        return true;
    }

    // --- System / Config Operations ---

    public void RefreshMonitors()
    {
        _suppressMonitorSelection = true;
        try
        {
            RebuildMonitorOptions();
        }
        finally
        {
            _suppressMonitorSelection = false;
        }

        OnPropertyChanged(nameof(PinnedMonitorDevice));
    }

    private void RebuildMonitorOptions()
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
            var primarySuffix = monitor.IsPrimary ? "  ★" : string.Empty;
            var name = string.IsNullOrWhiteSpace(monitor.FriendlyName) ? monitor.DeviceName : monitor.FriendlyName;
            var text = $"{name} · {monitor.BoundsPx.Width}×{monitor.BoundsPx.Height} · {scalePercent}%{primarySuffix}";
            AvailableMonitors.Add(new MonitorOption(monitor.DeviceName, text));
        }

        if (!string.IsNullOrWhiteSpace(_config.Display.PinnedMonitorDevice) &&
            AvailableMonitors.All(m => !string.Equals(m.DeviceName, _config.Display.PinnedMonitorDevice, StringComparison.OrdinalIgnoreCase)))
        {
            AvailableMonitors.Add(new MonitorOption(
                _config.Display.PinnedMonitorDevice,
                $"{_config.Display.PinnedMonitorDevice} · {T("common.notFound")}"));
        }
    }

    public bool ExportProfile()
    {
        var dialog = new SaveFileDialog
        {
            Title = TrimEllipsis(T("studio.system.exportProfile")),
            Filter = "JSON (*.json)|*.json|*.*|*.*",
            FileName = "CyberLaunch-profile.json",
            DefaultExt = ".json",
            AddExtension = true
        };

        if (dialog.ShowDialog() != true)
        {
            return false;
        }

        if (_portabilityService is not null)
        {
            _portabilityService.ExportPortable(dialog.FileName, _config, AppVersion);
        }
        else
        {
            _configStore.ExportTo(dialog.FileName, _config);
        }

        StatusMessage = T("studio.system.statusExported");
        return true;
    }

    /// <summary>
    /// Imports a portable (or legacy) profile, applies it immediately and returns the import report
    /// (null when the user cancels the file dialog). Exceptions propagate to the caller for UI display.
    /// </summary>
    public ConfigImportReport? ImportProfile()
    {
        var dialog = new OpenFileDialog
        {
            Title = TrimEllipsis(T("studio.system.importProfile")),
            Filter = "JSON (*.json)|*.json|*.*|*.*",
            CheckFileExists = true
        };

        if (dialog.ShowDialog() != true)
        {
            return null;
        }

        return ImportProfileFrom(dialog.FileName);
    }

    public ConfigImportReport ImportProfileFrom(string sourcePath)
    {
        ConfigImportReport report;
        if (_portabilityService is not null)
        {
            IReadOnlyList<MonitorInfo> monitors;
            try
            {
                monitors = _monitorService.GetMonitors();
            }
            catch
            {
                monitors = [];
            }

            var iconsDirectory = Path.Combine(_configStore.ConfigDirectory, "icons");
            report = _portabilityService.ImportPortable(sourcePath, monitors, iconsDirectory);
        }
        else
        {
            report = BuildLocalImportReport(_configStore.ImportFrom(sourcePath));
        }

        ReplaceEntireConfig(report.Config);
        RefreshHotkeyStatuses();

        var conflictIssues = CustomHotkeys
            .Where(h => !h.IsRegistered)
            .Where(h => report.Issues.All(i => i.Kind != ImportIssueKind.HotkeyConflict ||
                                               !string.Equals(i.Target, h.HotkeyText, StringComparison.OrdinalIgnoreCase)))
            .Select(h => new ImportIssue(
                ImportIssueKind.HotkeyConflict,
                ImportIssueSeverity.Warning,
                null,
                null,
                h.HotkeyText,
                "studio.import.issueHotkeyConflict"))
            .ToList();

        if (conflictIssues.Count > 0)
        {
            report = report with { Issues = report.Issues.Concat(conflictIssues).ToList() };
        }

        StatusMessage = F("studio.system.statusImported", report.ValidSlots, report.TotalSlots);
        return report;
    }

    private ConfigImportReport BuildLocalImportReport(AppConfig imported)
    {
        var normalized = ConfigValidator.Normalize(imported);
        var issues = new List<ImportIssue>();
        var total = 0;
        var valid = 0;

        void Walk(IEnumerable<SliceItem> slices, string menuPath)
        {
            foreach (var slice in slices)
            {
                if (slice.ActionType == ActionType.Submenu)
                {
                    Walk(slice.Children ?? [], $"{menuPath} › {slice.Label}");
                    continue;
                }

                if (slice.ActionType == ActionType.Empty)
                {
                    continue;
                }

                total++;
                if (_sliceValidator is null)
                {
                    valid++;
                    continue;
                }

                SliceValidationResult result;
                try
                {
                    result = _sliceValidator.ValidateSlice(slice);
                }
                catch
                {
                    result = new SliceValidationResult(SliceValidationStatus.Valid);
                }

                switch (result.Status)
                {
                    case SliceValidationStatus.MissingTarget:
                        issues.Add(new ImportIssue(ImportIssueKind.MissingTarget, ImportIssueSeverity.Warning, menuPath, slice.Label, slice.Target, "studio.import.issueMissingTarget", result.Detail));
                        break;
                    case SliceValidationStatus.InvalidTarget:
                        issues.Add(new ImportIssue(ImportIssueKind.InvalidTarget, ImportIssueSeverity.Warning, menuPath, slice.Label, slice.Target, "studio.import.issueInvalidTarget", result.Detail));
                        break;
                    case SliceValidationStatus.MissingIcon:
                        valid++;
                        issues.Add(new ImportIssue(ImportIssueKind.MissingIcon, ImportIssueSeverity.Info, menuPath, slice.Label, slice.IconPath, "studio.import.issueMissingIcon", result.Detail));
                        break;
                    default:
                        valid++;
                        break;
                }
            }
        }

        Walk(normalized.RootMenu.Slices, normalized.RootMenu.Title);
        return new ConfigImportReport(normalized, total, valid, 0, 0, issues);
    }

    public void OpenConfigFolder()
    {
        Directory.CreateDirectory(_configStore.ConfigDirectory);
        OpenInExplorer(_configStore.ConfigDirectory);
    }

    public void ResetToDefaults()
    {
        var defaults = ConfigValidator.Normalize(DefaultConfigFactory.CreateDefault());
        ReplaceEntireConfig(defaults);
        RefreshHotkeyStatuses();
        StatusMessage = T("studio.system.statusReset");
    }

    private void ReplaceEntireConfig(AppConfig nextConfig)
    {
        var previousLanguage = SelectedLanguageCode;
        _config = ConfigValidator.Normalize(nextConfig);
        if (_onConfigChanged is null)
        {
            _configStore.Save(_config);
        }

        _menuSession.ResetToRoot(_config.RootMenu);
        RefreshAllCollections();
        RecomputeGeometry(notifyCanvas: true);
        SyncSelectedSlotAccentText();
        SyncVectorIconSelection();
        RefreshEverythingAvailability();

        OnPropertyChanged(string.Empty);
        _onConfigReloaded?.Invoke(_config);
        _onConfigChanged?.Invoke(_config);
        VisualPreviewChanged?.Invoke(this, EventArgs.Empty);

        if (!string.Equals(previousLanguage, SelectedLanguageCode, StringComparison.OrdinalIgnoreCase))
        {
            ApplyUiLanguage(SelectedLanguageCode);
        }
    }

    private void RefreshAllCollections()
    {
        RebuildSliceRows();
        RebuildBreadcrumbSegments();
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
            Slices.Add(new SliceSlotItemViewModel(i, items[i], T, IconResolver, _sliceValidator));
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
            ThemeCards.Clear();
            foreach (var preset in PresetLibrary.GetAllThemePresets(_config))
            {
                ThemePresets.Add(preset);
                ThemeCards.Add(new ThemeCardViewModel(preset));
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

            foreach (var card in ThemeCards)
            {
                card.IsActive = string.Equals(card.Name, _config.Theme.PresetName, StringComparison.OrdinalIgnoreCase);
            }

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
        if (_onConfigChanged is null)
        {
            _configStore.Save(_config);
        }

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
        OnPropertyChanged(nameof(ActivePatternKind));
        OnPropertyChanged(nameof(ActivePatternName));
        OnPropertyChanged(nameof(ActivePatternText));
        if (notifyCanvas)
        {
            VisualPreviewChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private SliceItem CreateLocalizedEmptySlot()
    {
        var slot = DefaultConfigFactory.CreateEmptySlot();
        slot.Label = T("defaults.emptySlot");
        return slot;
    }

    private bool IsPlaceholderLabel(string? label) =>
        string.IsNullOrWhiteSpace(label) ||
        string.Equals(label, T("defaults.emptySlot"), StringComparison.Ordinal) ||
        LegacyEmptyLabels.Contains(label, StringComparer.Ordinal);

    private void ApplyActionTypeChange(SliceItem item, ActionType nextType)
    {
        var wasPlaceholder = IsPlaceholderLabel(item.Label);
        item.ActionType = nextType;
        switch (nextType)
        {
            case ActionType.Empty:
                item.Label = T("defaults.emptySlot");
                item.Target = string.Empty;
                item.Arguments = string.Empty;
                item.WorkingDirectory = string.Empty;
                item.IconPath = null;
                item.VectorIconKey = null;
                item.AccentOverride = null;
                item.Children = null;
                break;

            case ActionType.Submenu:
                if (wasPlaceholder)
                {
                    item.Label = T("enums.ActionType.Submenu");
                }
                item.Target = string.Empty;
                item.Arguments = string.Empty;
                item.WorkingDirectory = string.Empty;
                item.Children ??= [];
                while (item.Children.Count < MinSlicesPerMenu)
                {
                    item.Children.Add(CreateLocalizedEmptySlot());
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
                if (wasPlaceholder)
                {
                    item.Label = GetDefaultSystemCommandLabel(cmd);
                }
                break;

            default:
                item.Children = null;
                if (wasPlaceholder)
                {
                    item.Label = T("defaults.untitled");
                }
                break;
        }
    }

    private string GetDefaultSystemCommandLabel(SystemCommandKind command) => command switch
    {
        SystemCommandKind.Lock => T("defaults.sysLock"),
        SystemCommandKind.Sleep => T("defaults.sysSleep"),
        SystemCommandKind.TaskManager => T("defaults.sysTaskManager"),
        SystemCommandKind.OpenWindowsSettings => T("defaults.sysOpenSettings"),
        SystemCommandKind.RunDialog => T("defaults.sysRunDialog"),
        SystemCommandKind.RestartExplorer => T("defaults.sysRestartExplorer"),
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
        OnPropertyChanged(nameof(CanConvertToSubmenu));
        OnPropertyChanged(nameof(IsSystemCommandSelected));
        OnPropertyChanged(nameof(IsEmptySlotSelected));
        OnPropertyChanged(nameof(CanClearSlot));
        OnPropertyChanged(nameof(ShowTargetFields));
        OnPropertyChanged(nameof(ShowBrowseTargetButtons));
        OnPropertyChanged(nameof(ShowLaunchArgsFields));
        OnPropertyChanged(nameof(ShowAdvancedSlotOptions));
        OnPropertyChanged(nameof(SelectedSlotIsTargetMissing));
        OnPropertyChanged(nameof(SelectedSlotNumberText));
        OnPropertyChanged(nameof(SelectedSlotIcon));
        OnPropertyChanged(nameof(SelectedSlotLabel));
        OnPropertyChanged(nameof(SelectedSlotActionType));
        OnPropertyChanged(nameof(SelectedSlotTarget));
        OnPropertyChanged(nameof(SelectedSlotArguments));
        OnPropertyChanged(nameof(SelectedSlotWorkingDirectory));
        OnPropertyChanged(nameof(SelectedSlotIconPath));
        OnPropertyChanged(nameof(SelectedSystemCommandKind));
        OnPropertyChanged(nameof(SelectedSlotAccentOverride));
        OnPropertyChanged(nameof(HasSelectedSlotAccent));
        OnPropertyChanged(nameof(SelectedSlotAccentPreview));
        OnPropertyChanged(nameof(SelectedSlotVectorIconKey));
        OnPropertyChanged(nameof(IsVectorIconAuto));
        OnPropertyChanged(nameof(HasSelectedSlotVectorIcon));
        OnPropertyChanged(nameof(SelectedSlotVectorGeometry));
        SyncSelectedSlotAccentText();
        SyncVectorIconSelection();
    }

    private void NotifyContextualLayoutFlags()
    {
        OnPropertyChanged(nameof(IsCircularWheelMode));
        OnPropertyChanged(nameof(IsAdaptivePolygonMode));
        OnPropertyChanged(nameof(ShowAngularGap));
        OnPropertyChanged(nameof(ShowItemGap));
        OnPropertyChanged(nameof(ActivePatternKind));
        OnPropertyChanged(nameof(ActivePatternName));
        OnPropertyChanged(nameof(ActivePatternText));
    }

    private void NotifyLayoutProperties()
    {
        OnPropertyChanged(nameof(Layout));
        OnPropertyChanged(nameof(LayoutMode));
        NotifyContextualLayoutFlags();
        OnPropertyChanged(nameof(OuterRadiusDip));
        OnPropertyChanged(nameof(InnerRadiusDip));
        OnPropertyChanged(nameof(ItemGapDip));
        OnPropertyChanged(nameof(AngularGapDeg));
        OnPropertyChanged(nameof(CornerRadiusDip));
        OnPropertyChanged(nameof(StartAngleOffsetDeg));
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
        OnPropertyChanged(nameof(ShowDigitBadges));
        OnPropertyChanged(nameof(SelectedSlotAccentPreview));
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        if (propertyName == nameof(SelectedSlotIcon))
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowSelectedSlotImage)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowSelectedSlotPlaceholder)));
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        LocalizationManager.Instance.LanguageChanged -= OnLanguageChanged;
        if (_subscribedToLocalService && _localization is not null)
        {
            _localization.LanguageChanged -= OnLanguageChanged;
        }

        if (_isRecordingHotkey)
        {
            SetHotkeyRecording(false);
        }
    }
}
