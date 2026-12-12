using System.Diagnostics;
using System.Runtime.InteropServices;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Platform;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Shell;

public sealed class SystemCommandExecutor : ISystemCommandExecutor
{
    private readonly ILogger? _logger;

    public SystemCommandExecutor(ILogger? logger = null)
    {
        _logger = logger;
    }

    public ActionExecutionResult Execute(SystemCommandKind command)
    {
        try
        {
            switch (command)
            {
                case SystemCommandKind.Lock:
                    if (!NativeMethods.LockWorkStation())
                    {
                        var err = Marshal.GetLastWin32Error();
                        return Fail($"LockWorkStation failed (Win32 error {err}).");
                    }
                    return new ActionExecutionResult(true, null);

                case SystemCommandKind.Sleep:
                    if (!NativeMethods.SetSuspendState(hibernate: false, forceCritical: false, disableWakeEvent: false))
                    {
                        var err = Marshal.GetLastWin32Error();
                        return Fail($"SetSuspendState failed (Win32 error {err}).");
                    }
                    return new ActionExecutionResult(true, null);

                case SystemCommandKind.TaskManager:
                    StartShell("taskmgr.exe", null);
                    return new ActionExecutionResult(true, null);

                case SystemCommandKind.OpenWindowsSettings:
                    StartShell("ms-settings:", null);
                    return new ActionExecutionResult(true, null);

                case SystemCommandKind.RunDialog:
                    StartShell("explorer.exe", "shell:::{2559a1f3-21d7-11d4-bdaf-00c04f60b9f0}");
                    return new ActionExecutionResult(true, null);

                case SystemCommandKind.RestartExplorer:
                    _ = Task.Run(() => RestartExplorerProcess(_logger));
                    return new ActionExecutionResult(true, null);

                default:
                    return Fail($"Unsupported system command: {command}");
            }
        }
        catch (Exception ex)
        {
            _logger?.Error($"System command '{command}' failed.", ex);
            return new ActionExecutionResult(false, ex.Message);
        }
    }

    private ActionExecutionResult Fail(string message)
    {
        _logger?.Warn(message);
        return new ActionExecutionResult(false, message);
    }

    private static void StartShell(string fileName, string? arguments)
    {
        var psi = new ProcessStartInfo(fileName)
        {
            UseShellExecute = true
        };
        if (!string.IsNullOrWhiteSpace(arguments))
        {
            psi.Arguments = arguments;
        }

        using var proc = Process.Start(psi);
    }

    private static void RestartExplorerProcess(ILogger? logger)
    {
        var processes = Process.GetProcessesByName("explorer");
        foreach (var proc in processes)
        {
            try
            {
                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: false);
                    _ = proc.WaitForExit(1500);
                }
            }
            catch (Exception ex)
            {
                logger?.Warn($"Failed stopping explorer.exe (pid={proc.Id}): {ex.Message}");
            }
            finally
            {
                proc.Dispose();
            }
        }

        Thread.Sleep(400);

        var restarted = Process.GetProcessesByName("explorer");
        var alreadyRunning = restarted.Length > 0;
        foreach (var proc in restarted)
        {
            proc.Dispose();
        }

        if (!alreadyRunning)
        {
            var explorerPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                "explorer.exe");

            StartShell(File.Exists(explorerPath) ? explorerPath : "explorer.exe", null);
        }
    }
}
