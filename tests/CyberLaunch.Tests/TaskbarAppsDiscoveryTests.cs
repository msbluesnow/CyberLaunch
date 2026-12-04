using System.Text;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Shell;

namespace CyberLaunch.Tests;

public sealed class TaskbarAppsDiscoveryTests
{
    [Fact]
    public void ExtractPidlRecords_ParsesValidStreamUntilEndMarker()
    {
        var pidl1 = new byte[] { 0x10, 0x00, 0xAA, 0xBB, 0x00, 0x00 };
        var pidl2 = new byte[] { 0x14, 0x00, 0xCC, 0xDD, 0xEE, 0xFF, 0x00, 0x00 };

        using var ms = new MemoryStream();
        using var bw = new BinaryWriter(ms);
        bw.Write((byte)0x00);
        bw.Write(pidl1.Length);
        bw.Write(pidl1);
        bw.Write((byte)0x00);
        bw.Write(pidl2.Length);
        bw.Write(pidl2);
        bw.Write((byte)0xFF);
        bw.Write(new byte[] { 0x99, 0x88 }); // trailing data ignored

        var records = TaskbandFavoritesParser.ExtractPidlRecords(ms.ToArray());

        Assert.Equal(2, records.Count);
        Assert.Equal(pidl1, records[0]);
        Assert.Equal(pidl2, records[1]);
    }

    [Fact]
    public void ExtractPidlRecords_HandlesNullEmptyAndTruncatedSafely()
    {
        Assert.Empty(TaskbandFavoritesParser.ExtractPidlRecords(null));
        Assert.Empty(TaskbandFavoritesParser.ExtractPidlRecords([]));
        Assert.Empty(TaskbandFavoritesParser.ExtractPidlRecords([0xFF]));
        Assert.Empty(TaskbandFavoritesParser.ExtractPidlRecords([0x00, 0x50, 0x00, 0x00, 0x00, 0x01]));
    }

    [Fact]
    public void TryExtractAumidFromUtf16_FindsPackagedAppId()
    {
        var payload = Encoding.Unicode.GetBytes("header\0Microsoft.PowerShell_8wekyb3d8bbwe!App\0footer");
        var aumid = TaskbandFavoritesParser.TryExtractAumidFromUtf16(payload);
        Assert.Equal("Microsoft.PowerShell_8wekyb3d8bbwe!App", aumid);

        var nonAumid = Encoding.Unicode.GetBytes("C:\\Program Files\\App\\app.exe");
        Assert.Null(TaskbandFavoritesParser.TryExtractAumidFromUtf16(nonAumid));
    }

    [Fact]
    public void BuildDeduplicationKey_NormalizesPathCaseAndSlashes()
    {
        var k1 = TaskbandFavoritesParser.BuildDeduplicationKey(ActionType.LaunchApp, "\"C:/Program Files/App/app.exe\"", " --foo ");
        var k2 = TaskbandFavoritesParser.BuildDeduplicationKey(ActionType.LaunchApp, @"c:\program files\app\app.exe\", "--foo");
        Assert.Equal(k1, k2);
    }

    [Fact]
    public void DiscoveryService_GetTaskbarApps_ReturnsStructuredPinnedAppsWithoutThrowing()
    {
        var service = new TaskbarAppsDiscoveryService();
        var apps = service.GetTaskbarApps();

        Assert.NotNull(apps);
        Assert.All(apps, app =>
        {
            Assert.False(string.IsNullOrWhiteSpace(app.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(app.Target));
        });
    }
}
