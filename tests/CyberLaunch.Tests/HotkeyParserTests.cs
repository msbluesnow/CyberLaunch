using CyberLaunch.Core.Input;

namespace CyberLaunch.Tests;

public sealed class HotkeyParserTests
{
    [Theory]
    [InlineData("Ctrl+Space", true, false, false, false, 0x20, "Ctrl+Space")]
    [InlineData("ctrl+shift+f1", true, false, true, false, 0x70, "Ctrl+Shift+F1")]
    [InlineData("Control+Menu+Super+Tab", true, true, false, true, 0x09, "Ctrl+Alt+Win+Tab")]
    [InlineData("Win+Alt+k", false, true, false, true, 'K', "Alt+Win+K")]
    [InlineData("F12", false, false, false, false, 0x7B, "F12")]
    [InlineData("Ctrl+Grave", true, false, false, false, 0xC0, "Ctrl+`")]
    public void TryParse_ValidHotkeys_ParsesCaseInsensitivelyAndCanonicalizes(
        string input,
        bool ctrl,
        bool alt,
        bool shift,
        bool win,
        int vk,
        string canonical)
    {
        var ok = HotkeyParser.TryParse(input, out var descriptor);

        Assert.True(ok);
        Assert.Equal(ctrl, descriptor.Ctrl);
        Assert.Equal(alt, descriptor.Alt);
        Assert.Equal(shift, descriptor.Shift);
        Assert.Equal(win, descriptor.Win);
        Assert.Equal(vk, descriptor.VirtualKey);
        Assert.Equal(canonical, descriptor.CanonicalText);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+")]
    [InlineData("+Space")]
    [InlineData("Ctrl++Space")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+UnknownKey")]
    [InlineData("F25")]
    public void TryParse_InvalidHotkeys_ReturnsFalse(string? input)
    {
        Assert.False(HotkeyParser.TryParse(input, out _));
    }
}
