using System.Runtime.InteropServices;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Input;

public sealed class GlobalHotkeyService : IGlobalHotkeyService
{
    private const int BaseHotkeyId = 0x434C;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    private readonly object _gate = new();
    private readonly Dictionary<int, HotkeyDescriptor> _registeredById = new();
    private readonly ILogger? _logger;
    private nint _windowHandle;
    private bool _disposed;

    public GlobalHotkeyService(ILogger? logger = null)
    {
        _logger = logger;
    }

    public event EventHandler? HotkeyPressed;
    public event EventHandler? SearchHotkeyPressed;

    public HotkeyGroupSyncResult SyncHotkeyGroups(
        nint windowHandle,
        IReadOnlyList<HotkeyDescriptor> wheelHotkeys,
        IReadOnlyList<HotkeyDescriptor> searchHotkeys)
    {
        // Stage 0 stub (search-platform implements full 2-group registration).
        _ = SearchHotkeyPressed;
        var wheelResults = SyncHotkeys(windowHandle, wheelHotkeys);
        var searchResults = (searchHotkeys ?? []).Select(d => new HotkeyRegistrationResult(d.CanonicalText, false)).ToList();
        return new HotkeyGroupSyncResult(wheelResults, searchResults);
    }

    public IReadOnlyList<HotkeyRegistrationResult> SyncHotkeys(nint windowHandle, IReadOnlyList<HotkeyDescriptor> descriptors)
    {
        lock (_gate)
        {
            UnregisterCore();

            var results = new List<HotkeyRegistrationResult>();
            if (descriptors is null || descriptors.Count == 0)
            {
                return results;
            }

            var seen = new HashSet<(uint Modifiers, int VirtualKey)>();
            var nextId = BaseHotkeyId;

            if (_disposed || windowHandle == nint.Zero)
            {
                foreach (var desc in descriptors)
                {
                    var modifiers = BuildModifiers(desc);
                    if (!seen.Add((modifiers, desc.VirtualKey)))
                    {
                        continue;
                    }

                    results.Add(new HotkeyRegistrationResult(
                        desc.CanonicalText ?? string.Empty,
                        IsRegistered: false,
                        Win32ErrorCode: 0,
                        ErrorReasonKey: "common.conflict"));
                }

                return results;
            }

            _windowHandle = windowHandle;

            foreach (var desc in descriptors)
            {
                var modifiers = BuildModifiers(desc);
                if (!seen.Add((modifiers, desc.VirtualKey)))
                {
                    continue;
                }

                var canonical = desc.CanonicalText ?? string.Empty;
                if (desc.VirtualKey <= 0)
                {
                    results.Add(new HotkeyRegistrationResult(
                        canonical,
                        IsRegistered: false,
                        Win32ErrorCode: 0,
                        ErrorReasonKey: "common.conflict"));
                    continue;
                }

                var id = nextId++;
                if (NativeMethods.RegisterHotKey(windowHandle, id, modifiers | NativeMethods.MOD_NOREPEAT, (uint)desc.VirtualKey))
                {
                    _registeredById[id] = desc;
                    _logger?.Info($"Global hotkey registered: {canonical} (id=0x{id:X})");
                    results.Add(new HotkeyRegistrationResult(canonical, IsRegistered: true));
                }
                else
                {
                    var err = Marshal.GetLastWin32Error();
                    var reasonKey = err == ErrorHotkeyAlreadyRegistered
                        ? "studio.triggers.hotkeyConflictTooltip"
                        : "common.conflict";
                    _logger?.Warn($"RegisterHotKey failed for '{canonical}' (Win32 error {err}).");
                    results.Add(new HotkeyRegistrationResult(canonical, IsRegistered: false, Win32ErrorCode: err, ErrorReasonKey: reasonKey));
                }
            }

            if (_registeredById.Count == 0)
            {
                _windowHandle = nint.Zero;
            }

            return results;
        }
    }

    public bool Register(nint windowHandle, HotkeyDescriptor descriptor)
    {
        if (_disposed || windowHandle == nint.Zero || descriptor.VirtualKey <= 0)
        {
            return false;
        }

        var results = SyncHotkeys(windowHandle, [descriptor]);
        return results.Count == 1 && results[0].IsRegistered;
    }

    public void Unregister()
    {
        lock (_gate)
        {
            UnregisterCore();
        }
    }

    public bool ProcessMessage(int msg, nint wParam)
    {
        if (msg != NativeMethods.WM_HOTKEY)
        {
            return false;
        }

        var rawId = (long)wParam;
        bool matched;
        lock (_gate)
        {
            matched = !_disposed &&
                      rawId is >= int.MinValue and <= int.MaxValue &&
                      _registeredById.ContainsKey((int)rawId);
        }

        if (!matched)
        {
            return false;
        }

        HotkeyPressed?.Invoke(this, EventArgs.Empty);
        return true;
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
            UnregisterCore();
        }
    }

    private void UnregisterCore()
    {
        if (_windowHandle != nint.Zero && _registeredById.Count > 0)
        {
            foreach (var id in _registeredById.Keys)
            {
                if (!NativeMethods.UnregisterHotKey(_windowHandle, id))
                {
                    var err = Marshal.GetLastWin32Error();
                    _logger?.Warn($"UnregisterHotKey(id=0x{id:X}) returned error {err}.");
                }
            }
        }

        _registeredById.Clear();
        _windowHandle = nint.Zero;
    }

    private static uint BuildModifiers(HotkeyDescriptor descriptor)
    {
        uint modifiers = 0;
        if (descriptor.Ctrl) modifiers |= NativeMethods.MOD_CONTROL;
        if (descriptor.Alt) modifiers |= NativeMethods.MOD_ALT;
        if (descriptor.Shift) modifiers |= NativeMethods.MOD_SHIFT;
        if (descriptor.Win) modifiers |= NativeMethods.MOD_WIN;
        return modifiers;
    }
}
