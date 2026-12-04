using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Shell;

public sealed partial class SliceTargetValidator : ISliceTargetValidator
{
    private static readonly Guid IShellItemGuid = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");

    private readonly IBrowserDetector _browserDetector;
    private readonly ILogger? _logger;

    public SliceTargetValidator(IBrowserDetector? browserDetector = null, ILogger? logger = null)
    {
        _logger = logger;
        _browserDetector = browserDetector ?? new BrowserDetector(logger);
    }

    public bool TryRemapForeignUserPath(string rawPath, out string remappedPath)
    {
        remappedPath = string.Empty;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        var expanded = ExpandAndTrim(rawPath);
        if (string.IsNullOrWhiteSpace(expanded))
        {
            return false;
        }

        var match = ForeignUserPathRegex().Match(expanded);
        if (!match.Success)
        {
            return false;
        }

        var otherUser = match.Groups[1].Value;
        var subPath = match.Groups[2].Value
            .Replace('/', Path.DirectorySeparatorChar)
            .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (string.IsNullOrWhiteSpace(subPath))
        {
            return false;
        }

        var currentProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(currentProfile))
        {
            return false;
        }

        var currentUserFolder = Path.GetFileName(
            currentProfile.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(currentUserFolder) ||
            string.Equals(otherUser, currentUserFolder, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var candidate = Path.Combine(currentProfile, subPath);
        if (File.Exists(candidate) || Directory.Exists(candidate))
        {
            remappedPath = candidate;
            return true;
        }

        return false;
    }

    public SliceValidationResult ValidateSlice(SliceItem item)
    {
        if (item is null)
        {
            return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: "Slice item is null.");
        }

        var result = item.ActionType switch
        {
            ActionType.Empty => new SliceValidationResult(SliceValidationStatus.Valid),
            ActionType.Submenu => new SliceValidationResult(SliceValidationStatus.Valid),
            ActionType.LaunchApp => ValidateLaunchApp(item),
            ActionType.OpenFolder => ValidateOpenFolder(item),
            ActionType.OpenUrl => ValidateOpenUrl(item),
            ActionType.SystemCommand => ValidateSystemCommand(item),
            ActionType.SendShortcut => ValidateSendShortcut(item),
            _ => new SliceValidationResult(
                SliceValidationStatus.InvalidTarget,
                Detail: $"Unsupported action type: {item.ActionType}")
        };

        if (result.Status == SliceValidationStatus.Valid &&
            !string.IsNullOrWhiteSpace(item.IconPath) &&
            !item.IconPath.Trim().StartsWith("embedded://", StringComparison.OrdinalIgnoreCase))
        {
            var expandedIcon = ExpandAndTrim(item.IconPath);
            if (string.IsNullOrWhiteSpace(expandedIcon) || !File.Exists(expandedIcon))
            {
                return new SliceValidationResult(
                    SliceValidationStatus.MissingIcon,
                    ResolvedTarget: result.ResolvedTarget,
                    Detail: item.IconPath);
            }
        }

        return result;
    }

    private SliceValidationResult ValidateLaunchApp(SliceItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Target))
        {
            return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: "Application target is empty.");
        }

        var expanded = ExpandAndTrim(item.Target);
        if (string.IsNullOrWhiteSpace(expanded))
        {
            return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: item.Target);
        }

        if (expanded.Equals("AUTO_DEFAULT_BROWSER", StringComparison.OrdinalIgnoreCase) ||
            expanded.Equals("wt.exe", StringComparison.OrdinalIgnoreCase) ||
            expanded.Equals("wt", StringComparison.OrdinalIgnoreCase))
        {
            return new SliceValidationResult(SliceValidationStatus.Valid, ResolvedTarget: expanded);
        }

        if (expanded.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
        {
            var aumid = expanded["shell:AppsFolder\\".Length..];
            if (string.IsNullOrWhiteSpace(aumid))
            {
                return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: item.Target);
            }

            return VerifyShellAppsFolderItem(expanded)
                ? new SliceValidationResult(SliceValidationStatus.Valid, ResolvedTarget: expanded)
                : new SliceValidationResult(SliceValidationStatus.MissingTarget, Detail: expanded);
        }

        if (expanded.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return expanded.Length > "shell:".Length
                ? new SliceValidationResult(SliceValidationStatus.Valid, ResolvedTarget: expanded)
                : new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: item.Target);
        }

        var (resolvedTarget, _) = ShellTargetResolver.ResolveAppTarget(item.Target, _browserDetector);
        var systemResolved = ShellTargetResolver.ResolveExecutableOnSystem(expanded);
        if (systemResolved is null &&
            !Path.IsPathRooted(expanded) &&
            !expanded.Contains(Path.DirectorySeparatorChar) &&
            !expanded.Contains(Path.AltDirectorySeparatorChar) &&
            !Path.HasExtension(expanded))
        {
            systemResolved = ShellTargetResolver.ResolveExecutableOnSystem($"{expanded}.exe");
        }

        var candidate = systemResolved ?? resolvedTarget;
        if (File.Exists(candidate) || Directory.Exists(candidate))
        {
            return new SliceValidationResult(SliceValidationStatus.Valid, ResolvedTarget: candidate);
        }

        if (TryRemapForeignUserPath(item.Target, out var remappedPath))
        {
            return new SliceValidationResult(
                SliceValidationStatus.Remapped,
                ResolvedTarget: remappedPath,
                RemappedFrom: expanded);
        }

        return new SliceValidationResult(SliceValidationStatus.MissingTarget, Detail: expanded);
    }

    private SliceValidationResult ValidateOpenFolder(SliceItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Target))
        {
            return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: "Folder target is empty.");
        }

        var expanded = ExpandAndTrim(item.Target);
        if (string.IsNullOrWhiteSpace(expanded))
        {
            return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: item.Target);
        }

        if (expanded.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return expanded.Length > "shell:".Length
                ? new SliceValidationResult(SliceValidationStatus.Valid, ResolvedTarget: expanded)
                : new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: item.Target);
        }

        if (Directory.Exists(expanded))
        {
            return new SliceValidationResult(SliceValidationStatus.Valid, ResolvedTarget: expanded);
        }

        if (TryRemapForeignUserPath(item.Target, out var remappedPath) && Directory.Exists(remappedPath))
        {
            return new SliceValidationResult(
                SliceValidationStatus.Remapped,
                ResolvedTarget: remappedPath,
                RemappedFrom: expanded);
        }

        return new SliceValidationResult(SliceValidationStatus.MissingTarget, Detail: expanded);
    }

    private static SliceValidationResult ValidateOpenUrl(SliceItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Target))
        {
            return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: "URL target is empty.");
        }

        var url = item.Target.Trim();
        if (!url.Contains("://", StringComparison.Ordinal) &&
            !url.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            url = $"https://{url}";
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme is "http" or "https" && string.IsNullOrWhiteSpace(uri.Host)))
        {
            return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: item.Target);
        }

        return new SliceValidationResult(SliceValidationStatus.Valid, ResolvedTarget: url);
    }

    private static SliceValidationResult ValidateSystemCommand(SliceItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Target) ||
            !Enum.TryParse<SystemCommandKind>(item.Target.Trim(), ignoreCase: true, out var command) ||
            !Enum.IsDefined(command))
        {
            return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: item.Target);
        }

        return new SliceValidationResult(SliceValidationStatus.Valid, ResolvedTarget: command.ToString());
    }

    private static SliceValidationResult ValidateSendShortcut(SliceItem item)
    {
        if (!HotkeyParser.TryParse(item.Target, out var descriptor))
        {
            return new SliceValidationResult(SliceValidationStatus.InvalidTarget, Detail: item.Target);
        }

        return new SliceValidationResult(SliceValidationStatus.Valid, ResolvedTarget: descriptor.CanonicalText);
    }

    private bool VerifyShellAppsFolderItem(string parsingName)
    {
        var comHr = NativeMethods.CoInitializeEx(nint.Zero, NativeMethods.COINIT_APARTMENTTHREADED);
        var shouldUninitialize = comHr == NativeMethods.S_OK || comHr == NativeMethods.S_FALSE;

        var shellItemPtr = nint.Zero;
        try
        {
            var iid = IShellItemGuid;
            var hr = NativeMethods.SHCreateItemFromParsingName(parsingName, nint.Zero, ref iid, out shellItemPtr);
            return hr == 0 && shellItemPtr != nint.Zero;
        }
        catch (Exception ex)
        {
            _logger?.Warn($"SHCreateItemFromParsingName failed for '{parsingName}': {ex.Message}");
            return false;
        }
        finally
        {
            if (shellItemPtr != nint.Zero)
            {
                _ = Marshal.Release(shellItemPtr);
            }

            if (shouldUninitialize)
            {
                NativeMethods.CoUninitialize();
            }
        }
    }

    private static string ExpandAndTrim(string rawPath) =>
        Environment.ExpandEnvironmentVariables(rawPath.Trim()).Trim('"').Trim();

    [GeneratedRegex(@"^[A-Za-z]:[\\/]Users[\\/]([^\\/]+)[\\/](.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex ForeignUserPathRegex();
}
