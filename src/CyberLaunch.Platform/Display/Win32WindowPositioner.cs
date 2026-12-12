using System.Runtime.InteropServices;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Display;

public sealed unsafe class Win32WindowPositioner : IWindowPositioner
{
    private const ushort DummySentinelVk = 0xE8;
    private static readonly nuint FocusUnlockExtraInfo = new(0x434C4655);

    private readonly ILogger? _logger;

    public Win32WindowPositioner(ILogger? logger = null)
    {
        _logger = logger;
    }

    public void ApplyToolWindowStyle(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        var exStyle = NativeMethods.GetWindowLongPtrW(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        var updated = (exStyle | NativeMethods.WS_EX_TOOLWINDOW) & ~NativeMethods.WS_EX_APPWINDOW;
        if (updated != exStyle)
        {
            _ = NativeMethods.SetWindowLongPtrW(hwnd, NativeMethods.GWL_EXSTYLE, new nint(updated));
            _ = NativeMethods.SetWindowPos(
                hwnd,
                nint.Zero,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE |
                NativeMethods.SWP_NOSIZE |
                NativeMethods.SWP_NOZORDER |
                NativeMethods.SWP_NOACTIVATE |
                NativeMethods.SWP_FRAMECHANGED);
        }
    }

    public void SetPhysicalBounds(nint hwnd, RectPx boundsPx, bool topmost = true, bool activate = false)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        var insertAfter = topmost ? NativeMethods.HWND_TOPMOST : NativeMethods.HWND_TOP;
        uint flags = 0;
        if (!topmost)
        {
            flags |= NativeMethods.SWP_NOZORDER;
        }

        if (!activate)
        {
            flags |= NativeMethods.SWP_NOACTIVATE;
        }

        if (!NativeMethods.SetWindowPos(
                hwnd,
                insertAfter,
                boundsPx.Left,
                boundsPx.Top,
                Math.Max(1, boundsPx.Width),
                Math.Max(1, boundsPx.Height),
                flags))
        {
            var err = Marshal.GetLastWin32Error();
            _logger?.Warn($"SetWindowPos failed for hwnd 0x{hwnd:X} (Win32 error {err}).");
        }
    }

    public bool IsForegroundWindow(nint hwnd) =>
        hwnd != nint.Zero && NativeMethods.GetForegroundWindow() == hwnd;

    public void BringToFront(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        if (NativeMethods.IsIconic(hwnd))
        {
            _ = NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        _ = NativeMethods.AllowSetForegroundWindow(NativeMethods.ASFW_ANY);

        // Attempt 1: standard AttachThreadInput + SetForegroundWindow.
        var fgHwnd = NativeMethods.GetForegroundWindow();
        var curTid = NativeMethods.GetCurrentThreadId();
        var fgTid = fgHwnd != nint.Zero ? NativeMethods.GetWindowThreadProcessId(fgHwnd, out _) : 0u;
        var attached = fgTid != 0 && fgTid != curTid && NativeMethods.AttachThreadInput(curTid, fgTid, true);
        try
        {
            PromoteAndActivate(hwnd);
        }
        finally
        {
            if (attached)
            {
                _ = NativeMethods.AttachThreadInput(curTid, fgTid, false);
            }
        }

        if (NativeMethods.GetForegroundWindow() == hwnd)
        {
            return;
        }

        // Attempt 2: when fgHwnd == 0, Desktop/Taskbar (Progman/WorkerW/Shell_TrayWnd), or after Win+D,
        // Windows denies foreground changes until an Alt key event satisfies the foreground lock check.
        SendAltKeyInput(keyUp: false);
        try
        {
            PromoteAndActivate(hwnd);
            if (NativeMethods.GetForegroundWindow() != hwnd)
            {
                // Ensure no other window activates its Alt menu bar when Alt is released.
                SendDummySentinelTap();
            }
        }
        finally
        {
            SendAltKeyInput(keyUp: true);
        }

        if (NativeMethods.GetForegroundWindow() == hwnd)
        {
            return;
        }

        // Attempt 3: foreground may belong to an elevated (UIPI) window; ensure TopMost Z-order still wins visually.
        _ = NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_NOTOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        _ = NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW | NativeMethods.SWP_NOACTIVATE);
    }

    private static void PromoteAndActivate(nint hwnd)
    {
        _ = NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_SHOWWINDOW);
        _ = NativeMethods.BringWindowToTop(hwnd);
        _ = NativeMethods.SetForegroundWindow(hwnd);
        _ = NativeMethods.SetActiveWindow(hwnd);
    }

    private static void SendAltKeyInput(bool keyUp)
    {
        var input = new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            u = new NativeMethods.INPUTUNION
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = NativeMethods.VK_MENU,
                    wScan = 0,
                    dwFlags = NativeMethods.KEYEVENTF_EXTENDEDKEY | (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0),
                    time = 0,
                    dwExtraInfo = FocusUnlockExtraInfo
                }
            }
        };
        _ = NativeMethods.SendInput(1, &input, sizeof(NativeMethods.INPUT));
    }

    private static void SendDummySentinelTap()
    {
        var inputs = stackalloc NativeMethods.INPUT[2];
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
                    dwExtraInfo = FocusUnlockExtraInfo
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
                    dwExtraInfo = FocusUnlockExtraInfo
                }
            }
        };
        _ = NativeMethods.SendInput(2, inputs, sizeof(NativeMethods.INPUT));
    }

    public void SetDwmTransitionsDisabled(nint hwnd, bool disabled)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        try
        {
            var value = disabled ? 1 : 0;
            var hr = NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_TRANSITIONS_FORCEDISABLED,
                ref value,
                sizeof(int));

            if (hr != 0)
            {
                _logger?.Warn($"DwmSetWindowAttribute(DWMWA_TRANSITIONS_FORCEDISABLED={value}) returned HRESULT 0x{hr:X8} for hwnd 0x{hwnd:X}.");
            }
        }
        catch (Exception ex)
        {
            _logger?.Warn($"DwmSetWindowAttribute failed for hwnd 0x{hwnd:X}: {ex.Message}");
        }
    }
}
