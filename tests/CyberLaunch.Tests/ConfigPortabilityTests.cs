using System.Text;
using System.Text.Json;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.Tests;

public sealed class ConfigPortabilityTests : IDisposable
{
    private static readonly byte[] PngBytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52, 1, 2, 3, 4];
    private static readonly byte[] IcoBytes = [0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x10, 0x10, 0x00, 0x00, 9, 8, 7];

    private readonly string _root;

    public ConfigPortabilityTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"CyberLaunchPortTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void Export_TokenizesPathsLongestPrefixFirstAndEmbedsSmallIcons()
    {
        var alice = CreateMachine("alice");
        var service = new ConfigPortabilityService(null, alice.Tokens);

        var smallIcon = WriteFile(Path.Combine(alice.Profile, "Pictures", "My Icon!.png"), PngBytes);
        var largeIcon = WriteFile(Path.Combine(alice.Profile, "Pictures", "huge.png"), new byte[512 * 1024 + 1]);
        var jpgIcon = WriteFile(Path.Combine(alice.Profile, "Pictures", "photo.jpg"), [1, 2, 3]);
        var icoIcon = WriteFile(Path.Combine(alice.LocalAppData, "Icons", "tool.ico"), IcoBytes);

        var config = DefaultConfigFactory.CreateDefault();
        config.RootMenu.Slices[4] = new SliceItem
        {
            Id = "app",
            Label = "App",
            ActionType = ActionType.LaunchApp,
            Target = Path.Combine(alice.LocalAppData, "Programs", "App", "app.exe").ToUpperInvariant(),
            WorkingDirectory = Path.Combine(alice.Profile, "Documents"),
            IconPath = smallIcon
        };
        config.RootMenu.Slices[5] = new SliceItem
        {
            Id = "tools",
            Label = "Tools",
            ActionType = ActionType.Submenu,
            IconPath = largeIcon,
            Children =
            [
                new SliceItem { Id = "x86", Label = "Legacy", ActionType = ActionType.LaunchApp, Target = Path.Combine(alice.ProgramFilesX86, "Old", "old.exe"), IconPath = jpgIcon },
                new SliceItem { Id = "pf", Label = "Modern", ActionType = ActionType.LaunchApp, Target = Path.Combine(alice.ProgramFiles, "New", "new.exe"), IconPath = icoIcon },
                new SliceItem { Id = "roam", Label = "Roaming", ActionType = ActionType.OpenFolder, Target = Path.Combine(alice.AppData, "Data") },
                new SliceItem { Id = "win", Label = "Notepad", ActionType = ActionType.LaunchApp, Target = Path.Combine(alice.WinDir, "notepad.exe") },
                new SliceItem { Id = "url", Label = "Web", ActionType = ActionType.OpenUrl, Target = "https://example.com/a" }
            ]
        };

        var exportPath = Path.Combine(_root, "out", "profile.cyberlaunch.json");
        service.ExportPortable(exportPath, config, "1.2.3");

        Assert.True(File.Exists(exportPath));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(exportPath)!));

        var json = File.ReadAllText(exportPath);
        Assert.Contains("\"format\": \"CyberLaunch.PortableProfile\"", json);
        Assert.DoesNotContain(alice.Profile.Replace("\\", "\\\\"), json, StringComparison.OrdinalIgnoreCase);

        var package = JsonSerializer.Deserialize<PortableConfigPackage>(json, ConfigJsonOptions.Default)!;
        Assert.Equal("1.2.3", package.AppVersion);
        Assert.Equal(3, package.Config.SchemaVersion);

        var app = package.Config.RootMenu.Slices.Single(s => s.Id == "app");
        Assert.Equal(@"%LOCALAPPDATA%\PROGRAMS\APP\APP.EXE", app.Target);
        Assert.Equal(@"%USERPROFILE%\Documents", app.WorkingDirectory);
        Assert.StartsWith(ConfigPortabilityService.EmbeddedIconScheme, app.IconPath);

        var tools = package.Config.RootMenu.Slices.Single(s => s.Id == "tools");
        Assert.Equal(@"%USERPROFILE%\Pictures\huge.png", tools.IconPath);

        var children = tools.Children!.ToDictionary(c => c.Id);
        Assert.Equal(@"%PROGRAMFILES(X86)%\Old\old.exe", children["x86"].Target);
        Assert.Equal(@"%USERPROFILE%\Pictures\photo.jpg", children["x86"].IconPath);
        Assert.Equal(@"%PROGRAMFILES%\New\new.exe", children["pf"].Target);
        Assert.StartsWith(ConfigPortabilityService.EmbeddedIconScheme, children["pf"].IconPath);
        Assert.Equal(@"%APPDATA%\Data", children["roam"].Target);
        Assert.Equal(@"%WINDIR%\notepad.exe", children["win"].Target);
        Assert.Equal("https://example.com/a", children["url"].Target);

        Assert.Equal(2, package.EmbeddedIcons.Count);
        var appKey = app.IconPath![ConfigPortabilityService.EmbeddedIconScheme.Length..];
        Assert.Matches("^My_Icon_[0-9a-f]{12}\\.png$", appKey);
        Assert.Equal(PngBytes, Convert.FromBase64String(package.EmbeddedIcons[appKey]));

        // Source config must not be mutated by export.
        Assert.Equal(smallIcon, config.RootMenu.Slices[4].IconPath);
    }

    [Fact]
    public void ImportPortable_OnAnotherPc_ExpandsTokensRestoresIconsAndValidates()
    {
        var alice = CreateMachine("alice");
        var bob = CreateMachine("bob");

        var config = DefaultConfigFactory.CreateDefault();
        config.RootMenu.Slices[4] = new SliceItem
        {
            Id = "app",
            Label = "App",
            ActionType = ActionType.LaunchApp,
            Target = WriteFile(Path.Combine(alice.LocalAppData, "Programs", "app.exe"), [1]),
            WorkingDirectory = alice.Profile,
            IconPath = WriteFile(Path.Combine(alice.Profile, "icon.png"), PngBytes)
        };
        config.RootMenu.Slices[5] = new SliceItem
        {
            Id = "missing",
            Label = "Gone",
            ActionType = ActionType.LaunchApp,
            Target = WriteFile(Path.Combine(alice.ProgramFiles, "OnlyAlice", "a.exe"), [1])
        };

        var exportPath = Path.Combine(_root, "profile.json");
        new ConfigPortabilityService(null, alice.Tokens).ExportPortable(exportPath, config);

        // Bob has the app installed in his own LocalAppData, but not the Program Files one.
        var bobApp = WriteFile(Path.Combine(bob.LocalAppData, "Programs", "app.exe"), [1]);
        var iconsDir = Path.Combine(bob.LocalAppData, "CyberLaunch", "icons");

        var report = new ConfigPortabilityService(null, bob.Tokens).ImportPortable(exportPath, [], iconsDir);

        var app = report.Config.RootMenu.Slices.Single(s => s.Id == "app");
        Assert.Equal(bobApp, app.Target);
        Assert.Equal(bob.Profile, app.WorkingDirectory);
        Assert.NotNull(app.IconPath);
        Assert.StartsWith(Path.GetFullPath(iconsDir), app.IconPath);
        Assert.Equal(PngBytes, File.ReadAllBytes(app.IconPath!));
        Assert.Equal(1, report.EmbeddedIconsRestored);

        var missing = report.Config.RootMenu.Slices.Single(s => s.Id == "missing");
        Assert.Equal(Path.Combine(bob.ProgramFiles, "OnlyAlice", "a.exe"), missing.Target);
        var issue = Assert.Single(report.Issues, i => i.Kind == ImportIssueKind.MissingTarget);
        Assert.Equal("Gone", issue.SlotLabel);
        Assert.Equal(ConfigPortabilityService.IssueKeyMissingTarget, issue.MessageKey);
        Assert.Equal(ImportIssueSeverity.Warning, issue.Severity);
        Assert.True(report.HasWarningsOrErrors);

        // browser(AUTO), explorer(shell:), terminal(wt.exe), 5 system commands, app, missing
        Assert.Equal(10, report.TotalSlots);
        Assert.Equal(9, report.ValidSlots);
        Assert.Equal(8, report.Config.RootMenu.Slices.Count);
    }

    [Fact]
    public void ImportPortable_SanitizesEmbeddedIconKeysAgainstPathTraversal()
    {
        var bob = CreateMachine("bob");
        var iconsDir = Path.Combine(_root, "sandbox", "icons");
        var png = Convert.ToBase64String(PngBytes);

        var config = DefaultConfigFactory.CreateDefault();
        config.RootMenu.Slices[4] = new SliceItem { Id = "a", Label = "A", ActionType = ActionType.OpenUrl, Target = "https://a", IconPath = @"embedded://..\..\evil.png" };
        config.RootMenu.Slices[5] = new SliceItem { Id = "b", Label = "B", ActionType = ActionType.OpenUrl, Target = "https://b", IconPath = "embedded://C:/Windows/System32/x.ico" };
        config.RootMenu.Slices[6] = new SliceItem { Id = "c", Label = "C", ActionType = ActionType.OpenUrl, Target = "https://c", IconPath = "embedded://payload.exe" };
        config.RootMenu.Slices[7] = new SliceItem { Id = "d", Label = "D", ActionType = ActionType.OpenUrl, Target = "https://d", IconPath = "embedded://fake.png" };

        var package = new PortableConfigPackage
        {
            Config = config,
            EmbeddedIcons = new Dictionary<string, string>
            {
                [@"..\..\evil.png"] = png,
                ["C:/Windows/System32/x.ico"] = Convert.ToBase64String(IcoBytes),
                ["payload.exe"] = png,
                ["fake.png"] = Convert.ToBase64String(Encoding.ASCII.GetBytes("MZ not an image")),
                ["nul.png"] = png,
                ["broken.png"] = "%%%not-base64%%%"
            }
        };

        var path = Path.Combine(_root, "malicious.json");
        File.WriteAllText(path, JsonSerializer.Serialize(package, ConfigJsonOptions.Default));

        var report = new ConfigPortabilityService(null, bob.Tokens).ImportPortable(path, [], iconsDir);

        var written = Directory.GetFiles(iconsDir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "_nul.png", "evil.png", "x.ico" }, written);
        Assert.Equal(3, report.EmbeddedIconsRestored);
        Assert.False(File.Exists(Path.Combine(_root, "evil.png")));
        Assert.False(File.Exists(Path.Combine(_root, "sandbox", "evil.png")));

        var slices = report.Config.RootMenu.Slices.ToDictionary(s => s.Id);
        Assert.Equal(Path.Combine(Path.GetFullPath(iconsDir), "evil.png"), slices["a"].IconPath);
        Assert.Equal(Path.Combine(Path.GetFullPath(iconsDir), "x.ico"), slices["b"].IconPath);
        Assert.Null(slices["c"].IconPath);
        Assert.Null(slices["d"].IconPath);
        Assert.Equal(2, report.Issues.Count(i => i.Kind == ImportIssueKind.MissingIcon));
    }

    [Fact]
    public void ImportPortable_AcceptsRawLegacyAppConfigJson()
    {
        var bob = CreateMachine("bob");
        const string legacy = """
        {
          "schemaVersion": 2,
          "activation": { "interceptWinKey": true, "fallbackHotkey": "ctrl+alt+space" },
          "display": { "monitorMode": "CursorMonitor", "reducedMotion": true },
          "rootMenu": {
            "title": "Main",
            "slices": [
              { "id": "t", "label": "Терминал", "actionType": "LaunchApp", "target": "wt.exe" },
              { "id": "s", "label": "Блокировка", "actionType": "SystemCommand", "target": "Lock" },
              { "id": "bad", "label": "Bad", "actionType": "SystemCommand", "target": "SelfDestruct" },
              { "id": "e", "label": "", "actionType": "Empty" }
            ]
          }
        }
        """;
        var path = Path.Combine(_root, "legacy.json");
        File.WriteAllText(path, legacy);

        var report = new ConfigPortabilityService(null, bob.Tokens).ImportPortable(path, [], Path.Combine(_root, "icons"));

        Assert.Equal(3, report.Config.SchemaVersion);
        Assert.Equal(new[] { "Ctrl+Alt+Space" }, report.Config.Activation.CustomHotkeys);
        Assert.True(report.Config.Display.DisableAllAnimations);
        Assert.Equal("Терминал", report.Config.RootMenu.Slices[0].Label);
        Assert.Equal("+ Add", report.Config.RootMenu.Slices[3].Label);
        Assert.Equal(3, report.TotalSlots);
        Assert.Equal(2, report.ValidSlots);
        Assert.Equal(0, report.EmbeddedIconsRestored);

        var invalid = Assert.Single(report.Issues);
        Assert.Equal(ImportIssueKind.InvalidTarget, invalid.Kind);
        Assert.Equal(ImportIssueSeverity.Error, invalid.Severity);
        Assert.Equal("Bad", invalid.SlotLabel);
        Assert.Equal("SelfDestruct", invalid.Target);
    }

    [Fact]
    public void ImportPortable_RemapsForeignUserProfilePathsWithFallbackRegex()
    {
        var bob = CreateMachine("bob");
        var bobTool = WriteFile(Path.Combine(bob.Profile, "Tools", "tool.exe"), [1]);
        var bobIcon = WriteFile(Path.Combine(bob.Profile, "Tools", "tool.png"), PngBytes);
        Directory.CreateDirectory(Path.Combine(bob.Profile, "Work"));

        var foreignUser = $"zz_nobody_{Guid.NewGuid():N}";
        var config = DefaultConfigFactory.CreateDefault();
        config.RootMenu.Slices[4] = new SliceItem
        {
            Id = "tool",
            Label = "Tool",
            ActionType = ActionType.LaunchApp,
            Target = $@"C:\Users\{foreignUser}\Tools\tool.exe",
            WorkingDirectory = $@"C:\Users\{foreignUser}\Work",
            IconPath = $@"C:\Users\{foreignUser}\Tools\tool.png"
        };
        config.RootMenu.Slices[5] = new SliceItem
        {
            Id = "gone",
            Label = "Gone",
            ActionType = ActionType.OpenFolder,
            Target = $@"C:\Users\{foreignUser}\Nowhere"
        };

        var path = Path.Combine(_root, "foreign.json");
        File.WriteAllText(path, JsonSerializer.Serialize(config, ConfigJsonOptions.Default));

        var report = new ConfigPortabilityService(null, bob.Tokens).ImportPortable(path, [], Path.Combine(_root, "icons"));

        var tool = report.Config.RootMenu.Slices.Single(s => s.Id == "tool");
        Assert.Equal(bobTool, tool.Target);
        Assert.Equal(Path.Combine(bob.Profile, "Work"), tool.WorkingDirectory);
        Assert.Equal(bobIcon, tool.IconPath);
        Assert.Equal(3, report.RemappedPathsCount);
        Assert.Equal(3, report.Issues.Count(i => i.Kind == ImportIssueKind.RemappedPath && i.Severity == ImportIssueSeverity.Info));
        Assert.Contains(report.Issues, i => i.Kind == ImportIssueKind.RemappedPath && i.Detail == $@"C:\Users\{foreignUser}\Tools\tool.exe");

        var gone = report.Config.RootMenu.Slices.Single(s => s.Id == "gone");
        Assert.Equal($@"C:\Users\{foreignUser}\Nowhere", gone.Target);
        Assert.Single(report.Issues, i => i.Kind == ImportIssueKind.MissingTarget && i.SlotLabel == "Gone");
    }

    [Fact]
    public void ImportPortable_UsesTargetValidatorWhenProvided()
    {
        var bob = CreateMachine("bob");
        var config = DefaultConfigFactory.CreateDefault();
        config.RootMenu.Slices[4] = new SliceItem { Id = "ok", Label = "Ok", ActionType = ActionType.LaunchApp, Target = "ok.exe" };
        config.RootMenu.Slices[5] = new SliceItem { Id = "remap", Label = "Remap", ActionType = ActionType.LaunchApp, Target = "old.exe" };
        config.RootMenu.Slices[6] = new SliceItem { Id = "icon", Label = "Icon", ActionType = ActionType.LaunchApp, Target = "icon.exe", IconPath = "relative-icon.png" };
        config.RootMenu.Slices[7] = new SliceItem { Id = "boom", Label = "Boom", ActionType = ActionType.LaunchApp, Target = "boom.exe" };

        var path = Path.Combine(_root, "validated.json");
        File.WriteAllText(path, JsonSerializer.Serialize(config, ConfigJsonOptions.Default));

        var validator = new FakeValidator(item => item.Target switch
        {
            "old.exe" => new SliceValidationResult(SliceValidationStatus.Remapped, "new.exe", "old.exe"),
            "icon.exe" => new SliceValidationResult(SliceValidationStatus.MissingIcon),
            "boom.exe" => throw new InvalidOperationException("validator crashed"),
            "wt.exe" => new SliceValidationResult(SliceValidationStatus.MissingTarget),
            _ => new SliceValidationResult(SliceValidationStatus.Valid)
        });

        var report = new ConfigPortabilityService(validator, bob.Tokens).ImportPortable(path, [], Path.Combine(_root, "icons"));

        Assert.Equal(12, report.TotalSlots);
        Assert.Equal(10, report.ValidSlots); // all except wt.exe (missing) and boom.exe (crash => invalid)
        Assert.Equal("new.exe", report.Config.RootMenu.Slices.Single(s => s.Id == "remap").Target);
        Assert.Equal(1, report.RemappedPathsCount);
        Assert.Single(report.Issues, i => i.Kind == ImportIssueKind.RemappedPath && i.Detail == "old.exe");
        Assert.Single(report.Issues, i => i.Kind == ImportIssueKind.MissingIcon && i.SlotLabel == "Icon");
        Assert.Single(report.Issues, i => i.Kind == ImportIssueKind.MissingTarget && i.Target == "wt.exe");
        var crash = Assert.Single(report.Issues, i => i.Kind == ImportIssueKind.InvalidTarget);
        Assert.Equal("validator crashed", crash.Detail);
        Assert.Equal(8, report.Config.RootMenu.Slices.Count);
        Assert.Equal(12, validator.ValidatedCount);
    }

    [Fact]
    public void ImportPortable_MissingPinnedMonitorFallsBackToCursorMonitor()
    {
        var bob = CreateMachine("bob");
        var config = DefaultConfigFactory.CreateDefault();
        config.Display.MonitorMode = MonitorMode.PinnedMonitor;
        config.Display.PinnedMonitorDevice = @"\\.\DISPLAY7";

        var path = Path.Combine(_root, "pinned.json");
        new ConfigPortabilityService(null, bob.Tokens).ExportPortable(path, config);

        var monitors = new[] { Monitor(@"\\.\DISPLAY1", true), Monitor(@"\\.\DISPLAY2", false) };
        var report = new ConfigPortabilityService(null, bob.Tokens).ImportPortable(path, monitors, Path.Combine(_root, "icons"));

        Assert.Equal(MonitorMode.CursorMonitor, report.Config.Display.MonitorMode);
        Assert.Null(report.Config.Display.PinnedMonitorDevice);
        var issue = Assert.Single(report.Issues);
        Assert.Equal(ImportIssueKind.MissingMonitor, issue.Kind);
        Assert.Equal(ImportIssueSeverity.Warning, issue.Severity);
        Assert.Equal(ConfigPortabilityService.IssueKeyMissingMonitor, issue.MessageKey);
        Assert.Equal(@"\\.\DISPLAY7", issue.Detail);

        // Same profile on a PC where the monitor exists keeps the pin.
        var withMonitor = new ConfigPortabilityService(null, bob.Tokens)
            .ImportPortable(path, [Monitor(@"\\.\display7", false)], Path.Combine(_root, "icons"));
        Assert.Equal(MonitorMode.PinnedMonitor, withMonitor.Config.Display.MonitorMode);
        Assert.Equal(@"\\.\DISPLAY7", withMonitor.Config.Display.PinnedMonitorDevice);
        Assert.Empty(withMonitor.Issues);
        Assert.False(withMonitor.HasWarningsOrErrors);
    }

    [Fact]
    public void ImportPortable_RejectsMalformedAndForeignFormats()
    {
        var service = new ConfigPortabilityService(null, CreateMachine("bob").Tokens);

        var bad = Path.Combine(_root, "bad.json");
        File.WriteAllText(bad, "{ definitely not json");
        Assert.ThrowsAny<JsonException>(() => service.ImportPortable(bad, [], _root));

        var foreign = Path.Combine(_root, "foreign-format.json");
        File.WriteAllText(foreign, """{ "format": "SomethingElse", "config": {} }""");
        Assert.Throws<InvalidDataException>(() => service.ImportPortable(foreign, [], _root));

        var array = Path.Combine(_root, "array.json");
        File.WriteAllText(array, "[]");
        Assert.Throws<InvalidDataException>(() => service.ImportPortable(array, [], _root));
    }

    [Fact]
    public void ConfigStore_ImportFrom_AcceptsPortablePackage()
    {
        var bob = CreateMachine("bob");
        var config = DefaultConfigFactory.CreateDefault();
        config.Theme.PresetName = "Neon Violet";

        var path = Path.Combine(_root, "portable.json");
        new ConfigPortabilityService(null, bob.Tokens).ExportPortable(path, config);

        var imported = new ConfigStore(Path.Combine(_root, "store")).ImportFrom(path);
        Assert.Equal("Neon Violet", imported.Theme.PresetName);
        Assert.Equal(3, imported.SchemaVersion);
    }

    [Fact]
    public void DefaultConstructor_UsesLiveMachineFoldersAndRoundTrips()
    {
        var service = new ConfigPortabilityService();
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        Assert.Equal(@"%LOCALAPPDATA%\Programs\x.exe", service.ToPortablePath(Path.Combine(local, "Programs", "x.exe")));
        Assert.Equal(@"%USERPROFILE%\Desktop", service.ToPortablePath(Path.Combine(profile, "Desktop")));
        Assert.Equal(@"%PROGRAMFILES(X86)%\Steam\steam.exe", service.ToPortablePath(Path.Combine(pf86, "Steam", "steam.exe")));
        Assert.Equal(profile + "Other", service.ToPortablePath(profile + "Other"));
        Assert.Equal("shell:MyComputerFolder", service.ToPortablePath("shell:MyComputerFolder"));

        Assert.Equal(Path.Combine(pf86, "Steam", "steam.exe"), service.ExpandPortablePath(@"%PROGRAMFILES(X86)%\Steam\steam.exe"));
        Assert.Equal(Path.Combine(local, "a"), service.ExpandPortablePath(@"%localappdata%\a"));
    }

    [Theory]
    [InlineData(@"..\..\evil.png", "evil.png")]
    [InlineData("a/b/c.ICO", "c.ico")]
    [InlineData("CON.png", "_CON.png")]
    [InlineData("we:ird?.png", "we_ird_.png")]
    [InlineData("..png", null)]
    [InlineData("...", null)]
    [InlineData("x.exe", null)]
    [InlineData("", null)]
    [InlineData("folder/", null)]
    public void SanitizeIconFileName_ProducesSafeLeafNames(string key, string? expected)
    {
        Assert.Equal(expected, ConfigPortabilityService.SanitizeIconFileName(key));
    }

    private static MonitorInfo Monitor(string device, bool primary) =>
        new(device, device, primary, new RectPx(0, 0, 1920, 1080), new RectPx(0, 0, 1920, 1040), 144, 144);

    private Machine CreateMachine(string user)
    {
        var machineRoot = Path.Combine(_root, $"pc-{user}");
        var profile = Path.Combine(machineRoot, "Users", user);
        var machine = new Machine(
            profile,
            Path.Combine(profile, "AppData", "Local"),
            Path.Combine(profile, "AppData", "Roaming"),
            Path.Combine(machineRoot, "Program Files"),
            Path.Combine(machineRoot, "Program Files (x86)"),
            Path.Combine(machineRoot, "Windows"));
        Directory.CreateDirectory(machine.LocalAppData);
        Directory.CreateDirectory(machine.AppData);
        return machine;
    }

    private static string WriteFile(string path, byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private sealed record Machine(string Profile, string LocalAppData, string AppData, string ProgramFiles, string ProgramFilesX86, string WinDir)
    {
        public IReadOnlyDictionary<string, string> Tokens => new Dictionary<string, string>
        {
            ["USERPROFILE"] = Profile,
            ["LOCALAPPDATA"] = LocalAppData,
            ["APPDATA"] = AppData,
            ["PROGRAMFILES"] = ProgramFiles,
            ["PROGRAMFILES(X86)"] = ProgramFilesX86,
            ["WINDIR"] = WinDir
        };
    }

    private sealed class FakeValidator(Func<SliceItem, SliceValidationResult> validate) : ISliceTargetValidator
    {
        public int ValidatedCount { get; private set; }

        public SliceValidationResult ValidateSlice(SliceItem item)
        {
            ValidatedCount++;
            return validate(item);
        }

        public bool TryRemapForeignUserPath(string rawPath, out string remappedPath)
        {
            remappedPath = string.Empty;
            return false;
        }
    }
}
