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

    public bool IsWinKeyDown { get; private set; }
    public bool ChordUsed { get; private set; }

    public WinKeyAction OnKeyDown(int vkCode, bool isInjected, long timestampMs)
    {
        if (isInjected)
        {
            return WinKeyAction.PassThrough;
        }

        if (vkCode == VkLWin)
        {
            if (!IsWinKeyDown)
            {
                IsWinKeyDown = true;
                ChordUsed = false;
            }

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

        if (vkCode != VkLWin)
        {
            return WinKeyAction.PassThrough;
        }

        var shouldToggle = IsWinKeyDown && !ChordUsed;
        IsWinKeyDown = false;
        ChordUsed = false;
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
    }
}
