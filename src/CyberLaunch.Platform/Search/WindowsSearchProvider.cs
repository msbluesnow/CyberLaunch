using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Search;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Search;

public sealed class WindowsSearchProvider : IFileSearchProvider
{
    private const string ConnectionString = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows'";
    private const int ErrorServiceDisabled = unchecked((int)0x80070422);
    private const int ErrorServiceNotActive = unchecked((int)0x80070426);

    private static readonly Lazy<Type?> AdodbConnectionType = new(
        static () => Type.GetTypeFromProgID("ADODB.Connection"),
        LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly TimeSpan ServiceCheckCacheTtl = TimeSpan.FromSeconds(10);

    private readonly object _serviceCheckGate = new();
    private readonly ILogger? _logger;
    private volatile bool _knownDead;
    private long _lastServiceCheckTimestamp;
    private bool _lastServiceRunning;

    public WindowsSearchProvider(ILogger? logger = null)
    {
        _logger = logger;
    }

    public SearchBackendKind Backend => SearchBackendKind.WindowsSearchIndex;

    public bool IsAvailable()
    {
        if (AdodbConnectionType.Value is null)
        {
            return false;
        }

        lock (_serviceCheckGate)
        {
            if (_lastServiceCheckTimestamp != 0 &&
                Stopwatch.GetElapsedTime(_lastServiceCheckTimestamp) < ServiceCheckCacheTtl)
            {
                return _lastServiceRunning && !_knownDead;
            }

            var serviceRunning = TryCheckWSearchServiceRunning();
            if (serviceRunning.HasValue)
            {
                _lastServiceRunning = serviceRunning.Value;
                _lastServiceCheckTimestamp = Stopwatch.GetTimestamp();
                _knownDead = !serviceRunning.Value;
                return serviceRunning.Value;
            }

            return !_knownDead;
        }
    }

    public Task<IReadOnlyList<SearchResultItem>> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested ||
            string.IsNullOrWhiteSpace(query) ||
            maxResults <= 0 ||
            !IsAvailable())
        {
            return Task.FromResult<IReadOnlyList<SearchResultItem>>([]);
        }

        var sanitized = SanitizeQuery(query);
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return Task.FromResult<IReadOnlyList<SearchResultItem>>([]);
        }

        var clampedMax = Math.Clamp(maxResults, 1, 50);
        return Task.Run<IReadOnlyList<SearchResultItem>>(
            () => ExecuteQuery(sanitized, clampedMax, cancellationToken),
            CancellationToken.None);
    }

    private IReadOnlyList<SearchResultItem> ExecuteQuery(
        string escapedQuery,
        int maxResults,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return [];
        }

        var connType = AdodbConnectionType.Value;
        if (connType is null)
        {
            return [];
        }

        object? conn = null;
        object? rs = null;

        try
        {
            conn = Activator.CreateInstance(connType);
            if (conn is null)
            {
                return [];
            }

            TrySetTimeout(connType, conn, "ConnectionTimeout", 3);
            TrySetTimeout(connType, conn, "CommandTimeout", 5);

            connType.InvokeMember(
                "Open",
                BindingFlags.InvokeMethod,
                binder: null,
                target: conn,
                args: [ConnectionString]);

            if (cancellationToken.IsCancellationRequested)
            {
                return [];
            }

            var sql = FormattableString.Invariant(
                $"SELECT TOP {maxResults} System.ItemName, System.ItemPathDisplay, System.ItemType FROM SystemIndex WHERE System.FileName LIKE '%{escapedQuery}%' ORDER BY System.DateModified DESC");

            rs = connType.InvokeMember(
                "Execute",
                BindingFlags.InvokeMethod,
                binder: null,
                target: conn,
                args: [sql]);

            if (rs is null)
            {
                return [];
            }

            var rsType = rs.GetType();
            var results = new List<SearchResultItem>(maxResults);

            while (!cancellationToken.IsCancellationRequested &&
                   results.Count < maxResults &&
                   !(bool)(rsType.InvokeMember("EOF", BindingFlags.GetProperty, null, rs, null) ?? true))
            {
                object? fields = null;
                object? nameField = null;
                object? pathField = null;

                try
                {
                    fields = rsType.InvokeMember("Fields", BindingFlags.GetProperty, null, rs, null);
                    if (fields is null)
                    {
                        break;
                    }

                    var fieldsType = fields.GetType();
                    nameField = fieldsType.InvokeMember("Item", BindingFlags.GetProperty, null, fields, [0]);
                    pathField = fieldsType.InvokeMember("Item", BindingFlags.GetProperty, null, fields, [1]);

                    var itemName = nameField?.GetType().InvokeMember("Value", BindingFlags.GetProperty, null, nameField, null) as string;
                    var itemPath = pathField?.GetType().InvokeMember("Value", BindingFlags.GetProperty, null, pathField, null) as string;

                    if (!string.IsNullOrWhiteSpace(itemPath))
                    {
                        var trimmedPath = itemPath.Trim();
                        var isFolder = Directory.Exists(trimmedPath);
                        var isFile = !isFolder && File.Exists(trimmedPath);

                        if (isFolder || isFile)
                        {
                            var title = !string.IsNullOrWhiteSpace(itemName)
                                ? itemName.Trim()
                                : Path.GetFileName(trimmedPath);
                            if (string.IsNullOrWhiteSpace(title))
                            {
                                title = trimmedPath;
                            }

                            var directoryPath = Path.GetDirectoryName(trimmedPath) ?? string.Empty;
                            var isExeOrBat = isFile && IsExecutableOrBatch(trimmedPath);

                            results.Add(new SearchResultItem(
                                Id: $"wsearch:{trimmedPath}",
                                Title: title,
                                Subtitle: directoryPath,
                                Kind: isFolder ? SearchResultKind.Folder : SearchResultKind.File,
                                ActionType: isFolder ? ActionType.OpenFolder : ActionType.LaunchApp,
                                Target: trimmedPath,
                                Arguments: string.Empty,
                                WorkingDirectory: isFolder ? string.Empty : directoryPath,
                                IconPath: null,
                                VectorIconKey: null,
                                Score: 0.0,
                                CanPinToWheel: true,
                                CanRunAsAdmin: isExeOrBat,
                                CanOpenLocation: true));
                        }
                    }
                }
                finally
                {
                    ReleaseCom(pathField);
                    ReleaseCom(nameField);
                    ReleaseCom(fields);
                }

                rsType.InvokeMember("MoveNext", BindingFlags.InvokeMethod, null, rs, null);
            }

            return results;
        }
        catch (Exception ex)
        {
            var actual = ex is TargetInvocationException tie && tie.InnerException is not null
                ? tie.InnerException
                : ex;

            if (actual is COMException comEx &&
                (comEx.HResult == ErrorServiceDisabled || comEx.HResult == ErrorServiceNotActive))
            {
                _knownDead = true;
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                _logger?.Warn($"Windows Search query failed: {actual.Message}");
            }

            return [];
        }
        finally
        {
            CloseAndRelease(rs);
            CloseAndRelease(conn);
        }
    }

    internal static string SanitizeQuery(string rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return string.Empty;
        }

        var trimmed = rawQuery.Trim();
        var sb = new StringBuilder(trimmed.Length + 8);
        foreach (var ch in trimmed)
        {
            if (char.IsControl(ch) || ch is '*' or '?' or ';')
            {
                continue;
            }

            switch (ch)
            {
                case '\'':
                    sb.Append("''");
                    break;
                case '[':
                    sb.Append("[[]");
                    break;
                case '%':
                    sb.Append("[%]");
                    break;
                case '_':
                    sb.Append("[_]");
                    break;
                default:
                    sb.Append(ch);
                    break;
            }
        }

        return sb.ToString().Trim();
    }

    private static bool? TryCheckWSearchServiceRunning()
    {
        var scm = NativeMethods.OpenSCManagerW(null, null, NativeMethods.SC_MANAGER_CONNECT);
        if (scm == nint.Zero)
        {
            return null;
        }

        var svc = nint.Zero;
        try
        {
            svc = NativeMethods.OpenServiceW(scm, "WSearch", NativeMethods.SERVICE_QUERY_STATUS);
            if (svc == nint.Zero)
            {
                return false;
            }

            return NativeMethods.QueryServiceStatus(svc, out var status)
                ? status.dwCurrentState == NativeMethods.SERVICE_RUNNING
                : null;
        }
        finally
        {
            if (svc != nint.Zero)
            {
                _ = NativeMethods.CloseServiceHandle(svc);
            }

            _ = NativeMethods.CloseServiceHandle(scm);
        }
    }

    private static void TrySetTimeout(Type connType, object conn, string propertyName, int seconds)
    {
        try
        {
            connType.InvokeMember(propertyName, BindingFlags.SetProperty, null, conn, [seconds]);
        }
        catch
        {
            // Ignore optional COM timeout property failure.
        }
    }

    private static void CloseAndRelease(object? comObject)
    {
        if (comObject is null)
        {
            return;
        }

        try
        {
            comObject.GetType().InvokeMember("Close", BindingFlags.InvokeMethod, null, comObject, null);
        }
        catch
        {
            // Ignore close errors if object failed to open.
        }
        finally
        {
            ReleaseCom(comObject);
        }
    }

    private static void ReleaseCom(object? comObject)
    {
        if (comObject is not null && Marshal.IsComObject(comObject))
        {
            _ = Marshal.FinalReleaseComObject(comObject);
        }
    }

    private static bool IsExecutableOrBatch(string path)
    {
        try
        {
            var ext = Path.GetExtension(path);
            return ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".bat", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".cmd", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
