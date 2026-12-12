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
    private Thread? _hookThread;
    private uint _hookThreadId;
    private SynchronizationContext? _syncContext;
    private MouseSideButton _activeButton = MouseSideButton.None;
    private bool _installRequested;
    private bool _disposed;
    private int _uiDispatchPending;

    public MouseButtonHookService(ILogger? logger = null)
    {
        _logger = logger;
        _hookProc = HookCallback;
    }

    ~MouseButtonHookService()
    {
        var handle = Interlocked.Exchange(ref _hookHandle, nint.Zero);
        if (handle != nint.Zero)
        {
            _ = NativeMethods.UnhookWindowsHookEx(handle);
        }
    }

    public MouseSideButton ActiveButton
    {
        get => _activeButton;
        set
        {
            var shouldInstall = false;
            var shouldUninstall = false;

            lock (_gate)
            {
                _activeButton = value;
                if (value == MouseSideButton.None)
                {
                    shouldUninstall = true;
                }
                else if (_installRequested && !_disposed && _hookHandle == nint.Zero)
                {
                    shouldInstall = true;
                }
            }

            if (shouldUninstall)
            {
                UninstallHookThread();
            }
            else if (shouldInstall)
            {
                InstallHookThread();
            }
        }
    }

    public event EventHandler? SideButtonPressed;

    public void Install()
    {
        bool shouldInstall;
        bool shouldUninstall;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _installRequested = true;
            _syncContext = SynchronizationContext.Current ?? _syncContext;
            shouldUninstall = _activeButton == MouseSideButton.None;
            shouldInstall = !shouldUninstall;
        }

        if (shouldUninstall)
        {
            UninstallHookThread();
        }
        else if (shouldInstall)
        {
            InstallHookThread();
        }
    }

    public void Uninstall()
    {
        lock (_gate)
        {
            _installRequested = false;
        }

        UninstallHookThread();
    }

    public void Reinstall()
    {
        bool shouldInstall;
        lock (_gate)
        {
            shouldInstall = !_disposed && _installRequested && _activeButton != MouseSideButton.None;
        }

        UninstallHookThread();
        if (shouldInstall)
        {
            InstallHookThread();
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
            _installRequested = false;
        }

        UninstallHookThread();
        GC.SuppressFinalize(this);
    }

    private void InstallHookThread()
    {
        Thread? threadToStart;
        ManualResetEventSlim? readyEvent;

        lock (_gate)
        {
            if (_disposed ||
                !_installRequested ||
                _activeButton == MouseSideButton.None ||
                _hookHandle != nint.Zero ||
                _hookThread is { IsAlive: true })
            {
                return;
            }

            _syncContext = SynchronizationContext.Current ?? _syncContext;
            readyEvent = new ManualResetEventSlim(false);
            var localReady = readyEvent;
            threadToStart = new Thread(() => RunHookLoop(localReady))
            {
                IsBackground = true,
                Name = "CyberLaunch.MouseHook"
            };
            _hookThread = threadToStart;
        }

        try
        {
            threadToStart.Start();
            if (!readyEvent.Wait(TimeSpan.FromMilliseconds(2000)))
            {
                _logger?.Warn("Timed out waiting for WH_MOUSE_LL hook thread initialization.");
            }
        }
        finally
        {
            readyEvent.Dispose();
        }
    }

    private void UninstallHookThread()
    {
        Thread? threadToJoin;
        uint tid;

        lock (_gate)
        {
            tid = Volatile.Read(ref _hookThreadId);
            threadToJoin = _hookThread;
        }

        if (tid != 0)
        {
            _ = NativeMethods.PostThreadMessageW(tid, NativeMethods.WM_QUIT, nint.Zero, nint.Zero);
        }

        if (threadToJoin is not null && !ReferenceEquals(threadToJoin, Thread.CurrentThread))
        {
            if (!threadToJoin.Join(TimeSpan.FromMilliseconds(1500)))
            {
                _logger?.Warn("WH_MOUSE_LL hook thread did not exit within 1500ms.");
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
        }
    }

    private void RunHookLoop(ManualResetEventSlim readyEvent)
    {
        var currentTid = NativeMethods.GetCurrentThreadId();
        nint localHook = nint.Zero;

        try
        {
            _ = NativeMethods.PeekMessageW(out _, nint.Zero, 0, 0, NativeMethods.PM_NOREMOVE);

            var moduleHandle = NativeMethods.GetModuleHandleW(null);
            localHook = NativeMethods.SetWindowsHookExW(
                NativeMethods.WH_MOUSE_LL,
                _hookProc,
                moduleHandle,
                0);

            if (localHook == nint.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                _logger?.Error($"Failed to install WH_MOUSE_LL hook (Win32 error {err}).");
                return;
            }

            bool abortEarly;
            MouseSideButton activeButton;
            lock (_gate)
            {
                activeButton = _activeButton;
                abortEarly = _disposed || !_installRequested || activeButton == MouseSideButton.None;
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

            _logger?.Info($"WH_MOUSE_LL hook installed for {activeButton}.");
            readyEvent.Set();

            while (NativeMethods.GetMessageW(out var msg, nint.Zero, 0, 0) > 0)
            {
                _ = NativeMethods.TranslateMessage(ref msg);
                _ = NativeMethods.DispatchMessageW(ref msg);
            }
        }
        catch (Exception ex)
        {
            _logger?.Error("WH_MOUSE_LL hook loop failed.", ex);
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

            var activeHandle = Interlocked.Exchange(ref _hookHandle, nint.Zero);
            var handleToUnhook = activeHandle != nint.Zero ? activeHandle : localHook;
            if (handleToUnhook != nint.Zero)
            {
                if (!NativeMethods.UnhookWindowsHookEx(handleToUnhook))
                {
                    var err = Marshal.GetLastWin32Error();
                    _logger?.Warn($"UnhookWindowsHookEx (mouse) returned error {err}.");
                }
                else
                {
                    _logger?.Info("WH_MOUSE_LL hook uninstalled.");
                }
            }
        }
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

                        return new nint(1);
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
                    var (sender, evt) = ((MouseButtonHookService, EventHandler))state!;
                    try
                    {
                        evt.Invoke(sender, EventArgs.Empty);
                    }
                    finally
                    {
                        Volatile.Write(ref sender._uiDispatchPending, 0);
                    }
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
            });
        }
    }
}
