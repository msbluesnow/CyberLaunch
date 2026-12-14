using CyberLaunch.Core.Config;
using CyberLaunch.Core.Navigation;

namespace CyberLaunch.Tests;

public sealed class MenuTreeOperationsTests
{
    private static SliceItem App(string id, string label) => new()
    {
        Id = id,
        Label = label,
        ActionType = ActionType.LaunchApp,
        Target = $"{id}.exe"
    };

    private static SliceItem Sub(string id, string label, params SliceItem[] children) => new()
    {
        Id = id,
        Label = label,
        ActionType = ActionType.Submenu,
        Children = [.. children]
    };

    private static SliceItem CreateEmpty() => DefaultConfigFactory.CreateEmptySlot();

    [Fact]
    public void MoveSliceIntoSubmenu_FillsFirstEmptySlotAndRemovesSourceWhenAboveMinimum()
    {
        var slices = new List<SliceItem>
        {
            App("studio", "Android Studio"),
            App("edge", "Browser"),
            Sub("sys", "Система",
                App("lock", "Lock"),
                CreateEmpty(),
                App("cmd", "Terminal")),
            App("code", "VS Code")
        };

        var result = MenuTreeOperations.MoveSliceIntoSubmenu(slices, sourceIndex: 0, targetSubmenuIndex: 2, CreateEmpty);

        Assert.Equal(MenuMoveOutcome.Moved, result.Outcome);
        Assert.True(result.SourceSlotRemoved);
        Assert.Equal(1, result.TargetSlotIndex);
        Assert.Equal(1, result.RemainingSelectedIndex); // targetSubmenuIndex 2 shifted down to 1

        Assert.Equal(3, slices.Count);
        var sys = slices[1];
        Assert.Equal("Система", sys.Label);
        Assert.Equal(3, sys.Children!.Count);
        Assert.Equal("Android Studio", sys.Children[1].Label);
    }

    [Fact]
    public void MoveSliceIntoSubmenu_AppendsWhenNoEmptySlotsAndSourceIndexAfterTargetPreservesIndex()
    {
        var slices = new List<SliceItem>
        {
            App("edge", "Browser"),
            Sub("sys", "Система",
                App("lock", "Lock"),
                App("sleep", "Sleep"),
                App("task", "Task Manager")),
            App("code", "VS Code"),
            App("studio", "Android Studio")
        };

        var result = MenuTreeOperations.MoveSliceIntoSubmenu(slices, sourceIndex: 3, targetSubmenuIndex: 1, CreateEmpty);

        Assert.Equal(MenuMoveOutcome.Moved, result.Outcome);
        Assert.True(result.SourceSlotRemoved);
        Assert.Equal(3, result.TargetSlotIndex);
        Assert.Equal(1, result.RemainingSelectedIndex);

        var sys = slices[1];
        Assert.Equal(4, sys.Children!.Count);
        Assert.Equal("Android Studio", sys.Children[3].Label);
        Assert.Equal(3, slices.Count);
    }

    [Fact]
    public void MoveSliceIntoSubmenu_ReplacesSourceWithEmptyWhenAtMinSlices()
    {
        var slices = new List<SliceItem>
        {
            App("studio", "Android Studio"),
            Sub("sys", "Система",
                App("lock", "Lock"),
                CreateEmpty(),
                CreateEmpty()),
            App("edge", "Browser")
        };

        var result = MenuTreeOperations.MoveSliceIntoSubmenu(slices, sourceIndex: 0, targetSubmenuIndex: 1, CreateEmpty);

        Assert.Equal(MenuMoveOutcome.Moved, result.Outcome);
        Assert.False(result.SourceSlotRemoved);
        Assert.Equal(1, result.RemainingSelectedIndex);
        Assert.Equal(3, slices.Count);
        Assert.Equal(ActionType.Empty, slices[0].ActionType);
        Assert.Equal("Android Studio", slices[1].Children![1].Label);
    }

    [Fact]
    public void MoveSliceIntoSubmenu_RejectsFullSubmenuWithoutMutating()
    {
        var fullChildren = Enumerable.Range(1, ConfigValidator.MaxSlices)
            .Select(i => App($"c{i}", $"Child {i}"))
            .ToArray();
        var sys = Sub("sys", "Система", fullChildren);
        var studio = App("studio", "Android Studio");
        var slices = new List<SliceItem> { studio, sys, App("edge", "Browser"), App("code", "VS Code") };

        var result = MenuTreeOperations.MoveSliceIntoSubmenu(slices, sourceIndex: 0, targetSubmenuIndex: 1, CreateEmpty);

        Assert.Equal(MenuMoveOutcome.TargetFull, result.Outcome);
        Assert.Equal(4, slices.Count);
        Assert.Same(studio, slices[0]);
        Assert.Equal(ConfigValidator.MaxSlices, sys.Children!.Count);
    }

    [Fact]
    public void MoveSliceIntoSubmenu_NestsSubmenuWithChildrenAndRejectsCycles()
    {
        var nestedTools = Sub("tools", "Инструменты",
            App("git", "Git"),
            App("wt", "Terminal"),
            CreateEmpty());
        var sys = Sub("sys", "Система",
            App("lock", "Lock"),
            CreateEmpty(),
            CreateEmpty());
        var slices = new List<SliceItem> { nestedTools, sys, App("edge", "Browser"), App("code", "VS Code") };

        var moveSubResult = MenuTreeOperations.MoveSliceIntoSubmenu(slices, sourceIndex: 0, targetSubmenuIndex: 1, CreateEmpty);
        Assert.Equal(MenuMoveOutcome.Moved, moveSubResult.Outcome);
        Assert.Same(nestedTools, sys.Children![1]);
        Assert.Equal("Git", sys.Children[1].Children![0].Label);

        // Self-drop or circular reference must be rejected cleanly
        var selfDrop = MenuTreeOperations.MoveSliceIntoSubmenu(slices, sourceIndex: 0, targetSubmenuIndex: 0, CreateEmpty);
        Assert.Equal(MenuMoveOutcome.InvalidArguments, selfDrop.Outcome);

        var parentContainsTarget = Sub("outer", "Outer", sys);
        var cycleSlices = new List<SliceItem> { parentContainsTarget, sys, App("a", "A") };
        var cycleResult = MenuTreeOperations.MoveSliceIntoSubmenu(cycleSlices, sourceIndex: 0, targetSubmenuIndex: 1, CreateEmpty);
        Assert.Equal(MenuMoveOutcome.CircularReference, cycleResult.Outcome);
    }

    [Fact]
    public void MoveSliceIntoSubmenu_RejectsEmptySourceNonSubmenuTargetAndBadBounds()
    {
        var slices = new List<SliceItem>
        {
            CreateEmpty(),
            App("edge", "Browser"),
            Sub("sys", "Система")
        };

        Assert.Equal(MenuMoveOutcome.EmptySourceNotAllowed,
            MenuTreeOperations.MoveSliceIntoSubmenu(slices, 0, 2, CreateEmpty).Outcome);
        Assert.Equal(MenuMoveOutcome.TargetNotSubmenu,
            MenuTreeOperations.MoveSliceIntoSubmenu(slices, 1, 0, CreateEmpty).Outcome);
        Assert.Equal(MenuMoveOutcome.InvalidArguments,
            MenuTreeOperations.MoveSliceIntoSubmenu(slices, -1, 2, CreateEmpty).Outcome);
        Assert.Equal(MenuMoveOutcome.InvalidArguments,
            MenuTreeOperations.MoveSliceIntoSubmenu(slices, 1, 99, CreateEmpty).Outcome);
    }

    [Fact]
    public void MoveSliceToParent_AndMoveSliceToAncestor_MoveOutAndPreserveRoundTripSymmetry()
    {
        var root = new MenuNode
        {
            Title = "Main",
            Slices =
            [
                App("studio", "Android Studio"),
                App("a2", "A2"),
                App("a3", "A3"),
                App("a4", "A4"),
                App("a5", "A5"),
                Sub("sys", "Система",
                    App("s1", "S1"),
                    App("s2", "S2"),
                    App("s3", "S3"),
                    App("s4", "S4"),
                    App("s5", "S5"))
            ]
        };

        var session = new MenuSession();
        session.ResetToRoot(root);

        // Cannot move to parent from root
        Assert.Equal(MenuMoveOutcome.InvalidArguments,
            MenuTreeOperations.MoveSliceToParent(session, 0, CreateEmpty).Outcome);

        // 1. Main (6 non-empty) -> move Android Studio into Система (5 non-empty)
        var intoResult = MenuTreeOperations.MoveSliceIntoSubmenu(root.Slices, 0, 5, CreateEmpty);
        Assert.Equal(MenuMoveOutcome.Moved, intoResult.Outcome);
        Assert.Equal(5, root.Slices.Count);
        Assert.Equal(6, root.Slices[4].Children!.Count);

        // 2. Enter Система and move Android Studio back to parent (Main)
        var entered = session.SelectIndex(4);
        Assert.Equal(SelectionOutcome.NavigatedIntoSubmenu, entered.Outcome);

        var backResult = MenuTreeOperations.MoveSliceToParent(session, 5, CreateEmpty);
        Assert.Equal(MenuMoveOutcome.Moved, backResult.Outcome);
        Assert.True(backResult.SourceSlotRemoved);
        Assert.Equal(5, root.Slices[4].Children!.Count);
        Assert.Equal(6, root.Slices.Count);
        Assert.Equal("Android Studio", root.Slices[5].Label);
        Assert.All(root.Slices, s => Assert.NotEqual(ActionType.Empty, s.ActionType));
    }

    [Fact]
    public void MoveSliceToAncestor_MovesFromDepth2ToRoot_AndGuardsFullAncestor()
    {
        var deepItem = App("deep", "Deep App");
        var powerSub = Sub("power", "Power",
            deepItem,
            App("sleep", "Sleep"),
            App("lock", "Lock"));
        var sysSub = Sub("sys", "Система",
            powerSub,
            App("cmd", "Cmd"),
            App("cfg", "Cfg"));
        var root = new MenuNode
        {
            Title = "Main",
            Slices = [sysSub, CreateEmpty(), App("browser", "Browser")]
        };

        var session = new MenuSession();
        session.ResetToRoot(root);
        session.SelectIndex(0); // Система
        session.SelectIndex(0); // Power
        Assert.Equal(2, session.Depth);

        // Move deepItem directly from depth 2 to root (depth 0), filling root's empty slot
        var result = MenuTreeOperations.MoveSliceToAncestor(session, sourceIndex: 0, targetDepth: 0, CreateEmpty);

        Assert.Equal(MenuMoveOutcome.Moved, result.Outcome);
        Assert.False(result.SourceSlotRemoved); // Power had 3 slices -> replaced with Empty
        Assert.Equal(ActionType.Empty, powerSub.Children![0].ActionType);
        Assert.Equal(3, root.Slices.Count);
        Assert.Same(deepItem, root.Slices[1]);

        // Reject moving empty slot
        Assert.Equal(MenuMoveOutcome.EmptySourceNotAllowed,
            MenuTreeOperations.MoveSliceToParent(session, 0, CreateEmpty).Outcome);

        // Reject when target ancestor is full (12 non-empty)
        var fullRoot = new MenuNode
        {
            Title = "Main",
            Slices =
            [
                Sub("sys", "Система", App("inside", "Inside"), App("two", "Two"), App("three", "Three")),
                .. Enumerable.Range(2, ConfigValidator.MaxSlices - 1).Select(i => App($"r{i}", $"R{i}"))
            ]
        };
        var fullSession = new MenuSession();
        fullSession.ResetToRoot(fullRoot);
        fullSession.SelectIndex(0);

        var fullResult = MenuTreeOperations.MoveSliceToParent(fullSession, 0, CreateEmpty);
        Assert.Equal(MenuMoveOutcome.TargetFull, fullResult.Outcome);
        Assert.Equal(3, fullRoot.Slices[0].Children!.Count);
        Assert.Equal(ConfigValidator.MaxSlices, fullRoot.Slices.Count);
    }

    [Fact]
    public void ReorderSlice_ReordersValidIndicesAndRejectsInvalid()
    {
        var slices = new List<SliceItem> { App("a", "A"), App("b", "B"), App("c", "C") };

        Assert.True(MenuTreeOperations.ReorderSlice(slices, 0, 2));
        Assert.Equal(["B", "C", "A"], slices.Select(s => s.Label).ToArray());

        Assert.False(MenuTreeOperations.ReorderSlice(slices, 1, 1));
        Assert.False(MenuTreeOperations.ReorderSlice(slices, -1, 1));
        Assert.False(MenuTreeOperations.ReorderSlice(slices, 0, 5));
    }
}
