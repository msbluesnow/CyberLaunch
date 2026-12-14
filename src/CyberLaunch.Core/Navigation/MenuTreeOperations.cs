using CyberLaunch.Core.Config;

namespace CyberLaunch.Core.Navigation;

public enum MenuMoveOutcome
{
    Moved,
    InvalidArguments,
    EmptySourceNotAllowed,
    TargetNotSubmenu,
    TargetFull,
    CircularReference
}

public sealed record MenuMoveResult(
    MenuMoveOutcome Outcome,
    SliceItem? MovedItem,
    int TargetSlotIndex,
    bool SourceSlotRemoved,
    int RemainingSelectedIndex);

/// <summary>
/// Pure hierarchy move and reorder operations for <see cref="MenuNode"/> and <see cref="MenuSession"/>.
/// </summary>
public static class MenuTreeOperations
{
    /// <summary>
    /// Moves a non-empty slice at <paramref name="sourceIndex"/> into a submenu slice at
    /// <paramref name="targetSubmenuIndex"/> on the same menu level.
    /// </summary>
    public static MenuMoveResult MoveSliceIntoSubmenu(
        List<SliceItem> currentSlices,
        int sourceIndex,
        int targetSubmenuIndex,
        Func<SliceItem> createEmptySlot,
        int minSlices = ConfigValidator.MinSlices,
        int maxSlices = ConfigValidator.MaxSlices)
    {
        ArgumentNullException.ThrowIfNull(currentSlices);
        ArgumentNullException.ThrowIfNull(createEmptySlot);

        if (sourceIndex < 0 || sourceIndex >= currentSlices.Count ||
            targetSubmenuIndex < 0 || targetSubmenuIndex >= currentSlices.Count ||
            sourceIndex == targetSubmenuIndex)
        {
            return new MenuMoveResult(MenuMoveOutcome.InvalidArguments, null, -1, false, sourceIndex);
        }

        var source = currentSlices[sourceIndex];
        if (source.ActionType == ActionType.Empty)
        {
            return new MenuMoveResult(MenuMoveOutcome.EmptySourceNotAllowed, null, -1, false, sourceIndex);
        }

        var target = currentSlices[targetSubmenuIndex];
        if (target.ActionType != ActionType.Submenu)
        {
            return new MenuMoveResult(MenuMoveOutcome.TargetNotSubmenu, null, -1, false, sourceIndex);
        }

        if (ContainsSliceReference(source, target))
        {
            return new MenuMoveResult(MenuMoveOutcome.CircularReference, null, -1, false, sourceIndex);
        }

        target.Children ??= [];
        var targetSlotIndex = target.Children.FindIndex(s => s.ActionType == ActionType.Empty);
        if (targetSlotIndex < 0 && target.Children.Count >= maxSlices)
        {
            return new MenuMoveResult(MenuMoveOutcome.TargetFull, source, -1, false, sourceIndex);
        }

        if (targetSlotIndex >= 0)
        {
            target.Children[targetSlotIndex] = source;
        }
        else
        {
            target.Children.Add(source);
            targetSlotIndex = target.Children.Count - 1;
        }

        while (target.Children.Count < minSlices)
        {
            target.Children.Add(createEmptySlot());
        }

        bool sourceRemoved;
        int remainingSelectedIndex;
        if (currentSlices.Count > minSlices)
        {
            currentSlices.RemoveAt(sourceIndex);
            sourceRemoved = true;
            remainingSelectedIndex = sourceIndex < targetSubmenuIndex ? targetSubmenuIndex - 1 : targetSubmenuIndex;
        }
        else
        {
            currentSlices[sourceIndex] = createEmptySlot();
            sourceRemoved = false;
            remainingSelectedIndex = targetSubmenuIndex;
        }

        return new MenuMoveResult(MenuMoveOutcome.Moved, source, targetSlotIndex, sourceRemoved, remainingSelectedIndex);
    }

    /// <summary>
    /// Moves a non-empty slice from the current menu level in <paramref name="session"/> up to an
    /// ancestor level at <paramref name="targetDepth"/>.
    /// </summary>
    public static MenuMoveResult MoveSliceToAncestor(
        MenuSession session,
        int sourceIndex,
        int targetDepth,
        Func<SliceItem> createEmptySlot,
        int minSlices = ConfigValidator.MinSlices,
        int maxSlices = ConfigValidator.MaxSlices)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(createEmptySlot);

        var currentSlices = session.CurrentNode.Slices;
        if (!session.CanGoBack ||
            targetDepth < 0 ||
            targetDepth >= session.Depth ||
            sourceIndex < 0 ||
            sourceIndex >= currentSlices.Count)
        {
            return new MenuMoveResult(MenuMoveOutcome.InvalidArguments, null, -1, false, sourceIndex);
        }

        var targetNode = session.GetNodeAtDepth(targetDepth);
        if (targetNode is null || ReferenceEquals(currentSlices, targetNode.Slices))
        {
            return new MenuMoveResult(MenuMoveOutcome.InvalidArguments, null, -1, false, sourceIndex);
        }

        var source = currentSlices[sourceIndex];
        if (source.ActionType == ActionType.Empty)
        {
            return new MenuMoveResult(MenuMoveOutcome.EmptySourceNotAllowed, null, -1, false, sourceIndex);
        }

        var targetSlotIndex = targetNode.Slices.FindIndex(s => s.ActionType == ActionType.Empty);
        if (targetSlotIndex < 0 && targetNode.Slices.Count >= maxSlices)
        {
            return new MenuMoveResult(MenuMoveOutcome.TargetFull, source, -1, false, sourceIndex);
        }

        if (targetSlotIndex >= 0)
        {
            targetNode.Slices[targetSlotIndex] = source;
        }
        else
        {
            targetNode.Slices.Add(source);
            targetSlotIndex = targetNode.Slices.Count - 1;
        }

        while (targetNode.Slices.Count < minSlices)
        {
            targetNode.Slices.Add(createEmptySlot());
        }

        bool sourceRemoved;
        int remainingSelectedIndex;
        if (currentSlices.Count > minSlices)
        {
            currentSlices.RemoveAt(sourceIndex);
            sourceRemoved = true;
            remainingSelectedIndex = Math.Clamp(sourceIndex, 0, currentSlices.Count - 1);
        }
        else
        {
            currentSlices[sourceIndex] = createEmptySlot();
            sourceRemoved = false;
            remainingSelectedIndex = sourceIndex;
        }

        return new MenuMoveResult(MenuMoveOutcome.Moved, source, targetSlotIndex, sourceRemoved, remainingSelectedIndex);
    }

    /// <summary>
    /// Moves a non-empty slice from the current submenu level up to its immediate parent menu.
    /// </summary>
    public static MenuMoveResult MoveSliceToParent(
        MenuSession session,
        int sourceIndex,
        Func<SliceItem> createEmptySlot,
        int minSlices = ConfigValidator.MinSlices,
        int maxSlices = ConfigValidator.MaxSlices)
    {
        ArgumentNullException.ThrowIfNull(session);
        return MoveSliceToAncestor(session, sourceIndex, session.Depth - 1, createEmptySlot, minSlices, maxSlices);
    }

    /// <summary>
    /// Reorders a slice within the same menu level.
    /// </summary>
    public static bool ReorderSlice(List<SliceItem> slices, int fromIndex, int toIndex)
    {
        ArgumentNullException.ThrowIfNull(slices);

        if (fromIndex < 0 || fromIndex >= slices.Count ||
            toIndex < 0 || toIndex >= slices.Count ||
            fromIndex == toIndex)
        {
            return false;
        }

        var moved = slices[fromIndex];
        slices.RemoveAt(fromIndex);
        slices.Insert(toIndex, moved);
        return true;
    }

    private static bool ContainsSliceReference(SliceItem candidateRoot, SliceItem target)
    {
        if (ReferenceEquals(candidateRoot, target))
        {
            return true;
        }

        if (candidateRoot.Children is null)
        {
            return false;
        }

        foreach (var child in candidateRoot.Children)
        {
            if (ContainsSliceReference(child, target))
            {
                return true;
            }
        }

        return false;
    }
}
