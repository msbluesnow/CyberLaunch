using System.Text;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Search;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Search;

/// <summary>
/// Universal Windows keyboard-layout converter using Win32 <c>GetKeyboardLayoutList</c>,
/// <c>VkKeyScanExW</c>, <c>MapVirtualKeyExW</c>, and <c>ToUnicodeEx(..., 0x04)</c>.
/// Remaps physical keystrokes dynamically across ALL keyboard layouts installed in Windows
/// without mutating dead-key state or running background timers.
/// </summary>
public sealed class WindowsKeyboardLayoutConverter : IKeyboardLayoutConverter
{
    private readonly ILogger? _logger;
    private readonly QwertyCyrillicLayoutConverter _fallback = new();

    public WindowsKeyboardLayoutConverter(ILogger? logger = null)
    {
        _logger = logger;
    }

    public IReadOnlyList<string> ExpandAcrossInstalledLayouts(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var results = new List<string>(4) { query };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { query };

        try
        {
            var layouts = GetDistinctInstalledLayouts();
            if (layouts.Count >= 2)
            {
                var sourceLayouts = SelectBestSourceLayouts(query, layouts);
                var keyState = new byte[256];
                var charBuf = new char[8];

                foreach (var srcHkl in sourceLayouts)
                {
                    foreach (var dstHkl in layouts)
                    {
                        if (dstHkl == srcHkl)
                        {
                            continue;
                        }

                        var converted = ConvertAcrossLayouts(query, srcHkl, dstHkl, keyState, charBuf);
                        if (!string.IsNullOrWhiteSpace(converted) && seen.Add(converted))
                        {
                            results.Add(converted);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Win32 keyboard layout expansion failed; falling back to static map: {ex.Message}");
        }

        // Also include static QWERTY <-> Cyrillic fallback in case only one layout handle was loaded in the session.
        foreach (var fallbackVariant in _fallback.ExpandAcrossInstalledLayouts(query))
        {
            if (seen.Add(fallbackVariant))
            {
                results.Add(fallbackVariant);
            }
        }

        return results;
    }

    private static List<nint> GetDistinctInstalledLayouts()
    {
        var distinct = new List<nint>();
        var seen = new HashSet<nint>();

        var active = NativeMethods.GetKeyboardLayout(0);
        if (active != nint.Zero && seen.Add(active))
        {
            distinct.Add(active);
        }

        var count = NativeMethods.GetKeyboardLayoutList(0, null);
        if (count <= 0)
        {
            return distinct;
        }

        var list = new nint[count];
        var read = NativeMethods.GetKeyboardLayoutList(count, list);
        for (var i = 0; i < Math.Min(read, list.Length); i++)
        {
            var hkl = list[i];
            if (hkl != nint.Zero && seen.Add(hkl))
            {
                distinct.Add(hkl);
            }
        }

        return distinct;
    }

    private static List<nint> SelectBestSourceLayouts(string query, List<nint> layouts)
    {
        var scores = new int[layouts.Count];
        var maxScore = 0;

        for (var i = 0; i < layouts.Count; i++)
        {
            var hkl = layouts[i];
            var matched = 0;
            foreach (var ch in query)
            {
                if (char.IsWhiteSpace(ch))
                {
                    continue;
                }

                if (NativeMethods.VkKeyScanExW(ch, hkl) != -1)
                {
                    matched++;
                }
            }

            scores[i] = matched;
            if (matched > maxScore)
            {
                maxScore = matched;
            }
        }

        var best = new List<nint>();
        if (maxScore <= 0)
        {
            return best;
        }

        for (var i = 0; i < layouts.Count; i++)
        {
            if (scores[i] == maxScore)
            {
                best.Add(layouts[i]);
            }
        }

        return best;
    }

    private static string ConvertAcrossLayouts(
        string query,
        nint srcHkl,
        nint dstHkl,
        byte[] keyState,
        char[] charBuf)
    {
        var sb = new StringBuilder(query.Length);

        foreach (var ch in query)
        {
            if (char.IsWhiteSpace(ch))
            {
                sb.Append(ch);
                continue;
            }

            var vkInfo = NativeMethods.VkKeyScanExW(ch, srcHkl);
            if (vkInfo == -1)
            {
                sb.Append(ch);
                continue;
            }

            var srcVk = (uint)(vkInfo & 0xFF);
            var shiftState = (byte)((vkInfo >> 8) & 0xFF);
            var scanCode = NativeMethods.MapVirtualKeyExW(srcVk, NativeMethods.MAPVK_VK_TO_VSC, srcHkl);
            if (scanCode == 0)
            {
                sb.Append(ch);
                continue;
            }

            var dstVk = NativeMethods.MapVirtualKeyExW(scanCode, NativeMethods.MAPVK_VSC_TO_VK_EX, dstHkl);
            if (dstVk == 0)
            {
                dstVk = srcVk;
            }

            var hasShift = (shiftState & 0x01) != 0;
            var hasCtrl = (shiftState & 0x02) != 0;
            var hasAlt = (shiftState & 0x04) != 0;

            keyState[0x10] = hasShift ? (byte)0x80 : (byte)0;
            keyState[0x11] = hasCtrl ? (byte)0x80 : (byte)0;
            keyState[0x12] = hasAlt ? (byte)0x80 : (byte)0;

            var translated = NativeMethods.ToUnicodeEx(
                dstVk,
                scanCode,
                keyState,
                charBuf,
                charBuf.Length,
                NativeMethods.TOUNICODE_NO_STATE_CHANGE,
                dstHkl);

            keyState[0x10] = 0;
            keyState[0x11] = 0;
            keyState[0x12] = 0;

            if (translated > 0)
            {
                sb.Append(charBuf, 0, Math.Min(translated, charBuf.Length));
            }
            else if (translated < 0 && charBuf[0] != '\0')
            {
                // Dead key (e.g. accented prefix) still carries its printable base glyph in charBuf[0].
                sb.Append(charBuf[0]);
            }
            else
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }
}
