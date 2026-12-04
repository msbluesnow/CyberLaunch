using CyberLaunch.Core.Config;
using CyberLaunch.Core.Geometry;

namespace CyberLaunch.Tests;

public sealed class AdaptivePolygonLayoutTests
{
    private readonly ParametricLayoutEngine _engine = new();

    [Theory]
    [InlineData(0, PolygonPatternKind.RegularPolygonTrapezoids)]
    [InlineData(1, PolygonPatternKind.RegularPolygonTrapezoids)]
    [InlineData(2, PolygonPatternKind.RegularPolygonTrapezoids)]
    [InlineData(3, PolygonPatternKind.TriangleShields)]
    [InlineData(4, PolygonPatternKind.SquareGrid2x2)]
    [InlineData(5, PolygonPatternKind.PentagonShields)]
    [InlineData(6, PolygonPatternKind.HexHoneycomb)]
    [InlineData(7, PolygonPatternKind.RegularPolygonTrapezoids)]
    [InlineData(8, PolygonPatternKind.SquareGrid3x3)]
    [InlineData(9, PolygonPatternKind.RegularPolygonTrapezoids)]
    [InlineData(10, PolygonPatternKind.RectGrid4x3)]
    [InlineData(11, PolygonPatternKind.RegularPolygonTrapezoids)]
    [InlineData(12, PolygonPatternKind.SquareGrid4x4)]
    public void AdaptivePolygon_AllCountsZeroToTwelve_ProducesExpectedPatternAndValidConvexGeometry(
        int count,
        PolygonPatternKind expectedPattern)
    {
        var config = new LayoutConfig
        {
            Mode = LayoutMode.AdaptivePolygon,
            OuterRadiusDip = 196,
            InnerRadiusDip = 54,
            ItemGapDip = 8,
            CornerRadiusDip = 8
        };

        var layout = _engine.ComputeLayout(count, config);

        Assert.Equal(LayoutMode.AdaptivePolygon, layout.Mode);
        Assert.Equal(expectedPattern, layout.PatternKind);
        Assert.Equal(count, layout.Slices.Count);
        Assert.False(layout.Hub.IsCircular);
        Assert.True(layout.Hub.PolygonVertices.Count >= 3);

        AssertStrictlyConvexClockwise(layout.Hub.PolygonVertices, "Hub");
        Assert.Equal(new HitTestResult(HitRegionKind.CenterHub, -1), layout.HitTest(layout.Hub.Center));

        AssertHubButtonsValid(layout);

        for (var i = 0; i < layout.Slices.Count; i++)
        {
            var slice = layout.Slices[i];
            Assert.True(slice.PolygonVertices.Count >= 3, $"Slice {i} has < 3 vertices");
            AssertStrictlyConvexClockwise(slice.PolygonVertices, $"Slice[{i}]");
            Assert.Equal(new HitTestResult(HitRegionKind.Slice, i), layout.HitTest(slice.Center));

            // No overlap with hub
            Assert.False(
                ConvexPolygonsOverlap(slice.PolygonVertices, layout.Hub.PolygonVertices),
                $"N={count}: Slice {i} overlaps hub");

            // No overlap with any other slice
            for (var j = i + 1; j < layout.Slices.Count; j++)
            {
                Assert.False(
                    ConvexPolygonsOverlap(slice.PolygonVertices, layout.Slices[j].PolygonVertices),
                    $"N={count}: Slice {i} overlaps slice {j}");
            }
        }
    }

    [Fact]
    public void AdaptivePolygon_ExactVertexCountsPerTessellationPattern()
    {
        LayoutGeometryResult Build(int n) => _engine.ComputeLayout(n, new LayoutConfig
        {
            Mode = LayoutMode.AdaptivePolygon,
            OuterRadiusDip = 196,
            InnerRadiusDip = 54,
            ItemGapDip = 8
        });

        var tri = Build(3);
        Assert.Equal(3, tri.Hub.PolygonVertices.Count);
        Assert.All(tri.Slices, s => Assert.Equal(5, s.PolygonVertices.Count));

        var sq2 = Build(4);
        Assert.Equal(4, sq2.Hub.PolygonVertices.Count);
        Assert.All(sq2.Slices, s => Assert.Equal(5, s.PolygonVertices.Count));

        var pent = Build(5);
        Assert.Equal(5, pent.Hub.PolygonVertices.Count);
        Assert.All(pent.Slices, s => Assert.Equal(5, s.PolygonVertices.Count));

        var hex = Build(6);
        Assert.Equal(6, hex.Hub.PolygonVertices.Count);
        Assert.All(hex.Slices, s => Assert.Equal(6, s.PolygonVertices.Count));

        var g3 = Build(8);
        Assert.Equal(4, g3.Hub.PolygonVertices.Count);
        Assert.All(g3.Slices, s => Assert.Equal(4, s.PolygonVertices.Count));

        var g43 = Build(10);
        Assert.Equal(4, g43.Hub.PolygonVertices.Count);
        Assert.All(g43.Slices, s => Assert.Equal(4, s.PolygonVertices.Count));
        Assert.Equal(g43.Slices[0].WidthDip * 2.0 + 8.0, g43.Hub.Bounds.Width, 3);

        var g44 = Build(12);
        Assert.Equal(4, g44.Hub.PolygonVertices.Count);
        Assert.All(g44.Slices, s => Assert.Equal(4, s.PolygonVertices.Count));
        Assert.Equal(g44.Slices[0].WidthDip * 2.0 + 8.0, g44.Hub.Bounds.Width, 3);
        Assert.Equal(g44.Slices[0].HeightDip * 2.0 + 8.0, g44.Hub.Bounds.Height, 3);

        foreach (var n in new[] { 7, 9, 11 })
        {
            var trap = Build(n);
            Assert.Equal(n, trap.Hub.PolygonVertices.Count);
            Assert.All(trap.Slices, s => Assert.Equal(4, s.PolygonVertices.Count));
        }
    }

    [Fact]
    public void AdaptivePolygon_HexHoneycomb_HasIdenticalHexagonsAndUniformParallelGaps()
    {
        const double itemGap = 10.0;
        var layout = _engine.ComputeLayout(6, new LayoutConfig
        {
            Mode = LayoutMode.AdaptivePolygon,
            OuterRadiusDip = 204,
            InnerRadiusDip = 54,
            ItemGapDip = itemGap
        });

        var hubArea = ParametricLayoutEngine.SignedArea(layout.Hub.PolygonVertices);
        Assert.All(layout.Slices, s => Assert.Equal(hubArea, ParametricLayoutEngine.SignedArea(s.PolygonVertices), 3));

        // Distance between central hub and each outer hexagon equals exactly itemGap
        foreach (var slice in layout.Slices)
        {
            var distToHub = MinDistanceBetweenPolygons(layout.Hub.PolygonVertices, slice.PolygonVertices);
            Assert.Equal(itemGap, distToHub, 3);
        }

        // Distance between adjacent outer hexagons equals exactly itemGap
        for (var i = 0; i < 6; i++)
        {
            var next = (i + 1) % 6;
            var distNeighbors = MinDistanceBetweenPolygons(
                layout.Slices[i].PolygonVertices,
                layout.Slices[next].PolygonVertices);
            Assert.Equal(itemGap, distNeighbors, 3);
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(10)]
    [InlineData(12)]
    public void AdaptivePolygon_SquareAndRectGrids_MaintainUniformParallelSeamsAndClockwiseOrder(int count)
    {
        const double itemGap = 8.0;
        var layout = _engine.ComputeLayout(count, new LayoutConfig
        {
            Mode = LayoutMode.AdaptivePolygon,
            OuterRadiusDip = 200,
            InnerRadiusDip = 52,
            ItemGapDip = itemGap
        });

        // Adjacent slices along the perimeter share an exact seam of width itemGap
        for (var i = 0; i < layout.Slices.Count; i++)
        {
            var next = (i + 1) % layout.Slices.Count;
            var seam = MinDistanceBetweenPolygons(layout.Slices[i].PolygonVertices, layout.Slices[next].PolygonVertices);
            Assert.Equal(itemGap, seam, 3);
        }

        // Clockwise angular ordering around the hub center
        var angles = layout.Slices.Select(s => s.MidAngleDeg).ToArray();
        for (var i = 1; i < angles.Length; i++)
        {
            var delta = ((angles[i] - angles[i - 1]) % 360.0 + 360.0) % 360.0;
            Assert.True(delta > 0 && delta < 180.0, $"Count {count}: slice {i} not clockwise after slice {i - 1}");
        }
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public void AdaptivePolygon_RotationByStartAngleOffset_PreservesAreasAndHitTesting(int count)
    {
        var baseline = _engine.ComputeLayout(count, new LayoutConfig
        {
            Mode = LayoutMode.AdaptivePolygon,
            OuterRadiusDip = 196,
            InnerRadiusDip = 54,
            ItemGapDip = 8,
            StartAngleOffsetDeg = 0
        });

        foreach (var angle in new[] { -90.0, -33.0, 45.0, 90.0, 180.0 })
        {
            var rotated = _engine.ComputeLayout(count, new LayoutConfig
            {
                Mode = LayoutMode.AdaptivePolygon,
                OuterRadiusDip = 196,
                InnerRadiusDip = 54,
                ItemGapDip = 8,
                StartAngleOffsetDeg = angle
            });

            Assert.Equal(
                ParametricLayoutEngine.SignedArea(baseline.Hub.PolygonVertices),
                ParametricLayoutEngine.SignedArea(rotated.Hub.PolygonVertices),
                3);

            Assert.Equal(new HitTestResult(HitRegionKind.CenterHub, -1), rotated.HitTest(rotated.Hub.Center));
            AssertHubButtonsValid(rotated);

            for (var i = 0; i < count; i++)
            {
                Assert.Equal(
                    ParametricLayoutEngine.SignedArea(baseline.Slices[i].PolygonVertices),
                    ParametricLayoutEngine.SignedArea(rotated.Slices[i].PolygonVertices),
                    3);
                Assert.Equal(new HitTestResult(HitRegionKind.Slice, i), rotated.HitTest(rotated.Slices[i].Center));
            }
        }
    }

    [Theory]
    [InlineData(120, 36, 0)]
    [InlineData(120, 36, 24)]
    [InlineData(120, 96, 24)]
    [InlineData(320, 96, 0)]
    [InlineData(320, 96, 24)]
    public void AdaptivePolygon_ExtremeBounds_NeverInvertOrOverlapForZeroToTwelve(
        double outer,
        double inner,
        double itemGap)
    {
        for (var count = 0; count <= 12; count++)
        {
            var layout = _engine.ComputeLayout(count, new LayoutConfig
            {
                Mode = LayoutMode.AdaptivePolygon,
                OuterRadiusDip = outer,
                InnerRadiusDip = inner,
                ItemGapDip = itemGap,
                CornerRadiusDip = 24,
                StartAngleOffsetDeg = 27
            });

            AssertStrictlyConvexClockwise(layout.Hub.PolygonVertices, $"N={count} Hub");
            AssertHubButtonsValid(layout);

            for (var i = 0; i < layout.Slices.Count; i++)
            {
                AssertStrictlyConvexClockwise(layout.Slices[i].PolygonVertices, $"N={count} Slice[{i}]");
                Assert.Equal(new HitTestResult(HitRegionKind.Slice, i), layout.HitTest(layout.Slices[i].Center));
                Assert.False(ConvexPolygonsOverlap(layout.Slices[i].PolygonVertices, layout.Hub.PolygonVertices));

                for (var j = i + 1; j < layout.Slices.Count; j++)
                {
                    Assert.False(ConvexPolygonsOverlap(layout.Slices[i].PolygonVertices, layout.Slices[j].PolygonVertices));
                }
            }
        }
    }

    [Fact]
    public void AdaptivePolygon_GapPointsBetweenHubAndSlices_HitTestReturnsNone()
    {
        var layout = _engine.ComputeLayout(6, new LayoutConfig
        {
            Mode = LayoutMode.AdaptivePolygon,
            OuterRadiusDip = 204,
            InnerRadiusDip = 54,
            ItemGapDip = 12
        });

        // Midpoint between origin (hub center) and slice[0] center lies inside the parallel seam gap
        var hubBoundaryDist = layout.Hub.RadiusDip;
        var gapMidPoint = new PointDip(layout.Origin.X, layout.Origin.Y - hubBoundaryDist - 4.0);
        Assert.Equal(HitTestResult.None, layout.HitTest(gapMidPoint));

        // Outside the entire outer polygon
        Assert.Equal(HitTestResult.None, layout.HitTest(new PointDip(layout.Origin.X, layout.Origin.Y - 250.0)));
    }

    private static void AssertHubButtonsValid(LayoutGeometryResult layout)
    {
        var hub = layout.Hub;
        RectDip[] buttons = [hub.BackButtonBounds, hub.SearchButtonBounds, hub.SettingsButtonBounds];

        Assert.False(RectsOverlap(buttons[0], buttons[1]));
        Assert.False(RectsOverlap(buttons[1], buttons[2]));
        Assert.False(RectsOverlap(buttons[0], buttons[2]));

        Assert.Equal(new HitTestResult(HitRegionKind.BackButton, -1), layout.HitTest(RectCenter(hub.BackButtonBounds)));
        Assert.Equal(new HitTestResult(HitRegionKind.SearchButton, -1), layout.HitTest(RectCenter(hub.SearchButtonBounds)));
        Assert.Equal(new HitTestResult(HitRegionKind.SettingsButton, -1), layout.HitTest(RectCenter(hub.SettingsButtonBounds)));

        foreach (var btn in buttons)
        {
            Assert.True(btn.Width > 0 && btn.Height > 0);
            PointDip[] corners =
            [
                new(btn.X, btn.Y),
                new(btn.Right, btn.Y),
                new(btn.Right, btn.Bottom),
                new(btn.X, btn.Bottom)
            ];
            foreach (var c in corners)
            {
                Assert.True(
                    ParametricLayoutEngine.IsPointInPolygon(hub.PolygonVertices, c),
                    $"Button corner ({c.X:F2},{c.Y:F2}) escaped hub polygon");
            }
        }
    }

    private static void AssertStrictlyConvexClockwise(IReadOnlyList<PointDip> poly, string label)
    {
        Assert.True(poly.Count >= 3, $"{label} has fewer than 3 vertices");
        Assert.True(ParametricLayoutEngine.SignedArea(poly) > 1.0, $"{label} area must be positive clockwise");

        var n = poly.Count;
        for (var i = 0; i < n; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % n];
            var c = poly[(i + 2) % n];
            var cross = ((b.X - a.X) * (c.Y - b.Y)) - ((b.Y - a.Y) * (c.X - b.X));
            Assert.True(cross > 1e-4, $"{label} vertex {(i + 1) % n} is not strictly convex clockwise (cross={cross})");
        }
    }

    private static bool ConvexPolygonsOverlap(IReadOnlyList<PointDip> a, IReadOnlyList<PointDip> b)
    {
        return !HasSeparatingAxis(a, b) && !HasSeparatingAxis(b, a);
    }

    private static bool HasSeparatingAxis(IReadOnlyList<PointDip> polyEdges, IReadOnlyList<PointDip> other)
    {
        for (var i = 0; i < polyEdges.Count; i++)
        {
            var p1 = polyEdges[i];
            var p2 = polyEdges[(i + 1) % polyEdges.Count];
            var nx = -(p2.Y - p1.Y);
            var ny = p2.X - p1.X;

            Project(polyEdges, nx, ny, out var minA, out var maxA);
            Project(other, nx, ny, out var minB, out var maxB);

            if (maxA <= minB + 1e-4 || maxB <= minA + 1e-4)
            {
                return true;
            }
        }

        return false;
    }

    private static void Project(IReadOnlyList<PointDip> poly, double nx, double ny, out double min, out double max)
    {
        min = double.PositiveInfinity;
        max = double.NegativeInfinity;
        foreach (var p in poly)
        {
            var d = (p.X * nx) + (p.Y * ny);
            min = Math.Min(min, d);
            max = Math.Max(max, d);
        }
    }

    private static double MinDistanceBetweenPolygons(IReadOnlyList<PointDip> a, IReadOnlyList<PointDip> b)
    {
        var min = double.PositiveInfinity;
        for (var i = 0; i < a.Count; i++)
        {
            var a1 = a[i];
            var a2 = a[(i + 1) % a.Count];
            for (var j = 0; j < b.Count; j++)
            {
                var b1 = b[j];
                var b2 = b[(j + 1) % b.Count];
                min = Math.Min(min, PointToSegmentDistance(a1, b1, b2));
                min = Math.Min(min, PointToSegmentDistance(b1, a1, a2));
            }
        }

        return min;
    }

    private static double PointToSegmentDistance(PointDip p, PointDip a, PointDip b)
    {
        var abx = b.X - a.X;
        var aby = b.Y - a.Y;
        var lenSq = (abx * abx) + (aby * aby);
        var t = lenSq < 1e-12 ? 0.0 : Math.Clamp((((p.X - a.X) * abx) + ((p.Y - a.Y) * aby)) / lenSq, 0.0, 1.0);
        var dx = p.X - (a.X + (abx * t));
        var dy = p.Y - (a.Y + (aby * t));
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static PointDip RectCenter(RectDip rect) => new(rect.CenterX, rect.CenterY);

    private static bool RectsOverlap(RectDip a, RectDip b) =>
        a.X < b.Right && a.Right > b.X && a.Y < b.Bottom && a.Bottom > b.Y;
}
