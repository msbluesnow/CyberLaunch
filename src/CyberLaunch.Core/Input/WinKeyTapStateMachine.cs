namespace CyberLaunch.Core.Input;

public enum WinKeyAction
{
    PassThrough,
    SuppressStartAndToggleOverlay,
    SuppressStartOnly
}

public sealed class WinKeyTapStateMachine
{
    public const int VkLWin = 0x5B;
    public const int VkRWin = 0x5C;
    public const long StaleStateTimeoutMs = 1500;
    public const long TapDebounceMs = 140;

    private long _lastLWinTimestampMs;
    private long _lastToggleTimestampMs = long.MinValue / 2;

    public bool IsWinKeyDown { get; private set; }
    public bool ChordUsed { get; private set; }

    public WinKeyAction OnKeyDown(int vkCode, bool isInjected, long timestampMs, bool otherModifiersDown = false)
    {
        if (isInjected)
        {
            return WinKeyAction.PassThrough;
        }

        if (IsStale(timestampMs))
        {
            Reset();
        }

        if (vkCode == VkLWin)
        {
            if (!IsWinKeyDown)
            {
                IsWinKeyDown = true;
                ChordUsed = otherModifiersDown;
            }
            else if (otherModifiersDown)
            {
                ChordUsed = true;
            }

            _lastLWinTimestampMs = timestampMs;
            return WinKeyAction.PassThrough;
        }

        if (IsWinKeyDown)
        {
            ChordUsed = true;
        }

        return WinKeyAction.PassThrough;
    }

    public WinKeyAction OnKeyUp(int vkCode, bool isInjected, long timestampMs, bool mouseButtonDown = false)
    {
        if (isInjected)
        {
            return WinKeyAction.PassThrough;
        }

        if (IsStale(timestampMs))
        {
            Reset();
            return WinKeyAction.PassThrough;
        }

        if (vkCode != VkLWin)
        {
            return WinKeyAction.PassThrough;
        }

        var shouldSuppress = IsWinKeyDown && !ChordUsed && !mouseButtonDown;
        Reset();
        if (!shouldSuppress)
        {
            return WinKeyAction.PassThrough;
        }

        if (timestampMs >= _lastToggleTimestampMs && (timestampMs - _lastToggleTimestampMs) < TapDebounceMs)
        {
            return WinKeyAction.SuppressStartOnly;
        }

        _lastToggleTimestampMs = timestampMs;
        return WinKeyAction.SuppressStartAndToggleOverlay;
    }

    public void OnMouseButtonDown()
    {
        if (IsWinKeyDown)
        {
            ChordUsed = true;
        }
    }

    public void Reset()
    {
        IsWinKeyDown = false;
        ChordUsed = false;
        _lastLWinTimestampMs = 0;
    }

    private bool IsStale(long timestampMs) =>
        IsWinKeyDown && (timestampMs < _lastLWinTimestampMs || (timestampMs - _lastLWinTimestampMs) > StaleStateTimeoutMs);
}
