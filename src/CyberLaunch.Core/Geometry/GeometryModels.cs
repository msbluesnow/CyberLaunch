using CyberLaunch.Core.Config;

namespace CyberLaunch.Core.Geometry;

public readonly record struct PointDip(double X, double Y);

public readonly record struct SizeDip(double Width, double Height);

public readonly record struct RectDip(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + (Width * 0.5);
    public double CenterY => Y + (Height * 0.5);

    public bool Contains(PointDip point) =>
        point.X >= X && point.X <= Right && point.Y >= Y && point.Y <= Bottom;
}

public readonly record struct PointPx(int X, int Y);

public readonly record struct RectPx(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
}

public enum HitRegionKind
{
    None,
    Slice,
    CenterHub,
    BackButton,
    SettingsButton,
    SearchButton
}

public enum PolygonPatternKind
{
    Circular,
    TriangleShields,
    SquareGrid2x2,
    PentagonShields,
    HexHoneycomb,
    SquareGrid3x3,
    RectGrid4x3,
    SquareGrid4x4,
    RegularPolygonTrapezoids
}

public readonly record struct HitTestResult(HitRegionKind Region, int SlotIndex)
{
    public static HitTestResult None { get; } = new(HitRegionKind.None, -1);
}

public sealed class SliceGeometry
{
    public required int Index { get; init; }
    public required ItemShape EffectiveShape { get; init; }
    public required PointDip Center { get; init; }
    public required RectDip Bounds { get; init; }
    public double StartAngleDeg { get; init; }
    public double EndAngleDeg { get; init; }
    public double MidAngleDeg { get; init; }
    public double InnerRadiusDip { get; init; }
    public double OuterRadiusDip { get; init; }
    public double WidthDip { get; init; }
    public double HeightDip { get; init; }
    public double CornerRadiusDip { get; init; }
    public IReadOnlyList<PointDip> PolygonVertices { get; init; } = [];
    public PointDip HoverOffsetVector { get; init; }
}

public sealed class HubGeometry
{
    public required bool IsCircular { get; init; }
    public required PointDip Center { get; init; }
    public required double RadiusDip { get; init; }
    public required RectDip Bounds { get; init; }
    public required RectDip BackButtonBounds { get; init; }
    public required RectDip SettingsButtonBounds { get; init; }
    public RectDip SearchButtonBounds { get; init; }
    public IReadOnlyList<PointDip> PolygonVertices { get; init; } = [];
    public double CornerRadiusDip { get; init; }
}

public sealed class LayoutGeometryResult
{
    private readonly Func<LayoutGeometryResult, PointDip, HitTestResult>? _hitTester;

    public LayoutGeometryResult(Func<LayoutGeometryResult, PointDip, HitTestResult>? hitTester = null)
    {
        _hitTester = hitTester;
    }

    public required LayoutMode Mode { get; init; }
    public required ItemShape RequestedShape { get; init; }
    public required ItemShape EffectiveShape { get; init; }
    public PolygonPatternKind PatternKind { get; init; } = PolygonPatternKind.Circular;
    public required SizeDip CanvasSize { get; init; }
    public required PointDip Origin { get; init; }
    public required double EffectiveInnerRadiusDip { get; init; }
    public required double EffectiveOuterRadiusDip { get; init; }
    public required double GlowMarginDip { get; init; }
    public required HubGeometry Hub { get; init; }
    public required IReadOnlyList<SliceGeometry> Slices { get; init; }

    public HitTestResult HitTest(PointDip point) =>
        _hitTester is not null ? _hitTester(this, point) : HitTestResult.None;
}

public readonly record struct WindowPlacementResult(
    RectDip LocalWindowRectDip,
    RectPx PhysicalWindowRectPx,
    PointPx WarpCursorTargetPx);
