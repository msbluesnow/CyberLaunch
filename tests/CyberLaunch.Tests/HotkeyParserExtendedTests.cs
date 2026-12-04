using CyberLaunch.Core.Config;
using CyberLaunch.Core.Input;

namespace CyberLaunch.Tests;

public sealed class HotkeyParserExtendedTests
{
    [Theory]
    [InlineData("Ctrl+`", 0xC0, "Ctrl+`")]
    [InlineData("Ctrl+Tilde", 0xC0, "Ctrl+`")]
    [InlineData("Alt+-", 0xBD, "Alt+-")]
    [InlineData("Alt+Minus", 0xBD, "Alt+-")]
    [InlineData("Ctrl+=", 0xBB, "Ctrl+=")]
    [InlineData("Ctrl+OemPlus", 0xBB, "Ctrl+=")]
    [InlineData("Win+[", 0xDB, "Win+[")]
    [InlineData("Win+]", 0xDD, "Win+]")]
    [InlineData("Ctrl+\\", 0xDC, "Ctrl+\\")]
    [InlineData("Ctrl+Backslash", 0xDC, "Ctrl+\\")]
    [InlineData("Shift+;", 0xBA, "Shift+;")]
    [InlineData("Ctrl+'", 0xDE, "Ctrl+'")]
    [InlineData("Ctrl+,", 0xBC, "Ctrl+,")]
    [InlineData("Ctrl+.", 0xBE, "Ctrl+.")]
    [InlineData("Ctrl+/", 0xBF, "Ctrl+/")]
    [InlineData("Ctrl+Slash", 0xBF, "Ctrl+/")]
    [InlineData("Ctrl+Num0", 0x60, "Ctrl+Num0")]
    [InlineData("Ctrl+numpad9", 0x69, "Ctrl+Num9")]
    [InlineData("Alt+NumMultiply", 0x6A, "Alt+NumMultiply")]
    [InlineData("Alt+NumAdd", 0x6B, "Alt+NumAdd")]
    [InlineData("Alt+NumSubtract", 0x6D, "Alt+NumSubtract")]
    [InlineData("Alt+NumDecimal", 0x6E, "Alt+NumDecimal")]
    [InlineData("Alt+NumDivide", 0x6F, "Alt+NumDivide")]
    [InlineData("Ctrl+Pause", 0x13, "Ctrl+Pause")]
    [InlineData("Ctrl+Break", 0x13, "Ctrl+Pause")]
    [InlineData("Shift+PrintScreen", 0x2C, "Shift+PrintScreen")]
    [InlineData("Shift+PrtSc", 0x2C, "Shift+PrintScreen")]
    [InlineData("Ctrl+ScrollLock", 0x91, "Ctrl+ScrollLock")]
    [InlineData("F1", 0x70, "F1")]
    [InlineData("F24", 0x87, "F24")]
    [InlineData("shift+win+alt+ctrl+f13", 0x7C, "Ctrl+Alt+Shift+Win+F13")]
    [InlineData("Ctrl+PgDn", 0x22, "Ctrl+PageDown")]
    [InlineData("Ctrl+7", '7', "Ctrl+7")]
    public void TryParse_ExtendedKeys(string input, int vk, string canonical)
    {
        Assert.True(HotkeyParser.TryParse(input, out var descriptor), input);
        Assert.Equal(vk, descriptor.VirtualKey);
        Assert.Equal(canonical, descriptor.CanonicalText);
    }

    [Theory]
    [InlineData("A")]
    [InlineData("Space")]
    [InlineData("`")]
    [InlineData("Num5")]
    [InlineData("Pause")]
    [InlineData("PrintScreen")]
    [InlineData("F0")]
    [InlineData("F+1")]
    [InlineData("Ctrl+F1F")]
    [InlineData("Ctrl+Num10")]
    [InlineData("Ctrl+Shift")]
    [InlineData("Win")]
    [InlineData("Ctrl+` +-")]
    [InlineData("Ctrl+Pause+ScrollLock")]
    public void TryParse_RejectsBareNonFunctionKeysAndMalformedInput(string input)
    {
        Assert.False(HotkeyParser.TryParse(input, out _), input);
    }

    [Theory]
    [InlineData(0x10)]
    [InlineData(0x11)]
    [InlineData(0x12)]
    [InlineData(0x5B)]
    [InlineData(0x5C)]
    [InlineData(0xA0)]
    [InlineData(0xA3)]
    [InlineData(0xA5)]
    public void TryFormat_RejectsBareModifierKeys(int vk)
    {
        Assert.False(HotkeyParser.TryFormat(false, false, false, false, vk, out _));
        Assert.False(HotkeyParser.TryFormat(true, true, true, true, vk, out _));
    }

    [Fact]
    public void TryFormat_FunctionKeysAllowedWithOrWithoutModifiers()
    {
        for (var vk = 0x70; vk <= 0x87; vk++)
        {
            Assert.True(HotkeyParser.TryFormat(false, false, false, false, vk, out var bare));
            Assert.Equal($"F{vk - 0x6F}", bare.CanonicalText);

            Assert.True(HotkeyParser.TryFormat(true, false, true, false, vk, out var modified));
            Assert.Equal($"Ctrl+Shift+F{vk - 0x6F}", modified.CanonicalText);
        }
    }

    [Theory]
    [InlineData('A')]
    [InlineData('5')]
    [InlineData(0x20)]
    [InlineData(0xC0)]
    [InlineData(0x60)]
    [InlineData(0x13)]
    public void TryFormat_NonFunctionKeysRequireModifier(int vk)
    {
        Assert.False(HotkeyParser.TryFormat(false, false, false, false, vk, out _));
        Assert.True(HotkeyParser.TryFormat(false, false, false, true, vk, out var withWin));
        Assert.True(withWin.Win);
        Assert.StartsWith("Win+", withWin.CanonicalText);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(0x07)]
    [InlineData(0xFF)]
    [InlineData(0x14)] // CapsLock is intentionally unsupported
    public void TryFormat_RejectsUnknownKeys(int vk)
    {
        Assert.False(HotkeyParser.TryFormat(true, false, false, false, vk, out _));
    }

    [Fact]
    public void TryFormat_OutputAlwaysRoundTripsThroughTryParse()
    {
        var count = 0;
        for (var vk = 1; vk <= 0xFE; vk++)
        {
            if (!HotkeyParser.TryFormat(true, true, false, false, vk, out var formatted))
            {
                continue;
            }

            count++;
            Assert.True(HotkeyParser.TryParse(formatted.CanonicalText, out var parsed), formatted.CanonicalText);
            Assert.Equal(formatted, parsed);
        }

        // 26 letters + 10 digits + 24 F-keys + 15 named nav/edit + 3 system + 11 OEM + 15 numpad
        Assert.Equal(104, count);
    }

    [Fact]
    public void ConfigValidator_MigratesLegacyFallbackHotkeyAndDeduplicates()
    {
        var config = new AppConfig
        {
            SchemaVersion = 2,
            UiLanguage = "  ",
            Activation = new ActivationConfig
            {
                FallbackHotkey = "alt+space",
                CustomHotkeys = ["ctrl+shift+f1", "Ctrl+Shift+F1", "garbage", "A", "Alt+Space"]
            }
        };

        var normalized = ConfigValidator.Normalize(config);

        Assert.Equal(3, normalized.SchemaVersion);
        Assert.Equal("auto", normalized.UiLanguage);
        Assert.Equal(string.Empty, normalized.Activation.FallbackHotkey);
        Assert.Equal(new[] { "Ctrl+Shift+F1", "Alt+Space" }, normalized.Activation.CustomHotkeys);
    }

    [Fact]
    public void ConfigValidator_MigratesLegacyFallbackIntoEmptyList()
    {
        var config = new AppConfig { Activation = new ActivationConfig { FallbackHotkey = "Win+Grave", CustomHotkeys = null! } };
        var normalized = ConfigValidator.Normalize(config);

        Assert.Equal(new[] { "Win+`" }, normalized.Activation.CustomHotkeys);
        Assert.Equal(string.Empty, normalized.Activation.FallbackHotkey);
    }

    [Fact]
    public void ConfigValidator_LegacyV2JsonMigratesHotkeyAndReducedMotion()
    {
        const string v2Json = """
        {
          "schemaVersion": 2,
          "activation": { "fallbackHotkey": "Ctrl+Alt+K" },
          "display": { "reducedMotion": true },
          "rootMenu": { "title": "Main", "slices": [] }
        }
        """;

        var parsed = System.Text.Json.JsonSerializer.Deserialize<AppConfig>(v2Json, ConfigJsonOptions.Default);
        var normalized = ConfigValidator.Normalize(parsed);

        Assert.Equal(3, normalized.SchemaVersion);
        Assert.Equal("auto", normalized.UiLanguage);
        Assert.Equal(new[] { "Ctrl+Alt+K" }, normalized.Activation.CustomHotkeys);
        Assert.True(normalized.Display.DisableAllAnimations);
        Assert.True(normalized.Display.ReducedMotion);
        Assert.Equal(4, normalized.RootMenu.Slices.Count);
        Assert.All(normalized.RootMenu.Slices, s => Assert.Equal("+ Add", s.Label));

        var json = System.Text.Json.JsonSerializer.Serialize(normalized, ConfigJsonOptions.Default);
        Assert.Contains("\"fallbackHotkey\": \"\"", json);
        var roundTrip = ConfigValidator.Normalize(System.Text.Json.JsonSerializer.Deserialize<AppConfig>(json, ConfigJsonOptions.Default));
        Assert.Equal(new[] { "Ctrl+Alt+K" }, roundTrip.Activation.CustomHotkeys);
        Assert.Equal(string.Empty, roundTrip.Activation.FallbackHotkey);
        Assert.Contains("\"schemaVersion\": 3", json);
    }

    [Fact]
    public void ConfigValidator_UntitledFallbackIsEnglish()
    {
        var config = new AppConfig
        {
            RootMenu = new MenuNode
            {
                Slices =
                [
                    new SliceItem { ActionType = ActionType.LaunchApp, Target = "notepad.exe", Label = " " },
                    new SliceItem
                    {
                        ActionType = ActionType.Submenu,
                        Label = "Tools",
                        Children = [new SliceItem { ActionType = ActionType.OpenUrl, Target = "https://example.com", Label = "" }]
                    }
                ]
            }
        };

        var normalized = ConfigValidator.Normalize(config);

        Assert.Equal("Untitled", normalized.RootMenu.Slices[0].Label);
        Assert.Equal("Untitled", normalized.RootMenu.Slices[1].Children![0].Label);
        Assert.Equal("+ Add", normalized.RootMenu.Slices[3].Label);
    }
}
