using System.Text;
using System.Text.RegularExpressions;
using CyberLaunch.Core.Config;

namespace CyberLaunch.Core.Platform;

public static partial class TaskbandFavoritesParser
{
    [GeneratedRegex(@"[A-Za-z0-9._-]{3,}_[A-Za-z0-9]{10,16}![A-Za-z0-9._-]+", RegexOptions.CultureInvariant)]
    private static partial Regex AumidPattern();

    /// <summary>
    /// Extracts serialized Shell ITEMIDLIST (PIDL) records from Windows 10/11
    /// HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband\Favorites.
    /// Record framing: [0x00][int32 length][pidl bytes...] repeated until [0xFF].
    /// </summary>
    public static IReadOnlyList<byte[]> ExtractPidlRecords(byte[]? favoritesBlob)
    {
        if (favoritesBlob is null || favoritesBlob.Length < 6)
        {
            return [];
        }

        var records = new List<byte[]>();
        var pos = 0;

        while (pos < favoritesBlob.Length)
        {
            var tag = favoritesBlob[pos++];
            if (tag == 0xFF)
            {
                break;
            }

            if (tag != 0x00 || pos + 4 > favoritesBlob.Length)
            {
                break;
            }

            var length = BitConverter.ToInt32(favoritesBlob, pos);
            pos += 4;

            if (length <= 2 || pos + length > favoritesBlob.Length)
            {
                break;
            }

            var pidl = new byte[length];
            Buffer.BlockCopy(favoritesBlob, pos, pidl, 0, length);
            records.Add(pidl);
            pos += length;
        }

        return records;
    }

    /// <summary>
    /// Fallback parser that scans UTF-16LE PIDL bytes for a packaged AppUserModelId
    /// (e.g. "Microsoft.PowerShell_8wekyb3d8bbwe!App").
    /// </summary>
    public static string? TryExtractAumidFromUtf16(byte[]? pidlBytes)
    {
        if (pidlBytes is null || pidlBytes.Length < 16)
        {
            return null;
        }

        var text = Encoding.Unicode.GetString(pidlBytes);
        var match = AumidPattern().Match(text);
        return match.Success ? match.Value : null;
    }

    public static string BuildDeduplicationKey(ActionType actionType, string? target, string? arguments)
    {
        var normalizedTarget = NormalizeTargetForKey(target);
        var normalizedArgs = (arguments ?? string.Empty).Trim();
        return $"{actionType}|{normalizedTarget}|{normalizedArgs}".ToUpperInvariant();
    }

    private static string NormalizeTargetForKey(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return string.Empty;
        }

        var trimmed = target.Trim().Trim('"');
        if (trimmed.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
        {
            return trimmed;
        }

        return trimmed.Replace('/', '\\').TrimEnd('\\');
    }
}
