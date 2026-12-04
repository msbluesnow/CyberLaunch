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
    private readonly Dictionary<int, (HotkeyDescriptor Descriptor, bool IsSearchGroup)> _registeredById = new();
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
        lock (_gate)
        {
            UnregisterCore();

            var wheelList = wheelHotkeys ?? [];
            var searchList = searchHotkeys ?? [];
            var seen = new HashSet<(uint Modifiers, int VirtualKey)>();
            var nextId = BaseHotkeyId;

            if (_disposed || windowHandle == nint.Zero)
            {
                var unavailWheel = BuildUnavailableResults(wheelList, isSearchGroup: false, seen);
                var unavailSearch = BuildUnavailableResults(searchList, isSearchGroup: true, seen);
                return new HotkeyGroupSyncResult(unavailWheel, unavailSearch);
            }

            _windowHandle = windowHandle;

            var wheelResults = RegisterGroup(windowHandle, wheelList, isSearchGroup: false, seen, ref nextId);
            var searchResults = RegisterGroup(windowHandle, searchList, isSearchGroup: true, seen, ref nextId);

            if (_registeredById.Count == 0)
            {
                _windowHandle = nint.Zero;
            }

            return new HotkeyGroupSyncResult(wheelResults, searchResults);
        }
    }

    public IReadOnlyList<HotkeyRegistrationResult> SyncHotkeys(nint windowHandle, IReadOnlyList<HotkeyDescriptor> descriptors) =>
        SyncHotkeyGroups(windowHandle, descriptors, []).WheelResults;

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
        bool isSearchGroup = false;
        lock (_gate)
        {
            if (!_disposed &&
                rawId is >= int.MinValue and <= int.MaxValue &&
                _registeredById.TryGetValue((int)rawId, out var entry))
            {
                matched = true;
                isSearchGroup = entry.IsSearchGroup;
            }
            else
            {
                matched = false;
            }
        }

        if (!matched)
        {
            return false;
        }

        if (isSearchGroup)
        {
            SearchHotkeyPressed?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            HotkeyPressed?.Invoke(this, EventArgs.Empty);
        }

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

    private static List<HotkeyRegistrationResult> BuildUnavailableResults(
        IReadOnlyList<HotkeyDescriptor> descriptors,
        bool isSearchGroup,
        HashSet<(uint Modifiers, int VirtualKey)> seen)
    {
        var results = new List<HotkeyRegistrationResult>(descriptors.Count);
        foreach (var desc in descriptors)
        {
            var modifiers = BuildModifiers(desc);
            var canonical = desc.CanonicalText ?? string.Empty;
            if (!seen.Add((modifiers, desc.VirtualKey)))
            {
                if (isSearchGroup)
                {
                    results.Add(new HotkeyRegistrationResult(
                        canonical,
                        IsRegistered: false,
                        Win32ErrorCode: 0,
                        ErrorReasonKey: "studio.triggers.hotkeyConflictTooltip"));
                }

                continue;
            }

            results.Add(new HotkeyRegistrationResult(
                canonical,
                IsRegistered: false,
                Win32ErrorCode: 0,
                ErrorReasonKey: "common.conflict"));
        }

        return results;
    }

    private List<HotkeyRegistrationResult> RegisterGroup(
        nint windowHandle,
        IReadOnlyList<HotkeyDescriptor> descriptors,
        bool isSearchGroup,
        HashSet<(uint Modifiers, int VirtualKey)> seen,
        ref int nextId)
    {
        var results = new List<HotkeyRegistrationResult>(descriptors.Count);
        foreach (var desc in descriptors)
        {
            var modifiers = BuildModifiers(desc);
            var canonical = desc.CanonicalText ?? string.Empty;
            if (!seen.Add((modifiers, desc.VirtualKey)))
            {
                if (isSearchGroup)
                {
                    _logger?.Warn($"Search hotkey '{canonical}' conflicts with an already-listed hotkey.");
                    results.Add(new HotkeyRegistrationResult(
                        canonical,
                        IsRegistered: false,
                        Win32ErrorCode: 0,
                        ErrorReasonKey: "studio.triggers.hotkeyConflictTooltip"));
                }

                continue;
            }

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
                _registeredById[id] = (desc, isSearchGroup);
                _logger?.Info($"Global {(isSearchGroup ? "search " : string.Empty)}hotkey registered: {canonical} (id=0x{id:X})");
                results.Add(new HotkeyRegistrationResult(canonical, IsRegistered: true));
            }
            else
            {
                var err = Marshal.GetLastWin32Error();
                var reasonKey = err == ErrorHotkeyAlreadyRegistered
                    ? "studio.triggers.hotkeyConflictTooltip"
                    : "common.conflict";
                _logger?.Warn($"RegisterHotKey failed for '{canonical}' (Win32 error {err}).");
                results.Add(new HotkeyRegistrationResult(
                    canonical,
                    IsRegistered: false,
                    Win32ErrorCode: err,
                    ErrorReasonKey: reasonKey));
            }
        }

        return results;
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
