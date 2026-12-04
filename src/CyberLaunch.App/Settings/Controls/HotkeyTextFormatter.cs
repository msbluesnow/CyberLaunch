namespace CyberLaunch.App.Settings.Controls;

/// <summary>
/// Pure canonical hotkey text helpers shared by <see cref="HotkeyRecorderBox"/> and the Settings view model.
/// Canonical order: Ctrl+Alt+Shift+Win+Key (matches CyberLaunch.Core HotkeyParser canonical output).
/// </summary>
public static class HotkeyTextFormatter
{
    private static readonly Dictionary<int, string> KeyNames = BuildKeyNames();

    private static readonly Dictionary<string, int> KeyLookup = BuildKeyLookup();

    public static bool IsFunctionKey(int virtualKey) => virtualKey is >= 0x70 and <= 0x87;

    public static bool IsModifierKey(int virtualKey) =>
        virtualKey is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    public static string? GetKeyName(int virtualKey) =>
        KeyNames.TryGetValue(virtualKey, out var name) ? name : null;

    public static string FormatModifiers(bool ctrl, bool alt, bool shift, bool win)
    {
        var parts = new List<string>(4);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        return string.Join(" + ", parts);
    }

    /// <summary>
    /// Formats a captured chord. Fails for bare modifiers, unsupported keys, or non-F keys without any modifier
    /// (<paramref name="missingModifier"/> is true in the latter case).
    /// </summary>
    public static bool TryFormat(bool ctrl, bool alt, bool shift, bool win, int virtualKey, out string canonical, out bool missingModifier)
    {
        canonical = string.Empty;
        missingModifier = false;

        if (IsModifierKey(virtualKey))
        {
            return false;
        }

        var keyName = GetKeyName(virtualKey);
        if (keyName is null)
        {
            return false;
        }

        if (!IsFunctionKey(virtualKey) && !(ctrl || alt || shift || win))
        {
            missingModifier = true;
            return false;
        }

        var parts = new List<string>(5);
        if (ctrl) parts.Add("Ctrl");
        if (alt) parts.Add("Alt");
        if (shift) parts.Add("Shift");
        if (win) parts.Add("Win");
        parts.Add(keyName);
        canonical = string.Join("+", parts);
        return true;
    }

    /// <summary>
    /// Parses free-form hotkey text ("ctrl + shift + a", "Alt+Q", "F12") into canonical form.
    /// </summary>
    public static bool TryCanonicalize(string? text, out string canonical)
    {
        canonical = string.Empty;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        bool ctrl = false, alt = false, shift = false, win = false;
        var vk = 0;

        foreach (var rawPart in text.Split('+'))
        {
            var part = rawPart.Trim();
            if (part.Length == 0)
            {
                return false;
            }

            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    ctrl = true;
                    continue;
                case "ALT":
                case "MENU":
                    alt = true;
                    continue;
                case "SHIFT":
                    shift = true;
                    continue;
                case "WIN":
                case "LWIN":
                case "RWIN":
                case "WINDOWS":
                case "SUPER":
                    win = true;
                    continue;
            }

            if (vk != 0 || !KeyLookup.TryGetValue(part, out vk))
            {
                return false;
            }
        }

        return vk != 0 && TryFormat(ctrl, alt, shift, win, vk, out canonical, out _);
    }

    private static Dictionary<int, string> BuildKeyNames()
    {
        var map = new Dictionary<int, string>
        {
            [0x08] = "Backspace",
            [0x09] = "Tab",
            [0x0D] = "Enter",
            [0x13] = "Pause",
            [0x1B] = "Esc",
            [0x20] = "Space",
            [0x21] = "PageUp",
            [0x22] = "PageDown",
            [0x23] = "End",
            [0x24] = "Home",
            [0x25] = "Left",
            [0x26] = "Up",
            [0x27] = "Right",
            [0x28] = "Down",
            [0x2C] = "PrintScreen",
            [0x2D] = "Insert",
            [0x2E] = "Delete",
            [0x6A] = "NumMultiply",
            [0x6B] = "NumAdd",
            [0x6D] = "NumSubtract",
            [0x6E] = "NumDecimal",
            [0x6F] = "NumDivide",
            [0x91] = "ScrollLock",
            [0xBA] = ";",
            [0xBB] = "=",
            [0xBC] = ",",
            [0xBD] = "-",
            [0xBE] = ".",
            [0xBF] = "/",
            [0xC0] = "`",
            [0xDB] = "[",
            [0xDC] = "\\",
            [0xDD] = "]",
            [0xDE] = "'"
        };

        for (var c = 'A'; c <= 'Z'; c++)
        {
            map[c] = c.ToString();
        }

        for (var d = '0'; d <= '9'; d++)
        {
            map[d] = d.ToString();
        }

        for (var n = 0; n <= 9; n++)
        {
            map[0x60 + n] = $"Num{n}";
        }

        for (var f = 1; f <= 24; f++)
        {
            map[0x70 + f - 1] = $"F{f}";
        }

        return map;
    }

    private static Dictionary<string, int> BuildKeyLookup()
    {
        var lookup = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (vk, name) in KeyNames)
        {
            lookup[name] = vk;
        }

        lookup["Spacebar"] = 0x20;
        lookup["Return"] = 0x0D;
        lookup["Escape"] = 0x1B;
        lookup["Back"] = 0x08;
        lookup["Ins"] = 0x2D;
        lookup["Del"] = 0x2E;
        lookup["PgUp"] = 0x21;
        lookup["PgDn"] = 0x22;
        lookup["Tilde"] = 0xC0;
        lookup["Grave"] = 0xC0;
        lookup["OemTilde"] = 0xC0;
        lookup["PrtSc"] = 0x2C;
        return lookup;
    }
}
