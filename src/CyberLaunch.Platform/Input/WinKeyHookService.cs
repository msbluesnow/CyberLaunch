using System.Runtime.InteropServices;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Input;

public sealed unsafe class WinKeyHookService : IWinKeyHookService
{
    private const ushort DummySentinelVk = 0xE8;

    private readonly object _gate = new();
    private readonly WinKeyTapStateMachine _stateMachine = new();
    private readonly NativeMethods.LowLevelHookProc _hookProc;
    private readonly ILogger? _logger;

    private nint _hookHandle;
    private SynchronizationContext? _syncContext;
    private volatile bool _isEnabled = true;
    private bool _hasStarted;
    private bool _disposed;

    public WinKeyHookService(ILogger? logger = null)
    {
        _logger = logger;
        _hookProc = HookCallback;
    }

    ~WinKeyHookService()
    {
        Uninstall();
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            lock (_gate)
            {
                _isEnabled = value;
                if (!value)
                {
                    Uninstall();
                }
                else if (!_disposed && _hasStarted && _hookHandle == nint.Zero)
                {
                    Install();
                }
            }
        }
    }

    public bool IsInstalled
    {
        get
        {
            lock (_gate)
            {
                return _hookHandle != nint.Zero;
            }
        }
    }

    public event EventHandler? WinKeyTapped;

    public void Install()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _hasStarted = true;
            _syncContext = SynchronizationContext.Current ?? _syncContext;

            if (!_isEnabled || _hookHandle != nint.Zero)
            {
                return;
            }

            var moduleHandle = NativeMethods.GetModuleHandleW(null);
            _hookHandle = NativeMethods.SetWindowsHookExW(
                NativeMethods.WH_KEYBOARD_LL,
                _hookProc,
                moduleHandle,
                0);

            if (_hookHandle == nint.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                _logger?.Error($"Failed to install WH_KEYBOARD_LL hook (Win32 error {err}).");
            }
            else
            {
                _logger?.Info("WH_KEYBOARD_LL hook installed.");
            }
        }
    }

    public void Uninstall()
    {
        lock (_gate)
        {
            if (_hookHandle != nint.Zero)
            {
                if (!NativeMethods.UnhookWindowsHookEx(_hookHandle))
                {
                    var err = Marshal.GetLastWin32Error();
                    _logger?.Warn($"UnhookWindowsHookEx (keyboard) returned error {err}.");
                }

                _hookHandle = nint.Zero;
                _logger?.Info("WH_KEYBOARD_LL hook uninstalled.");
            }

            _stateMachine.Reset();
        }
    }

    public void ResetState()
    {
        _stateMachine.Reset();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Uninstall();
        }

        GC.SuppressFinalize(this);
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && _isEnabled && lParam != nint.Zero)
        {
            var kbd = (NativeMethods.KBDLLHOOKSTRUCT*)lParam;
            var isInjected = (kbd->flags & (NativeMethods.LLKHF_INJECTED | NativeMethods.LLKHF_LOWER_IL_INJECTED)) != 0;
            var msg = (int)wParam;

            if (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN)
            {
                _stateMachine.OnKeyDown((int)kbd->vkCode, isInjected, kbd->time);
            }
            else if (msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP)
            {
                var action = _stateMachine.OnKeyUp((int)kbd->vkCode, isInjected, kbd->time);
                if (action == WinKeyAction.SuppressStartAndToggleOverlay)
                {
                    var sent = SendDummySentinelAndLWinUp();
                    DispatchWinKeyTapped();
                    if (sent == 3)
                    {
                        // Swallow physical LWin Up so Windows receives 0xE8 DOWN -> 0xE8 UP -> LWin UP in order.
                        return new nint(1);
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private static uint SendDummySentinelAndLWinUp()
    {
        var inputs = stackalloc NativeMethods.INPUT[3];
        inputs[0] = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            u = new NativeMethods.INPUTUNION
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = DummySentinelVk,
                    wScan = 0,
                    dwFlags = 0,
                    time = 0,
                    dwExtraInfo = 0
                }
            }
        };
        inputs[1] = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            u = new NativeMethods.INPUTUNION
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = DummySentinelVk,
                    wScan = 0,
                    dwFlags = NativeMethods.KEYEVENTF_KEYUP,
                    time = 0,
                    dwExtraInfo = 0
                }
            }
        };
        inputs[2] = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            u = new NativeMethods.INPUTUNION
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = (ushort)WinKeyTapStateMachine.VkLWin,
                    wScan = 0,
                    dwFlags = NativeMethods.KEYEVENTF_EXTENDEDKEY | NativeMethods.KEYEVENTF_KEYUP,
                    time = 0,
                    dwExtraInfo = 0
                }
            }
        };

        return NativeMethods.SendInput(3, inputs, sizeof(NativeMethods.INPUT));
    }

    private void DispatchWinKeyTapped()
    {
        var handler = WinKeyTapped;
        if (handler is null)
        {
            return;
        }

        var syncContext = _syncContext;
        if (syncContext is not null)
        {
            syncContext.Post(static state =>
            {
                var (sender, evt) = ((WinKeyHookService, EventHandler))state!;
                sender._logger?.Info("LWin tap detected; toggling overlay.");
                evt.Invoke(sender, EventArgs.Empty);
            }, (this, handler));
        }
        else
        {
            _ = Task.Run(() =>
            {
                _logger?.Info("LWin tap detected; toggling overlay.");
                handler.Invoke(this, EventArgs.Empty);
            });
        }
    }
}
