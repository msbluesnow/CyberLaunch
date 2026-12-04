using System.Runtime.InteropServices;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Input;

public sealed class GlobalHotkeyService : IGlobalHotkeyService
{
    private const int HotkeyId = 0x434C;

    private readonly ILogger? _logger;
    private nint _windowHandle;
    private bool _isRegistered;
    private bool _disposed;

    public GlobalHotkeyService(ILogger? logger = null)
    {
        _logger = logger;
    }

    public event EventHandler? HotkeyPressed;

    public IReadOnlyList<HotkeyRegistrationResult> SyncHotkeys(nint windowHandle, IReadOnlyList<HotkeyDescriptor> descriptors)
    {
        Unregister();
        var results = new List<HotkeyRegistrationResult>();
        if (descriptors is null || descriptors.Count == 0)
        {
            return results;
        }

        // Stage 0 stub (platform-v1 implements full multi-ID pool).
        var first = descriptors[0];
        var ok = Register(windowHandle, first);
        results.Add(new HotkeyRegistrationResult(first.CanonicalText, ok));
        return results;
    }

    public bool Register(nint windowHandle, HotkeyDescriptor descriptor)
    {
        if (_disposed || windowHandle == nint.Zero || descriptor.VirtualKey <= 0)
        {
            return false;
        }

        Unregister();

        uint modifiers = NativeMethods.MOD_NOREPEAT;
        if (descriptor.Ctrl) modifiers |= NativeMethods.MOD_CONTROL;
        if (descriptor.Alt) modifiers |= NativeMethods.MOD_ALT;
        if (descriptor.Shift) modifiers |= NativeMethods.MOD_SHIFT;
        if (descriptor.Win) modifiers |= NativeMethods.MOD_WIN;

        if (!NativeMethods.RegisterHotKey(windowHandle, HotkeyId, modifiers, (uint)descriptor.VirtualKey))
        {
            var err = Marshal.GetLastWin32Error();
            _logger?.Warn($"RegisterHotKey failed for '{descriptor.CanonicalText}' (Win32 error {err}).");
            return false;
        }

        _windowHandle = windowHandle;
        _isRegistered = true;
        _logger?.Info($"Global hotkey registered: {descriptor.CanonicalText}");
        return true;
    }

    public void Unregister()
    {
        if (!_isRegistered || _windowHandle == nint.Zero)
        {
            _isRegistered = false;
            _windowHandle = nint.Zero;
            return;
        }

        if (!NativeMethods.UnregisterHotKey(_windowHandle, HotkeyId))
        {
            var err = Marshal.GetLastWin32Error();
            _logger?.Warn($"UnregisterHotKey returned error {err}.");
        }

        _isRegistered = false;
        _windowHandle = nint.Zero;
    }

    public bool ProcessMessage(int msg, nint wParam)
    {
        if (msg == NativeMethods.WM_HOTKEY && _isRegistered && wParam == HotkeyId)
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        return false;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Unregister();
    }
}
