using System.Diagnostics;
using System.Runtime.InteropServices;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Platform;
using CyberLaunch.Core.Search;
using CyberLaunch.Platform.Native;
using Microsoft.Win32;

namespace CyberLaunch.Platform.Shell;

public sealed class InstalledAppsProvider : IInstalledAppsProvider
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromMinutes(5);

    private static readonly string[] FilteredNoiseTokens =
    [
        "uninstall",
        "удалить",
        "readme",
        "help",
        "license",
        "website",
        "manual",
        "деинсталл"
    ];

    private static readonly HashSet<string> IgnoredFileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".chm",
        ".hlp",
        ".html",
        ".htm",
        ".url",
        ".txt",
        ".pdf",
        ".msi"
    };

    private readonly object _gate = new();
    private readonly ILogger? _logger;
    private IReadOnlyList<SearchResultItem>? _cachedApps;
    private long _cachedTimestamp;

    public InstalledAppsProvider(ILogger? logger = null)
    {
        _logger = logger;
    }

    public IReadOnlyList<SearchResultItem> GetInstalledApps(bool forceRefresh = false)
    {
        lock (_gate)
        {
            if (!forceRefresh &&
                _cachedApps is not null &&
                Stopwatch.GetElapsedTime(_cachedTimestamp) < CacheTtl)
            {
                return _cachedApps;
            }

            var collected = CollectInstalledAppsOnSta();
            _cachedApps = collected;
            _cachedTimestamp = Stopwatch.GetTimestamp();
            return collected;
        }
    }

    private IReadOnlyList<SearchResultItem> CollectInstalledAppsOnSta()
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
        {
            return CollectAllSources();
        }

        IReadOnlyList<SearchResultItem> result = [];
        Exception? captured = null;

        var staThread = new Thread(() =>
        {
            try
            {
                result = CollectAllSources();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        })
        {
            IsBackground = true,
            Name = "CyberLaunch.InstalledAppsScan"
        };

        staThread.SetApartmentState(ApartmentState.STA);
        staThread.Start();
        if (!staThread.Join(TimeSpan.FromSeconds(10)))
        {
            _logger?.Warn("Installed apps scan timed out after 10s on STA worker.");
            return [];
        }

        if (captured is not null)
        {
            _logger?.Warn($"Installed apps scan failed on STA worker: {captured.Message}");
        }

        return result;
    }

    private IReadOnlyList<SearchResultItem> CollectAllSources()
    {
        var comHr = NativeMethods.CoInitializeEx(nint.Zero, NativeMethods.COINIT_APARTMENTTHREADED);
        var shouldUninitialize = comHr == NativeMethods.S_OK || comHr == NativeMethods.S_FALSE;

        try
        {
            var candidates = new List<(SearchResultItem Item, int Priority)>();
            CollectStartMenuShortcuts(candidates);
            CollectShellAppsFolder(candidates);
            CollectRegistryAppPaths(candidates);
            return DeduplicateAndSort(candidates);
        }
        finally
        {
            if (shouldUninitialize)
            {
                NativeMethods.CoUninitialize();
            }
        }
    }

    private void CollectStartMenuShortcuts(List<(SearchResultItem Item, int Priority)> candidates)
    {
        var folders = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        };

        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var enumOptions = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true
        };

        foreach (var folder in folders)
        {
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                continue;
            }

            try
            {
                foreach (var lnkPath in Directory.EnumerateFiles(folder, "*.lnk", enumOptions))
                {
                    if (!seenPaths.Add(lnkPath))
                    {
                        continue;
                    }

                    try
                    {
                        var title = CleanTitle(Path.GetFileNameWithoutExtension(lnkPath));
                        if (string.IsNullOrWhiteSpace(title) || IsFilteredNoise(title, lnkPath))
                        {
                            continue;
                        }

                        var resolved = ShellLinkResolver.TryResolve(lnkPath);
                        if (resolved is null || string.IsNullOrWhiteSpace(resolved.Value.TargetPath))
                        {
                            continue;
                        }

                        var target = ExpandAndNormalizePath(resolved.Value.TargetPath);
                        if (string.IsNullOrWhiteSpace(target) ||
                            target.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ||
                            IsFilteredNoise(title, target) ||
                            IsIgnoredTargetFile(target) ||
                            !File.Exists(target))
                        {
                            continue;
                        }

                        var arguments = string.IsNullOrWhiteSpace(resolved.Value.Arguments)
                            ? string.Empty
                            : Environment.ExpandEnvironmentVariables(resolved.Value.Arguments.Trim());

                        var workingDir = string.IsNullOrWhiteSpace(resolved.Value.WorkingDirectory)
                            ? string.Empty
                            : ExpandAndNormalizePath(resolved.Value.WorkingDirectory);
                        if (string.IsNullOrWhiteSpace(workingDir) || !Directory.Exists(workingDir))
                        {
                            workingDir = Path.GetDirectoryName(target) ?? string.Empty;
                        }

                        var item = CreateAppItem(
                            title: title,
                            subtitle: Path.GetDirectoryName(target) ?? target,
                            target: target,
                            arguments: arguments,
                            workingDirectory: workingDir);
                        candidates.Add((item, 3));
                    }
                    catch (Exception ex)
                    {
                        _logger?.Warn($"Skipping shortcut '{lnkPath}': {ex.Message}");
                    }
                }
            }
            catch (Exception ex)
            {
                _logger?.Warn($"Failed enumerating Start Menu folder '{folder}': {ex.Message}");
            }
        }
    }

    private void CollectShellAppsFolder(List<(SearchResultItem Item, int Priority)> candidates)
    {
        var folderPtr = nint.Zero;
        var enumPtr = nint.Zero;
        IShellItem? folder = null;
        IEnumShellItems? enumerator = null;

        try
        {
            var iidShellItem = NativeMethods.IID_IShellItem;
            var hr = NativeMethods.SHCreateItemFromParsingName(
                "shell:AppsFolder",
                nint.Zero,
                ref iidShellItem,
                out folderPtr);
            if (hr != NativeMethods.S_OK || folderPtr == nint.Zero)
            {
                _logger?.Warn($"SHCreateItemFromParsingName(shell:AppsFolder) failed (HRESULT 0x{hr:X8}).");
                return;
            }

            folder = (IShellItem)Marshal.GetTypedObjectForIUnknown(folderPtr, typeof(IShellItem));
            Marshal.Release(folderPtr);
            folderPtr = nint.Zero;

            var bhidEnum = NativeMethods.BHID_EnumItems;
            var iidEnum = NativeMethods.IID_IEnumShellItems;
            hr = folder.BindToHandler(nint.Zero, ref bhidEnum, ref iidEnum, out enumPtr);
            if (hr != NativeMethods.S_OK || enumPtr == nint.Zero)
            {
                _logger?.Warn($"BindToHandler(BHID_EnumItems) failed (HRESULT 0x{hr:X8}).");
                return;
            }

            enumerator = (IEnumShellItems)Marshal.GetTypedObjectForIUnknown(enumPtr, typeof(IEnumShellItems));
            Marshal.Release(enumPtr);
            enumPtr = nint.Zero;

            while (enumerator.Next(1, out var itemPtr, out var fetched) == NativeMethods.S_OK && fetched == 1)
            {
                IShellItem? shellItem = null;
                try
                {
                    if (itemPtr == nint.Zero)
                    {
                        continue;
                    }

                    shellItem = (IShellItem)Marshal.GetTypedObjectForIUnknown(itemPtr, typeof(IShellItem));
                    Marshal.Release(itemPtr);
                    itemPtr = nint.Zero;

                    var displayName = TryGetShellItemName(shellItem, NativeMethods.SIGDN_NORMALDISPLAY);
                    var parsingName = TryGetShellItemName(shellItem, NativeMethods.SIGDN_DESKTOPABSOLUTEPARSING);

                    if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(parsingName))
                    {
                        continue;
                    }

                    var title = CleanTitle(displayName);
                    if (string.IsNullOrWhiteSpace(title) || IsFilteredNoise(title, parsingName))
                    {
                        continue;
                    }

                    var resolvedItem = BuildAppsFolderItem(title, parsingName.Trim());
                    if (resolvedItem is not null)
                    {
                        candidates.Add((resolvedItem, 2));
                    }
                }
                catch (Exception ex)
                {
                    _logger?.Warn($"Skipping shell:AppsFolder item: {ex.Message}");
                }
                finally
                {
                    if (itemPtr != nint.Zero)
                    {
                        Marshal.Release(itemPtr);
                    }

                    if (shellItem is not null && Marshal.IsComObject(shellItem))
                    {
                        Marshal.FinalReleaseComObject(shellItem);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed enumerating shell:AppsFolder: {ex.Message}");
        }
        finally
        {
            if (enumPtr != nint.Zero)
            {
                Marshal.Release(enumPtr);
            }

            if (folderPtr != nint.Zero)
            {
                Marshal.Release(folderPtr);
            }

            if (enumerator is not null && Marshal.IsComObject(enumerator))
            {
                Marshal.FinalReleaseComObject(enumerator);
            }

            if (folder is not null && Marshal.IsComObject(folder))
            {
                Marshal.FinalReleaseComObject(folder);
            }
        }
    }

    private static SearchResultItem? BuildAppsFolderItem(string title, string parsingName)
    {
        if (TryResolveKnownFolderParsingName(parsingName, out var knownPath))
        {
            if (IsFilteredNoise(title, knownPath) || IsIgnoredTargetFile(knownPath) || !File.Exists(knownPath))
            {
                return null;
            }

            return CreateAppItem(
                title: title,
                subtitle: Path.GetDirectoryName(knownPath) ?? knownPath,
                target: knownPath,
                arguments: string.Empty,
                workingDirectory: Path.GetDirectoryName(knownPath) ?? string.Empty);
        }

        if (Path.IsPathRooted(parsingName))
        {
            if (parsingName.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ||
                IsFilteredNoise(title, parsingName) ||
                IsIgnoredTargetFile(parsingName) ||
                !File.Exists(parsingName))
            {
                return null;
            }

            return CreateAppItem(
                title: title,
                subtitle: Path.GetDirectoryName(parsingName) ?? parsingName,
                target: parsingName,
                arguments: string.Empty,
                workingDirectory: Path.GetDirectoryName(parsingName) ?? string.Empty);
        }

        var shellTarget = parsingName.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)
            ? parsingName
            : $"shell:AppsFolder\\{parsingName}";

        return CreateAppItem(
            title: title,
            subtitle: "Windows App",
            target: shellTarget,
            arguments: string.Empty,
            workingDirectory: string.Empty);
    }

    private void CollectRegistryAppPaths(List<(SearchResultItem Item, int Priority)> candidates)
    {
        const string appPathsSubKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths";
        ScanRegistryAppPathsHive(Registry.CurrentUser, appPathsSubKey, candidates);
        ScanRegistryAppPathsHive(Registry.LocalMachine, appPathsSubKey, candidates);
    }

    private void ScanRegistryAppPathsHive(
        RegistryKey hive,
        string subKeyPath,
        List<(SearchResultItem Item, int Priority)> candidates)
    {
        try
        {
            using var root = hive.OpenSubKey(subKeyPath, writable: false);
            if (root is null)
            {
                return;
            }

            foreach (var entryName in root.GetSubKeyNames())
            {
                try
                {
                    using var entryKey = root.OpenSubKey(entryName, writable: false);
                    var rawPath = entryKey?.GetValue(null) as string;
                    if (string.IsNullOrWhiteSpace(rawPath))
                    {
                        continue;
                    }

                    var target = ExpandAndNormalizePath(rawPath);
                    if (string.IsNullOrWhiteSpace(target) ||
                        target.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) ||
                        IsIgnoredTargetFile(target) ||
                        !File.Exists(target))
                    {
                        continue;
                    }

                    var title = ResolveFriendlyAppName(target, entryName);
                    if (string.IsNullOrWhiteSpace(title) || IsFilteredNoise(title, target) || IsFilteredNoise(entryName, target))
                    {
                        continue;
                    }

                    var item = CreateAppItem(
                        title: title,
                        subtitle: Path.GetDirectoryName(target) ?? target,
                        target: target,
                        arguments: string.Empty,
                        workingDirectory: Path.GetDirectoryName(target) ?? string.Empty);
                    candidates.Add((item, 1));
                }
                catch (Exception ex)
                {
                    _logger?.Warn($"Skipping App Paths entry '{entryName}': {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Failed reading registry App Paths from {hive.Name}: {ex.Message}");
        }
    }

    private static IReadOnlyList<SearchResultItem> DeduplicateAndSort(
        List<(SearchResultItem Item, int Priority)> candidates)
    {
        var byTargetAndArgs = new Dictionary<string, (SearchResultItem Item, int Priority)>(StringComparer.OrdinalIgnoreCase);

        foreach (var candidate in candidates)
        {
            var targetKey = NormalizeTargetKey(candidate.Item.Target);
            var argsKey = candidate.Item.Arguments.Trim();
            var compositeKey = $"{targetKey}|{argsKey}";

            if (!byTargetAndArgs.TryGetValue(compositeKey, out var existing) ||
                IsBetterCandidate(candidate, existing))
            {
                byTargetAndArgs[compositeKey] = candidate;
            }
        }

        var byDisplayName = new Dictionary<string, (SearchResultItem Item, int Priority)>(StringComparer.OrdinalIgnoreCase);
        var result = new List<SearchResultItem>(byTargetAndArgs.Count);

        foreach (var candidate in byTargetAndArgs.Values)
        {
            if (!string.IsNullOrWhiteSpace(candidate.Item.Arguments))
            {
                result.Add(candidate.Item);
                continue;
            }

            var nameKey = NormalizeDisplayNameKey(candidate.Item.Title);
            if (!byDisplayName.TryGetValue(nameKey, out var existing) ||
                IsBetterCandidate(candidate, existing))
            {
                byDisplayName[nameKey] = candidate;
            }
        }

        foreach (var entry in byDisplayName.Values)
        {
            result.Add(entry.Item);
        }

        result.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase));
        return result;
    }

    private static bool IsBetterCandidate(
        (SearchResultItem Item, int Priority) candidate,
        (SearchResultItem Item, int Priority) existing)
    {
        if (candidate.Priority != existing.Priority)
        {
            return candidate.Priority > existing.Priority;
        }

        var candShell = candidate.Item.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
        var existShell = existing.Item.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
        if (candShell != existShell)
        {
            return !candShell;
        }

        var candHasWorkDir = !string.IsNullOrWhiteSpace(candidate.Item.WorkingDirectory);
        var existHasWorkDir = !string.IsNullOrWhiteSpace(existing.Item.WorkingDirectory);
        if (candHasWorkDir != existHasWorkDir)
        {
            return candHasWorkDir;
        }

        return candidate.Item.Title.Length < existing.Item.Title.Length;
    }

    private static SearchResultItem CreateAppItem(
        string title,
        string subtitle,
        string target,
        string arguments,
        string workingDirectory)
    {
        var isShellTarget = target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
        var idSource = string.IsNullOrWhiteSpace(arguments) ? target : $"{target}|{arguments}";

        return new SearchResultItem(
            Id: $"app:{idSource}",
            Title: title,
            Subtitle: subtitle,
            Kind: SearchResultKind.InstalledApp,
            ActionType: ActionType.LaunchApp,
            Target: target,
            Arguments: arguments,
            WorkingDirectory: workingDirectory,
            IconPath: null,
            VectorIconKey: null,
            Score: 0.0,
            CanPinToWheel: true,
            CanRunAsAdmin: !isShellTarget,
            CanOpenLocation: !isShellTarget);
    }

    private static string? TryGetShellItemName(IShellItem item, uint sigdn)
    {
        if (item.GetDisplayName(sigdn, out var ptr) != NativeMethods.S_OK || ptr == nint.Zero)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(ptr);
        }
        finally
        {
            NativeMethods.CoTaskMemFree(ptr);
        }
    }

    private static bool TryResolveKnownFolderParsingName(string parsingName, out string resolvedPath)
    {
        resolvedPath = string.Empty;
        if (!parsingName.StartsWith('{'))
        {
            return false;
        }

        var endBrace = parsingName.IndexOf('}');
        if (endBrace <= 1 || endBrace + 1 >= parsingName.Length)
        {
            return false;
        }

        var sep = parsingName[endBrace + 1];
        if (sep != '\\' && sep != '/')
        {
            return false;
        }

        if (!Guid.TryParse(parsingName.AsSpan(1, endBrace - 1), out var folderId))
        {
            return false;
        }

        if (NativeMethods.SHGetKnownFolderPath(ref folderId, 0, nint.Zero, out var folderPtr) != NativeMethods.S_OK ||
            folderPtr == nint.Zero)
        {
            return false;
        }

        try
        {
            var baseDir = Marshal.PtrToStringUni(folderPtr);
            if (string.IsNullOrWhiteSpace(baseDir))
            {
                return false;
            }

            var relative = parsingName[(endBrace + 2)..].TrimStart('\\', '/');
            resolvedPath = Path.Combine(baseDir, relative);
            return true;
        }
        finally
        {
            NativeMethods.CoTaskMemFree(folderPtr);
        }
    }

    private static string ResolveFriendlyAppName(string exePath, string registrySubKeyName)
    {
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exePath);
            var candidate = !string.IsNullOrWhiteSpace(info.FileDescription)
                ? info.FileDescription
                : info.ProductName;

            if (!string.IsNullOrWhiteSpace(candidate))
            {
                var trimmed = candidate.Trim();
                if (trimmed.Length <= 48 && !trimmed.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    return trimmed;
                }
            }
        }
        catch
        {
            // Fall back to filename / registry subkey name.
        }

        var fallback = Path.GetFileNameWithoutExtension(registrySubKeyName);
        if (string.IsNullOrWhiteSpace(fallback))
        {
            fallback = Path.GetFileNameWithoutExtension(exePath);
        }

        return CleanTitle(fallback);
    }

    private static string ExpandAndNormalizePath(string rawPath)
    {
        var expanded = Environment.ExpandEnvironmentVariables(rawPath.Trim()).Trim('"').Trim();
        if (string.IsNullOrWhiteSpace(expanded))
        {
            return string.Empty;
        }

        try
        {
            return Path.IsPathRooted(expanded) ? Path.GetFullPath(expanded) : expanded;
        }
        catch
        {
            return expanded;
        }
    }

    private static string NormalizeTargetKey(string target)
    {
        var trimmed = target.Trim();
        if (trimmed.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        try
        {
            return Path.GetFullPath(trimmed).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return trimmed;
        }
    }

    private static string NormalizeDisplayNameKey(string title) =>
        title.Trim();

    private static string CleanTitle(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^4].Trim();
        }

        return trimmed;
    }

    private static bool IsFilteredNoise(string title, string target)
    {
        var targetFileName = string.Empty;
        try
        {
            if (!target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            {
                targetFileName = Path.GetFileNameWithoutExtension(target);
            }
        }
        catch
        {
            // Ignore malformed path.
        }

        if (targetFileName.Equals("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        foreach (var token in FilteredNoiseTokens)
        {
            if (title.Contains(token, StringComparison.OrdinalIgnoreCase) ||
                targetFileName.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsIgnoredTargetFile(string path)
    {
        try
        {
            var ext = Path.GetExtension(path);
            return !string.IsNullOrEmpty(ext) && IgnoredFileExtensions.Contains(ext);
        }
        catch
        {
            return false;
        }
    }
}
