using System.Collections.Concurrent;
using System.Text;

namespace CyberLaunch.Core.Diagnostics;

public interface ILogger
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}

public sealed class FileLogger : ILogger
{
    internal const long DefaultMaxLogBytes = 2L * 1024L * 1024L;
    private const int RotationCheckInterval = 256;

    private readonly object _gate = new();
    private readonly ConcurrentQueue<string> _queue = new();
    private readonly long _maxLogBytes;
    private bool _directoryEnsured;
    private int _draining;
    private int _writesSinceSizeCheck = RotationCheckInterval;

    public FileLogger(string? logFilePath = null)
        : this(logFilePath, DefaultMaxLogBytes)
    {
    }

    public FileLogger(string? logFilePath, long maxLogBytes)
    {
        LogFilePath = string.IsNullOrWhiteSpace(logFilePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CyberLaunch",
                "cyberlaunch.log")
            : logFilePath;
        _maxLogBytes = Math.Max(1024L, maxLogBytes);
    }

    public string LogFilePath { get; }

    public void Info(string message) => Enqueue("INFO", message, null, flushImmediately: false);
    public void Warn(string message) => Enqueue("WARN", message, null, flushImmediately: false);
    public void Error(string message, Exception? exception = null) => Enqueue("ERROR", message, exception, flushImmediately: true);

    public void Flush()
    {
        WriteQueuedBatch();
    }

    private void Enqueue(string level, string message, Exception? exception, bool flushImmediately)
    {
        var line = exception is null
            ? $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}"
            : $"{DateTimeOffset.Now:O} [{level}] {message} :: {exception}{Environment.NewLine}";

        _queue.Enqueue(line);

        if (flushImmediately)
        {
            Flush();
            return;
        }

        TriggerDrain();
    }

    private void TriggerDrain()
    {
        if (Interlocked.CompareExchange(ref _draining, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(DrainQueue);
    }

    private void DrainQueue()
    {
        try
        {
            while (true)
            {
                WriteQueuedBatch();
                Volatile.Write(ref _draining, 0);
                if (_queue.IsEmpty || Interlocked.CompareExchange(ref _draining, 1, 0) != 0)
                {
                    break;
                }
            }
        }
        catch
        {
            Volatile.Write(ref _draining, 0);
        }
    }

    private void WriteQueuedBatch()
    {
        lock (_gate)
        {
            if (_queue.IsEmpty)
            {
                return;
            }

            try
            {
                var sb = new StringBuilder();
                while (_queue.TryDequeue(out var line))
                {
                    sb.Append(line);
                }

                if (sb.Length == 0)
                {
                    return;
                }

                if (!_directoryEnsured)
                {
                    var dir = Path.GetDirectoryName(LogFilePath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    _directoryEnsured = true;
                }

                RotateIfOversizedLocked();
                File.AppendAllText(LogFilePath, sb.ToString());
                _writesSinceSizeCheck++;
            }
            catch
            {
                // Never throw from diagnostic logging.
            }
        }
    }

    private void RotateIfOversizedLocked()
    {
        if (_writesSinceSizeCheck < RotationCheckInterval)
        {
            return;
        }

        _writesSinceSizeCheck = 0;

        try
        {
            var info = new FileInfo(LogFilePath);
            if (!info.Exists || info.Length <= _maxLogBytes)
            {
                return;
            }

            var rotatedPath = LogFilePath + ".1";
            File.Move(LogFilePath, rotatedPath, overwrite: true);
        }
        catch
        {
            // Best-effort rotation; continue appending if move fails.
        }
    }
}
