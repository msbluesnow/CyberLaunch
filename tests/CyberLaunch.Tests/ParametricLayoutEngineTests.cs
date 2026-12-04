using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;
using CyberLaunch.Core.Platform;

namespace CyberLaunch.Tests;

public sealed class ParametricLayoutEngineTests
{
    private readonly ParametricLayoutEngine _engine = new();

    public static IEnumerable<object[]> ModesAndCounts()
    {
        foreach (LayoutMode mode in Enum.GetValues<LayoutMode>())
        {
            foreach (var count in new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 })
            {
                yield return [mode, count];
            }
        }
    }

    [Theory]
    [MemberData(nameof(ModesAndCounts))]
    public void ComputeLayout_AllModesAndCountsZeroToTwelve_ProducesValidGeometry(LayoutMode mode, int count)
    {
        var config = new LayoutConfig
        {
            Mode = mode,
            ItemShape = ItemShape.Sector,
            OuterRadiusDip = 190,
            InnerRadiusDip = 52,
            ItemGapDip = 8,
            AngularGapDeg = 4.0,
            CornerRadiusDip = 10,
            StartAngleOffsetDeg = 0
        };

        var layout = _engine.ComputeLayout(count, config);

        var expectedMode = mode == LayoutMode.AdaptivePolygon
            ? LayoutMode.AdaptivePolygon
            : LayoutMode.CircularWheel;

        Assert.Equal(expectedMode, layout.Mode);
        Assert.Equal(count, layout.Slices.Count);
        Assert.True(layout.CanvasSize.Width > 0);
        Assert.True(layout.CanvasSize.Height > 0);
        Assert.True(layout.Origin.X > 0 && layout.Origin.X < layout.CanvasSize.Width);
        Assert.True(layout.Origin.Y > 0 && layout.Origin.Y < layout.CanvasSize.Height);

        AssertRectInsideCanvas(layout.Hub.BackButtonBounds, layout.CanvasSize);
        AssertRectInsideCanvas(layout.Hub.SearchButtonBounds, layout.CanvasSize);
        AssertRectInsideCanvas(layout.Hub.SettingsButtonBounds, layout.CanvasSize);

        Assert.False(RectsOverlap(layout.Hub.BackButtonBounds, layout.Hub.SearchButtonBounds));
        Assert.False(RectsOverlap(layout.Hub.SearchButtonBounds, layout.Hub.SettingsButtonBounds));
        Assert.False(RectsOverlap(layout.Hub.BackButtonBounds, layout.Hub.SettingsButtonBounds));

        foreach (var slice in layout.Slices)
        {
            AssertRectInsideCanvas(slice.Bounds, layout.CanvasSize);
            var hoverMag = Math.Sqrt(
                (slice.HoverOffsetVector.X * slice.HoverOffsetVector.X) +
                (slice.HoverOffsetVector.Y * slice.HoverOffsetVector.Y));
            Assert.InRange(hoverMag, 6.9, 7.1);
        }
    }

    [Theory]
    [InlineData(LayoutMode.RadialWheel)]
    [InlineData(LayoutMode.EdgeArc)]
    [InlineData(LayoutMode.EdgeBar)]
    public void ComputeLayout_LegacyModes_FallBackCleanlyToCircularWheel(LayoutMode legacyMode)
    {
        var config = new LayoutConfig
        {
            Mode = legacyMode,
            OuterRadiusDip = 190,
            InnerRadiusDip = 52,
            AngularGapDeg = 4.0,
            CornerRadiusDip = 10
        };

        var layout = _engine.ComputeLayout(8, config);

        Assert.Equal(LayoutMode.CircularWheel, layout.Mode);
        Assert.Equal(PolygonPatternKind.Circular, layout.PatternKind);
        Assert.Equal(ItemShape.Sector, layout.EffectiveShape);
        Assert.True(layout.Hub.IsCircular);
        Assert.Equal(8, layout.Slices.Count);
    }

    [Fact]
    public void ComputeLayout_ClampsSliceCountBelowZeroAndAboveTwelve()
    {
        var config = new LayoutConfig { Mode = LayoutMode.CircularWheel };

        Assert.Empty(_engine.ComputeLayout(-5, config).Slices);
        Assert.Equal(12, _engine.ComputeLayout(99, config).Slices.Count);
    }

    [Fact]
    public void CircularWheel_NorthClockwiseAngleSystem_PlacesZeroDegAtTwelveOClock()
    {
        var config = new LayoutConfig
        {
            Mode = LayoutMode.CircularWheel,
            OuterRadiusDip = 190,
            InnerRadiusDip = 52,
            StartAngleOffsetDeg = -45 // Slot 0 midpoint at (-45 + 45) = 0 deg (North)
        };

        var layout = _engine.ComputeLayout(4, config);

        Assert.Equal(layout.Origin.X, layout.Slices[0].Center.X, 4);
        Assert.True(layout.Slices[0].Center.Y < layout.Origin.Y);

        Assert.True(layout.Slices[1].Center.X > layout.Origin.X);
        Assert.Equal(layout.Origin.Y, layout.Slices[1].Center.Y, 4);

        Assert.Equal(layout.Origin.X, layout.Slices[2].Center.X, 4);
        Assert.True(layout.Slices[2].Center.Y > layout.Origin.Y);

        Assert.True(layout.Slices[3].Center.X < layout.Origin.X);
        Assert.Equal(layout.Origin.Y, layout.Slices[3].Center.Y, 4);
    }

    [Fact]
    public void CircularWheel_MaxSlicesAndMaxAngularGap_NeverDegenerates()
    {
        var config = new LayoutConfig
        {
            Mode = LayoutMode.CircularWheel,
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

    [Fact]
    public void CircularWheel_ClampsParametersToV4Contracts()
    {
        var config = new LayoutConfig
        {
            Mode = LayoutMode.CircularWheel,
            OuterRadiusDip = 120,
            InnerRadiusDip = 96, // Should clamp to outer - 32 = 88
            AngularGapDeg = 30,
            CornerRadiusDip = 30,
            StartAngleOffsetDeg = 270 // Should clamp to 180
        };

        var layout = _engine.ComputeLayout(6, config);

        Assert.Equal(120, layout.EffectiveOuterRadiusDip, 4);
        Assert.Equal(88, layout.EffectiveInnerRadiusDip, 4);
        Assert.Equal(88, layout.Hub.RadiusDip, 4);
        Assert.All(layout.Slices, s =>
        {
            Assert.True(s.CornerRadiusDip <= (120 - 88) * 0.5 + 1e-6);
            Assert.True(s.EndAngleDeg - s.StartAngleDeg >= 360.0 / 6.0 - 14.0 - 1e-6);
        });
        Assert.Equal(180.0 + 30.0, layout.Slices[0].MidAngleDeg, 4);
    }

    [Fact]
    public void CircularWheel_HubButtons_StayStrictlyInsideCircleAndNeverOverlap()
    {
        foreach (var inner in new[] { 36.0, 52.0, 96.0 })
        {
            var layout = _engine.ComputeLayout(8, new LayoutConfig
            {
                Mode = LayoutMode.CircularWheel,
                OuterRadiusDip = 190,
                InnerRadiusDip = inner
            });

            var hub = layout.Hub;
            Assert.True(hub.IsCircular);
            Assert.False(RectsOverlap(hub.BackButtonBounds, hub.SearchButtonBounds));
            Assert.False(RectsOverlap(hub.SearchButtonBounds, hub.SettingsButtonBounds));
            Assert.False(RectsOverlap(hub.BackButtonBounds, hub.SettingsButtonBounds));

            foreach (var btn in new[] { hub.BackButtonBounds, hub.SearchButtonBounds, hub.SettingsButtonBounds })
            {
                AssertRectInsideCircle(btn, hub.Center, hub.RadiusDip);
            }

            // Left-to-right ordering: Back < Search < Settings
            Assert.True(hub.BackButtonBounds.Right <= hub.SearchButtonBounds.X);
            Assert.True(hub.SearchButtonBounds.Right <= hub.SettingsButtonBounds.X);
        }
    }

    [Fact]
    public void CircularWheel_HitTest_DistinguishesAllThreeButtonsHubGapsAndSectors()
    {
        var layout = _engine.ComputeLayout(8, new LayoutConfig
        {
            Mode = LayoutMode.CircularWheel,
            OuterRadiusDip = 188,
            InnerRadiusDip = 52,
            AngularGapDeg = 6.0,
            StartAngleOffsetDeg = -22.5 // Slot 0 spans across 0 deg (North)
        });

        Assert.Equal(new HitTestResult(HitRegionKind.BackButton, -1), layout.HitTest(RectCenter(layout.Hub.BackButtonBounds)));
        Assert.Equal(new HitTestResult(HitRegionKind.SearchButton, -1), layout.HitTest(RectCenter(layout.Hub.SearchButtonBounds)));
        Assert.Equal(new HitTestResult(HitRegionKind.SettingsButton, -1), layout.HitTest(RectCenter(layout.Hub.SettingsButtonBounds)));
        Assert.Equal(new HitTestResult(HitRegionKind.CenterHub, -1), layout.HitTest(layout.Origin));

        var northHit = new PointDip(layout.Origin.X, layout.Origin.Y - 110);
        Assert.Equal(new HitTestResult(HitRegionKind.Slice, 0), layout.HitTest(northHit));

        var gapRad = 22.5 * Math.PI / 180.0;
        var gapPoint = new PointDip(
            layout.Origin.X + (110 * Math.Sin(gapRad)),
            layout.Origin.Y - (110 * Math.Cos(gapRad)));
        Assert.Equal(HitTestResult.None, layout.HitTest(gapPoint));

        Assert.Equal(HitTestResult.None, layout.HitTest(new PointDip(layout.Origin.X, layout.Origin.Y - 200)));
    }

    [Theory]
    [InlineData(96u, 0, 0)]
    [InlineData(120u, 1920, 0)]
    [InlineData(144u, -1920, 0)]
    public void ComputeWindowPlacement_MixedDpiAndNegativeXMonitor_ClampsAtCursorAndCenters(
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

        foreach (var mode in new[] { LayoutMode.CircularWheel, LayoutMode.AdaptivePolygon })
        {
            var layoutConfig = new LayoutConfig { Mode = mode, OuterRadiusDip = 190 };
            var layout = _engine.ComputeLayout(8, layoutConfig);

            var atCursorConfig = new DisplayConfig { Placement = OverlayPlacement.AtCursor };
            var nearCornerCursor = new PointPx(monitorLeftPx + 10, monitorTopPx + 10);
            var clamped = _engine.ComputeWindowPlacement(layout, layoutConfig, atCursorConfig, monitor, nearCornerCursor);

            Assert.True(clamped.LocalWindowRectDip.X >= monitor.WorkAreaDip.X - 1e-6);
            Assert.True(clamped.LocalWindowRectDip.Y >= monitor.WorkAreaDip.Y - 1e-6);
            Assert.True(clamped.LocalWindowRectDip.Right <= monitor.WorkAreaDip.Right + 1e-6);
            Assert.True(clamped.LocalWindowRectDip.Bottom <= monitor.WorkAreaDip.Bottom + 1e-6);
            Assert.True(clamped.PhysicalWindowRectPx.Left >= monitor.WorkAreaPx.Left);
            Assert.True(clamped.PhysicalWindowRectPx.Top >= monitor.WorkAreaPx.Top);

            var centerCursor = new PointPx(monitorLeftPx + 960, monitorTopPx + 500);
            var placedAtCursor = _engine.ComputeWindowPlacement(layout, layoutConfig, atCursorConfig, monitor, centerCursor);
            Assert.InRange(Math.Abs(placedAtCursor.WarpCursorTargetPx.X - centerCursor.X), 0, 1);
            Assert.InRange(Math.Abs(placedAtCursor.WarpCursorTargetPx.Y - centerCursor.Y), 0, 1);

            var centeredConfig = new DisplayConfig { Placement = OverlayPlacement.CenteredOnMonitor };
            var centered = _engine.ComputeWindowPlacement(layout, layoutConfig, centeredConfig, monitor, nearCornerCursor);
            Assert.Equal(monitor.WorkAreaDip.CenterX, centered.LocalWindowRectDip.CenterX, 3);
            Assert.Equal(monitor.WorkAreaDip.CenterY, centered.LocalWindowRectDip.CenterY, 3);
        }
    }

    private static PointDip RectCenter(RectDip rect) => new(rect.CenterX, rect.CenterY);

    private static void AssertRectInsideCanvas(RectDip rect, SizeDip canvas)
    {
        Assert.True(rect.X >= -1e-6, $"Rect X {rect.X} < 0");
        Assert.True(rect.Y >= -1e-6, $"Rect Y {rect.Y} < 0");
        Assert.True(rect.Right <= canvas.Width + 1e-6, $"Rect Right {rect.Right} > {canvas.Width}");
        Assert.True(rect.Bottom <= canvas.Height + 1e-6, $"Rect Bottom {rect.Bottom} > {canvas.Height}");
    }

    private static void AssertRectInsideCircle(RectDip rect, PointDip center, double radius)
    {
        PointDip[] corners =
        [
            new(rect.X, rect.Y),
            new(rect.Right, rect.Y),
            new(rect.Right, rect.Bottom),
            new(rect.X, rect.Bottom)
        ];

        foreach (var c in corners)
        {
            var dx = c.X - center.X;
            var dy = c.Y - center.Y;
            var dist = Math.Sqrt((dx * dx) + (dy * dy));
            Assert.True(dist <= radius + 1e-6, $"Corner ({c.X:F2},{c.Y:F2}) dist {dist:F2} > radius {radius:F2}");
        }
    }

    private static bool RectsOverlap(RectDip a, RectDip b) =>
        a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;
}
