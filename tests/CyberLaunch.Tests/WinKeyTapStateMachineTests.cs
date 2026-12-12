using CyberLaunch.Core.Input;

namespace CyberLaunch.Tests;

public sealed class WinKeyTapStateMachineTests
{
    private const int VkE = 0x45;
    private const int VkD = 0x44;
    private const int VkL = 0x4C;
    private const int VkS = 0x53;
    private const int VkLShift = 0xA0;

    [Fact]
    public void CleanSingleTap_ReturnsSuppressStartAndToggleOverlay_AndResets()
    {
        var sm = new WinKeyTapStateMachine();

        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 100));
        Assert.True(sm.IsWinKeyDown);
        Assert.False(sm.ChordUsed);

        Assert.Equal(WinKeyAction.SuppressStartAndToggleOverlay, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 150));
        Assert.False(sm.IsWinKeyDown);
        Assert.False(sm.ChordUsed);

        // Subsequent stray LWin up does not re-trigger
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 200));
    }

    [Theory]
    [InlineData(VkE)]
    [InlineData(VkD)]
    public void SystemChord_WinPlusKey_PassesThrough(int chordKey)
    {
        var sm = new WinKeyTapStateMachine();

        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 100));
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(chordKey, false, 120));
        Assert.True(sm.ChordUsed);
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyUp(chordKey, false, 140));
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 160));
        Assert.False(sm.IsWinKeyDown);
    }

    [Fact]
    public void MultiKeyChord_WinShiftS_PassesThrough()
    {
        var sm = new WinKeyTapStateMachine();

        sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 100);
        sm.OnKeyDown(VkLShift, false, 110);
        sm.OnKeyDown(VkS, false, 120);
        sm.OnKeyUp(VkS, false, 140);
        sm.OnKeyUp(VkLShift, false, 150);

        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 170));
    }

    [Fact]
    public void MouseButtonDownWhileWinHeld_CancelsTap()
    {
        var sm = new WinKeyTapStateMachine();

        sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 100);
        sm.OnMouseButtonDown();
        Assert.True(sm.ChordUsed);

        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 180));
    }

    [Fact]
    public void InjectedEvents_AreCompletelyIgnored()
    {
        var sm = new WinKeyTapStateMachine();

        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, isInjected: true, 100));
        Assert.False(sm.IsWinKeyDown);

        sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, isInjected: false, 200);
        // Injected key does not cancel real tap
        sm.OnKeyDown(VkE, isInjected: true, 210);
        Assert.False(sm.ChordUsed);

        // Injected key up does not consume real tap
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, isInjected: true, 220));
        Assert.True(sm.IsWinKeyDown);

        Assert.Equal(WinKeyAction.SuppressStartAndToggleOverlay, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, isInjected: false, 250));
    }

    [Fact]
    public void LWinAutoRepeat_DoesNotCancelTap()
    {
        var sm = new WinKeyTapStateMachine();

        sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 100);
        sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 400);
        sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 450);

        Assert.True(sm.IsWinKeyDown);
        Assert.False(sm.ChordUsed);
        Assert.Equal(WinKeyAction.SuppressStartAndToggleOverlay, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 500));
    }

    [Fact]
    public void StaleStateAfterWinL_RecoversCleanlyWhenTimestampGapExceeds1500Ms()
    {
        var sm = new WinKeyTapStateMachine();

        // Simulate Win+L where lock screen swallows LWin up
        sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 1000);
        sm.OnKeyDown(VkL, false, 1050);
        Assert.True(sm.IsWinKeyDown);
        Assert.True(sm.ChordUsed);

        // 10 seconds later after unlocking, user taps LWin cleanly
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 11000));
        Assert.True(sm.IsWinKeyDown);
        Assert.False(sm.ChordUsed);
        Assert.Equal(WinKeyAction.SuppressStartAndToggleOverlay, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 11060));

        // Stale LWin up alone (> 1500ms after LWin down) resets and passes through
        sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 12000);
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 14000));
        Assert.False(sm.IsWinKeyDown);
    }

    [Fact]
    public void SwitchBounceWithinDebounceWindow_SuppressesStartWithoutDoubleToggle()
    {
        var sm = new WinKeyTapStateMachine();

        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 1000));
        Assert.Equal(WinKeyAction.SuppressStartAndToggleOverlay, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 1040));

        // Bounced tap 50ms later (< TapDebounceMs) suppresses Start Menu but does not re-toggle overlay.
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 1070));
        Assert.Equal(WinKeyAction.SuppressStartOnly, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 1090));

        // Tap after debounce window (>= TapDebounceMs) toggles normally again.
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 1200));
        Assert.Equal(WinKeyAction.SuppressStartAndToggleOverlay, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 1220));
    }

    [Fact]
    public void PreHeldModifierOrMouseButton_PassesThrough()
    {
        var sm = new WinKeyTapStateMachine();

        // Modifier already held before LWin went down -> treat as chord.
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 2000, otherModifiersDown: true));
        Assert.True(sm.ChordUsed);
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 2040));

        // Mouse button held when LWin is released -> treat as chord.
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 2500));
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 2540, mouseButtonDown: true));
    }
}
