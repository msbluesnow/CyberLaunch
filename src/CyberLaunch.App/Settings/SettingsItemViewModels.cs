using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using CyberLaunch.App.Overlay.Controls;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.App.Settings;

/// <summary>
/// Localized enum option for ComboBoxes / segmented selectors. DisplayName updates live on language change
/// (bind with DisplayMemberPath="DisplayName" so the closed selection box refreshes too).
/// </summary>
public sealed class EnumOption<T> : INotifyPropertyChanged where T : struct, Enum
{
    private string _displayName;

    public EnumOption(T value, string displayName)
    {
        Value = value;
        _displayName = displayName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public T Value { get; }
    public string LocalizationKey => $"enums.{typeof(T).Name}.{Value}";

    public string DisplayName
    {
        get => _displayName;
        private set
        {
            if (!string.Equals(_displayName, value, StringComparison.Ordinal))
            {
                _displayName = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
            }
        }
    }

    public void Refresh(Func<string, string> translate) => DisplayName = translate(LocalizationKey);

    public override string ToString() => DisplayName;
}

public sealed record MonitorOption(string? DeviceName, string DisplayText)
{
    public override string ToString() => DisplayText;
}

public sealed class LanguageOption : INotifyPropertyChanged
{
    private string _displayName;

    public LanguageOption(string code, string displayName)
    {
        Code = code;
        _displayName = displayName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Code { get; }

    public string DisplayName
    {
        get => _displayName;
        set
        {
            if (!string.Equals(_displayName, value, StringComparison.Ordinal))
            {
                _displayName = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
            }
        }
    }

    public override string ToString() => DisplayName;
}

public enum SlotDropHighlight
{
    None,
    Reorder,
    MoveIntoSubmenu
}

public sealed class BreadcrumbSegmentViewModel : INotifyPropertyChanged
{
    private bool _isDropTargetHighlighted;

    public BreadcrumbSegmentViewModel(int depth, string title, bool isCurrent, bool showSeparator)
    {
        Depth = depth;
        Title = title;
        IsCurrent = isCurrent;
        ShowSeparator = showSeparator;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Depth { get; }
    public string Title { get; }
    public bool IsCurrent { get; }
    public bool ShowSeparator { get; }

    public bool IsDropTargetHighlighted
    {
        get => _isDropTargetHighlighted;
        set
        {
            if (_isDropTargetHighlighted != value)
            {
                _isDropTargetHighlighted = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDropTargetHighlighted)));
            }
        }
    }
}

public sealed class SliceSlotItemViewModel : INotifyPropertyChanged
{
    private readonly Func<string, string> _translate;
    private readonly Func<SliceItem, ImageSource?>? _iconResolver;
    private readonly ISliceTargetValidator? _validator;
    private ImageSource? _icon;
    private bool _iconResolved;
    private bool _isTargetMissing;
    private SlotDropHighlight _dropHighlight;

    public SliceSlotItemViewModel(
        int index,
        SliceItem item,
        Func<string, string>? translate = null,
        Func<SliceItem, ImageSource?>? iconResolver = null,
        ISliceTargetValidator? validator = null)
    {
        Index = index;
        Item = item;
        _translate = translate ?? (key => key);
        _iconResolver = iconResolver;
        _validator = validator;
        _isTargetMissing = ComputeIsTargetMissing();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public int Index { get; private set; }
    public SliceItem Item { get; }
    public int DisplayNumber => Index + 1;
    public string Label => string.IsNullOrWhiteSpace(Item.Label) ? _translate("defaults.untitled") : Item.Label;
    public ActionType ActionType => Item.ActionType;
    public bool IsSubmenu => Item.ActionType == ActionType.Submenu;
    public bool IsEmpty => Item.ActionType == ActionType.Empty;

    public string BadgeText => Item.ActionType switch
    {
        ActionType.Empty => string.Empty,
        ActionType.Submenu => $"{_translate("enums.ActionType.Submenu")} · {Item.Children?.Count ?? 0}",
        _ => _translate($"enums.ActionType.{Item.ActionType}")
    };

    public bool HasBadge => !string.IsNullOrEmpty(BadgeText);

    public ImageSource? Icon
    {
        get
        {
            if (!_iconResolved)
            {
                _iconResolved = true;
                if (_iconResolver is not null && Item.ActionType != ActionType.Empty)
                {
                    try
                    {
                        _icon = _iconResolver(Item);
                    }
                    catch
                    {
                        _icon = null;
                    }
                }
            }

            return _icon;
        }
    }

    public bool HasIcon => Icon is not null;

    public bool HasVectorIcon =>
        Item.ActionType != ActionType.Empty &&
        BuiltInVectorIcons.TryGetByKey(Item.VectorIconKey, out _);

    public Geometry? VectorIconGeometry =>
        Item.ActionType != ActionType.Empty &&
        BuiltInVectorIcons.TryGetByKey(Item.VectorIconKey, out var geometry)
            ? geometry
            : null;

    public bool ShowImageIcon => !HasVectorIcon && HasIcon;
    public bool ShowFallbackDot => !HasVectorIcon && !HasIcon;
    public bool HasAccentOverride => !string.IsNullOrWhiteSpace(Item.AccentOverride);
    public string AccentColor => string.IsNullOrWhiteSpace(Item.AccentOverride) ? "#00E5FF" : Item.AccentOverride!;

    public bool IsTargetMissing => _isTargetMissing;

    public SlotDropHighlight DropHighlight
    {
        get => _dropHighlight;
        set
        {
            if (_dropHighlight != value)
            {
                _dropHighlight = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DropHighlight)));
            }
        }
    }

    public void Refresh(int index)
    {
        Index = index;
        _iconResolved = false;
        _icon = null;
        _dropHighlight = SlotDropHighlight.None;
        _isTargetMissing = ComputeIsTargetMissing();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private bool ComputeIsTargetMissing()
    {
        if (_validator is null ||
            Item.ActionType is ActionType.Empty or ActionType.Submenu or ActionType.SystemCommand or ActionType.SendShortcut ||
            string.IsNullOrWhiteSpace(Item.Target))
        {
            return false;
        }

        try
        {
            var result = _validator.ValidateSlice(Item);
            return result.Status is SliceValidationStatus.MissingTarget or SliceValidationStatus.InvalidTarget;
        }
        catch
        {
            return false;
        }
    }
}

public enum TaskbarAppFilter
{
    All,
    Running,
    Pinned
}

public sealed class TaskbarAppCandidateViewModel : INotifyPropertyChanged
{
    private string _sourceBadge = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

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

    public string SourceBadge
    {
        get => _sourceBadge;
        private set
        {
            if (!string.Equals(_sourceBadge, value, StringComparison.Ordinal))
            {
                _sourceBadge = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SourceBadge)));
            }
        }
    }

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

    public void RefreshBadge(Func<string, string> translate)
    {
        var running = translate("studio.taskbar.badgeRunning");
        var pinned = translate("studio.taskbar.badgePinned");
        SourceBadge = (IsRunning, IsPinned) switch
        {
            (true, true) => $"{running} • {pinned}",
            (true, false) => running,
            _ => pinned
        };
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeForeground)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeBackground)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BadgeBorder)));
    }
}

public sealed class CustomHotkeyItemViewModel
{
    public CustomHotkeyItemViewModel(string hotkeyText, bool isRegistered, string statusText, string statusTooltip)
    {
        HotkeyText = hotkeyText;
        IsRegistered = isRegistered;
        StatusText = statusText;
        StatusTooltip = statusTooltip;
    }

    public string HotkeyText { get; }
    public bool IsRegistered { get; }
    public bool IsConflict => !IsRegistered;
    public string StatusText { get; }
    public string StatusTooltip { get; }
}

public sealed class ThemeCardViewModel : INotifyPropertyChanged
{
    private bool _isActive;

    public ThemeCardViewModel(ThemePreset preset)
    {
        Preset = preset;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ThemePreset Preset { get; }
    public string Name => Preset.Name;
    public bool IsBuiltIn => Preset.IsBuiltIn;
    public string BackgroundColor => Preset.Theme.BackgroundColor;
    public string HoverColor => Preset.Theme.HoverBackgroundColor;
    public string AccentColor => Preset.Theme.AccentColor;

    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive != value)
            {
                _isActive = value;
                OnPropertyChanged();
            }
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

/// <summary>
/// One curated built-in vector icon in the Selected Slice picker (live-localized tooltip, cyan border when selected).
/// </summary>
public sealed class VectorIconOptionViewModel : INotifyPropertyChanged
{
    private string _displayName;
    private bool _isSelected;

    public VectorIconOptionViewModel(string key, string localizationKey, Geometry geometry, string displayName)
    {
        Key = key;
        LocalizationKey = localizationKey;
        Geometry = geometry;
        _displayName = displayName;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Key { get; }
    public string LocalizationKey { get; }
    public Geometry Geometry { get; }

    public string DisplayName
    {
        get => _displayName;
        private set
        {
            if (!string.Equals(_displayName, value, StringComparison.Ordinal))
            {
                _displayName = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected != value)
            {
                _isSelected = value;
                OnPropertyChanged();
            }
        }
    }

    public void Refresh(Func<string, string> translate) => DisplayName = translate(LocalizationKey);

    public override string ToString() => DisplayName;

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
