namespace CyberLaunch.Core.Diagnostics;

public interface ILogger
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? exception = null);
}

public sealed class FileLogger : ILogger
{
    private readonly object _gate = new();

    public FileLogger(string? logFilePath = null)
    {
        LogFilePath = string.IsNullOrWhiteSpace(logFilePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CyberLaunch",
                "cyberlaunch.log")
            : logFilePath;
    }

    public string LogFilePath { get; }

    public void Info(string message) => Write("INFO", message, null);
    public void Warn(string message) => Write("WARN", message, null);
    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private void Write(string level, string message, Exception? exception)
    {
        try
        {
            var dir = Path.GetDirectoryName(LogFilePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var line = exception is null
                ? $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}"
                : $"{DateTimeOffset.Now:O} [{level}] {message} :: {exception}{Environment.NewLine}";

            lock (_gate)
            {
                File.AppendAllText(LogFilePath, line);
            }
        }
        catch
        {
            // Never throw from diagnostic logging.
        }
    }
}
