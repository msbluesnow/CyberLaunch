namespace CyberLaunch.Core.Input;

public readonly record struct HotkeyDescriptor(
    bool Ctrl,
    bool Alt,
    bool Shift,
    bool Win,
    int VirtualKey,
    string CanonicalText);

public static class HotkeyParser
{
    public static bool TryParse(string? text, out HotkeyDescriptor descriptor)
    {
        descriptor = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        bool ctrl = false, alt = false, shift = false, win = false;
        int vk = 0;
        string? canonicalKey = null;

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
                    ctrl = true;
                    break;
                case "ALT":
                case "MENU":
                    alt = true;
                    break;
                case "SHIFT":
                    shift = true;
                    break;
                case "WIN":
                case "LWIN":
                case "RWIN":
                case "WINDOWS":
                case "SUPER":
                    win = true;
                    break;
                case "SPACE":
                case "SPACEBAR":
                    if (!AssignKey(0x20, "Space", ref vk, ref canonicalKey)) return false;
                    break;
                case "TAB":
                    if (!AssignKey(0x09, "Tab", ref vk, ref canonicalKey)) return false;
                    break;
                case "ENTER":
                case "RETURN":
                    if (!AssignKey(0x0D, "Enter", ref vk, ref canonicalKey)) return false;
                    break;
                case "ESC":
                case "ESCAPE":
                    if (!AssignKey(0x1B, "Esc", ref vk, ref canonicalKey)) return false;
                    break;
                case "BACKSPACE":
                case "BACK":
                    if (!AssignKey(0x08, "Backspace", ref vk, ref canonicalKey)) return false;
                    break;
                case "INSERT":
                case "INS":
                    if (!AssignKey(0x2D, "Insert", ref vk, ref canonicalKey)) return false;
                    break;
                case "DELETE":
                case "DEL":
                    if (!AssignKey(0x2E, "Delete", ref vk, ref canonicalKey)) return false;
                    break;
                case "HOME":
                    if (!AssignKey(0x24, "Home", ref vk, ref canonicalKey)) return false;
                    break;
                case "END":
                    if (!AssignKey(0x23, "End", ref vk, ref canonicalKey)) return false;
                    break;
                case "PAGEUP":
                case "PGUP":
                    if (!AssignKey(0x21, "PageUp", ref vk, ref canonicalKey)) return false;
                    break;
                case "PAGEDOWN":
                case "PGDN":
                    if (!AssignKey(0x22, "PageDown", ref vk, ref canonicalKey)) return false;
                    break;
                case "UP":
                    if (!AssignKey(0x26, "Up", ref vk, ref canonicalKey)) return false;
                    break;
                case "DOWN":
                    if (!AssignKey(0x28, "Down", ref vk, ref canonicalKey)) return false;
                    break;
                case "LEFT":
                    if (!AssignKey(0x25, "Left", ref vk, ref canonicalKey)) return false;
                    break;
                case "RIGHT":
                    if (!AssignKey(0x27, "Right", ref vk, ref canonicalKey)) return false;
                    break;
                case "`":
                case "TILDE":
                case "GRAVE":
                case "OEMTILDE":
                    if (!AssignKey(0xC0, "`", ref vk, ref canonicalKey)) return false;
                    break;
                default:
                    if (upper.Length == 1 && char.IsAsciiLetterOrDigit(upper[0]))
                    {
                        if (!AssignKey(upper[0], upper, ref vk, ref canonicalKey)) return false;
                    }
                    else if (upper.StartsWith('F') && int.TryParse(upper[1..], out var fNum) && fNum is >= 1 and <= 24)
                    {
                        if (!AssignKey(0x70 + fNum - 1, $"F{fNum}", ref vk, ref canonicalKey)) return false;
                    }
                    else
                    {
                        return false;
                    }
                    break;
            }
        }

        if (vk == 0 || canonicalKey is null)
        {
            return false;
        }

        var canonicalParts = new List<string>();
        if (ctrl) canonicalParts.Add("Ctrl");
        if (alt) canonicalParts.Add("Alt");
        if (shift) canonicalParts.Add("Shift");
        if (win) canonicalParts.Add("Win");
        canonicalParts.Add(canonicalKey);

        descriptor = new HotkeyDescriptor(ctrl, alt, shift, win, vk, string.Join("+", canonicalParts));
        return true;
    }

    private static bool AssignKey(int keyCode, string keyName, ref int vk, ref string? canonicalKey)
    {
        if (vk != 0)
        {
            return false;
        }

        vk = keyCode;
        canonicalKey = keyName;
        return true;
    }
}
