namespace CyberLaunch.Core.Input;

public enum WinKeyAction
{
    PassThrough,
    SuppressStartAndToggleOverlay
}

public sealed class WinKeyTapStateMachine
{
    public const int VkLWin = 0x5B;
    public const int VkRWin = 0x5C;
    public const long StaleStateTimeoutMs = 1500;

    private long _lastLWinTimestampMs;

    public bool IsWinKeyDown { get; private set; }
    public bool ChordUsed { get; private set; }

    public WinKeyAction OnKeyDown(int vkCode, bool isInjected, long timestampMs)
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
                ChordUsed = false;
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

    public WinKeyAction OnKeyUp(int vkCode, bool isInjected, long timestampMs)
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

        var shouldToggle = IsWinKeyDown && !ChordUsed;
        Reset();
        return shouldToggle ? WinKeyAction.SuppressStartAndToggleOverlay : WinKeyAction.PassThrough;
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
