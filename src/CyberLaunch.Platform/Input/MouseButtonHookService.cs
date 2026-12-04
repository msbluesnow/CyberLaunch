using System.Runtime.InteropServices;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Input;

public sealed unsafe class MouseButtonHookService : IMouseButtonHookService
{
    private readonly object _gate = new();
    private readonly NativeMethods.LowLevelHookProc _hookProc;
    private readonly ILogger? _logger;

    private nint _hookHandle;
    private SynchronizationContext? _syncContext;
    private MouseSideButton _activeButton = MouseSideButton.None;
    private bool _installRequested;
    private bool _disposed;

    public MouseButtonHookService(ILogger? logger = null)
    {
        _logger = logger;
        _hookProc = HookCallback;
    }

    ~MouseButtonHookService()
    {
        UninstallCore();
    }

    public MouseSideButton ActiveButton
    {
        get => _activeButton;
        set
        {
            lock (_gate)
            {
                _activeButton = value;
                if (value == MouseSideButton.None)
                {
                    UninstallCore();
                }
                else if (_installRequested && !_disposed && _hookHandle == nint.Zero)
                {
                    InstallCore();
                }
            }
        }
    }

    public event EventHandler? SideButtonPressed;

    public void Install()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _installRequested = true;
            if (_activeButton == MouseSideButton.None)
            {
                UninstallCore();
                return;
            }

            InstallCore();
        }
    }

    public void Uninstall()
    {
        lock (_gate)
        {
            _installRequested = false;
            UninstallCore();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Uninstall();
        GC.SuppressFinalize(this);
    }

    private void InstallCore()
    {
        if (_hookHandle != nint.Zero || _activeButton == MouseSideButton.None)
        {
            return;
        }

        _syncContext = SynchronizationContext.Current;
        var moduleHandle = NativeMethods.GetModuleHandleW(null);
        _hookHandle = NativeMethods.SetWindowsHookExW(
            NativeMethods.WH_MOUSE_LL,
            _hookProc,
            moduleHandle,
            0);

        if (_hookHandle == nint.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            _logger?.Error($"Failed to install WH_MOUSE_LL hook (Win32 error {err}).");
        }
        else
        {
            _logger?.Info($"WH_MOUSE_LL hook installed for {_activeButton}.");
        }
    }

    private void UninstallCore()
    {
        if (_hookHandle == nint.Zero)
        {
            return;
        }

        if (!NativeMethods.UnhookWindowsHookEx(_hookHandle))
        {
            var err = Marshal.GetLastWin32Error();
            _logger?.Warn($"UnhookWindowsHookEx (mouse) returned error {err}.");
        }

        _hookHandle = nint.Zero;
        _logger?.Info("WH_MOUSE_LL hook uninstalled.");
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        // Fast path for zero idle CPU: return immediately on WM_MOUSEMOVE without allocations or struct marshaling.
        if (nCode < 0 || wParam == NativeMethods.WM_MOUSEMOVE)
        {
            return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
        }

        if ((wParam == NativeMethods.WM_XBUTTONDOWN || wParam == NativeMethods.WM_XBUTTONUP) && lParam != nint.Zero)
        {
            var active = _activeButton;
            if (active != MouseSideButton.None)
            {
                var info = (NativeMethods.MSLLHOOKSTRUCT*)lParam;
                var isInjected = (info->flags & (NativeMethods.LLMHF_INJECTED | NativeMethods.LLMHF_LOWER_IL_INJECTED)) != 0;
                if (!isInjected)
                {
                    var xButton = (ushort)((info->mouseData >> 16) & 0xFFFF);
                    var matched = (active == MouseSideButton.XButton1 && xButton == NativeMethods.XBUTTON1) ||
                                  (active == MouseSideButton.XButton2 && xButton == NativeMethods.XBUTTON2);

                    if (matched)
                    {
                        if (wParam == NativeMethods.WM_XBUTTONDOWN)
                        {
                            DispatchSideButtonPressed();
                        }

                        return 1;
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private void DispatchSideButtonPressed()
    {
        var handler = SideButtonPressed;
        if (handler is null)
        {
            return;
        }

        var syncContext = _syncContext;
        if (syncContext is not null)
        {
            syncContext.Post(static state =>
            {
                var (sender, evt) = ((MouseButtonHookService, EventHandler))state!;
                evt.Invoke(sender, EventArgs.Empty);
            }, (this, handler));
        }
        else
        {
            _ = Task.Run(() => handler.Invoke(this, EventArgs.Empty));
        }
    }
}
