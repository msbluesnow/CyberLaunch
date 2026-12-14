using CyberLaunch.Core.Config;
using CyberLaunch.Core.Navigation;

namespace CyberLaunch.Tests;

public sealed class MenuSessionTests
{
    private static MenuNode CreateSampleMenu() => new()
    {
        Title = "Main",
        Slices =
        [
            new SliceItem { Id = "browser", Label = "Browser", ActionType = ActionType.LaunchApp, Target = "msedge.exe" },
            new SliceItem
            {
                Id = "sys",
                Label = "Система",
                ActionType = ActionType.Submenu,
                Children =
                [
                    new SliceItem { Id = "lock", Label = "Lock", ActionType = ActionType.SystemCommand, Target = "Lock" },
                    new SliceItem
                    {
                        Id = "power",
                        Label = "Power",
                        ActionType = ActionType.Submenu,
                        Children =
                        [
                            new SliceItem { Id = "sleep", Label = "Sleep", ActionType = ActionType.SystemCommand, Target = "Sleep" }
                        ]
                    },
                    DefaultConfigFactory.CreateEmptySlot("sys-empty")
                ]
            },
            DefaultConfigFactory.CreateEmptySlot("root-empty")
        ]
    };

    [Fact]
    public void SubmenuNavigation_UpdatesBreadcrumbsDepthAndGoBack()
    {
        var session = new MenuSession();
        var root = CreateSampleMenu();
        session.ResetToRoot(root);

        Assert.Equal(0, session.Depth);
        Assert.False(session.CanGoBack);
        Assert.Equal("Main", session.BreadcrumbText);
        Assert.Empty(session.GetCurrentMenuPath());

        var firstLevel = session.SelectIndex(1);
        Assert.Equal(SelectionOutcome.NavigatedIntoSubmenu, firstLevel.Outcome);
        Assert.Equal(1, session.Depth);
        Assert.True(session.CanGoBack);
        Assert.Equal("Main › Система", session.BreadcrumbText);
        Assert.Equal([1], session.GetCurrentMenuPath());

        var secondLevel = session.SelectIndex(1);
        Assert.Equal(SelectionOutcome.NavigatedIntoSubmenu, secondLevel.Outcome);
        Assert.Equal(2, session.Depth);
        Assert.Equal("Main › Система › Power", session.BreadcrumbText);
        Assert.Equal([1, 1], session.GetCurrentMenuPath());

        Assert.True(session.GoBack());
        Assert.Equal(1, session.Depth);
        Assert.Equal([1], session.GetCurrentMenuPath());

        Assert.True(session.GoBack());
        Assert.Equal(0, session.Depth);
        Assert.False(session.CanGoBack);
        Assert.False(session.GoBack());
    }

    [Fact]
    public void SelectDigit_SupportsOneThroughNineAndHandlesEmptyAndBounds()
    {
        var session = new MenuSession();
        session.ResetToRoot(CreateSampleMenu());

        var digit1 = session.SelectDigit(1);
        Assert.Equal(SelectionOutcome.ExecuteAction, digit1.Outcome);
        Assert.Equal(0, digit1.SlotIndex);
        Assert.Equal("Browser", digit1.Item?.Label);

        var digit3 = session.SelectDigit(3);
        Assert.Equal(SelectionOutcome.EditEmptySlot, digit3.Outcome);
        Assert.Equal(2, digit3.SlotIndex);
        Assert.Empty(digit3.MenuPath);

        Assert.Equal(SelectionOutcome.None, session.SelectDigit(0).Outcome);
        Assert.Equal(SelectionOutcome.None, session.SelectDigit(10).Outcome);
        Assert.Equal(SelectionOutcome.None, session.SelectDigit(9).Outcome);
    }

    [Fact]
    public void NavigateByPath_RestoresDeepSubmenu_AndResetsOnInvalidPath()
    {
        var session = new MenuSession();
        var root = CreateSampleMenu();

        Assert.True(session.NavigateByPath(root, [1, 1]));
        Assert.Equal(2, session.Depth);
        Assert.Equal("Power", session.CurrentNode.Title);

        var emptyInSub = new MenuSession();
        emptyInSub.NavigateByPath(root, [1]);
        var emptyResult = emptyInSub.SelectIndex(2);
        Assert.Equal(SelectionOutcome.EditEmptySlot, emptyResult.Outcome);
        Assert.Equal([1], emptyResult.MenuPath);

        // Invalid path (slot 0 is not a submenu) resets safely to root
        Assert.False(session.NavigateByPath(root, [1, 0]));
        Assert.Equal(0, session.Depth);
        Assert.Equal("Main", session.CurrentNode.Title);
    }

    [Fact]
    public void ParentNode_GetNodeAtDepth_AndNavigateToDepth_WorkAcrossNestedMenus()
    {
        var session = new MenuSession();
        var root = CreateSampleMenu();
        session.ResetToRoot(root);

        Assert.Same(root, session.RootNode);
        Assert.Null(session.ParentNode);
        Assert.Same(root, session.GetNodeAtDepth(0));
        Assert.Null(session.GetNodeAtDepth(-1));
        Assert.Null(session.GetNodeAtDepth(1));
        Assert.False(session.NavigateToDepth(0));
        Assert.False(session.NavigateToDepth(1));

        session.SelectIndex(1); // Система
        Assert.Equal(1, session.Depth);
        Assert.Same(root, session.ParentNode);
        Assert.Equal("Система", session.GetNodeAtDepth(1)?.Title);

        session.SelectIndex(1); // Power
        Assert.Equal(2, session.Depth);
        Assert.Equal("Система", session.ParentNode?.Title);
        Assert.Same(root, session.GetNodeAtDepth(0));
        Assert.Equal("Система", session.GetNodeAtDepth(1)?.Title);
        Assert.Equal("Power", session.GetNodeAtDepth(2)?.Title);

        Assert.False(session.NavigateToDepth(2));
        Assert.False(session.NavigateToDepth(-1));

        Assert.True(session.NavigateToDepth(0));
        Assert.Equal(0, session.Depth);
        Assert.Same(root, session.CurrentNode);
        Assert.Null(session.ParentNode);
    }
}
