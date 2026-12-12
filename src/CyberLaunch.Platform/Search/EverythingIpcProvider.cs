using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using CyberLaunch.Core.Config;
using CyberLaunch.Core.Diagnostics;
using CyberLaunch.Core.Search;
using CyberLaunch.Platform.Native;

namespace CyberLaunch.Platform.Search;

public sealed class EverythingIpcProvider : IFileSearchProvider
{
    private const string DefaultEverythingWindowClass = "EVERYTHING_TASKBAR_NOTIFICATION";
    private const uint EverythingIpcCopyDataQuery2W = 18;
    private const uint EverythingIpcQuery2RequestName = 0x00000001;
    private const uint EverythingIpcQuery2RequestPath = 0x00000002;
    private const uint EverythingIpcSortNameAscending = 1;
    private const uint EverythingIpcFolderFlag = 0x00000001;
    private const uint ReplyCopyDataMessageId = 0x434C0001;
    private const uint SendTimeoutMs = 400;
    private const int ReplyTimeoutMs = 450;
    private const int MaxReplyBytes = 16 * 1024 * 1024;
    private const int EverythingQuery2HeaderBytes = 28;
    private const int EverythingList2HeaderBytes = 20;
    private const int EverythingItem2Bytes = 8;
    private const int BackoffFailureThreshold = 2;
    private static readonly TimeSpan BackoffDuration = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _ipcGate = new(1, 1);
    private readonly ILogger? _logger;
    private readonly string _everythingWindowClass;
    private int _consecutiveFailures;
    private long _backoffUntilTimestamp;

    public EverythingIpcProvider(ILogger? logger = null)
        : this(logger, DefaultEverythingWindowClass)
    {
    }

    internal EverythingIpcProvider(ILogger? logger, string everythingWindowClass)
    {
        _logger = logger;
        _everythingWindowClass = string.IsNullOrWhiteSpace(everythingWindowClass)
            ? DefaultEverythingWindowClass
            : everythingWindowClass;
    }

    public SearchBackendKind Backend => SearchBackendKind.EverythingIpc;

    public bool IsAvailable() =>
        !IsInBackoff() &&
        NativeMethods.FindWindowW(_everythingWindowClass, null) != nint.Zero;

    public async Task<IReadOnlyList<SearchResultItem>> SearchAsync(
        string query,
        int maxResults,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (string.IsNullOrWhiteSpace(query) ||
            maxResults <= 0 ||
            IsInBackoff())
        {
            return [];
        }

        var everythingHwnd = NativeMethods.FindWindowW(_everythingWindowClass, null);
        if (everythingHwnd == nint.Zero)
        {
            return [];
        }

        if (!await _ipcGate.WaitAsync(250, cancellationToken).ConfigureAwait(false))
        {
            throw new TimeoutException("Everything IPC query gate timed out.");
        }

        var trimmedQuery = query.Trim();
        var clampedMax = Math.Clamp(maxResults, 1, 100);
        var tcs = new TaskCompletionSource<IReadOnlyList<SearchResultItem>>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            var thread = new Thread(() =>
            {
                try
                {
                    var results = ExecuteQueryOnStaThread(everythingHwnd, trimmedQuery, clampedMax, cancellationToken);
                    tcs.TrySetResult(results);
                }
                catch (OperationCanceledException oce)
                {
                    tcs.TrySetCanceled(oce.CancellationToken);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
                finally
                {
                    _ipcGate.Release();
                }
            })
            {
                IsBackground = true,
                Name = "CyberLaunch.EverythingIpcQuery"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        catch (Exception ex)
        {
            _ipcGate.Release();
            _logger?.Warn($"Failed to start Everything IPC query thread: {ex.Message}");
            tcs.TrySetResult([]);
        }

        return await tcs.Task.ConfigureAwait(false);
    }

    private bool IsInBackoff()
    {
        var until = Volatile.Read(ref _backoffUntilTimestamp);
        if (until == 0)
        {
            return false;
        }

        if (Stopwatch.GetTimestamp() < until)
        {
            return true;
        }

        Volatile.Write(ref _backoffUntilTimestamp, 0);
        return false;
    }

    private void RecordFailure()
    {
        var failures = Interlocked.Increment(ref _consecutiveFailures);
        if (failures >= BackoffFailureThreshold)
        {
            var ticks = (long)(BackoffDuration.TotalSeconds * Stopwatch.Frequency);
            Volatile.Write(ref _backoffUntilTimestamp, Stopwatch.GetTimestamp() + ticks);
        }
    }

    private void ResetFailures()
    {
        Interlocked.Exchange(ref _consecutiveFailures, 0);
        Volatile.Write(ref _backoffUntilTimestamp, 0);
    }

    private unsafe IReadOnlyList<SearchResultItem> ExecuteQueryOnStaThread(
        nint everythingHwnd,
        string query,
        int maxResults,
        CancellationToken cancellationToken)
    {
        nint replyHwnd = nint.Zero;
        nint hInstance = nint.Zero;
        string? className = null;
        byte[]? replyBytes = null;
        bool received = false;

        NativeMethods.WndProcDelegate wndProc = (hwnd, msg, wParam, lParam) =>
        {
            if (msg == NativeMethods.WM_COPYDATA && lParam != nint.Zero)
            {
                var cds = *(NativeMethods.COPYDATASTRUCT*)lParam;
                if ((ulong)cds.dwData == ReplyCopyDataMessageId &&
                    cds.lpData != nint.Zero &&
                    cds.cbData >= EverythingList2HeaderBytes &&
                    cds.cbData <= MaxReplyBytes)
                {
                    var buffer = new byte[cds.cbData];
                    Marshal.Copy(cds.lpData, buffer, 0, cds.cbData);
                    replyBytes = buffer;
                    received = true;
                    return new nint(1);
                }
            }

            return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
        };

        try
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return [];
            }

            hInstance = NativeMethods.GetModuleHandleW(null);
            className = $"CyberLaunchEverythingReply_{Guid.NewGuid():N}";

            var wc = new NativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProc),
                hInstance = hInstance,
                lpszClassName = className
            };

            if (NativeMethods.RegisterClassExW(ref wc) == 0)
            {
                var err = Marshal.GetLastWin32Error();
                _logger?.Warn($"RegisterClassExW failed for Everything IPC reply window (Win32 error {err}).");
                return [];
            }

            replyHwnd = NativeMethods.CreateWindowExW(
                0,
                className,
                string.Empty,
                0,
                0,
                0,
                0,
                0,
                NativeMethods.HWND_MESSAGE,
                nint.Zero,
                hInstance,
                nint.Zero);

            if (replyHwnd == nint.Zero)
            {
                var err = Marshal.GetLastWin32Error();
                _logger?.Warn($"CreateWindowExW failed for Everything IPC reply window (Win32 error {err}).");
                return [];
            }

            var queryPayload = BuildQuery2Payload(replyHwnd, query, maxResults);
            fixed (byte* pQuery = queryPayload)
            {
                var cds = new NativeMethods.COPYDATASTRUCT
                {
                    dwData = new nint((int)EverythingIpcCopyDataQuery2W),
                    cbData = queryPayload.Length,
                    lpData = (nint)pQuery
                };

                var sendRes = NativeMethods.SendMessageTimeoutW(
                    everythingHwnd,
                    NativeMethods.WM_COPYDATA,
                    replyHwnd,
                    (nint)(&cds),
                    NativeMethods.SMTO_ABORTIFHUNG,
                    SendTimeoutMs,
                    out _);

                if (sendRes == nint.Zero)
                {
                    var err = Marshal.GetLastWin32Error();
                    _logger?.Warn($"SendMessageTimeoutW to Everything failed (Win32 error {err}).");
                    if (!cancellationToken.IsCancellationRequested)
                    {
                        RecordFailure();
                        throw new TimeoutException($"SendMessageTimeoutW to Everything failed (Win32 error {err}).");
                    }

                    return [];
                }
            }

            PumpUntilReplyOrTimeout(ref received, cancellationToken);

            if (!received || replyBytes is null)
            {
                if (!cancellationToken.IsCancellationRequested)
                {
                    _logger?.Warn("Everything IPC query timed out before receiving a reply.");
                    RecordFailure();
                    throw new TimeoutException("Everything IPC query timed out before receiving a reply.");
                }

                return [];
            }

            ResetFailures();
            return ParseList2Reply(replyBytes, maxResults, _logger);
        }
        catch (TimeoutException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Everything IPC search failed: {ex.Message}");
            return [];
        }
        finally
        {
            if (replyHwnd != nint.Zero)
            {
                _ = NativeMethods.DestroyWindow(replyHwnd);
            }

            if (className is not null)
            {
                _ = NativeMethods.UnregisterClassW(className, hInstance);
            }

            GC.KeepAlive(wndProc);
        }
    }

    private static unsafe void PumpUntilReplyOrTimeout(ref bool received, CancellationToken cancellationToken)
    {
        if (received || cancellationToken.IsCancellationRequested)
        {
            return;
        }

        ManualResetEvent? cancelEvent = null;
        CancellationTokenRegistration cancelReg = default;
        var safeHandleRefAdded = false;

        try
        {
            nint cancelHandle = nint.Zero;
            if (cancellationToken.CanBeCanceled)
            {
                cancelEvent = new ManualResetEvent(initialState: false);
                cancelReg = cancellationToken.Register(static state =>
                {
                    var ev = (ManualResetEvent)state!;
                    try
                    {
                        ev.Set();
                    }
                    catch (ObjectDisposedException)
                    {
                        // Query finished concurrently.
                    }
                }, cancelEvent);

                if (cancellationToken.IsCancellationRequested)
                {
                    return;
                }

                cancelEvent.SafeWaitHandle.DangerousAddRef(ref safeHandleRefAdded);
                cancelHandle = cancelEvent.SafeWaitHandle.DangerousGetHandle();
            }

            var startTimestamp = Stopwatch.GetTimestamp();
            while (!received && !cancellationToken.IsCancellationRequested)
            {
                while (NativeMethods.PeekMessageW(out var msg, nint.Zero, 0, 0, NativeMethods.PM_REMOVE))
                {
                    _ = NativeMethods.TranslateMessage(ref msg);
                    _ = NativeMethods.DispatchMessageW(ref msg);
                    if (received || cancellationToken.IsCancellationRequested)
                    {
                        return;
                    }
                }

                var elapsedMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
                var remainingMs = (int)Math.Ceiling(ReplyTimeoutMs - elapsedMs);
                if (remainingMs <= 0)
                {
                    return;
                }

                uint waitResult;
                if (cancelHandle != nint.Zero)
                {
                    waitResult = NativeMethods.MsgWaitForMultipleObjects(
                        1,
                        &cancelHandle,
                        false,
                        (uint)remainingMs,
                        NativeMethods.QS_ALLINPUT);
                    if (waitResult == NativeMethods.WAIT_OBJECT_0)
                    {
                        return;
                    }

                    if (waitResult != NativeMethods.WAIT_OBJECT_0 + 1)
                    {
                        return;
                    }
                }
                else
                {
                    waitResult = NativeMethods.MsgWaitForMultipleObjects(
                        0,
                        null,
                        false,
                        (uint)remainingMs,
                        NativeMethods.QS_ALLINPUT);
                    if (waitResult != NativeMethods.WAIT_OBJECT_0)
                    {
                        return;
                    }
                }
            }
        }
        finally
        {
            cancelReg.Dispose();
            if (safeHandleRefAdded && cancelEvent is not null)
            {
                cancelEvent.SafeWaitHandle.DangerousRelease();
            }

            cancelEvent?.Dispose();
        }
    }

    private static byte[] BuildQuery2Payload(nint replyHwnd, string query, int maxResults)
    {
        var queryByteCount = Encoding.Unicode.GetByteCount(query) + 2; // null-terminated UTF-16
        var payload = new byte[EverythingQuery2HeaderBytes + queryByteCount];
        var span = payload.AsSpan();

        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(0, 4), unchecked((uint)replyHwnd.ToInt64()));
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(4, 4), ReplyCopyDataMessageId);
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(8, 4), 0u); // search_flags
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(12, 4), 0u); // offset
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(16, 4), (uint)maxResults);
        BinaryPrimitives.WriteUInt32LittleEndian(
            span.Slice(20, 4),
            EverythingIpcQuery2RequestName | EverythingIpcQuery2RequestPath);
        BinaryPrimitives.WriteUInt32LittleEndian(span.Slice(24, 4), EverythingIpcSortNameAscending);

        _ = Encoding.Unicode.GetBytes(query, span.Slice(EverythingQuery2HeaderBytes));
        payload[^2] = 0;
        payload[^1] = 0;
        return payload;
    }

    internal static IReadOnlyList<SearchResultItem> ParseList2Reply(
        ReadOnlySpan<byte> buffer,
        int maxResults,
        ILogger? logger = null)
    {
        if (buffer.Length < EverythingList2HeaderBytes)
        {
            logger?.Warn("Malformed Everything IPC LIST2 header (buffer too small).");
            return [];
        }

        var numItems = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(4, 4));
        if (numItems == 0)
        {
            return [];
        }

        var requestFlags = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(12, 4));
        var itemsTableEnd = EverythingList2HeaderBytes + ((long)numItems * EverythingItem2Bytes);
        if (itemsTableEnd > buffer.Length)
        {
            logger?.Warn($"Malformed Everything IPC LIST2 table (numItems={numItems}, bytes={buffer.Length}).");
            return [];
        }

        var count = (int)Math.Min(numItems, (uint)Math.Max(0, maxResults));
        var results = new List<SearchResultItem>(count);

        for (var i = 0; i < count; i++)
        {
            var entryOffset = EverythingList2HeaderBytes + (i * EverythingItem2Bytes);
            var flags = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(entryOffset, 4));
            var dataOffset = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(entryOffset + 4, 4));

            if (dataOffset < (uint)itemsTableEnd || dataOffset >= (uint)buffer.Length)
            {
                logger?.Warn($"Malformed Everything IPC item data_offset ({dataOffset}) for item {i}.");
                continue;
            }

            var cursor = (int)dataOffset;
            var name = string.Empty;
            var path = string.Empty;

            if ((requestFlags & EverythingIpcQuery2RequestName) != 0)
            {
                if (!TryReadLengthPrefixedUtf16(buffer, ref cursor, out name))
                {
                    logger?.Warn($"Malformed Everything IPC name payload at item {i}.");
                    continue;
                }
            }

            if ((requestFlags & EverythingIpcQuery2RequestPath) != 0)
            {
                if (!TryReadLengthPrefixedUtf16(buffer, ref cursor, out path))
                {
                    logger?.Warn($"Malformed Everything IPC path payload at item {i}.");
                    continue;
                }
            }

            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            string fullPath;
            string title;
            string directoryPath;

            if (string.IsNullOrWhiteSpace(path))
            {
                fullPath = name;
                title = Path.GetFileName(fullPath);
                if (string.IsNullOrEmpty(title))
                {
                    title = fullPath;
                }

                directoryPath = Path.GetDirectoryName(fullPath) ?? string.Empty;
            }
            else
            {
                fullPath = Path.Combine(path, name);
                title = string.IsNullOrWhiteSpace(name) ? fullPath : name;
                directoryPath = path;
            }

            var isFolder = (flags & EverythingIpcFolderFlag) != 0;
            var isExeOrBat = !isFolder && IsExecutableOrBatch(fullPath);

            results.Add(new SearchResultItem(
                Id: $"ev:{fullPath}",
                Title: title,
                Subtitle: directoryPath,
                Kind: isFolder ? SearchResultKind.Folder : SearchResultKind.File,
                ActionType: isFolder ? ActionType.OpenFolder : ActionType.LaunchApp,
                Target: fullPath,
                Arguments: string.Empty,
                WorkingDirectory: isFolder ? string.Empty : directoryPath,
                IconPath: null,
                VectorIconKey: null,
                Score: 0.0,
                CanPinToWheel: true,
                CanRunAsAdmin: isExeOrBat,
                CanOpenLocation: true));
        }

        return results;
    }

    private static bool TryReadLengthPrefixedUtf16(ReadOnlySpan<byte> buffer, ref int cursor, out string text)
    {
        text = string.Empty;
        if ((long)cursor + 4L > buffer.Length)
        {
            return false;
        }

        var charLen = BinaryPrimitives.ReadUInt32LittleEndian(buffer.Slice(cursor, 4));
        cursor += 4;

        var totalBytesWithNull = ((long)charLen + 1L) * 2L;
        if (charLen > int.MaxValue / 2 || (long)cursor + totalBytesWithNull > buffer.Length)
        {
            return false;
        }

        var byteLen = (int)charLen * 2;
        text = byteLen == 0 ? string.Empty : Encoding.Unicode.GetString(buffer.Slice(cursor, byteLen));
        cursor += (int)totalBytesWithNull;
        return true;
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
