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
    CircularWheel = 0,
    AdaptivePolygon = 1,

    /// <summary>Legacy v1–v3 alias; normalized to CircularWheel.</summary>
    RadialWheel = 2,

    /// <summary>Legacy v1–v3 edge mode; normalized to CircularWheel.</summary>
    EdgeArc = 3,

    /// <summary>Legacy v1–v3 edge mode; normalized to CircularWheel.</summary>
    EdgeBar = 4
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
