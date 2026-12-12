using CyberLaunch.Core.Diagnostics;

namespace CyberLaunch.Tests;

public sealed class FileLoggerTests : IDisposable
{
    private readonly string _tempDir;

    public FileLoggerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"cyberlaunch-log-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }

    [Fact]
    public void InfoWarnAndFlush_WriteExpectedEntries()
    {
        var logPath = Path.Combine(_tempDir, "nested", "cyberlaunch.log");
        var logger = new FileLogger(logPath);

        logger.Info("startup ok");
        logger.Warn("minor warning");
        logger.Flush();

        Assert.True(File.Exists(logPath));
        var content = File.ReadAllText(logPath);
        Assert.Contains("[INFO] startup ok", content);
        Assert.Contains("[WARN] minor warning", content);
    }

    [Fact]
    public void OversizedLog_RotatesToBackupFileAndContinuesAppending()
    {
        var logPath = Path.Combine(_tempDir, "cyberlaunch.log");
        var logger = new FileLogger(logPath, maxLogBytes: 1024);

        logger.Info(new string('A', 1200));
        logger.Flush();

        // Trigger the periodic size check after 256 writes.
        for (var i = 0; i < 260; i++)
        {
            logger.Info($"line-{i}");
            logger.Flush();
        }

        logger.Info("after-rotation");
        logger.Flush();

        var backupPath = logPath + ".1";
        Assert.True(File.Exists(backupPath));
        Assert.True(File.Exists(logPath));
        var currentText = File.ReadAllText(logPath);
        Assert.Contains("after-rotation", currentText);
    }
}
