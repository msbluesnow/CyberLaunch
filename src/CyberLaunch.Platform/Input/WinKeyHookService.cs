using System.Runtime.InteropServices;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Input;

public sealed unsafe class WinKeyHookService : IWinKeyHookService
{
    private const ushort DummySentinelVk = 0xE8;
    private const uint WmAppDispatchTap = NativeMethods.WM_APP + 1;
    private const uint WmAppResetState = NativeMethods.WM_APP + 2;
    private static readonly nuint SentinelToggleExtraInfo = new(0x434C5754);
    private static readonly nuint SentinelSuppressOnlyExtraInfo = new(0x434C5753);

    private readonly object _gate = new();
    private readonly WinKeyTapStateMachine _stateMachine = new();
    private readonly NativeMethods.LowLevelHookProc _hookProc;
    private readonly ILogger? _logger;

    private nint _hookHandle;
    private Thread? _hookThread;
    private uint _hookThreadId;
    private SynchronizationContext? _syncContext;
    private volatile bool _isEnabled = true;
    private bool _hasStarted;
    private bool _disposed;
    private int _pendingSentinelToggle;
    private int _uiDispatchPending;

    public WinKeyHookService(ILogger? logger = null)
    {
        _logger = logger;
        _hookProc = HookCallback;
    }

    ~WinKeyHookService()
    {
        var handle = Interlocked.Exchange(ref _hookHandle, nint.Zero);
        if (handle != nint.Zero)
        {
            _ = NativeMethods.UnhookWindowsHookEx(handle);
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            var shouldInstall = false;
            var shouldUninstall = false;
            lock (_gate)
            {
                _isEnabled = value;
                if (!value)
                {
                    shouldUninstall = true;
                }
                else if (!_disposed && _hasStarted && _hookHandle == nint.Zero)
                {
                    shouldInstall = true;
                }
            }

            if (shouldUninstall)
            {
                Uninstall();
            }
            else if (shouldInstall)
            {
                Install();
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
        Thread? threadToStart = null;
        ManualResetEventSlim? readyEvent = null;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _hasStarted = true;
            _syncContext = SynchronizationContext.Current ?? _syncContext;

            if (!_isEnabled || _hookHandle != nint.Zero || _hookThread is { IsAlive: true })
            {
                return;
            }

            readyEvent = new ManualResetEventSlim(false);
            var localReady = readyEvent;
            threadToStart = new Thread(() => RunHookLoop(localReady))
            {
                IsBackground = true,
                Name = "CyberLaunch.WinKeyHook"
            };
            _hookThread = threadToStart;
        }

        try
        {
            threadToStart.Start();
            if (!readyEvent.Wait(TimeSpan.FromMilliseconds(2000)))
            {
                _logger?.Warn("Timed out waiting for WH_KEYBOARD_LL hook thread initialization.");
            }
        }
        finally
        {
            readyEvent.Dispose();
        }
    }

    public void Uninstall()
    {
        Thread? threadToJoin;
        uint tid;

        lock (_gate)
        {
            tid = Volatile.Read(ref _hookThreadId);
            threadToJoin = _hookThread;
            _stateMachine.Reset();
            Volatile.Write(ref _pendingSentinelToggle, 0);
        }

        if (tid != 0)
        {
            _ = NativeMethods.PostThreadMessageW(tid, NativeMethods.WM_QUIT, nint.Zero, nint.Zero);
        }

        if (threadToJoin is not null && !ReferenceEquals(threadToJoin, Thread.CurrentThread))
        {
            if (!threadToJoin.Join(TimeSpan.FromMilliseconds(1500)))
            {
                _logger?.Warn("WH_KEYBOARD_LL hook thread did not exit within 1500ms.");
                var fallbackHandle = Interlocked.Exchange(ref _hookHandle, nint.Zero);
                if (fallbackHandle != nint.Zero)
                {
                    _ = NativeMethods.UnhookWindowsHookEx(fallbackHandle);
                }
            }
        }

        lock (_gate)
        {
            if (ReferenceEquals(_hookThread, threadToJoin))
            {
                _hookThread = null;
            }

            _stateMachine.Reset();
            Volatile.Write(ref _pendingSentinelToggle, 0);
        }
    }

    public void Reinstall()
    {
        Uninstall();

        bool shouldInstall;
        lock (_gate)
        {
            shouldInstall = !_disposed && _isEnabled && _hasStarted;
        }

        if (shouldInstall)
        {
            Install();
        }
    }

    public void ResetState()
    {
        var tid = Volatile.Read(ref _hookThreadId);
        if (tid != 0 && NativeMethods.PostThreadMessageW(tid, WmAppResetState, nint.Zero, nint.Zero))
        {
            return;
        }

        lock (_gate)
        {
            _stateMachine.Reset();
            Volatile.Write(ref _pendingSentinelToggle, 0);
        }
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
        }

        Uninstall();
        GC.SuppressFinalize(this);
    }

    private void RunHookLoop(ManualResetEventSlim readyEvent)
    {
        var currentTid = NativeMethods.GetCurrentThreadId();
        nint localHook = nint.Zero;

        try
        {
            // Force message queue creation before signaling readiness or accepting PostThreadMessageW.
            _ = NativeMethods.PeekMessageW(out _, nint.Zero, 0, 0, NativeMethods.PM_NOREMOVE);

            var moduleHandle = NativeMethods.GetModuleHandleW(null);
            localHook = NativeMethods.SetWindowsHookExW(
                NativeMethods.WH_KEYBOARD_LL,
                _hookProc,
                moduleHandle,
                0);

            if (localHook == nint.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                _logger?.Error($"Failed to install WH_KEYBOARD_LL hook (Win32 error {err}).");
                return;
            }

            bool abortEarly;
            lock (_gate)
            {
                abortEarly = _disposed || !_isEnabled;
                if (!abortEarly)
                {
                    Volatile.Write(ref _hookHandle, localHook);
                    Volatile.Write(ref _hookThreadId, currentTid);
                }
            }

            if (abortEarly)
            {
                _ = NativeMethods.UnhookWindowsHookEx(localHook);
                localHook = nint.Zero;
                return;
            }

            _logger?.Info("WH_KEYBOARD_LL hook installed.");
            readyEvent.Set();

            while (NativeMethods.GetMessageW(out var msg, nint.Zero, 0, 0) > 0)
            {
                if (msg.message == WmAppDispatchTap)
                {
                    if (Interlocked.Exchange(ref _pendingSentinelToggle, 0) == 1)
                    {
                        DispatchWinKeyTapped();
                    }

                    continue;
                }

                if (msg.message == WmAppResetState)
                {
                    _stateMachine.Reset();
                    Volatile.Write(ref _pendingSentinelToggle, 0);
                    continue;
                }

                _ = NativeMethods.TranslateMessage(ref msg);
                _ = NativeMethods.DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            _logger?.Error("WH_KEYBOARD_LL hook loop failed.", ex);
        }
        finally
        {
            try
            {
                readyEvent.Set();
            }
            catch (ObjectDisposedException)
            {
            }

            Volatile.Write(ref _hookThreadId, 0);
            Volatile.Write(ref _pendingSentinelToggle, 0);
            _stateMachine.Reset();

            var activeHandle = Interlocked.Exchange(ref _hookHandle, nint.Zero);
            var handleToUnhook = activeHandle != nint.Zero ? activeHandle : localHook;
            if (handleToUnhook != nint.Zero)
            {
                if (!NativeMethods.UnhookWindowsHookEx(handleToUnhook))
                {
                    var err = Marshal.GetLastWin32Error();
                    _logger?.Warn($"UnhookWindowsHookEx (keyboard) returned error {err}.");
                }
                else
                {
                    _logger?.Info("WH_KEYBOARD_LL hook uninstalled.");
                }
            }
        }
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && _isEnabled && lParam != nint.Zero)
        {
            var kbd = (NativeMethods.KBDLLHOOKSTRUCT*)lParam;
            var isInjected = (kbd->flags & (NativeMethods.LLKHF_INJECTED | NativeMethods.LLKHF_LOWER_IL_INJECTED)) != 0;
            var msg = (int)wParam;

            if (isInjected &&
                kbd->dwExtraInfo == SentinelToggleExtraInfo &&
                (msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP) &&
                kbd->vkCode == WinKeyTapStateMachine.VkLWin)
            {
                var next = NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
                if (Interlocked.Exchange(ref _pendingSentinelToggle, 0) == 1)
                {
                    DispatchWinKeyTapped();
                }

                return next;
            }

            var nowMs = Environment.TickCount64;
            if (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN)
            {
                var otherModifiersDown = !isInjected &&
                                         kbd->vkCode == WinKeyTapStateMachine.VkLWin &&
                                         AreOtherModifiersDown();
                _stateMachine.OnKeyDown((int)kbd->vkCode, isInjected, nowMs, otherModifiersDown);
            }
            else if (msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP)
            {
                var mouseButtonDown = !isInjected &&
                                      kbd->vkCode == WinKeyTapStateMachine.VkLWin &&
                                      AreMouseButtonsDown();
                var action = _stateMachine.OnKeyUp((int)kbd->vkCode, isInjected, nowMs, mouseButtonDown);
                if (action == WinKeyAction.SuppressStartAndToggleOverlay)
                {
                    var sent = SendDummySentinelAndLWinUp(forToggle: true);
                    if (sent == 3)
                    {
                        Volatile.Write(ref _pendingSentinelToggle, 1);
                        var tid = Volatile.Read(ref _hookThreadId);
                        if (tid != 0)
                        {
                            _ = NativeMethods.PostThreadMessageW(tid, WmAppDispatchTap, nint.Zero, nint.Zero);
                        }

                        // Swallow physical LWin Up so Windows receives 0xE8 DOWN -> 0xE8 UP -> LWin UP in order.
                        return new nint(1);
                    }

                    DispatchWinKeyTapped();
                }
                else if (action == WinKeyAction.SuppressStartOnly)
                {
                    var sent = SendDummySentinelAndLWinUp(forToggle: false);
                    if (sent == 3)
                    {
                        return new nint(1);
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_hookHandle, nCode, wParam, lParam);
    }

    private static bool AreOtherModifiersDown() =>
        IsKeyDownAsync(NativeMethods.VK_CONTROL) ||
        IsKeyDownAsync(NativeMethods.VK_MENU) ||
        IsKeyDownAsync(NativeMethods.VK_SHIFT) ||
        IsKeyDownAsync(NativeMethods.VK_RWIN);

    private static bool AreMouseButtonsDown() =>
        IsKeyDownAsync(NativeMethods.VK_LBUTTON) ||
        IsKeyDownAsync(NativeMethods.VK_RBUTTON) ||
        IsKeyDownAsync(NativeMethods.VK_MBUTTON);

    private static bool IsKeyDownAsync(int vk) =>
        (NativeMethods.GetAsyncKeyState(vk) & 0x8000) != 0;

    private static uint SendDummySentinelAndLWinUp(bool forToggle)
    {
        var extraInfo = forToggle ? SentinelToggleExtraInfo : SentinelSuppressOnlyExtraInfo;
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
                    dwExtraInfo = extraInfo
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
                    dwExtraInfo = extraInfo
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
                    wScan = 0x5B,
                    dwFlags = NativeMethods.KEYEVENTF_EXTENDEDKEY | NativeMethods.KEYEVENTF_KEYUP,
                    time = 0,
                    dwExtraInfo = extraInfo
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

        if (Interlocked.Exchange(ref _uiDispatchPending, 1) != 0)
        {
            return;
        }

        var syncContext = _syncContext;
        if (syncContext is not null)
        {
            try
            {
                syncContext.Post(static state =>
                {
                    var (sender, evt) = ((WinKeyHookService, EventHandler))state!;
                    try
                    {
                        evt.Invoke(sender, EventArgs.Empty);
                    }
                    finally
                    {
                        Volatile.Write(ref sender._uiDispatchPending, 0);
                    }

                    sender._logger?.Info("LWin tap detected; toggling overlay.");
                }, (this, handler));
            }
            catch
            {
                Volatile.Write(ref _uiDispatchPending, 0);
            }
        }
        else
        {
            _ = Task.Run(() =>
            {
                try
                {
                    handler.Invoke(this, EventArgs.Empty);
                }
                finally
                {
                    Volatile.Write(ref _uiDispatchPending, 0);
                }

                _logger?.Info("LWin tap detected; toggling overlay.");
            });
        }
    }
}
