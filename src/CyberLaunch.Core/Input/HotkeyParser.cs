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

        var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var part in parts)
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL":
                case "CONTROL":
                    ctrl = true;
                    break;
                case "ALT":
                    alt = true;
                    break;
                case "SHIFT":
                    shift = true;
                    break;
                case "WIN":
                case "LWIN":
                    win = true;
                    break;
                case "SPACE":
                    vk = 0x20;
                    break;
                default:
                    if (part.Length == 1 && char.IsLetterOrDigit(part[0]))
                    {
                        vk = char.ToUpperInvariant(part[0]);
                    }
                    else if (part.StartsWith('F') && int.TryParse(part[1..], out var fNum) && fNum is >= 1 and <= 24)
                    {
                        vk = 0x70 + fNum - 1;
                    }
                    else
                    {
                        return false;
                    }
                    break;
            }
        }

        if (vk == 0)
        {
            return false;
        }

        var canonicalParts = new List<string>();
        if (ctrl) canonicalParts.Add("Ctrl");
        if (alt) canonicalParts.Add("Alt");
        if (shift) canonicalParts.Add("Shift");
        if (win) canonicalParts.Add("Win");
        canonicalParts.Add(vk == 0x20 ? "Space" : ((char)vk).ToString());

        descriptor = new HotkeyDescriptor(ctrl, alt, shift, win, vk, string.Join("+", canonicalParts));
        return true;
    }
}
