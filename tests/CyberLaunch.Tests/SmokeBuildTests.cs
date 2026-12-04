using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Input;
using CyberLaunch.Core.Navigation;

namespace CyberLaunch.Tests;

public sealed class SmokeBuildTests
{
    [Fact]
    public void DefaultConfig_HasEightHybridSlots()
    {
        var config = DefaultConfigFactory.CreateDefault();
        Assert.Equal(3, config.SchemaVersion);
        Assert.Equal(8, config.RootMenu.Slices.Count);
        Assert.Equal(4, config.RootMenu.Slices.Count(s => s.ActionType == ActionType.Empty));
        Assert.Equal(0.0, config.Theme.BackdropDimOpacity);

        var engine = new ParametricLayoutEngine();
        var layout = engine.ComputeLayout(config.RootMenu.Slices, config.Layout);
        Assert.Equal(8, layout.Slices.Count);

        var session = new MenuSession();
        session.ResetToRoot(config.RootMenu);
        Assert.Equal("Main", session.BreadcrumbText);

        var sm = new WinKeyTapStateMachine();
        Assert.Equal(WinKeyAction.PassThrough, sm.OnKeyDown(WinKeyTapStateMachine.VkLWin, false, 1));
        Assert.Equal(WinKeyAction.SuppressStartAndToggleOverlay, sm.OnKeyUp(WinKeyTapStateMachine.VkLWin, false, 2));
    }
}
