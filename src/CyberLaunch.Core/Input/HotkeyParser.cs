namespace CyberLaunch.Core.Input;

public readonly record struct HotkeyDescriptor(
    bool Ctrl,
    bool Alt,
    bool Shift,
    bool Win,
    int VirtualKey,
    string CanonicalText);

/// <summary>
/// Parses and formats global hotkey strings such as "Ctrl+Alt+Space", "Win+Shift+`", "Ctrl+Num5" or "F12".
/// Rules: exactly one non-modifier key; F1–F24 may be used bare, every other key requires at least one
/// modifier (Ctrl/Alt/Shift/Win) so that a global hotkey can never swallow normal typing.
/// </summary>
public static class HotkeyParser
{
    private const int VkF1 = 0x70;
    private const int VkF24 = 0x87;

    private static readonly Dictionary<string, (int Vk, string Name)> NamedKeys = BuildNamedKeys();
    private static readonly Dictionary<int, string> CanonicalNamesByVk = BuildCanonicalNames();

    private static readonly HashSet<int> ModifierVirtualKeys =
    [
        0x10, // VK_SHIFT
        0x11, // VK_CONTROL
        0x12, // VK_MENU
        0x5B, // VK_LWIN
        0x5C, // VK_RWIN
        0xA0, // VK_LSHIFT
        0xA1, // VK_RSHIFT
        0xA2, // VK_LCONTROL
        0xA3, // VK_RCONTROL
        0xA4, // VK_LMENU
        0xA5  // VK_RMENU
    ];

    public static bool TryParse(string? text, out HotkeyDescriptor descriptor)
    {
        descriptor = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        bool ctrl = false, alt = false, shift = false, win = false;
        var vk = 0;

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part))
            {
                return false;
            }

            var upper = part.ToUpperInvariant();
            switch (upper)
            {
                case "CTRL":
                case "CONTROL":
                case "CTL":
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

            if (!TryResolveKeyToken(upper, out var keyVk))
            {
                return false;
            }

            if (vk != 0)
            {
                // More than one non-modifier key.
                return false;
            }

            vk = keyVk;
        }

        return TryFormat(ctrl, alt, shift, win, vk, out descriptor);
    }

    /// <summary>
    /// Builds a canonical descriptor from a recorded key chord (used by the interactive Hotkey Recorder).
    /// Rejects bare modifier keys and unknown virtual keys; F1–F24 are allowed without modifiers,
    /// every other key requires at least one modifier.
    /// </summary>
    public static bool TryFormat(bool ctrl, bool alt, bool shift, bool win, int virtualKey, out HotkeyDescriptor descriptor)
    {
        descriptor = default;

        if (virtualKey <= 0 || ModifierVirtualKeys.Contains(virtualKey))
        {
            return false;
        }

        if (!CanonicalNamesByVk.TryGetValue(virtualKey, out var keyName))
        {
            return false;
        }

        var hasModifier = ctrl || alt || shift || win;
        if (!hasModifier && !IsFunctionKey(virtualKey))
        {
            return false;
        }

        var canonicalParts = new List<string>(5);
        if (ctrl) canonicalParts.Add("Ctrl");
        if (alt) canonicalParts.Add("Alt");
        if (shift) canonicalParts.Add("Shift");
        if (win) canonicalParts.Add("Win");
        canonicalParts.Add(keyName);

        descriptor = new HotkeyDescriptor(ctrl, alt, shift, win, virtualKey, string.Join("+", canonicalParts));
        return true;
    }

    /// <summary>
    /// Returns the canonical display name for a supported non-modifier virtual key (e.g. 0xC0 -> "`", 0x60 -> "Num0").
    /// </summary>
    public static bool TryGetKeyName(int virtualKey, out string keyName)
    {
        if (CanonicalNamesByVk.TryGetValue(virtualKey, out var name))
        {
            keyName = name;
            return true;
        }

        keyName = string.Empty;
        return false;
    }

    public static bool IsModifierKey(int virtualKey) => ModifierVirtualKeys.Contains(virtualKey);

    public static bool IsFunctionKey(int virtualKey) => virtualKey is >= VkF1 and <= VkF24;

    private static bool TryResolveKeyToken(string upper, out int vk)
    {
        vk = 0;
        if (NamedKeys.TryGetValue(upper, out var named))
        {
            vk = named.Vk;
            return true;
        }

        if (upper.Length == 1 && char.IsAsciiLetterOrDigit(upper[0]))
        {
            vk = upper[0];
            return true;
        }

        if (upper.Length >= 2 && upper[0] == 'F' && upper[1..].All(char.IsAsciiDigit) &&
            int.TryParse(upper[1..], out var fNum) && fNum is >= 1 and <= 24)
        {
            vk = VkF1 + fNum - 1;
            return true;
        }

        return false;
    }

    private static Dictionary<string, (int Vk, string Name)> BuildNamedKeys()
    {
        var map = new Dictionary<string, (int, string)>(StringComparer.OrdinalIgnoreCase);

        void Add(int vk, string canonical, params string[] aliases)
        {
            map[canonical.ToUpperInvariant()] = (vk, canonical);
            foreach (var alias in aliases)
            {
                map[alias.ToUpperInvariant()] = (vk, canonical);
            }
        }

        // Editing / navigation
        Add(0x20, "Space", "Spacebar");
        Add(0x09, "Tab");
        Add(0x0D, "Enter", "Return");
        Add(0x1B, "Esc", "Escape");
        Add(0x08, "Backspace", "Back");
        Add(0x2D, "Insert", "Ins");
        Add(0x2E, "Delete", "Del");
        Add(0x24, "Home");
        Add(0x23, "End");
        Add(0x21, "PageUp", "PgUp", "Prior");
        Add(0x22, "PageDown", "PgDn", "Next");
        Add(0x26, "Up", "UpArrow");
        Add(0x28, "Down", "DownArrow");
        Add(0x25, "Left", "LeftArrow");
        Add(0x27, "Right", "RightArrow");

        // System keys
        Add(0x13, "Pause", "Break");
        Add(0x2C, "PrintScreen", "PrtSc", "PrtScn", "PrintScrn", "Snapshot");
        Add(0x91, "ScrollLock", "Scroll");

        // OEM keys (US layout names)
        Add(0xC0, "`", "Tilde", "Grave", "OemTilde", "Oem3", "Backquote");
        Add(0xBD, "-", "Minus", "OemMinus", "Hyphen", "Dash");
        Add(0xBB, "=", "Equals", "Equal", "OemPlus", "Plus");
        Add(0xDB, "[", "LBracket", "LeftBracket", "OpenBracket", "OemOpenBrackets", "Oem4");
        Add(0xDD, "]", "RBracket", "RightBracket", "CloseBracket", "OemCloseBrackets", "Oem6");
        Add(0xDC, "\\", "Backslash", "OemPipe", "OemBackslash", "Oem5", "Pipe");
        Add(0xBA, ";", "Semicolon", "OemSemicolon", "Oem1");
        Add(0xDE, "'", "Quote", "Apostrophe", "OemQuotes", "Oem7");
        Add(0xBC, ",", "Comma", "OemComma");
        Add(0xBE, ".", "Period", "Dot", "OemPeriod");
        Add(0xBF, "/", "Slash", "OemQuestion", "Oem2", "Question");

        // Numpad
        for (var i = 0; i <= 9; i++)
        {
            Add(0x60 + i, $"Num{i}", $"Numpad{i}", $"NumPad{i}");
        }

        Add(0x6A, "NumMultiply", "Multiply", "NumpadMultiply", "Num*");
        Add(0x6B, "NumAdd", "Add", "NumpadAdd", "NumPlus");
        Add(0x6D, "NumSubtract", "Subtract", "NumpadSubtract", "NumMinus", "Num-");
        Add(0x6E, "NumDecimal", "Decimal", "NumpadDecimal", "Num.");
        Add(0x6F, "NumDivide", "Divide", "NumpadDivide", "Num/");

        return map;
    }

    private static Dictionary<int, string> BuildCanonicalNames()
    {
        var map = new Dictionary<int, string>();
        foreach (var (vk, name) in NamedKeys.Values)
        {
            map[vk] = name;
        }

        for (var c = 'A'; c <= 'Z'; c++)
        {
            map[c] = c.ToString();
        }

        for (var c = '0'; c <= '9'; c++)
        {
            map[c] = c.ToString();
        }

        for (var f = 1; f <= 24; f++)
        {
            map[VkF1 + f - 1] = $"F{f}";
        }

        return map;
    }
}
