using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.Core.Config;

/// <summary>
/// Exports/imports portable Cyber Launch profiles for cross-PC transfer.
/// Export rewrites well-known folder prefixes to environment tokens (%USERPROFILE%, %LOCALAPPDATA%, ...)
/// and embeds small custom icons as base64. Import accepts both portable packages and raw legacy
/// <see cref="AppConfig"/> JSON, restores icons, remaps foreign user-profile paths and reports
/// (never deletes) anything that is missing on the target PC.
/// </summary>
public sealed class ConfigPortabilityService : IConfigPortabilityService
{
    public const string EmbeddedIconScheme = "embedded://";
    public const long MaxEmbeddedIconBytes = 512 * 1024;

    public const string IssueKeyMissingTarget = "studio.import.issueMissingTarget";
    public const string IssueKeyMissingIcon = "studio.import.issueMissingIcon";
    public const string IssueKeyRemappedPath = "studio.import.issueRemappedPath";
    public const string IssueKeyMissingMonitor = "studio.import.issueMissingMonitor";
    public const string IssueKeyHotkeyConflict = "studio.import.issueHotkeyConflict";
    public const string IssueKeyInvalidTarget = "studio.import.issueInvalidTarget";

    private const int MaxIconFileNameLength = 96;

    private static readonly Regex ForeignUserPathRegex = new(
        @"^[A-Za-z]:\\Users\\([^\\]+)\\(.+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly ISliceTargetValidator? _targetValidator;

    /// <summary>Token ("%LOCALAPPDATA%") / root path pairs, longest root first.</summary>
    private readonly IReadOnlyList<KeyValuePair<string, string>> _folderTokens;

    private readonly string _currentUserProfile;

    public ConfigPortabilityService(ISliceTargetValidator? targetValidator = null)
        : this(targetValidator, folderTokens: null)
    {
    }

    /// <summary>
    /// Test/advanced constructor: <paramref name="folderTokens"/> maps environment variable names
    /// (e.g. "USERPROFILE", "LOCALAPPDATA") to root folders, replacing the live machine folders.
    /// </summary>
    public ConfigPortabilityService(ISliceTargetValidator? targetValidator, IReadOnlyDictionary<string, string>? folderTokens)
    {
        _targetValidator = targetValidator;

        var tokens = folderTokens ?? GetSystemFolderTokens();
        _folderTokens = tokens
            .Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => new KeyValuePair<string, string>(
                "%" + p.Key.Trim('%').ToUpperInvariant() + "%",
                p.Value.TrimEnd('\\', '/')))
            .Where(p => p.Value.Length > 2)
            .OrderByDescending(p => p.Value.Length)
            .ToList();

        _currentUserProfile = tokens.TryGetValue("USERPROFILE", out var profile) && !string.IsNullOrWhiteSpace(profile)
            ? profile.TrimEnd('\\', '/')
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\', '/');
    }

    public void ExportPortable(string destinationPath, AppConfig config, string appVersion = "1.0.0")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(config);

        var clone = ConfigValidator.Normalize(config.DeepClone());
        var package = new PortableConfigPackage
        {
            Format = PortableConfigPackage.ExpectedFormat,
            FormatVersion = PortableConfigPackage.CurrentFormatVersion,
            ExportedAtUtc = DateTimeOffset.UtcNow,
            AppVersion = string.IsNullOrWhiteSpace(appVersion) ? "1.0.0" : appVersion.Trim(),
            Config = clone,
            EmbeddedIcons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        };

        foreach (var slice in EnumerateSlices(clone.RootMenu.Slices))
        {
            slice.Target = ToPortablePath(slice.Target) ?? string.Empty;
            slice.WorkingDirectory = ToPortablePath(slice.WorkingDirectory) ?? string.Empty;
            slice.IconPath = ExportIconPath(slice.IconPath, package.EmbeddedIcons);
        }

        var json = JsonSerializer.Serialize(package, ConfigJsonOptions.Default);
        WriteAtomic(destinationPath, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json));
    }

    public ConfigImportReport ImportPortable(
        string sourcePath,
        IReadOnlyList<MonitorInfo> availableMonitors,
        string iconsDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);

        var json = File.ReadAllText(sourcePath);
        var loaded = DeserializeAnyConfig(json, out var package)
            ?? throw new InvalidDataException("Configuration file is empty or null.");
        var config = ConfigValidator.Normalize(loaded);

        var issues = new List<ImportIssue>();
        var restoredIcons = RestoreEmbeddedIcons(package?.EmbeddedIcons, iconsDirectory, out var iconsRestored);

        var context = new ImportContext(issues, restoredIcons);
        WalkImport(config.RootMenu.Slices, string.IsNullOrWhiteSpace(config.RootMenu.Title) ? "Main" : config.RootMenu.Title, context);

        CheckPinnedMonitor(config.Display, availableMonitors ?? [], issues);

        return new ConfigImportReport(
            config,
            context.TotalSlots,
            context.ValidSlots,
            context.RemappedPaths,
            iconsRestored,
            issues);
    }

    /// <summary>
    /// Deserializes either a <see cref="PortableConfigPackage"/> (detected by <c>"format": "CyberLaunch.PortableProfile"</c>)
    /// or a raw legacy <see cref="AppConfig"/> document. Throws <see cref="JsonException"/> on malformed JSON and
    /// <see cref="InvalidDataException"/> on unsupported documents.
    /// </summary>
    public static AppConfig? DeserializeAnyConfig(string json, out PortableConfigPackage? package)
    {
        package = null;
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        using var doc = JsonDocument.Parse(json, DocumentOptions);
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Configuration file must contain a JSON object.");
        }

        string? format = null;
        foreach (var prop in root.EnumerateObject())
        {
            if (string.Equals(prop.Name, "format", StringComparison.OrdinalIgnoreCase) &&
                prop.Value.ValueKind == JsonValueKind.String)
            {
                format = prop.Value.GetString();
                break;
            }
        }

        if (format is null)
        {
            return root.Deserialize<AppConfig>(ConfigJsonOptions.Default);
        }

        if (!string.Equals(format, PortableConfigPackage.ExpectedFormat, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Unsupported profile format '{format}'.");
        }

        package = root.Deserialize<PortableConfigPackage>(ConfigJsonOptions.Default)
            ?? throw new InvalidDataException("Portable profile is empty.");
        return package.Config ?? throw new InvalidDataException("Portable profile does not contain a configuration.");
    }

    /// <summary>
    /// Rewrites an absolute path under a well-known folder to its portable environment token form
    /// (longest matching root first, case-insensitive). Non-matching values are returned unchanged.
    /// </summary>
    public string? ToPortablePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            path.StartsWith('%') ||
            path.StartsWith(EmbeddedIconScheme, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        foreach (var (token, root) in _folderTokens)
        {
            if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase) &&
                (path.Length == root.Length || path[root.Length] is '\\' or '/'))
            {
                return token + path[root.Length..];
            }
        }

        return path;
    }

    /// <summary>
    /// Expands portable environment tokens (configured folder tokens first, then process environment).
    /// </summary>
    public string? ExpandPortablePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.Contains('%'))
        {
            return path;
        }

        var result = path;
        foreach (var (token, root) in _folderTokens)
        {
            if (result.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                result = result.Replace(token, root, StringComparison.OrdinalIgnoreCase);
            }
        }

        try
        {
            return Environment.ExpandEnvironmentVariables(result);
        }
        catch (ArgumentException)
        {
            return result;
        }
    }

    /// <summary>
    /// Produces a safe icon file name (no directories, no traversal, .png/.ico only) or null when unusable.
    /// </summary>
    public static string? SanitizeIconFileName(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        var name = key.Replace('/', '\\');
        var lastSeparator = name.LastIndexOf('\\');
        if (lastSeparator >= 0)
        {
            name = name[(lastSeparator + 1)..];
        }

        var invalid = Path.GetInvalidFileNameChars();
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
        {
            builder.Append(ch == ':' || ch < 32 || Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
        }

        name = builder.ToString().Trim().Trim('.', ' ');
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var extension = Path.GetExtension(name).ToLowerInvariant();
        if (extension is not (".png" or ".ico"))
        {
            return null;
        }

        var stem = Path.GetFileNameWithoutExtension(name).Trim().TrimEnd('.');
        if (string.IsNullOrEmpty(stem) || stem.All(c => c == '.' || c == '_'))
        {
            return null;
        }

        if (ReservedDeviceNames.Contains(stem.Split('.')[0]))
        {
            stem = "_" + stem;
        }

        if (stem.Length > MaxIconFileNameLength)
        {
            stem = stem[..MaxIconFileNameLength];
        }

        return stem + extension;
    }

    private string? ExportIconPath(string? iconPath, Dictionary<string, string> embeddedIcons)
    {
        if (string.IsNullOrWhiteSpace(iconPath))
        {
            return iconPath;
        }

        if (iconPath.StartsWith(EmbeddedIconScheme, StringComparison.OrdinalIgnoreCase))
        {
            return iconPath;
        }

        var expanded = ExpandPortablePath(iconPath) ?? iconPath;
        try
        {
            var extension = Path.GetExtension(expanded).ToLowerInvariant();
            if (extension is ".png" or ".ico" && Path.IsPathFullyQualified(expanded))
            {
                var info = new FileInfo(expanded);
                if (info.Exists && info.Length > 0 && info.Length <= MaxEmbeddedIconBytes)
                {
                    var bytes = File.ReadAllBytes(expanded);
                    if (bytes.Length > 0 && bytes.Length <= MaxEmbeddedIconBytes)
                    {
                        var key = MakeIconKey(Path.GetFileNameWithoutExtension(expanded), extension, bytes);
                        embeddedIcons[key] = Convert.ToBase64String(bytes);
                        return EmbeddedIconScheme + key;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Fall through to a portable path reference.
        }

        return ToPortablePath(expanded);
    }

    private static string MakeIconKey(string stem, string extension, byte[] bytes)
    {
        var safeStem = new StringBuilder(stem.Length);
        foreach (var ch in stem)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            {
                safeStem.Append(ch);
            }
            else if (safeStem.Length > 0 && safeStem[^1] != '_')
            {
                safeStem.Append('_');
            }
        }

        var cleanStem = safeStem.ToString().Trim('_');
        if (cleanStem.Length == 0)
        {
            cleanStem = "icon";
        }
        else if (cleanStem.Length > 40)
        {
            cleanStem = cleanStem[..40];
        }

        var hash = Convert.ToHexString(SHA256.HashData(bytes))[..12].ToLowerInvariant();
        return $"{cleanStem}_{hash}{extension}";
    }

    private static Dictionary<string, string> RestoreEmbeddedIcons(
        Dictionary<string, string>? embeddedIcons,
        string iconsDirectory,
        out int restoredCount)
    {
        restoredCount = 0;
        var restored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (embeddedIcons is null || embeddedIcons.Count == 0 || string.IsNullOrWhiteSpace(iconsDirectory))
        {
            return restored;
        }

        string root;
        try
        {
            root = Path.GetFullPath(iconsDirectory).TrimEnd('\\', '/');
            Directory.CreateDirectory(root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return restored;
        }

        var rootWithSeparator = root + Path.DirectorySeparatorChar;
        var maxBase64Length = (MaxEmbeddedIconBytes + 2) / 3 * 4 + 16;

        foreach (var (key, base64) in embeddedIcons)
        {
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(base64) || base64.Length > maxBase64Length)
            {
                continue;
            }

            var safeName = SanitizeIconFileName(key);
            if (safeName is null)
            {
                continue;
            }

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(base64);
            }
            catch (FormatException)
            {
                continue;
            }

            if (bytes.Length == 0 || bytes.Length > MaxEmbeddedIconBytes || !HasImageSignature(bytes, Path.GetExtension(safeName)))
            {
                continue;
            }

            try
            {
                var fullPath = Path.GetFullPath(Path.Combine(root, safeName));
                if (!fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                WriteAtomic(fullPath, bytes);
                restored[key] = fullPath;
                restoredCount++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Skip unwritable icon; the slice will report MissingIcon.
            }
        }

        return restored;
    }

    private static bool HasImageSignature(byte[] bytes, string extension)
    {
        if (string.Equals(extension, ".png", StringComparison.OrdinalIgnoreCase))
        {
            return bytes.Length >= 8 &&
                   bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47 &&
                   bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A;
        }

        if (string.Equals(extension, ".ico", StringComparison.OrdinalIgnoreCase))
        {
            return bytes.Length >= 6 && bytes[0] == 0 && bytes[1] == 0 && bytes[2] == 1 && bytes[3] == 0;
        }

        return false;
    }

    private void WalkImport(List<SliceItem>? slices, string menuPath, ImportContext context)
    {
        if (slices is null)
        {
            return;
        }

        foreach (var slice in slices)
        {
            if (slice is null || slice.ActionType == ActionType.Empty)
            {
                continue;
            }

            var iconIssueRecorded = ImportIcon(slice, menuPath, context);

            if (slice.ActionType == ActionType.Submenu)
            {
                WalkImport(slice.Children, $"{menuPath} / {slice.Label}", context);
                continue;
            }

            context.TotalSlots++;
            var remapRecorded = ImportPaths(slice, menuPath, context);
            ValidateImportedSlice(slice, menuPath, context, iconIssueRecorded, remapRecorded);
        }
    }

    /// <returns>True when a MissingIcon issue was recorded for the slice.</returns>
    private bool ImportIcon(SliceItem slice, string menuPath, ImportContext context)
    {
        var icon = slice.IconPath;
        if (string.IsNullOrWhiteSpace(icon))
        {
            return false;
        }

        if (icon.StartsWith(EmbeddedIconScheme, StringComparison.OrdinalIgnoreCase))
        {
            var key = icon[EmbeddedIconScheme.Length..];
            if (context.RestoredIcons.TryGetValue(key, out var restoredPath))
            {
                slice.IconPath = restoredPath;
                return false;
            }

            slice.IconPath = null;
            context.Issues.Add(new ImportIssue(
                ImportIssueKind.MissingIcon, ImportIssueSeverity.Warning, menuPath, slice.Label, icon, IssueKeyMissingIcon, key));
            return true;
        }

        var expanded = ExpandPortablePath(icon) ?? icon;
        slice.IconPath = expanded;

        if (!IsFullyQualified(expanded) || PathExists(expanded))
        {
            return false;
        }

        if (TryRemapForeignUserPath(expanded, out var remapped) && PathExists(remapped))
        {
            slice.IconPath = remapped;
            context.RemappedPaths++;
            context.Issues.Add(new ImportIssue(
                ImportIssueKind.RemappedPath, ImportIssueSeverity.Info, menuPath, slice.Label, remapped, IssueKeyRemappedPath, expanded));
            return false;
        }

        context.Issues.Add(new ImportIssue(
            ImportIssueKind.MissingIcon, ImportIssueSeverity.Warning, menuPath, slice.Label, expanded, IssueKeyMissingIcon));
        return true;
    }

    /// <returns>True when a RemappedPath issue was recorded for the slice target.</returns>
    private bool ImportPaths(SliceItem slice, string menuPath, ImportContext context)
    {
        slice.Target = ExpandPortablePath(slice.Target) ?? string.Empty;
        slice.WorkingDirectory = ExpandPortablePath(slice.WorkingDirectory) ?? string.Empty;

        var remapRecorded = false;
        if (slice.ActionType is ActionType.LaunchApp or ActionType.OpenFolder &&
            IsFullyQualified(slice.Target) &&
            !PathExists(slice.Target) &&
            TryRemapForeignUserPath(slice.Target, out var remappedTarget))
        {
            context.RemappedPaths++;
            context.Issues.Add(new ImportIssue(
                ImportIssueKind.RemappedPath, ImportIssueSeverity.Info, menuPath, slice.Label, remappedTarget, IssueKeyRemappedPath, slice.Target));
            slice.Target = remappedTarget;
            remapRecorded = true;
        }

        if (IsFullyQualified(slice.WorkingDirectory) &&
            !Directory.Exists(slice.WorkingDirectory) &&
            TryRemapForeignUserPath(slice.WorkingDirectory, out var remappedWorkingDirectory))
        {
            context.RemappedPaths++;
            context.Issues.Add(new ImportIssue(
                ImportIssueKind.RemappedPath, ImportIssueSeverity.Info, menuPath, slice.Label, remappedWorkingDirectory, IssueKeyRemappedPath, slice.WorkingDirectory));
            slice.WorkingDirectory = remappedWorkingDirectory;
        }

        return remapRecorded;
    }

    private void ValidateImportedSlice(SliceItem slice, string menuPath, ImportContext context, bool iconIssueRecorded, bool remapRecorded)
    {
        SliceValidationResult result;
        if (_targetValidator is not null)
        {
            try
            {
                result = _targetValidator.ValidateSlice(slice);
            }
            catch (Exception ex)
            {
                result = new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: ex.Message);
            }
        }
        else
        {
            result = ValidateFallback(slice);
        }

        switch (result.Status)
        {
            case SliceValidationStatus.Valid:
                context.ValidSlots++;
                break;

            case SliceValidationStatus.Remapped:
                context.ValidSlots++;
                if (!string.IsNullOrWhiteSpace(result.ResolvedTarget) &&
                    !string.Equals(result.ResolvedTarget, slice.Target, StringComparison.OrdinalIgnoreCase))
                {
                    var original = result.RemappedFrom ?? slice.Target;
                    slice.Target = result.ResolvedTarget;
                    context.RemappedPaths++;
                    context.Issues.Add(new ImportIssue(
                        ImportIssueKind.RemappedPath, ImportIssueSeverity.Info, menuPath, slice.Label, slice.Target, IssueKeyRemappedPath, original));
                }
                else if (!remapRecorded)
                {
                    context.RemappedPaths++;
                    context.Issues.Add(new ImportIssue(
                        ImportIssueKind.RemappedPath, ImportIssueSeverity.Info, menuPath, slice.Label, slice.Target, IssueKeyRemappedPath, result.RemappedFrom ?? result.Detail));
                }

                break;

            case SliceValidationStatus.MissingIcon:
                context.ValidSlots++;
                if (!iconIssueRecorded)
                {
                    context.Issues.Add(new ImportIssue(
                        ImportIssueKind.MissingIcon, ImportIssueSeverity.Warning, menuPath, slice.Label, slice.IconPath, IssueKeyMissingIcon, result.Detail));
                }

                break;

            case SliceValidationStatus.MissingTarget:
                context.Issues.Add(new ImportIssue(
                    ImportIssueKind.MissingTarget, ImportIssueSeverity.Warning, menuPath, slice.Label, slice.Target, IssueKeyMissingTarget, result.Detail));
                break;

            case SliceValidationStatus.InvalidTarget:
            default:
                context.Issues.Add(new ImportIssue(
                    ImportIssueKind.InvalidTarget, ImportIssueSeverity.Error, menuPath, slice.Label, slice.Target, IssueKeyInvalidTarget, result.Detail));
                break;
        }
    }

    /// <summary>
    /// Pure, dependency-free validation used when no platform validator is supplied.
    /// Only fully-qualified file-system targets are checked for existence; shell monikers,
    /// bare executables resolved via PATH (wt.exe) and URLs are accepted as-is.
    /// </summary>
    private static SliceValidationResult ValidateFallback(SliceItem slice)
    {
        var target = slice.Target?.Trim() ?? string.Empty;
        switch (slice.ActionType)
        {
            case ActionType.LaunchApp:
            case ActionType.OpenFolder:
                if (target.Length == 0)
                {
                    return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: "Empty target");
                }

                if (target.IndexOfAny(['<', '>', '|']) >= 0 && !target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                {
                    return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: "Illegal characters in path");
                }

                if (IsFullyQualified(target) && !PathExists(target))
                {
                    return new SliceValidationResult(SliceValidationStatus.MissingTarget, target);
                }

                return new SliceValidationResult(SliceValidationStatus.Valid, target);

            case ActionType.OpenUrl:
            case ActionType.SendShortcut:
                return target.Length == 0
                    ? new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: "Empty target")
                    : new SliceValidationResult(SliceValidationStatus.Valid, target);

            case ActionType.SystemCommand:
                return Enum.TryParse<SystemCommandKind>(target, ignoreCase: true, out var kind) && Enum.IsDefined(kind)
                    ? new SliceValidationResult(SliceValidationStatus.Valid, target)
                    : new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: $"Unknown system command '{target}'");

            default:
                return new SliceValidationResult(SliceValidationStatus.Valid, target);
        }
    }

    private bool TryRemapForeignUserPath(string rawPath, out string remappedPath)
    {
        remappedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        if (_targetValidator is not null)
        {
            try
            {
                if (_targetValidator.TryRemapForeignUserPath(rawPath, out var remapped) &&
                    !string.IsNullOrWhiteSpace(remapped) &&
                    !string.Equals(remapped, rawPath, StringComparison.OrdinalIgnoreCase))
                {
                    remappedPath = remapped;
                    return true;
                }
            }
            catch
            {
                // A faulty validator must never abort the import.
            }

            return false;
        }

        var match = ForeignUserPathRegex.Match(rawPath);
        if (!match.Success || string.IsNullOrEmpty(_currentUserProfile))
        {
            return false;
        }

        if (rawPath.StartsWith(_currentUserProfile + "\\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        try
        {
            var candidate = Path.Combine(_currentUserProfile, match.Groups[2].Value);
            if (PathExists(candidate))
            {
                remappedPath = candidate;
                return true;
            }
        }
        catch (ArgumentException)
        {
            // Malformed remainder; treat as not remappable.
        }

        return false;
    }

    private static void CheckPinnedMonitor(DisplayConfig display, IReadOnlyList<MonitorInfo> availableMonitors, List<ImportIssue> issues)
    {
        var device = display.PinnedMonitorDevice;
        var found = !string.IsNullOrWhiteSpace(device) &&
                    availableMonitors.Any(m => m is not null && string.Equals(m.DeviceName, device, StringComparison.OrdinalIgnoreCase));

        if (found)
        {
            return;
        }

        if (display.MonitorMode == MonitorMode.PinnedMonitor)
        {
            display.MonitorMode = MonitorMode.CursorMonitor;
            issues.Add(new ImportIssue(
                ImportIssueKind.MissingMonitor, ImportIssueSeverity.Warning, null, null, device, IssueKeyMissingMonitor, device));
        }

        display.PinnedMonitorDevice = null;
    }

    private static IEnumerable<SliceItem> EnumerateSlices(List<SliceItem>? slices)
    {
        if (slices is null)
        {
            yield break;
        }

        foreach (var slice in slices)
        {
            if (slice is null)
            {
                continue;
            }

            yield return slice;
            foreach (var child in EnumerateSlices(slice.Children))
            {
                yield return child;
            }
        }
    }

    private static bool IsFullyQualified(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            return Path.IsPathFullyQualified(path);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static bool PathExists(string path)
    {
        try
        {
            return File.Exists(path) || Directory.Exists(path);
        }
        catch
        {
            return false;
        }
    }

    private static Dictionary<string, string> GetSystemFolderTokens()
    {
        var tokens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        void Add(string name, Environment.SpecialFolder folder)
        {
            try
            {
                var path = Environment.GetFolderPath(folder);
                if (!string.IsNullOrWhiteSpace(path))
                {
                    tokens[name] = path;
                }
            }
            catch
            {
                // Folder not available on this system.
            }
        }

        Add("LOCALAPPDATA", Environment.SpecialFolder.LocalApplicationData);
        Add("APPDATA", Environment.SpecialFolder.ApplicationData);
        Add("USERPROFILE", Environment.SpecialFolder.UserProfile);
        Add("PROGRAMFILES(X86)", Environment.SpecialFolder.ProgramFilesX86);
        Add("PROGRAMFILES", Environment.SpecialFolder.ProgramFiles);
        Add("WINDIR", Environment.SpecialFolder.Windows);
        return tokens;
    }

    private static void WriteAtomic(string destinationPath, byte[] content)
    {
        var fullPath = Path.GetFullPath(destinationPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tempPath = Path.Combine(string.IsNullOrEmpty(directory) ? "." : directory, $".{Path.GetFileName(fullPath)}.tmp.{Guid.NewGuid():N}");
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                stream.Write(content, 0, content.Length);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup.
                }
            }
        }
    }

    private sealed class ImportContext(List<ImportIssue> issues, Dictionary<string, string> restoredIcons)
    {
        public List<ImportIssue> Issues { get; } = issues;
        public Dictionary<string, string> RestoredIcons { get; } = restoredIcons;
        public int TotalSlots { get; set; }
        public int ValidSlots { get; set; }
        public int RemappedPaths { get; set; }
    }
}
