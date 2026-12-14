using CyberLaunch.Core.Config;

namespace CyberLaunch.Core.Navigation;

public enum SelectionOutcome
{
    None,
    ExecuteAction,
    NavigatedIntoSubmenu,
    EditEmptySlot
}

public sealed record SelectionResult(
    SelectionOutcome Outcome,
    SliceItem? Item,
    int SlotIndex,
    IReadOnlyList<int> MenuPath);

public sealed class MenuSession
{
    private readonly Stack<(MenuNode Node, int ParentSlotIndex)> _stack = new();
    private MenuNode _root = new();

    public MenuNode RootNode => _root;
    public MenuNode CurrentNode => _stack.Count > 0 ? _stack.Peek().Node : _root;
    public MenuNode? ParentNode => CanGoBack ? GetNodeAtDepth(Depth - 1) : null;
    public IReadOnlyList<SliceItem> CurrentSlices => CurrentNode.Slices;
    public int Depth => _stack.Count;
    public bool CanGoBack => _stack.Count > 0;

    public IReadOnlyList<string> Breadcrumbs
    {
        get
        {
            var list = new List<string> { _root.Title };
            foreach (var entry in _stack.Reverse())
            {
                list.Add(entry.Node.Title);
            }

            return list;
        }
    }

    public string BreadcrumbText => string.Join(" › ", Breadcrumbs);

    public void ResetToRoot(MenuNode root)
    {
        _root = root ?? new MenuNode();
        _stack.Clear();
    }

    public SelectionResult SelectIndex(int index)
    {
        var slices = CurrentSlices;
        if (index < 0 || index >= slices.Count)
        {
            return new SelectionResult(SelectionOutcome.None, null, index, GetCurrentMenuPath());
        }

        var item = slices[index];
        var currentPath = GetCurrentMenuPath();

        if (item.ActionType == ActionType.Empty)
        {
            return new SelectionResult(SelectionOutcome.EditEmptySlot, item, index, currentPath);
        }

        if (item.ActionType == ActionType.Submenu)
        {
            item.Children ??= [];
            var childNode = new MenuNode
            {
                Title = string.IsNullOrWhiteSpace(item.Label) ? "Подменю" : item.Label,
                Slices = item.Children
            };
            _stack.Push((childNode, index));
            return new SelectionResult(SelectionOutcome.NavigatedIntoSubmenu, item, index, GetCurrentMenuPath());
        }

        return new SelectionResult(SelectionOutcome.ExecuteAction, item, index, currentPath);
    }

    public SelectionResult SelectDigit(int digit)
    {
        if (digit < 1 || digit > 9)
        {
            return new SelectionResult(SelectionOutcome.None, null, -1, GetCurrentMenuPath());
        }

        return SelectIndex(digit - 1);
    }

    public bool GoBack()
    {
        if (_stack.Count == 0)
        {
            return false;
        }

        _stack.Pop();
        return true;
    }

    public MenuNode? GetNodeAtDepth(int depth)
    {
        if (depth == 0)
        {
            return _root;
        }

        if (depth < 0 || depth > _stack.Count)
        {
            return null;
        }

        return _stack.Reverse().ElementAt(depth - 1).Node;
    }

    public bool NavigateToDepth(int depth)
    {
        if (depth < 0 || depth >= Depth)
        {
            return false;
        }

        while (_stack.Count > depth)
        {
            _stack.Pop();
        }

        return true;
    }

    public IReadOnlyList<int> GetCurrentMenuPath() =>
        _stack.Reverse().Select(entry => entry.ParentSlotIndex).ToArray();

    public bool NavigateByPath(MenuNode root, IReadOnlyList<int>? path)
    {
        ResetToRoot(root);
        if (path is null || path.Count == 0)
        {
            return true;
        }

        foreach (var slotIndex in path)
        {
            if (slotIndex < 0 || slotIndex >= CurrentSlices.Count)
            {
                ResetToRoot(root);
                return false;
            }

            var item = CurrentSlices[slotIndex];
            if (item.ActionType != ActionType.Submenu)
            {
                ResetToRoot(root);
                return false;
            }

            SelectIndex(slotIndex);
        }

        return true;
    }
}
