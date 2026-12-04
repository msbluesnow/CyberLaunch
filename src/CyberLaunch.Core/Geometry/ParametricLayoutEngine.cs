using CyberLaunch.Core.Config;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.Core.Geometry;

public interface IParametricLayoutEngine
{
    LayoutGeometryResult ComputeLayout(int sliceCount, LayoutConfig config, double glowMarginDip = 24.0);
    LayoutGeometryResult ComputeLayout(IReadOnlyList<SliceItem> items, LayoutConfig config, double glowMarginDip = 24.0);
    HitTestResult HitTest(LayoutGeometryResult layout, PointDip point);
    WindowPlacementResult ComputeWindowPlacement(
        LayoutGeometryResult layout,
        LayoutConfig layoutConfig,
        DisplayConfig displayConfig,
        MonitorInfo monitor,
        PointPx? cursorPx);
}

/// <summary>
/// v1.1 radical 2-mode geometry engine:
/// <list type="bullet">
/// <item><see cref="LayoutMode.CircularWheel"/> — classic annular sectors around a circular hub
/// (legacy RadialWheel / EdgeArc / EdgeBar fall back to this mode).</item>
/// <item><see cref="LayoutMode.AdaptivePolygon"/> — exact convex tessellation per slice count
/// (shields, square grids, honeycomb, trapezoids), every tile touching the hub with parallel seams.</item>
/// </list>
/// Angle convention: degrees measured clockwise from 12 o'clock (north); screen Y grows downward.
/// All polygon vertex lists are emitted in visual clockwise order (positive shoelace area in Y-down space).
/// </summary>
public sealed class ParametricLayoutEngine : IParametricLayoutEngine
{
    public const int MaxSupportedSlices = 12;
    public const double HoverOffsetDip = 7.0;

    public const double MinOuterRadiusDip = 120.0;
    public const double MaxOuterRadiusDip = 320.0;
    public const double MinInnerRadiusDip = 36.0;
    public const double MaxInnerRadiusDip = 96.0;
    public const double MinRingThicknessDip = 32.0;
    public const double MaxItemGapDip = 24.0;
    public const double MaxAngularGapDeg = 14.0;
    public const double MaxCornerRadiusDip = 24.0;

    private const double DegToRad = Math.PI / 180.0;
    private const double RadToDeg = 180.0 / Math.PI;
    private const double Sqrt3 = 1.7320508075688772;
    private const double Sqrt7 = 2.6457513110645907;

    /// <summary>Maps legacy layout modes onto the two v1.1 primary modes.</summary>
    public static LayoutMode NormalizeMode(LayoutMode mode) =>
        mode == LayoutMode.AdaptivePolygon ? LayoutMode.AdaptivePolygon : LayoutMode.CircularWheel;

    /// <summary>Returns the exact tessellation pattern used by <see cref="LayoutMode.AdaptivePolygon"/> for a slice count.</summary>
    public static PolygonPatternKind ResolvePatternKind(int sliceCount) => Math.Clamp(sliceCount, 0, MaxSupportedSlices) switch
    {
        3 => PolygonPatternKind.TriangleShields,
        4 => PolygonPatternKind.SquareGrid2x2,
        5 => PolygonPatternKind.PentagonShields,
        6 => PolygonPatternKind.HexHoneycomb,
        8 => PolygonPatternKind.SquareGrid3x3,
        10 => PolygonPatternKind.RectGrid4x3,
        12 => PolygonPatternKind.SquareGrid4x4,
        _ => PolygonPatternKind.RegularPolygonTrapezoids
    };

    public LayoutGeometryResult ComputeLayout(IReadOnlyList<SliceItem> items, LayoutConfig config, double glowMarginDip = 24.0)
        => ComputeLayout(items?.Count ?? 0, config, glowMarginDip);

    public LayoutGeometryResult ComputeLayout(int sliceCount, LayoutConfig config, double glowMarginDip = 24.0)
    {
        ArgumentNullException.ThrowIfNull(config);

        var count = Math.Clamp(sliceCount, 0, MaxSupportedSlices);
        var p = LayoutParameters.From(config, glowMarginDip);

        return NormalizeMode(config.Mode) == LayoutMode.AdaptivePolygon
            ? BuildAdaptivePolygonLayout(count, config, p)
            : BuildCircularWheelLayout(count, config, p);
    }

    public HitTestResult HitTest(LayoutGeometryResult layout, PointDip point)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var hub = layout.Hub;

        if (RectHit(hub.BackButtonBounds, point))
        {
            return new HitTestResult(HitRegionKind.BackButton, -1);
        }

        if (RectHit(hub.SettingsButtonBounds, point))
        {
            return new HitTestResult(HitRegionKind.SettingsButton, -1);
        }

        if (RectHit(hub.SearchButtonBounds, point))
        {
            return new HitTestResult(HitRegionKind.SearchButton, -1);
        }

        if (IsPointInHub(hub, point))
        {
            return new HitTestResult(HitRegionKind.CenterHub, -1);
        }

        foreach (var slice in layout.Slices)
        {
            if (IsPointInSlice(layout.Origin, slice, point))
            {
                return new HitTestResult(HitRegionKind.Slice, slice.Index);
            }
        }

        return HitTestResult.None;
    }

    public WindowPlacementResult ComputeWindowPlacement(
        LayoutGeometryResult layout,
        LayoutConfig layoutConfig,
        DisplayConfig displayConfig,
        MonitorInfo monitor,
        PointPx? cursorPx)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(layoutConfig);
        ArgumentNullException.ThrowIfNull(displayConfig);
        ArgumentNullException.ThrowIfNull(monitor);

        var workDip = monitor.WorkAreaDip;
        var scaleX = monitor.ScaleX;
        var scaleY = monitor.ScaleY;

        double left;
        double top;

        if (displayConfig.Placement == OverlayPlacement.AtCursor && cursorPx.HasValue)
        {
            // Physical cursor -> this monitor's DIP space (same space as WorkAreaDip, valid for negative-X monitors).
            var cursorDip = new PointDip(cursorPx.Value.X / scaleX, cursorPx.Value.Y / scaleY);
            left = cursorDip.X - layout.Origin.X;
            top = cursorDip.Y - layout.Origin.Y;
        }
        else
        {
            left = workDip.X + ((workDip.Width - layout.CanvasSize.Width) * 0.5);
            top = workDip.Y + ((workDip.Height - layout.CanvasSize.Height) * 0.5);
        }

        // Edge clamp: keep the whole overlay inside the work area.
        left = ClampAxis(left, workDip.X, workDip.Width, layout.CanvasSize.Width);
        top = ClampAxis(top, workDip.Y, workDip.Height, layout.CanvasSize.Height);

        var rectDip = new RectDip(left, top, layout.CanvasSize.Width, layout.CanvasSize.Height);
        var pxX = (int)Math.Round(rectDip.X * scaleX);
        var pxY = (int)Math.Round(rectDip.Y * scaleY);
        var pxW = (int)Math.Round(rectDip.Width * scaleX);
        var pxH = (int)Math.Round(rectDip.Height * scaleY);
        var warpPx = new PointPx(
            (int)Math.Round((rectDip.X + layout.Origin.X) * scaleX),
            (int)Math.Round((rectDip.Y + layout.Origin.Y) * scaleY));

        return new WindowPlacementResult(rectDip, new RectPx(pxX, pxY, pxW, pxH), warpPx);
    }

    // ------------------------------------------------------------------------------------------
    // Mode 1: CircularWheel
    // ------------------------------------------------------------------------------------------

    private LayoutGeometryResult BuildCircularWheelLayout(int count, LayoutConfig config, LayoutParameters p)
    {
        var size = (p.Outer + p.Margin) * 2.0;
        var origin = new PointDip(size * 0.5, size * 0.5);
        var slices = BuildSectorSlices(count, origin, p.Inner, p.Outer, p.StartOffset, p.AngularGap, p.Corner);
        var hub = BuildCircularHub(origin, p.Inner);

        return new LayoutGeometryResult(HitTest)
        {
            Mode = LayoutMode.CircularWheel,
            RequestedShape = config.ItemShape,
            EffectiveShape = ItemShape.Sector,
            PatternKind = PolygonPatternKind.Circular,
            CanvasSize = new SizeDip(size, size),
            Origin = origin,
            EffectiveInnerRadiusDip = p.Inner,
            EffectiveOuterRadiusDip = p.Outer,
            GlowMarginDip = p.Margin,
            Hub = hub,
            Slices = slices
        };
    }

    private static List<SliceGeometry> BuildSectorSlices(
        int count,
        PointDip origin,
        double inner,
        double outer,
        double startDeg,
        double angularGapDeg,
        double cornerRadius)
    {
        var slices = new List<SliceGeometry>(count);
        if (count <= 0)
        {
            return slices;
        }

        var step = 360.0 / count;
        var effectiveGap = count == 1 ? 0.0 : Math.Clamp(angularGapDeg, 0.0, Math.Max(0.0, step - 4.0));
        var midR = (inner + outer) * 0.5;

        for (var i = 0; i < count; i++)
        {
            var slotStart = startDeg + (i * step);
            var slotEnd = slotStart + step;
            var mid = (slotStart + slotEnd) * 0.5;
            var sectorStart = slotStart + (effectiveGap * 0.5);
            var sectorEnd = slotEnd - (effectiveGap * 0.5);
            var midRad = mid * DegToRad;
            var bounds = ComputeSectorBounds(origin, inner, outer, sectorStart, sectorEnd);

            slices.Add(new SliceGeometry
            {
                Index = i,
                EffectiveShape = ItemShape.Sector,
                Center = PointOnRing(origin, midR, midRad),
                Bounds = bounds,
                StartAngleDeg = sectorStart,
                EndAngleDeg = sectorEnd,
                MidAngleDeg = mid,
                InnerRadiusDip = inner,
                OuterRadiusDip = outer,
                WidthDip = bounds.Width,
                HeightDip = bounds.Height,
                CornerRadiusDip = Math.Min(cornerRadius, (outer - inner) * 0.5),
                HoverOffsetVector = new PointDip(Math.Sin(midRad) * HoverOffsetDip, -Math.Cos(midRad) * HoverOffsetDip)
            });
        }

        return slices;
    }

    private static HubGeometry BuildCircularHub(PointDip origin, double radius)
    {
        var buttons = FitHubButtons(origin, radius, pt =>
        {
            var dx = pt.X - origin.X;
            var dy = pt.Y - origin.Y;
            return (dx * dx) + (dy * dy) <= radius * radius;
        });

        return new HubGeometry
        {
            IsCircular = true,
            Center = origin,
            RadiusDip = radius,
            Bounds = new RectDip(origin.X - radius, origin.Y - radius, radius * 2.0, radius * 2.0),
            BackButtonBounds = buttons.Back,
            SearchButtonBounds = buttons.Search,
            SettingsButtonBounds = buttons.Settings
        };
    }

    // ------------------------------------------------------------------------------------------
    // Mode 2: AdaptivePolygon
    // ------------------------------------------------------------------------------------------

    private LayoutGeometryResult BuildAdaptivePolygonLayout(int count, LayoutConfig config, LayoutParameters p)
    {
        var pattern = ResolvePatternKind(count);
        var (rawTiles, rawHub) = BuildRawTessellation(count, pattern, p.Outer, p.Inner);

        // Parallel seams: every tile (and the hub) is inset by half the gap so each shared edge leaves exactly ItemGapDip.
        // Guard against collapsing tiny tiles at extreme settings.
        var minInradius = rawTiles.Append(rawHub).Min(t => ComputePole(t).Inradius);
        var halfGap = Math.Min(p.ItemGap * 0.5, Math.Max(0.0, minInradius * 0.45));

        var rotation = p.StartOffset * DegToRad;
        var cos = Math.Cos(rotation);
        var sin = Math.Sin(rotation);
        PointDip Rotate(PointDip v) => new((v.X * cos) - (v.Y * sin), (v.X * sin) + (v.Y * cos));

        var tiles = rawTiles.Select(t => InsetConvex(t, halfGap).Select(Rotate).ToArray()).ToList();
        var hubPoly = InsetConvex(rawHub, halfGap).Select(Rotate).ToArray();

        var halfX = 0.0;
        var halfY = 0.0;
        foreach (var v in tiles.SelectMany(t => t).Concat(hubPoly))
        {
            halfX = Math.Max(halfX, Math.Abs(v.X));
            halfY = Math.Max(halfY, Math.Abs(v.Y));
        }

        var canvas = new SizeDip((halfX + p.Margin) * 2.0, (halfY + p.Margin) * 2.0);
        var origin = new PointDip(halfX + p.Margin, halfY + p.Margin);
        PointDip[] Translate(PointDip[] poly) => poly.Select(v => new PointDip(v.X + origin.X, v.Y + origin.Y)).ToArray();

        var slices = new List<SliceGeometry>(tiles.Count);
        var maxVertexRadius = 0.0;
        for (var i = 0; i < tiles.Count; i++)
        {
            var poly = Translate(tiles[i]);
            maxVertexRadius = Math.Max(maxVertexRadius, poly.Max(v => Distance(v, origin)));
            slices.Add(CreatePolygonSlice(i, poly, origin, p.Corner));
        }

        var hubVertices = Translate(hubPoly);
        var hub = CreatePolygonHub(hubVertices, origin, p.Corner);

        return new LayoutGeometryResult(HitTest)
        {
            Mode = LayoutMode.AdaptivePolygon,
            RequestedShape = config.ItemShape,
            EffectiveShape = ItemShape.Hexagon,
            PatternKind = pattern,
            CanvasSize = canvas,
            Origin = origin,
            EffectiveInnerRadiusDip = hub.RadiusDip,
            EffectiveOuterRadiusDip = Math.Max(maxVertexRadius, hubVertices.Max(v => Distance(v, origin))),
            GlowMarginDip = p.Margin,
            Hub = hub,
            Slices = slices
        };
    }

    /// <summary>
    /// Builds the exact (gap-free) tessellation in local coordinates centered on (0,0), unrotated.
    /// Tiles are returned in slot order (clockwise); every polygon is convex and clockwise.
    /// </summary>
    private static (List<PointDip[]> Tiles, PointDip[] Hub) BuildRawTessellation(
        int count,
        PolygonPatternKind pattern,
        double outer,
        double inner)
    {
        switch (pattern)
        {
            case PolygonPatternKind.TriangleShields:
                {
                    // Central triangle hub has vertices on the 3 cut rays so each shield has one
                    // straight inner edge -> strictly convex 5-vertex shields.
                    var hc = Math.Min(inner * 1.35, outer * 0.36);
                    return BuildShields(3, outer, hc);
                }

            case PolygonPatternKind.PentagonShields:
                {
                    var midR = outer * Math.Cos(Math.PI / 5.0);
                    var hc = Math.Min(inner * 1.2, midR * 0.6);
                    return BuildShields(5, outer, hc);
                }

            case PolygonPatternKind.SquareGrid2x2:
                {
                    var r = outer;
                    var d = Math.Min(inner * Math.Sqrt(2.0), r * 0.62);
                    var tiles = new List<PointDip[]>
                    {
                        new PointDip[] { new(0, -r), new(r, -r), new(r, 0), new(d, 0), new(0, -d) },
                        new PointDip[] { new(r, 0), new(r, r), new(0, r), new(0, d), new(d, 0) },
                        new PointDip[] { new(0, r), new(-r, r), new(-r, 0), new(-d, 0), new(0, d) },
                        new PointDip[] { new(-r, 0), new(-r, -r), new(0, -r), new(0, -d), new(-d, 0) }
                    };
                    PointDip[] hub = [new(0, -d), new(d, 0), new(0, d), new(-d, 0)];
                    return (tiles.Select(EnsureClockwise).ToList(), EnsureClockwise(hub));
                }

            case PolygonPatternKind.HexHoneycomb:
                {
                    // {6,3} honeycomb: 7 identical flat-top hexagons; bounding radius = sqrt(7) * hR = outer.
                    var hR = outer / Sqrt7;
                    var tiles = new List<PointDip[]>(6);
                    for (var k = 0; k < 6; k++)
                    {
                        tiles.Add(BuildFlatTopHexagon(PolarLocal(60.0 * k, Sqrt3 * hR), hR));
                    }

                    return (tiles, BuildFlatTopHexagon(new PointDip(0, 0), hR));
                }

            case PolygonPatternKind.SquareGrid3x3:
                {
                    var c = (outer * 2.0) / 3.0;
                    (int Col, int Row)[] order = [(1, 0), (2, 0), (2, 1), (2, 2), (1, 2), (0, 2), (0, 1), (0, 0)];
                    var tiles = order.Select(cell => GridRect(-outer, -outer, c, cell.Col, cell.Row, 1, 1)).ToList();
                    return (tiles, GridRect(-outer, -outer, c, 1, 1, 1, 1));
                }

            case PolygonPatternKind.RectGrid4x3:
                {
                    var c = outer * 0.54; // width = 2.16 * outer, height = 1.62 * outer
                    var x0 = -2.0 * c;
                    var y0 = -1.5 * c;
                    (int Col, int Row)[] order =
                    [
                        (0, 0), (1, 0), (2, 0), (3, 0),
                        (3, 1),
                        (3, 2), (2, 2), (1, 2), (0, 2),
                        (0, 1)
                    ];
                    var tiles = order.Select(cell => GridRect(x0, y0, c, cell.Col, cell.Row, 1, 1)).ToList();
                    return (tiles, GridRect(x0, y0, c, 1, 1, 2, 1));
                }

            case PolygonPatternKind.SquareGrid4x4:
                {
                    var c = outer * 0.5;
                    var x0 = -2.0 * c;
                    var y0 = -2.0 * c;
                    (int Col, int Row)[] order =
                    [
                        (0, 0), (1, 0), (2, 0), (3, 0),
                        (3, 1), (3, 2),
                        (3, 3), (2, 3), (1, 3), (0, 3),
                        (0, 2), (0, 1)
                    ];
                    var tiles = order.Select(cell => GridRect(x0, y0, c, cell.Col, cell.Row, 1, 1)).ToList();
                    return (tiles, GridRect(x0, y0, c, 1, 1, 2, 2));
                }

            default:
                return BuildTrapezoidsOrFallback(count, outer, inner);
        }
    }

    private static (List<PointDip[]> Tiles, PointDip[] Hub) BuildShields(int n, double outer, double hubCircumradius)
    {
        var half = 180.0 / n;
        var midR = outer * Math.Cos(Math.PI / n);
        var tiles = new List<PointDip[]>(n);

        for (var k = 0; k < n; k++)
        {
            var theta = k * 360.0 / n;
            PointDip[] shield =
            [
                PolarLocal(theta - half, midR),
                PolarLocal(theta, outer),
                PolarLocal(theta + half, midR),
                PolarLocal(theta + half, hubCircumradius),
                PolarLocal(theta - half, hubCircumradius)
            ];
            tiles.Add(EnsureClockwise(shield));
        }

        var hub = Enumerable.Range(0, n)
            .Select(j => PolarLocal(half + (j * 360.0 / n), hubCircumradius))
            .ToArray();
        return (tiles, EnsureClockwise(hub));
    }

    private static (List<PointDip[]> Tiles, PointDip[] Hub) BuildTrapezoidsOrFallback(int count, double outer, double inner)
    {
        if (count >= 3)
        {
            var outerV = new PointDip[count];
            var innerV = new PointDip[count];
            for (var k = 0; k < count; k++)
            {
                var theta = k * 360.0 / count;
                outerV[k] = PolarLocal(theta, outer);
                innerV[k] = PolarLocal(theta, inner);
            }

            var tiles = new List<PointDip[]>(count);
            for (var k = 0; k < count; k++)
            {
                var next = (k + 1) % count;
                tiles.Add(EnsureClockwise([outerV[k], outerV[next], innerV[next], innerV[k]]));
            }

            return (tiles, EnsureClockwise(innerV));
        }

        // Degenerate counts (0..2): convex square cells adjacent to a square hub (no regular 1-/2-gon exists).
        var c = outer * 0.66;
        var hubRect = GridRect(-c * 0.5, -c * 0.5, c, 0, 0, 1, 1);
        var fallbackTiles = new List<PointDip[]>(count);
        if (count == 1)
        {
            fallbackTiles.Add(GridRect(-c * 0.5, -c * 1.5, c, 0, 0, 1, 1));
        }
        else if (count == 2)
        {
            fallbackTiles.Add(GridRect(c * 0.5, -c * 0.5, c, 0, 0, 1, 1));
            fallbackTiles.Add(GridRect(-c * 1.5, -c * 0.5, c, 0, 0, 1, 1));
        }

        return (fallbackTiles, hubRect);
    }

    private static PointDip[] BuildFlatTopHexagon(PointDip center, double circumradius)
    {
        var vertices = new PointDip[6];
        for (var j = 0; j < 6; j++)
        {
            var v = PolarLocal(30.0 + (j * 60.0), circumradius);
            vertices[j] = new PointDip(center.X + v.X, center.Y + v.Y);
        }

        return EnsureClockwise(vertices);
    }

    private static PointDip[] GridRect(double x0, double y0, double cell, int col, int row, int colSpan, int rowSpan)
    {
        var left = x0 + (col * cell);
        var top = y0 + (row * cell);
        var right = left + (colSpan * cell);
        var bottom = top + (rowSpan * cell);
        return [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];
    }

    private static SliceGeometry CreatePolygonSlice(int index, PointDip[] poly, PointDip origin, double corner)
    {
        var bounds = ComputePolygonBounds(poly);
        var center = ComputeVisualCenter(poly, out var inradius);

        var dx = center.X - origin.X;
        var dy = center.Y - origin.Y;
        var len = Math.Sqrt((dx * dx) + (dy * dy));
        var hover = len > 1e-9
            ? new PointDip(dx / len * HoverOffsetDip, dy / len * HoverOffsetDip)
            : new PointDip(0.0, -HoverOffsetDip);

        var mid = len > 1e-9 ? NormalizeAngle360(Math.Atan2(dx, -dy) * RadToDeg) : 0.0;
        var minRel = double.PositiveInfinity;
        var maxRel = double.NegativeInfinity;
        foreach (var v in poly)
        {
            var a = NormalizeAngle360(Math.Atan2(v.X - origin.X, -(v.Y - origin.Y)) * RadToDeg);
            var rel = NormalizeAngle180(a - mid);
            minRel = Math.Min(minRel, rel);
            maxRel = Math.Max(maxRel, rel);
        }

        return new SliceGeometry
        {
            Index = index,
            EffectiveShape = ItemShape.Hexagon,
            Center = center,
            Bounds = bounds,
            StartAngleDeg = mid + minRel,
            EndAngleDeg = mid + maxRel,
            MidAngleDeg = mid,
            InnerRadiusDip = MinDistanceToBoundary(poly, origin),
            OuterRadiusDip = poly.Max(v => Distance(v, origin)),
            WidthDip = bounds.Width,
            HeightDip = bounds.Height,
            CornerRadiusDip = Math.Min(corner, inradius * 0.5),
            PolygonVertices = poly,
            HoverOffsetVector = hover
        };
    }

    private static HubGeometry CreatePolygonHub(PointDip[] poly, PointDip origin, double corner)
    {
        var inradius = Math.Max(0.0, MinSignedEdgeDistance(poly, origin));
        var bounds = ComputePolygonBounds(poly);
        var buttons = FitHubButtons(origin, inradius, pt => MinSignedEdgeDistance(poly, pt) >= 0.0);

        return new HubGeometry
        {
            IsCircular = false,
            Center = origin,
            RadiusDip = inradius,
            Bounds = bounds,
            BackButtonBounds = buttons.Back,
            SearchButtonBounds = buttons.Search,
            SettingsButtonBounds = buttons.Settings,
            PolygonVertices = poly,
            CornerRadiusDip = Math.Min(corner, inradius * 0.5)
        };
    }

    // ------------------------------------------------------------------------------------------
    // Hub buttons
    // ------------------------------------------------------------------------------------------

    /// <summary>
    /// Lays out Back (left), Search (center) and Settings (right) as one horizontal row of equal squares, preferring the
    /// lower half of the hub. Buttons never overlap, never cover the hub center (so the center stays a CenterHub hit),
    /// and every button corner (plus a 1 DIP safety margin) lies inside the hub shape.
    /// </summary>
    private static (RectDip Back, RectDip Search, RectDip Settings) FitHubButtons(
        PointDip center,
        double inscribedRadius,
        Func<PointDip, bool> contains)
    {
        const double centerClearance = 2.0;
        var r = Math.Max(1.0, inscribedRadius);
        var maxSize = Math.Clamp(r * 0.34, 10.0, 22.0);
        double[] lowerFracs = [0.40, 0.34, 0.28, 0.22, 0.16, 0.10];
        double[] upperFracs = [-0.30, -0.40, -0.22, -0.50, -0.16];

        bool TryRow(double s, double rowCenterY, double safety, out (RectDip, RectDip, RectDip) row)
        {
            var gap = Math.Max(1.5, s * 0.25);
            var pitch = s + gap;
            var rects = new RectDip[3];
            for (var i = 0; i < 3; i++)
            {
                var cx = center.X + ((i - 1) * pitch);
                rects[i] = new RectDip(cx - (s * 0.5), rowCenterY - (s * 0.5), s, s);
            }

            row = (rects[0], rects[1], rects[2]);
            foreach (var rect in rects)
            {
                if (!contains(new PointDip(rect.X - safety, rect.Y - safety))
                    || !contains(new PointDip(rect.Right + safety, rect.Y - safety))
                    || !contains(new PointDip(rect.Right + safety, rect.Bottom + safety))
                    || !contains(new PointDip(rect.X - safety, rect.Bottom + safety)))
                {
                    return false;
                }
            }

            return true;
        }

        foreach (var fracs in new[] { lowerFracs, upperFracs })
        {
            for (var s = maxSize; s >= 2.0; s -= 0.5)
            {
                var safety = s >= 6.0 ? 1.0 : 0.25;
                var clearance = s >= 6.0 ? centerClearance : 0.5;
                foreach (var frac in fracs)
                {
                    var cy = center.Y + (frac * r);
                    var clearsCenter = frac > 0
                        ? cy - (s * 0.5) >= center.Y + clearance
                        : cy + (s * 0.5) <= center.Y - clearance;
                    if (!clearsCenter)
                    {
                        continue;
                    }

                    if (TryRow(s, cy, safety, out var row))
                    {
                        return row;
                    }
                }
            }
        }

        // Last resort for sub-4 DIP degenerate hubs.
        var tiny = Math.Max(1.0, r * 0.2);
        var y = center.Y + (r * 0.25);
        return (
            new RectDip(center.X - (tiny * 1.75), y, tiny, tiny),
            new RectDip(center.X - (tiny * 0.5), y, tiny, tiny),
            new RectDip(center.X + (tiny * 0.75), y, tiny, tiny));
    }

    // ------------------------------------------------------------------------------------------
    // Hit testing helpers
    // ------------------------------------------------------------------------------------------

    private static bool RectHit(RectDip rect, PointDip point) =>
        rect.Width > 0 && rect.Height > 0 && rect.Contains(point);

    private static bool IsPointInHub(HubGeometry hub, PointDip point)
    {
        if (hub.IsCircular)
        {
            var dx = point.X - hub.Center.X;
            var dy = point.Y - hub.Center.Y;
            return (dx * dx) + (dy * dy) <= hub.RadiusDip * hub.RadiusDip;
        }

        return hub.PolygonVertices.Count >= 3
            ? IsPointInPolygon(hub.PolygonVertices, point)
            : hub.Bounds.Contains(point);
    }

    private static bool IsPointInSlice(PointDip origin, SliceGeometry slice, PointDip point)
    {
        if (slice.PolygonVertices.Count >= 3)
        {
            return IsPointInPolygon(slice.PolygonVertices, point);
        }

        switch (slice.EffectiveShape)
        {
            case ItemShape.Sector:
                {
                    var dx = point.X - origin.X;
                    var dy = point.Y - origin.Y;
                    var r = Math.Sqrt((dx * dx) + (dy * dy));
                    if (r < slice.InnerRadiusDip || r > slice.OuterRadiusDip)
                    {
                        return false;
                    }

                    var span = slice.EndAngleDeg - slice.StartAngleDeg;
                    if (span >= 359.999)
                    {
                        return true;
                    }

                    if (span <= 0)
                    {
                        return false;
                    }

                    var angle = NormalizeAngle360(Math.Atan2(dx, -dy) * RadToDeg);
                    var rel = NormalizeAngle360(angle - slice.StartAngleDeg);
                    return rel <= span + 1e-9;
                }

            case ItemShape.Circle:
                {
                    var radius = slice.WidthDip * 0.5;
                    var dx = point.X - slice.Center.X;
                    var dy = point.Y - slice.Center.Y;
                    return (dx * dx) + (dy * dy) <= (radius * radius) + 1e-9;
                }

            default:
                return slice.Bounds.Contains(point);
        }
    }

    /// <summary>Exact point-in-polygon (ray casting) with inclusive edges.</summary>
    public static bool IsPointInPolygon(IReadOnlyList<PointDip> vertices, PointDip point)
    {
        if (vertices.Count < 3)
        {
            return false;
        }

        var inside = false;
        for (int i = 0, j = vertices.Count - 1; i < vertices.Count; j = i++)
        {
            var vi = vertices[i];
            var vj = vertices[j];

            if (IsPointOnSegment(vj, vi, point))
            {
                return true;
            }

            if ((vi.Y > point.Y) != (vj.Y > point.Y))
            {
                var intersectX = ((vj.X - vi.X) * (point.Y - vi.Y) / (vj.Y - vi.Y)) + vi.X;
                if (point.X < intersectX)
                {
                    inside = !inside;
                }
            }
        }

        return inside;
    }

    private static bool IsPointOnSegment(PointDip a, PointDip b, PointDip p)
    {
        const double eps = 1e-7;
        var cross = ((p.X - a.X) * (b.Y - a.Y)) - ((p.Y - a.Y) * (b.X - a.X));
        if (Math.Abs(cross) > eps)
        {
            return false;
        }

        return p.X >= Math.Min(a.X, b.X) - eps
            && p.X <= Math.Max(a.X, b.X) + eps
            && p.Y >= Math.Min(a.Y, b.Y) - eps
            && p.Y <= Math.Max(a.Y, b.Y) + eps;
    }

    // ------------------------------------------------------------------------------------------
    // Polygon math
    // ------------------------------------------------------------------------------------------

    /// <summary>Signed shoelace area; positive means visual clockwise order in Y-down screen space.</summary>
    public static double SignedArea(IReadOnlyList<PointDip> poly)
    {
        var sum = 0.0;
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            sum += (a.X * b.Y) - (b.X * a.Y);
        }

        return sum * 0.5;
    }

    private static PointDip[] EnsureClockwise(PointDip[] poly)
    {
        if (SignedArea(poly) < 0)
        {
            Array.Reverse(poly);
        }

        return poly;
    }

    /// <summary>
    /// Exact parallel inset of a convex clockwise polygon: each edge line moves inward along its normal by
    /// <paramref name="distance"/>, and consecutive shifted lines are intersected.
    /// </summary>
    public static PointDip[] InsetConvex(IReadOnlyList<PointDip> poly, double distance)
    {
        var n = poly.Count;
        if (n < 3 || distance <= 1e-12)
        {
            return poly.ToArray();
        }

        var linePoints = new PointDip[n];
        var lineDirs = new PointDip[n];
        for (var i = 0; i < n; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % n];
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len < 1e-12)
            {
                len = 1e-12;
            }

            var nx = -dy / len;
            var ny = dx / len;
            linePoints[i] = new PointDip(a.X + (nx * distance), a.Y + (ny * distance));
            lineDirs[i] = new PointDip(dx, dy);
        }

        var result = new PointDip[n];
        for (var i = 0; i < n; i++)
        {
            var prev = (i - 1 + n) % n;
            var p = linePoints[prev];
            var u = lineDirs[prev];
            var q = linePoints[i];
            var v = lineDirs[i];
            var denom = Cross(u, v);
            if (Math.Abs(denom) < 1e-12)
            {
                result[i] = q;
                continue;
            }

            var t = Cross(new PointDip(q.X - p.X, q.Y - p.Y), v) / denom;
            result[i] = new PointDip(p.X + (u.X * t), p.Y + (u.Y * t));
        }

        return result;
    }

    /// <summary>Minimum signed distance from a point to the edge lines of a convex clockwise polygon (positive inside).</summary>
    private static double MinSignedEdgeDistance(IReadOnlyList<PointDip> poly, PointDip p)
    {
        var min = double.PositiveInfinity;
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            var dx = b.X - a.X;
            var dy = b.Y - a.Y;
            var len = Math.Sqrt((dx * dx) + (dy * dy));
            if (len < 1e-12)
            {
                continue;
            }

            var d = (((p.X - a.X) * -dy) + ((p.Y - a.Y) * dx)) / len;
            min = Math.Min(min, d);
        }

        return min;
    }

    private static PointDip ComputeCentroid(IReadOnlyList<PointDip> poly)
    {
        var area = SignedArea(poly);
        if (Math.Abs(area) < 1e-12)
        {
            return new PointDip(poly.Average(v => v.X), poly.Average(v => v.Y));
        }

        double cx = 0;
        double cy = 0;
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            var f = (a.X * b.Y) - (b.X * a.Y);
            cx += (a.X + b.X) * f;
            cy += (a.Y + b.Y) * f;
        }

        return new PointDip(cx / (6.0 * area), cy / (6.0 * area));
    }

    /// <summary>
    /// Pole of inaccessibility (Chebyshev center) of a convex polygon via pattern search, tie-broken toward the centroid.
    /// </summary>
    private static (PointDip Pole, double Inradius) ComputePole(IReadOnlyList<PointDip> poly)
    {
        var centroid = ComputeCentroid(poly);
        double Objective(PointDip pt)
        {
            var dx = pt.X - centroid.X;
            var dy = pt.Y - centroid.Y;
            return MinSignedEdgeDistance(poly, pt) - (1e-4 * ((dx * dx) + (dy * dy)));
        }

        var bounds = ComputePolygonBounds(poly);
        var step = Math.Max(bounds.Width, bounds.Height) * 0.25;
        var best = centroid;
        var bestValue = Objective(best);

        for (var iter = 0; iter < 400 && step > 1e-4; iter++)
        {
            var improved = false;
            for (var dxi = -1; dxi <= 1; dxi++)
            {
                for (var dyi = -1; dyi <= 1; dyi++)
                {
                    if (dxi == 0 && dyi == 0)
                    {
                        continue;
                    }

                    var candidate = new PointDip(best.X + (dxi * step), best.Y + (dyi * step));
                    var value = Objective(candidate);
                    if (value > bestValue + 1e-12)
                    {
                        best = candidate;
                        bestValue = value;
                        improved = true;
                    }
                }
            }

            if (!improved)
            {
                step *= 0.5;
            }
        }

        return (best, Math.Max(0.0, MinSignedEdgeDistance(poly, best)));
    }

    /// <summary>Visual center = midpoint of area centroid and pole of inaccessibility (both interior for convex tiles).</summary>
    private static PointDip ComputeVisualCenter(IReadOnlyList<PointDip> poly, out double inradius)
    {
        var centroid = ComputeCentroid(poly);
        var (pole, r) = ComputePole(poly);
        inradius = r;
        return new PointDip((centroid.X + pole.X) * 0.5, (centroid.Y + pole.Y) * 0.5);
    }

    private static double MinDistanceToBoundary(IReadOnlyList<PointDip> poly, PointDip p)
    {
        var min = double.PositiveInfinity;
        for (var i = 0; i < poly.Count; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % poly.Count];
            var abx = b.X - a.X;
            var aby = b.Y - a.Y;
            var lenSq = (abx * abx) + (aby * aby);
            var t = lenSq < 1e-12 ? 0.0 : Math.Clamp((((p.X - a.X) * abx) + ((p.Y - a.Y) * aby)) / lenSq, 0.0, 1.0);
            var proj = new PointDip(a.X + (abx * t), a.Y + (aby * t));
            min = Math.Min(min, Distance(proj, p));
        }

        return min;
    }

    private static RectDip ComputeSectorBounds(PointDip origin, double inner, double outer, double startDeg, double endDeg)
    {
        var span = endDeg - startDeg;
        if (span >= 359.999)
        {
            return new RectDip(origin.X - outer, origin.Y - outer, outer * 2.0, outer * 2.0);
        }

        var sampleAngles = new List<double>(8) { startDeg, endDeg };
        for (var cardinal = 0; cardinal < 360; cardinal += 90)
        {
            var rel = NormalizeAngle360(cardinal - startDeg);
            if (rel > 0 && rel < span)
            {
                sampleAngles.Add(cardinal);
            }
        }

        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;

        foreach (var angle in sampleAngles)
        {
            var rad = angle * DegToRad;
            var pInner = PointOnRing(origin, inner, rad);
            var pOuter = PointOnRing(origin, outer, rad);
            minX = Math.Min(minX, Math.Min(pInner.X, pOuter.X));
            minY = Math.Min(minY, Math.Min(pInner.Y, pOuter.Y));
            maxX = Math.Max(maxX, Math.Max(pInner.X, pOuter.X));
            maxY = Math.Max(maxY, Math.Max(pInner.Y, pOuter.Y));
        }

        return new RectDip(minX, minY, maxX - minX, maxY - minY);
    }

    private static RectDip ComputePolygonBounds(IReadOnlyList<PointDip> vertices)
    {
        var minX = double.PositiveInfinity;
        var minY = double.PositiveInfinity;
        var maxX = double.NegativeInfinity;
        var maxY = double.NegativeInfinity;

        foreach (var v in vertices)
        {
            minX = Math.Min(minX, v.X);
            minY = Math.Min(minY, v.Y);
            maxX = Math.Max(maxX, v.X);
            maxY = Math.Max(maxY, v.Y);
        }

        return new RectDip(minX, minY, maxX - minX, maxY - minY);
    }

    private static double Cross(PointDip a, PointDip b) => (a.X * b.Y) - (a.Y * b.X);

    private static double Distance(PointDip a, PointDip b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    /// <summary>Point at <paramref name="radius"/> from (0,0) at a north-clockwise angle in degrees.</summary>
    private static PointDip PolarLocal(double angleDeg, double radius)
    {
        var rad = angleDeg * DegToRad;
        return new PointDip(radius * Math.Sin(rad), -radius * Math.Cos(rad));
    }

    private static PointDip PointOnRing(PointDip origin, double radius, double angleRad) =>
        new(origin.X + (radius * Math.Sin(angleRad)), origin.Y - (radius * Math.Cos(angleRad)));

    private static double ClampAxis(double pos, double workStart, double workExtent, double canvasExtent) =>
        canvasExtent >= workExtent
            ? workStart
            : Math.Clamp(pos, workStart, workStart + workExtent - canvasExtent);

    private static double NormalizeAngle360(double deg)
    {
        var result = deg % 360.0;
        return result < 0 ? result + 360.0 : result;
    }

    private static double NormalizeAngle180(double deg)
    {
        var result = NormalizeAngle360(deg);
        return result > 180.0 ? result - 360.0 : result;
    }

    private static double Sanitize(double value, double fallback) =>
        double.IsFinite(value) ? value : fallback;

    private readonly record struct LayoutParameters(
        double Outer,
        double Inner,
        double ItemGap,
        double AngularGap,
        double Corner,
        double StartOffset,
        double Margin)
    {
        public static LayoutParameters From(LayoutConfig config, double glowMarginDip)
        {
            var outer = Math.Clamp(Sanitize(config.OuterRadiusDip, 190.0), MinOuterRadiusDip, MaxOuterRadiusDip);
            var inner = Math.Clamp(
                Sanitize(config.InnerRadiusDip, 52.0),
                MinInnerRadiusDip,
                Math.Min(MaxInnerRadiusDip, outer - MinRingThicknessDip));

            return new LayoutParameters(
                outer,
                inner,
                Math.Clamp(Sanitize(config.ItemGapDip, 8.0), 0.0, MaxItemGapDip),
                Math.Clamp(Sanitize(config.AngularGapDeg, 4.0), 0.0, MaxAngularGapDeg),
                Math.Clamp(Sanitize(config.CornerRadiusDip, 10.0), 0.0, MaxCornerRadiusDip),
                Math.Clamp(Sanitize(config.StartAngleOffsetDeg, 0.0), -180.0, 180.0),
                Math.Max(0.0, Sanitize(glowMarginDip, 24.0)));
        }
    }
}
