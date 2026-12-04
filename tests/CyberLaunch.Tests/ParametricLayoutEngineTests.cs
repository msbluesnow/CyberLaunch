using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.Tests;

public sealed class ParametricLayoutEngineTests
{
    private readonly ParametricLayoutEngine _engine = new();

    public static IEnumerable<object[]> AllTopologiesShapesAndCounts()
    {
        foreach (LayoutMode mode in Enum.GetValues<LayoutMode>())
        {
            foreach (ItemShape shape in Enum.GetValues<ItemShape>())
            {
                foreach (var count in new[] { 4, 8, 12 })
                {
                    yield return [mode, shape, count];
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllTopologiesShapesAndCounts))]
    public void ComputeLayout_AllTopologiesShapesAndCounts_ProducesValidNonEmptyGeometry(
        LayoutMode mode,
        ItemShape shape,
        int count)
    {
        var config = new LayoutConfig
        {
            Mode = mode,
            ItemShape = shape,
            OuterRadiusDip = 188,
            InnerRadiusDip = 50,
            NodeSizeDip = 64,
            ItemGapDip = 10,
            AngularGapDeg = 4.0,
            CornerRadiusDip = 14,
            EdgeSide = EdgeSide.Left,
            EdgeOffsetDip = 16,
            ArcSweepDeg = 160
        };

        var layout = _engine.ComputeLayout(count, config);

        Assert.Equal(mode, layout.Mode);
        Assert.Equal(shape, layout.RequestedShape);
        Assert.Equal(count, layout.Slices.Count);
        Assert.True(layout.CanvasSize.Width > 0);
        Assert.True(layout.CanvasSize.Height > 0);
        Assert.True(layout.Origin.X > 0 && layout.Origin.X < layout.CanvasSize.Width);
        Assert.True(layout.Origin.Y > 0 && layout.Origin.Y < layout.CanvasSize.Height);

        AssertRectInsideCanvas(layout.Hub.BackButtonBounds, layout.CanvasSize);
        AssertRectInsideCanvas(layout.Hub.SettingsButtonBounds, layout.CanvasSize);
        Assert.False(RectsOverlap(layout.Hub.BackButtonBounds, layout.Hub.SettingsButtonBounds));

        foreach (var slice in layout.Slices)
        {
            AssertRectInsideCanvas(slice.Bounds, layout.CanvasSize);
            var hoverMag = Math.Sqrt((slice.HoverOffsetVector.X * slice.HoverOffsetVector.X) + (slice.HoverOffsetVector.Y * slice.HoverOffsetVector.Y));
            Assert.InRange(hoverMag, 6.0, 8.0);
        }
    }

    [Fact]
    public void RadialWheel_NorthClockwiseAngleSystem_PlacesZeroDegAtTwelveOClock()
    {
        var config = new LayoutConfig
        {
            Mode = LayoutMode.RadialWheel,
            ItemShape = ItemShape.Circle,
            OuterRadiusDip = 188,
            InnerRadiusDip = 52,
            NodeSizeDip = 60,
            StartAngleOffsetDeg = -45 // Slot 0 midpoint at (-45 + 45) = 0 deg (North)
        };

        var layout = _engine.ComputeLayout(4, config);

        // Slot 0 centered at 0 deg (North): same X as origin, Y < origin.Y
        Assert.Equal(layout.Origin.X, layout.Slices[0].Center.X, 4);
        Assert.True(layout.Slices[0].Center.Y < layout.Origin.Y);

        // Slot 1 centered at 90 deg (East): X > origin.X, same Y as origin
        Assert.True(layout.Slices[1].Center.X > layout.Origin.X);
        Assert.Equal(layout.Origin.Y, layout.Slices[1].Center.Y, 4);

        // Slot 2 centered at 180 deg (South): same X as origin, Y > origin.Y
        Assert.Equal(layout.Origin.X, layout.Slices[2].Center.X, 4);
        Assert.True(layout.Slices[2].Center.Y > layout.Origin.Y);

        // Slot 3 centered at 270 deg (West): X < origin.X, same Y as origin
        Assert.True(layout.Slices[3].Center.X < layout.Origin.X);
        Assert.Equal(layout.Origin.Y, layout.Slices[3].Center.Y, 4);
    }

    [Fact]
    public void RadialWheel_Sector_WithMaxSlicesAndMaxAngularGap_NeverDegenerates()
    {
        var config = new LayoutConfig
        {
            Mode = LayoutMode.RadialWheel,
            ItemShape = ItemShape.Sector,
            OuterRadiusDip = 200,
            InnerRadiusDip = 50,
            AngularGapDeg = 14.0
        };

        var layout = _engine.ComputeLayout(12, config);

        Assert.Equal(12, layout.Slices.Count);
        foreach (var slice in layout.Slices)
        {
            var span = slice.EndAngleDeg - slice.StartAngleDeg;
            Assert.True(span >= 4.0, $"Sector {slice.Index} span {span} should be >= 4.0");
            Assert.Equal(360.0 / 12, (slice.MidAngleDeg - config.StartAngleOffsetDeg) / (slice.Index + 0.5), 4);
        }
    }

    [Theory]
    [InlineData(ItemShape.Circle)]
    [InlineData(ItemShape.RoundedSquare)]
    [InlineData(ItemShape.Hexagon)]
    [InlineData(ItemShape.Pill)]
    public void RadialWheel_DetachedShapes_ExpandRadiusToPreventOverlapAtTwelveLargeNodes(ItemShape shape)
    {
        var config = new LayoutConfig
        {
            Mode = LayoutMode.RadialWheel,
            ItemShape = shape,
            OuterRadiusDip = 120,
            InnerRadiusDip = 48,
            NodeSizeDip = 104,
            ItemGapDip = 24
        };

        var layout = _engine.ComputeLayout(12, config);

        Assert.True(layout.EffectiveOuterRadiusDip > config.OuterRadiusDip);
        AssertDetachedSlicesDoNotOverlap(layout.Slices, itemGapDip: 24);
    }

    [Fact]
    public void HexagonAndPill_HaveExpectedShapeProperties()
    {
        var hexLayout = _engine.ComputeLayout(6, new LayoutConfig
        {
            Mode = LayoutMode.RadialWheel,
            ItemShape = ItemShape.Hexagon,
            NodeSizeDip = 64
        });

        foreach (var slice in hexLayout.Slices)
        {
            Assert.Equal(6, slice.PolygonVertices.Count);
            Assert.True(slice.Bounds.Width > 0);
            Assert.True(slice.Bounds.Height > 0);
        }

        var pillLayout = _engine.ComputeLayout(6, new LayoutConfig
        {
            Mode = LayoutMode.RadialWheel,
            ItemShape = ItemShape.Pill,
            NodeSizeDip = 64
        });

        foreach (var slice in pillLayout.Slices)
        {
            Assert.Equal(64 * 1.45, slice.WidthDip, 3);
            Assert.Equal(64 * 0.72, slice.HeightDip, 3);
            Assert.True(slice.WidthDip > slice.HeightDip);
            Assert.Equal(slice.HeightDip * 0.5, slice.CornerRadiusDip, 3);
        }
    }

    [Theory]
    [InlineData(EdgeSide.Left, 90.0)]
    [InlineData(EdgeSide.Right, 270.0)]
    [InlineData(EdgeSide.Bottom, 0.0)]
    [InlineData(EdgeSide.Top, 180.0)]
    public void EdgeArc_AllFourSides_FanInwardAndProduceCompactCanvas(EdgeSide side, double expectedCenterAngle)
    {
        var arcConfig = new LayoutConfig
        {
            Mode = LayoutMode.EdgeArc,
            ItemShape = ItemShape.Sector,
            EdgeSide = side,
            OuterRadiusDip = 220,
            InnerRadiusDip = 56,
            ArcSweepDeg = 160
        };

        var arcLayout = _engine.ComputeLayout(6, arcConfig);
        var wheelLayout = _engine.ComputeLayout(6, new LayoutConfig
        {
            Mode = LayoutMode.RadialWheel,
            ItemShape = ItemShape.Sector,
            OuterRadiusDip = 220,
            InnerRadiusDip = 56
        });

        var avgMid = arcLayout.Slices.Average(s => s.MidAngleDeg);
        Assert.Equal(expectedCenterAngle, avgMid, 3);

        if (side is EdgeSide.Left or EdgeSide.Right)
        {
            Assert.True(arcLayout.CanvasSize.Width < wheelLayout.CanvasSize.Width);
        }
        else
        {
            Assert.True(arcLayout.CanvasSize.Height < wheelLayout.CanvasSize.Height);
        }
    }

    [Fact]
    public void EdgeBar_SectorMapsToRoundedSquare_AndBuildsRectangularHubWithCompactPitch()
    {
        var bottomConfig = new LayoutConfig
        {
            Mode = LayoutMode.EdgeBar,
            ItemShape = ItemShape.Sector,
            EdgeSide = EdgeSide.Bottom,
            NodeSizeDip = 64,
            ItemGapDip = 12,
            CornerRadiusDip = 15
        };

        var bottomLayout = _engine.ComputeLayout(6, bottomConfig);

        Assert.Equal(ItemShape.Sector, bottomLayout.RequestedShape);
        Assert.Equal(ItemShape.RoundedSquare, bottomLayout.EffectiveShape);
        Assert.False(bottomLayout.Hub.IsCircular);
        Assert.True(bottomLayout.Hub.Bounds.Contains(new PointDip(bottomLayout.Hub.BackButtonBounds.CenterX, bottomLayout.Hub.BackButtonBounds.CenterY)));
        Assert.True(bottomLayout.Hub.Bounds.Contains(new PointDip(bottomLayout.Hub.SettingsButtonBounds.CenterX, bottomLayout.Hub.SettingsButtonBounds.CenterY)));

        for (var i = 1; i < bottomLayout.Slices.Count; i++)
        {
            Assert.Equal(bottomLayout.Slices[0].Center.Y, bottomLayout.Slices[i].Center.Y, 4);
            var pitchX = bottomLayout.Slices[i].Center.X - bottomLayout.Slices[i - 1].Center.X;
            Assert.Equal(64 + 12, pitchX, 4);
            Assert.Equal(15, bottomLayout.Slices[i].CornerRadiusDip, 4);
        }

        var rightConfig = bottomConfig.Clone();
        rightConfig.EdgeSide = EdgeSide.Right;
        rightConfig.ItemShape = ItemShape.Hexagon;
        var rightLayout = _engine.ComputeLayout(5, rightConfig);

        Assert.Equal(ItemShape.Hexagon, rightLayout.EffectiveShape);
        for (var i = 1; i < rightLayout.Slices.Count; i++)
        {
            Assert.Equal(rightLayout.Slices[0].Center.X, rightLayout.Slices[i].Center.X, 4);
            var pitchY = rightLayout.Slices[i].Center.Y - rightLayout.Slices[i - 1].Center.Y;
            Assert.Equal(rightLayout.Slices[0].HeightDip + 12, pitchY, 4);
        }
    }

    [Fact]
    public void HitTest_ExactGeometry_DistinguishesButtonsHubGapsAndAllShapes()
    {
        var sectorLayout = _engine.ComputeLayout(8, new LayoutConfig
        {
            Mode = LayoutMode.RadialWheel,
            ItemShape = ItemShape.Sector,
            OuterRadiusDip = 188,
            InnerRadiusDip = 50,
            AngularGapDeg = 6.0,
            StartAngleOffsetDeg = -22.5 // Slot 0 spans across 0 deg (North)
        });

        // Buttons inside hub take precedence over CenterHub
        var backCenter = new PointDip(sectorLayout.Hub.BackButtonBounds.CenterX, sectorLayout.Hub.BackButtonBounds.CenterY);
        var settingsCenter = new PointDip(sectorLayout.Hub.SettingsButtonBounds.CenterX, sectorLayout.Hub.SettingsButtonBounds.CenterY);
        Assert.Equal(new HitTestResult(HitRegionKind.BackButton, -1), sectorLayout.HitTest(backCenter));
        Assert.Equal(new HitTestResult(HitRegionKind.SettingsButton, -1), sectorLayout.HitTest(settingsCenter));

        // Origin hits CenterHub
        Assert.Equal(new HitTestResult(HitRegionKind.CenterHub, -1), sectorLayout.HitTest(sectorLayout.Origin));

        // Slot 0 crosses 0 deg (North)
        var northHit = new PointDip(sectorLayout.Origin.X, sectorLayout.Origin.Y - 110);
        Assert.Equal(new HitTestResult(HitRegionKind.Slice, 0), sectorLayout.HitTest(northHit));

        // Gap between Slot 0 and Slot 1 is at 22.5 deg
        var gapRad = 22.5 * Math.PI / 180.0;
        var gapPoint = new PointDip(
            sectorLayout.Origin.X + (110 * Math.Sin(gapRad)),
            sectorLayout.Origin.Y - (110 * Math.Cos(gapRad)));
        Assert.Equal(HitTestResult.None, sectorLayout.HitTest(gapPoint));

        // Outside outer radius is None
        Assert.Equal(HitTestResult.None, sectorLayout.HitTest(new PointDip(sectorLayout.Origin.X, sectorLayout.Origin.Y - 200)));

        // Circle corner exclusion
        var circleLayout = _engine.ComputeLayout(4, new LayoutConfig
        {
            Mode = LayoutMode.RadialWheel,
            ItemShape = ItemShape.Circle,
            NodeSizeDip = 64
        });
        var cSlice = circleLayout.Slices[0];
        Assert.Equal(new HitTestResult(HitRegionKind.Slice, 0), circleLayout.HitTest(cSlice.Center));
        Assert.Equal(HitTestResult.None, circleLayout.HitTest(new PointDip(cSlice.Bounds.X + 1, cSlice.Bounds.Y + 1)));

        // RoundedSquare corner exclusion
        var roundedLayout = _engine.ComputeLayout(4, new LayoutConfig
        {
            Mode = LayoutMode.EdgeBar,
            ItemShape = ItemShape.RoundedSquare,
            NodeSizeDip = 64,
            CornerRadiusDip = 20
        });
        var rSlice = roundedLayout.Slices[0];
        Assert.Equal(new HitTestResult(HitRegionKind.Slice, 0), roundedLayout.HitTest(rSlice.Center));
        Assert.Equal(HitTestResult.None, roundedLayout.HitTest(new PointDip(rSlice.Bounds.X + 1, rSlice.Bounds.Y + 1)));

        // Pill hit and corner exclusion
        var pillLayout = _engine.ComputeLayout(4, new LayoutConfig
        {
            Mode = LayoutMode.EdgeBar,
            ItemShape = ItemShape.Pill,
            NodeSizeDip = 64
        });
        var pSlice = pillLayout.Slices[0];
        Assert.Equal(new HitTestResult(HitRegionKind.Slice, 0), pillLayout.HitTest(pSlice.Center));
        Assert.Equal(HitTestResult.None, pillLayout.HitTest(new PointDip(pSlice.Bounds.X + 1, pSlice.Bounds.Y + 1)));

        // Hexagon hit & vertex & corner exclusion
        var hexLayout = _engine.ComputeLayout(4, new LayoutConfig
        {
            Mode = LayoutMode.EdgeBar,
            ItemShape = ItemShape.Hexagon,
            NodeSizeDip = 64
        });
        var hSlice = hexLayout.Slices[0];
        Assert.Equal(new HitTestResult(HitRegionKind.Slice, 0), hexLayout.HitTest(hSlice.Center));
        Assert.Equal(new HitTestResult(HitRegionKind.Slice, 0), hexLayout.HitTest(hSlice.PolygonVertices[0]));
        Assert.Equal(HitTestResult.None, hexLayout.HitTest(new PointDip(hSlice.Bounds.X + 0.5, hSlice.Bounds.Y + 0.5)));

        // EdgeBar rectangular Hub hit
        Assert.Equal(new HitTestResult(HitRegionKind.CenterHub, -1), hexLayout.HitTest(hexLayout.Hub.Center));
    }

    [Theory]
    [InlineData(96u, 0, 0)]
    [InlineData(120u, 1920, 0)]
    [InlineData(144u, -1920, 0)]
    public void ComputeWindowPlacement_MixedDpiAndNegativeXMonitor_ClampsAtCursorAndWarpsToOrigin(
        uint dpi,
        int monitorLeftPx,
        int monitorTopPx)
    {
        var monitor = new MonitorInfo(
            @"\\.\DISPLAY_TEST",
            "Test Display",
            monitorLeftPx == 0,
            new RectPx(monitorLeftPx, monitorTopPx, 1920, 1080),
            new RectPx(monitorLeftPx, monitorTopPx, 1920, 1032),
            dpi,
            dpi);

        var layoutConfig = new LayoutConfig { Mode = LayoutMode.RadialWheel, ItemShape = ItemShape.Sector, OuterRadiusDip = 188 };
        var displayConfig = new DisplayConfig { Placement = OverlayPlacement.AtCursor };
        var layout = _engine.ComputeLayout(8, layoutConfig);

        // Cursor near top-left corner of the monitor -> EdgeClamp should keep window strictly inside WorkAreaDip
        var nearCornerCursor = new PointPx(monitorLeftPx + 10, monitorTopPx + 10);
        var clamped = _engine.ComputeWindowPlacement(layout, layoutConfig, displayConfig, monitor, nearCornerCursor);

        Assert.True(clamped.LocalWindowRectDip.X >= monitor.WorkAreaDip.X - 1e-6);
        Assert.True(clamped.LocalWindowRectDip.Y >= monitor.WorkAreaDip.Y - 1e-6);
        Assert.True(clamped.LocalWindowRectDip.Right <= monitor.WorkAreaDip.Right + 1e-6);
        Assert.True(clamped.LocalWindowRectDip.Bottom <= monitor.WorkAreaDip.Bottom + 1e-6);
        Assert.True(clamped.PhysicalWindowRectPx.Left >= monitor.WorkAreaPx.Left);
        Assert.True(clamped.PhysicalWindowRectPx.Top >= monitor.WorkAreaPx.Top);

        // Cursor near center of monitor -> Origin lands at cursor in physical pixels
        var centerCursor = new PointPx(monitorLeftPx + 960, monitorTopPx + 500);
        var centered = _engine.ComputeWindowPlacement(layout, layoutConfig, displayConfig, monitor, centerCursor);
        Assert.InRange(Math.Abs(centered.WarpCursorTargetPx.X - centerCursor.X), 0, 1);
        Assert.InRange(Math.Abs(centered.WarpCursorTargetPx.Y - centerCursor.Y), 0, 1);
    }

    [Theory]
    [InlineData(EdgeSide.Left, EdgeAlignment.FollowCursor)]
    [InlineData(EdgeSide.Right, EdgeAlignment.Start)]
    [InlineData(EdgeSide.Top, EdgeAlignment.End)]
    [InlineData(EdgeSide.Bottom, EdgeAlignment.Center)]
    public void ComputeWindowPlacement_EdgeArcAndEdgeBar_AlignAndClampInsideWorkArea(
        EdgeSide side,
        EdgeAlignment alignment)
    {
        var monitor = new MonitorInfo(
            @"\\.\DISPLAY1",
            "Primary",
            true,
            new RectPx(0, 0, 2560, 1440),
            new RectPx(0, 0, 2560, 1392),
            144,
            144);

        var layoutConfig = new LayoutConfig
        {
            Mode = LayoutMode.EdgeArc,
            EdgeSide = side,
            EdgeAlignment = alignment,
            EdgeOffsetDip = 16,
            OuterRadiusDip = 180
        };
        var layout = _engine.ComputeLayout(6, layoutConfig);
        var placement = _engine.ComputeWindowPlacement(
            layout,
            layoutConfig,
            new DisplayConfig(),
            monitor,
            new PointPx(2400, 1300));

        var work = monitor.WorkAreaDip;
        Assert.True(placement.LocalWindowRectDip.X >= work.X - 1e-6);
        Assert.True(placement.LocalWindowRectDip.Y >= work.Y - 1e-6);
        Assert.True(placement.LocalWindowRectDip.Right <= work.Right + 1e-6);
        Assert.True(placement.LocalWindowRectDip.Bottom <= work.Bottom + 1e-6);

        if (side == EdgeSide.Left)
        {
            Assert.Equal(work.X + 16, placement.LocalWindowRectDip.X, 4);
        }
        else if (side == EdgeSide.Right)
        {
            Assert.Equal(work.Right - 16, placement.LocalWindowRectDip.Right, 4);
        }
        else if (side == EdgeSide.Top)
        {
            Assert.Equal(work.Y + 16, placement.LocalWindowRectDip.Y, 4);
        }
        else
        {
            Assert.Equal(work.Bottom - 16, placement.LocalWindowRectDip.Bottom, 4);
        }
    }

    private static void AssertRectInsideCanvas(RectDip rect, SizeDip canvas)
    {
        Assert.True(rect.X >= -1e-6, $"Rect X {rect.X} < 0");
        Assert.True(rect.Y >= -1e-6, $"Rect Y {rect.Y} < 0");
        Assert.True(rect.Right <= canvas.Width + 1e-6, $"Rect Right {rect.Right} > {canvas.Width}");
        Assert.True(rect.Bottom <= canvas.Height + 1e-6, $"Rect Bottom {rect.Bottom} > {canvas.Height}");
    }

    private static bool RectsOverlap(RectDip a, RectDip b) =>
        a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;

    private static void AssertDetachedSlicesDoNotOverlap(IReadOnlyList<SliceGeometry> slices, double itemGapDip)
    {
        for (var i = 0; i < slices.Count; i++)
        {
            for (var j = i + 1; j < slices.Count; j++)
            {
                var a = slices[i];
                var b = slices[j];
                if (a.EffectiveShape is ItemShape.Circle or ItemShape.Hexagon)
                {
                    var dx = a.Center.X - b.Center.X;
                    var dy = a.Center.Y - b.Center.Y;
                    var dist = Math.Sqrt((dx * dx) + (dy * dy));
                    var minDist = a.WidthDip + itemGapDip - 0.5;
                    Assert.True(dist >= minDist, $"Slices {i} & {j} distance {dist} < {minDist}");
                }
                else
                {
                    var overlapX = a.Bounds.X < b.Bounds.Right + itemGapDip - 0.5 && a.Bounds.Right + itemGapDip - 0.5 > b.Bounds.X;
                    var overlapY = a.Bounds.Y < b.Bounds.Bottom + itemGapDip - 0.5 && a.Bounds.Bottom + itemGapDip - 0.5 > b.Bounds.Y;
                    Assert.False(overlapX && overlapY, $"Slices {i} & {j} bounds overlap or violate gap");
                }
            }
        }
    }
}
