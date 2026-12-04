namespace CyberLaunch.Core.Config;

public enum MouseSideButton
{
    None,
    XButton1,
    XButton2
}

public enum SelectionMode
{
    HoverClick,
    FlickRelease,
    HoverDwell
}

public enum MonitorMode
{
    CursorMonitor,
    PinnedMonitor,
    AllMonitors
}

public enum OverlayPlacement
{
    AtCursor,
    CenteredOnMonitor
}

public enum LayoutMode
{
    RadialWheel,
    EdgeArc,
    EdgeBar
}

public enum ItemShape
{
    Sector,
    Circle,
    RoundedSquare,
    Hexagon,
    Pill
}

public enum EdgeSide
{
    Bottom,
    Left,
    Right,
    Top
}

public enum EdgeAlignment
{
    Center,
    Start,
    End,
    FollowCursor
}

public enum LabelMode
{
    IconAndLabel,
    IconOnly,
    HoverOnly
}

public enum ActionType
{
    LaunchApp,
    OpenFolder,
    OpenUrl,
    Submenu,
    SystemCommand,
    Empty,
    SendShortcut
}

public enum SystemCommandKind
{
    Lock,
    Sleep,
    TaskManager,
    OpenWindowsSettings,
    RunDialog,
    RestartExplorer
}
