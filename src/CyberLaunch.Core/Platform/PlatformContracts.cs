using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Input;

namespace CyberLaunch.Core.Platform;

public sealed record MonitorInfo(
    string DeviceName,
    string FriendlyName,
    bool IsPrimary,
    RectPx BoundsPx,
    RectPx WorkAreaPx,
    uint DpiX,
    uint DpiY)
{
    public double ScaleX => DpiX <= 0 ? 1.0 : DpiX / 96.0;
    public double ScaleY => DpiY <= 0 ? 1.0 : DpiY / 96.0;

    public RectDip WorkAreaDip => new(
        WorkAreaPx.Left / ScaleX,
        WorkAreaPx.Top / ScaleY,
        WorkAreaPx.Width / ScaleX,
        WorkAreaPx.Height / ScaleY);

    public RectDip BoundsDip => new(
        BoundsPx.Left / ScaleX,
        BoundsPx.Top / ScaleY,
        BoundsPx.Width / ScaleX,
        BoundsPx.Height / ScaleY);
}

public sealed record IconBitmapData(int Width, int Height, int Stride, byte[] Bgra32Pixels);

public sealed record DetectedBrowserInfo(string Name, string ExecutablePath, string? Arguments);

public enum ActionFailureKind
{
    None,
    TargetNotFound,
    InvalidTarget,
    AccessDenied,
    ExecutionError
}

public sealed record ActionExecutionResult(
    bool Success,
    string? ErrorMessage,
    ActionFailureKind FailureKind = ActionFailureKind.None,
    string? Target = null);

public sealed record HotkeyRegistrationResult(
    string HotkeyText,
    bool IsRegistered,
    int Win32ErrorCode = 0,
    string? ErrorReasonKey = null);

public sealed record HotkeyGroupSyncResult(
    IReadOnlyList<HotkeyRegistrationResult> WheelResults,
    IReadOnlyList<HotkeyRegistrationResult> SearchResults);

public enum SliceValidationStatus
{
    Valid,
    Remapped,
    MissingTarget,
    MissingIcon,
    InvalidTarget
}

public sealed record SliceValidationResult(
    SliceValidationStatus Status,
    string? ResolvedTarget = null,
    string? RemappedFrom = null,
    string? Detail = null);

public interface ISliceTargetValidator
{
    SliceValidationResult ValidateSlice(SliceItem item);
    bool TryRemapForeignUserPath(string rawPath, out string remappedPath);
}

public enum TaskbarAppSource
{
    Running,
    Pinned
}

public sealed record DiscoveredTaskbarApp(
    string DisplayName,
    string Target,
    string Arguments,
    string WorkingDirectory,
    ActionType ActionType,
    TaskbarAppSource Source,
    string? Subtitle = null,
    string? IconTarget = null);

public interface ITaskbarAppsDiscoveryService
{
    IReadOnlyList<DiscoveredTaskbarApp> GetTaskbarApps();
}

public interface IWinKeyHookService : IDisposable
{
    bool IsEnabled { get; set; }
    bool IsInstalled { get; }
    event EventHandler? WinKeyTapped;
    void Install();
    void Uninstall();
    void Reinstall();
    void ResetState();
}

public interface IGlobalHotkeyService : IDisposable
{
    event EventHandler? HotkeyPressed;
    event EventHandler? SearchHotkeyPressed;
    HotkeyGroupSyncResult SyncHotkeyGroups(
        nint windowHandle,
        IReadOnlyList<HotkeyDescriptor> wheelHotkeys,
        IReadOnlyList<HotkeyDescriptor> searchHotkeys);
    IReadOnlyList<HotkeyRegistrationResult> SyncHotkeys(nint windowHandle, IReadOnlyList<HotkeyDescriptor> descriptors);
    bool Register(nint windowHandle, HotkeyDescriptor descriptor);
    void Unregister();
    bool ProcessMessage(int msg, nint wParam);
}

public interface IMouseButtonHookService : IDisposable
{
    MouseSideButton ActiveButton { get; set; }
    event EventHandler? SideButtonPressed;
    void Install();
    void Uninstall();
    void Reinstall();
}

public interface IMonitorService : IDisposable
{
    event EventHandler? DisplaysChanged;
    IReadOnlyList<MonitorInfo> GetMonitors();
    PointPx GetCursorPositionPx();
    bool SetCursorPositionPx(PointPx position);
    MonitorInfo GetMonitorAtCursor();
    MonitorInfo? FindMonitorByDevice(string? deviceName);
    void NotifyDisplayChanged();
}

public interface IShellLauncher
{
    ActionExecutionResult Execute(SliceItem item);
    ActionExecutionResult Execute(SliceItem item, bool runAsAdmin);
    ActionExecutionResult OpenContainingFolder(string targetPath);
}

public interface IBrowserDetector
{
    DetectedBrowserInfo DetectDefaultBrowser();
}

public interface ISystemCommandExecutor
{
    ActionExecutionResult Execute(SystemCommandKind command);
}

public interface IIconExtractor
{
    IconBitmapData? ExtractIcon(string target, int sizePx = 48);
}

public interface IAutoStartService
{
    bool IsEnabled();
    void SetEnabled(bool enabled, string executablePath);
}

public interface IWindowPositioner
{
    void ApplyToolWindowStyle(nint hwnd);
    void SetPhysicalBounds(nint hwnd, RectPx boundsPx, bool topmost = true, bool activate = false);
    void BringToFront(nint hwnd);
    bool IsForegroundWindow(nint hwnd);
    void SetDwmTransitionsDisabled(nint hwnd, bool disabled);
}
