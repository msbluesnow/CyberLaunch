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

public sealed class ParametricLayoutEngine : IParametricLayoutEngine
{
    private const double HoverOffsetDip = 7.0;
    private const double PillWidthFactor = 1.45;
    private const double PillHeightFactor = 0.72;
    private const double DegToRad = Math.PI / 180.0;
    private const double RadToDeg = 180.0 / Math.PI;

    public LayoutGeometryResult ComputeLayout(IReadOnlyList<SliceItem> items, LayoutConfig config, double glowMarginDip = 24.0)
        => ComputeLayout(items?.Count ?? 0, config, glowMarginDip);

    public LayoutGeometryResult ComputeLayout(int sliceCount, LayoutConfig config, double glowMarginDip = 24.0)
    {
        ArgumentNullException.ThrowIfNull(config);

        var count = Math.Clamp(sliceCount, 0, 12);
        var margin = Math.Max(0.0, Sanitize(glowMarginDip, 24.0));
        var outer = Math.Clamp(Sanitize(config.OuterRadiusDip, 188.0), 120.0, 320.0);
        var inner = Math.Clamp(Sanitize(config.InnerRadiusDip, 50.0), 28.0, Math.Min(96.0, outer - 24.0));
        var nodeSize = Math.Clamp(Sanitize(config.NodeSizeDip, 64.0), 40.0, 104.0);
        var itemGap = Math.Clamp(Sanitize(config.ItemGapDip, 10.0), 0.0, 32.0);
        var angularGap = Math.Clamp(Sanitize(config.AngularGapDeg, 4.0), 0.0, 14.0);
        var cornerRadius = Math.Clamp(Sanitize(config.CornerRadiusDip, 14.0), 0.0, 32.0);
        var startOffset = Sanitize(config.StartAngleOffsetDeg, 0.0);
        var arcSweep = Math.Clamp(Sanitize(config.ArcSweepDeg, 160.0), 90.0, 200.0);

        var effectiveShape = config.Mode == LayoutMode.EdgeBar && config.ItemShape == ItemShape.Sector
            ? ItemShape.RoundedSquare
            : config.ItemShape;

        return config.Mode switch
        {
            LayoutMode.EdgeArc => BuildEdgeArcLayout(
                count, config, effectiveShape, outer, inner, nodeSize, itemGap, angularGap, cornerRadius, startOffset, arcSweep, margin),
            LayoutMode.EdgeBar => BuildEdgeBarLayout(
                count, config, effectiveShape, nodeSize, itemGap, cornerRadius, margin),
            _ => BuildRadialWheelLayout(
                count, config, effectiveShape, outer, inner, nodeSize, itemGap, angularGap, cornerRadius, startOffset, margin)
        };
    }

    public HitTestResult HitTest(LayoutGeometryResult layout, PointDip point)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (layout.Hub.BackButtonBounds.Contains(point))
        {
            return new HitTestResult(HitRegionKind.BackButton, -1);
        }

        if (layout.Hub.SettingsButtonBounds.Contains(point))
        {
            return new HitTestResult(HitRegionKind.SettingsButton, -1);
        }

        if (layout.Hub.IsCircular)
        {
            var dx = point.X - layout.Hub.Center.X;
            var dy = point.Y - layout.Hub.Center.Y;
            if ((dx * dx) + (dy * dy) <= layout.Hub.RadiusDip * layout.Hub.RadiusDip)
            {
                return new HitTestResult(HitRegionKind.CenterHub, -1);
            }
        }
        else if (layout.Hub.Bounds.Contains(point))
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
        var cursorDip = cursorPx.HasValue
            ? new PointDip(cursorPx.Value.X / scaleX, cursorPx.Value.Y / scaleY)
            : new PointDip(workDip.CenterX, workDip.CenterY);

        double left;
        double top;

        if (layoutConfig.Mode == LayoutMode.RadialWheel)
        {
            if (displayConfig.Placement == OverlayPlacement.AtCursor && cursorPx.HasValue)
            {
                left = cursorDip.X - layout.Origin.X;
                top = cursorDip.Y - layout.Origin.Y;
            }
            else
            {
                left = workDip.X + ((workDip.Width - layout.CanvasSize.Width) * 0.5);
                top = workDip.Y + ((workDip.Height - layout.CanvasSize.Height) * 0.5);
            }
        }
        else
        {
            var offset = Math.Clamp(Sanitize(layoutConfig.EdgeOffsetDip, 16.0), 0.0, 48.0);
            switch (layoutConfig.EdgeSide)
            {
                case EdgeSide.Left:
                    left = workDip.X + offset;
                    top = AlignAlongAxis(
                        layoutConfig.EdgeAlignment,
                        workDip.Y,
                        workDip.Height,
                        layout.CanvasSize.Height,
                        offset,
                        cursorDip.Y - layout.Origin.Y);
                    break;
                case EdgeSide.Right:
                    left = workDip.Right - layout.CanvasSize.Width - offset;
                    top = AlignAlongAxis(
                        layoutConfig.EdgeAlignment,
                        workDip.Y,
                        workDip.Height,
                        layout.CanvasSize.Height,
                        offset,
                        cursorDip.Y - layout.Origin.Y);
                    break;
                case EdgeSide.Top:
                    top = workDip.Y + offset;
                    left = AlignAlongAxis(
                        layoutConfig.EdgeAlignment,
                        workDip.X,
                        workDip.Width,
                        layout.CanvasSize.Width,
                        offset,
                        cursorDip.X - layout.Origin.X);
                    break;
                case EdgeSide.Bottom:
                default:
                    top = workDip.Bottom - layout.CanvasSize.Height - offset;
                    left = AlignAlongAxis(
                        layoutConfig.EdgeAlignment,
                        workDip.X,
                        workDip.Width,
                        layout.CanvasSize.Width,
                        offset,
                        cursorDip.X - layout.Origin.X);
                    break;
            }
        }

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

    private LayoutGeometryResult BuildRadialWheelLayout(
        int count,
        LayoutConfig config,
        ItemShape effectiveShape,
        double outer,
        double inner,
        double nodeSize,
        double itemGap,
        double angularGap,
        double cornerRadius,
        double startOffset,
        double margin)
    {
        if (effectiveShape == ItemShape.Sector)
        {
            var size = (outer + margin) * 2.0;
            var origin = new PointDip(size * 0.5, size * 0.5);
            var slices = BuildSectorSlices(
                count, origin, inner, outer, startOffset, 360.0, angularGap, cornerRadius);
            var hub = BuildCircularHub(origin, inner);

            return new LayoutGeometryResult(HitTest)
            {
                Mode = LayoutMode.RadialWheel,
                RequestedShape = config.ItemShape,
                EffectiveShape = effectiveShape,
                CanvasSize = new SizeDip(size, size),
                Origin = origin,
                EffectiveInnerRadiusDip = inner,
                EffectiveOuterRadiusDip = outer,
                GlowMarginDip = margin,
                Hub = hub,
                Slices = slices
            };
        }

        var shapeSpec = GetDetachedShapeSpec(effectiveShape, nodeSize, cornerRadius);
        var ringRadius = SolveDetachedRingRadius(
            count,
            inner,
            outer,
            360.0,
            isClosedLoop: true,
            startOffset,
            effectiveShape,
            shapeSpec,
            itemGap);

        var effectiveOuter = Math.Max(outer, ringRadius + shapeSpec.BoundingRadius);
        var totalSize = (effectiveOuter + margin) * 2.0;
        var wheelOrigin = new PointDip(totalSize * 0.5, totalSize * 0.5);
        var detachedSlices = BuildDetachedRingSlices(
            count,
            wheelOrigin,
            ringRadius,
            inner,
            effectiveOuter,
            startOffset,
            360.0,
            effectiveShape,
            shapeSpec);

        return new LayoutGeometryResult(HitTest)
        {
            Mode = LayoutMode.RadialWheel,
            RequestedShape = config.ItemShape,
            EffectiveShape = effectiveShape,
            CanvasSize = new SizeDip(totalSize, totalSize),
            Origin = wheelOrigin,
            EffectiveInnerRadiusDip = inner,
            EffectiveOuterRadiusDip = effectiveOuter,
            GlowMarginDip = margin,
            Hub = BuildCircularHub(wheelOrigin, inner),
            Slices = detachedSlices
        };
    }

    private LayoutGeometryResult BuildEdgeArcLayout(
        int count,
        LayoutConfig config,
        ItemShape effectiveShape,
        double outer,
        double inner,
        double nodeSize,
        double itemGap,
        double angularGap,
        double cornerRadius,
        double startOffset,
        double arcSweep,
        double margin)
    {
        var normalAngle = GetEdgeOutwardNormalDeg(config.EdgeSide);
        var arcStart = normalAngle - (arcSweep * 0.5) + startOffset;
        var localOrigin = new PointDip(0, 0);

        List<SliceGeometry> localSlices;
        double effectiveOuter;

        if (effectiveShape == ItemShape.Sector)
        {
            effectiveOuter = outer;
            localSlices = BuildSectorSlices(
                count, localOrigin, inner, outer, arcStart, arcSweep, angularGap, cornerRadius);
        }
        else
        {
            var shapeSpec = GetDetachedShapeSpec(effectiveShape, nodeSize, cornerRadius);
            var ringRadius = SolveDetachedRingRadius(
                count,
                inner,
                outer,
                arcSweep,
                isClosedLoop: false,
                arcStart,
                effectiveShape,
                shapeSpec,
                itemGap);
            effectiveOuter = Math.Max(outer, ringRadius + shapeSpec.BoundingRadius);
            localSlices = BuildDetachedRingSlices(
                count,
                localOrigin,
                ringRadius,
                inner,
                effectiveOuter,
                arcStart,
                arcSweep,
                effectiveShape,
                shapeSpec);
        }

        var localHub = BuildCircularHub(localOrigin, inner);
        var union = localHub.Bounds;
        foreach (var slice in localSlices)
        {
            union = UnionRect(union, slice.Bounds);
        }

        var shiftX = -union.X + margin;
        var shiftY = -union.Y + margin;
        var shiftedOrigin = new PointDip(shiftX, shiftY);
        var shiftedSlices = localSlices.Select(s => OffsetSlice(s, shiftX, shiftY)).ToList();
        var shiftedHub = OffsetHub(localHub, shiftX, shiftY);
        var canvasSize = new SizeDip(union.Width + (margin * 2.0), union.Height + (margin * 2.0));

        return new LayoutGeometryResult(HitTest)
        {
            Mode = LayoutMode.EdgeArc,
            RequestedShape = config.ItemShape,
            EffectiveShape = effectiveShape,
            CanvasSize = canvasSize,
            Origin = shiftedOrigin,
            EffectiveInnerRadiusDip = inner,
            EffectiveOuterRadiusDip = effectiveOuter,
            GlowMarginDip = margin,
            Hub = shiftedHub,
            Slices = shiftedSlices
        };
    }

    private LayoutGeometryResult BuildEdgeBarLayout(
        int count,
        LayoutConfig config,
        ItemShape effectiveShape,
        double nodeSize,
        double itemGap,
        double cornerRadius,
        double margin)
    {
        var shapeSpec = GetDetachedShapeSpec(effectiveShape, nodeSize, cornerRadius);
        var isHorizontal = config.EdgeSide is EdgeSide.Top or EdgeSide.Bottom;
        var hubGap = Math.Clamp(itemGap, 6.0, 16.0);

        double stripWidth;
        double stripHeight;
        double pitch;

        if (isHorizontal)
        {
            pitch = shapeSpec.Width + itemGap;
            stripWidth = count > 0 ? (count * shapeSpec.Width) + ((count - 1) * itemGap) : 0.0;
            stripHeight = count > 0 ? shapeSpec.Height : 0.0;
        }
        else
        {
            pitch = shapeSpec.Height + itemGap;
            stripWidth = count > 0 ? shapeSpec.Width : 0.0;
            stripHeight = count > 0 ? (count * shapeSpec.Height) + ((count - 1) * itemGap) : 0.0;
        }

        var hubWidth = isHorizontal ? Math.Max(stripWidth, 220.0) : Math.Max(stripWidth, 168.0);
        var hubHeight = 38.0;
        var contentWidth = Math.Max(stripWidth, hubWidth);
        var contentHeight = count > 0 ? hubHeight + hubGap + stripHeight : hubHeight;

        double hubX = margin + ((contentWidth - hubWidth) * 0.5);
        double hubY;
        double barStartX;
        double barStartY;

        if (isHorizontal)
        {
            barStartX = margin + ((contentWidth - stripWidth) * 0.5);
            if (config.EdgeSide == EdgeSide.Top)
            {
                barStartY = margin;
                hubY = count > 0 ? margin + stripHeight + hubGap : margin;
            }
            else
            {
                hubY = margin;
                barStartY = margin + hubHeight + hubGap;
            }
        }
        else
        {
            hubY = margin;
            barStartY = margin + hubHeight + hubGap;
            barStartX = config.EdgeSide == EdgeSide.Left
                ? margin
                : margin + contentWidth - stripWidth;
        }

        var hubBounds = new RectDip(hubX, hubY, hubWidth, hubHeight);
        var btnSize = 22.0;
        var btnPadX = 8.0;
        var btnY = hubBounds.Y + ((hubBounds.Height - btnSize) * 0.5);
        var backBounds = new RectDip(hubBounds.X + btnPadX, btnY, btnSize, btnSize);
        var settingsBounds = new RectDip(hubBounds.Right - btnPadX - btnSize, btnY, btnSize, btnSize);

        var hub = new HubGeometry
        {
            IsCircular = false,
            Center = new PointDip(hubBounds.CenterX, hubBounds.CenterY),
            RadiusDip = 0.0,
            Bounds = hubBounds,
            BackButtonBounds = backBounds,
            SettingsButtonBounds = settingsBounds
        };

        var hoverDir = GetEdgeBarHoverVector(config.EdgeSide);
        var inwardAngle = GetEdgeOutwardNormalDeg(config.EdgeSide);
        var slices = new List<SliceGeometry>(count);

        for (var i = 0; i < count; i++)
        {
            var center = isHorizontal
                ? new PointDip(barStartX + (i * pitch) + (shapeSpec.Width * 0.5), barStartY + (shapeSpec.Height * 0.5))
                : new PointDip(barStartX + (shapeSpec.Width * 0.5), barStartY + (i * pitch) + (shapeSpec.Height * 0.5));

            slices.Add(CreateDetachedSlice(
                i,
                effectiveShape,
                center,
                inwardAngle,
                0.0,
                0.0,
                shapeSpec,
                hoverDir));
        }

        var canvasSize = new SizeDip(contentWidth + (margin * 2.0), contentHeight + (margin * 2.0));
        var origin = count > 0
            ? new PointDip(
                isHorizontal ? barStartX + (stripWidth * 0.5) : barStartX + (stripWidth * 0.5),
                isHorizontal ? barStartY + (stripHeight * 0.5) : barStartY + (stripHeight * 0.5))
            : hub.Center;

        return new LayoutGeometryResult(HitTest)
        {
            Mode = LayoutMode.EdgeBar,
            RequestedShape = config.ItemShape,
            EffectiveShape = effectiveShape,
            CanvasSize = canvasSize,
            Origin = origin,
            EffectiveInnerRadiusDip = 0.0,
            EffectiveOuterRadiusDip = 0.0,
            GlowMarginDip = margin,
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
        double totalSweepDeg,
        double angularGapDeg,
        double cornerRadius)
    {
        var slices = new List<SliceGeometry>(count);
        if (count <= 0)
        {
            return slices;
        }

        var step = totalSweepDeg / count;
        var maxSafeGap = Math.Max(0.0, step - 4.0);
        var effectiveGap = count == 1 && totalSweepDeg >= 360.0
            ? 0.0
            : Math.Clamp(angularGapDeg, 0.0, maxSafeGap);

        var midR = (inner + outer) * 0.5;
        for (var i = 0; i < count; i++)
        {
            var slotStart = startDeg + (i * step);
            var slotEnd = slotStart + step;
            var mid = (slotStart + slotEnd) * 0.5;
            var sectorStart = slotStart + (effectiveGap * 0.5);
            var sectorEnd = slotEnd - (effectiveGap * 0.5);

            var midRad = mid * DegToRad;
            var center = PointOnRing(origin, midR, midRad);
            var bounds = ComputeSectorBounds(origin, inner, outer, sectorStart, sectorEnd);

            slices.Add(new SliceGeometry
            {
                Index = i,
                EffectiveShape = ItemShape.Sector,
                Center = center,
                Bounds = bounds,
                StartAngleDeg = sectorStart,
                EndAngleDeg = sectorEnd,
                MidAngleDeg = mid,
                InnerRadiusDip = inner,
                OuterRadiusDip = outer,
                WidthDip = bounds.Width,
                HeightDip = bounds.Height,
                CornerRadiusDip = cornerRadius,
                HoverOffsetVector = new PointDip(Math.Sin(midRad) * HoverOffsetDip, -Math.Cos(midRad) * HoverOffsetDip)
            });
        }

        return slices;
    }

    private static List<SliceGeometry> BuildDetachedRingSlices(
        int count,
        PointDip origin,
        double ringRadius,
        double inner,
        double outer,
        double startDeg,
        double totalSweepDeg,
        ItemShape shape,
        DetachedShapeSpec spec)
    {
        var slices = new List<SliceGeometry>(count);
        if (count <= 0)
        {
            return slices;
        }

        var step = totalSweepDeg / count;
        for (var i = 0; i < count; i++)
        {
            var mid = startDeg + ((i + 0.5) * step);
            var midRad = mid * DegToRad;
            var center = PointOnRing(origin, ringRadius, midRad);
            var hover = new PointDip(Math.Sin(midRad) * HoverOffsetDip, -Math.Cos(midRad) * HoverOffsetDip);

            slices.Add(CreateDetachedSlice(i, shape, center, mid, inner, outer, spec, hover));
        }

        return slices;
    }

    private static SliceGeometry CreateDetachedSlice(
        int index,
        ItemShape shape,
        PointDip center,
        double midAngleDeg,
        double innerRadius,
        double outerRadius,
        DetachedShapeSpec spec,
        PointDip hoverOffsetVector)
    {
        if (shape == ItemShape.Hexagon)
        {
            var vertices = BuildHexagonVertices(center, spec.HexRadius);
            var bounds = ComputePolygonBounds(vertices);
            return new SliceGeometry
            {
                Index = index,
                EffectiveShape = shape,
                Center = center,
                Bounds = bounds,
                StartAngleDeg = midAngleDeg,
                EndAngleDeg = midAngleDeg,
                MidAngleDeg = midAngleDeg,
                InnerRadiusDip = innerRadius,
                OuterRadiusDip = outerRadius,
                WidthDip = bounds.Width,
                HeightDip = bounds.Height,
                CornerRadiusDip = 0.0,
                PolygonVertices = vertices,
                HoverOffsetVector = hoverOffsetVector
            };
        }

        var rect = new RectDip(
            center.X - (spec.Width * 0.5),
            center.Y - (spec.Height * 0.5),
            spec.Width,
            spec.Height);

        return new SliceGeometry
        {
            Index = index,
            EffectiveShape = shape,
            Center = center,
            Bounds = rect,
            StartAngleDeg = midAngleDeg,
            EndAngleDeg = midAngleDeg,
            MidAngleDeg = midAngleDeg,
            InnerRadiusDip = innerRadius,
            OuterRadiusDip = outerRadius,
            WidthDip = spec.Width,
            HeightDip = spec.Height,
            CornerRadiusDip = spec.CornerRadius,
            HoverOffsetVector = hoverOffsetVector
        };
    }

    private static double SolveDetachedRingRadius(
        int count,
        double inner,
        double outer,
        double sweepDeg,
        bool isClosedLoop,
        double startDeg,
        ItemShape shape,
        DetachedShapeSpec spec,
        double itemGap)
    {
        var hubClearance = inner + spec.BoundingRadius + Math.Max(4.0, itemGap * 0.5);
        var baseline = Math.Max((inner + outer) * 0.5, hubClearance);

        if (count <= 1)
        {
            return baseline;
        }

        var stepDeg = sweepDeg / count;
        var sweepRad = sweepDeg * DegToRad;
        var requiredArcPerNode = spec.NominalSpan + itemGap;
        var minArcRadius = isClosedLoop
            ? (count * requiredArcPerNode) / (2.0 * Math.PI)
            : (count * requiredArcPerNode) / sweepRad;

        var halfStepRad = (stepDeg * 0.5) * DegToRad;
        var minChordRadius = halfStepRad > 1e-4
            ? (spec.NominalSpan + itemGap) / (2.0 * Math.Sin(halfStepRad))
            : baseline;

        var low = Math.Max(baseline, Math.Max(minArcRadius, minChordRadius));
        if (DetachedNodesClearEachOther(low, count, startDeg, sweepDeg, shape, spec, itemGap))
        {
            return low;
        }

        var high = low;
        for (var i = 0; i < 12 && !DetachedNodesClearEachOther(high, count, startDeg, sweepDeg, shape, spec, itemGap); i++)
        {
            high *= 1.5;
        }

        for (var iter = 0; iter < 24; iter++)
        {
            var mid = (low + high) * 0.5;
            if (DetachedNodesClearEachOther(mid, count, startDeg, sweepDeg, shape, spec, itemGap))
            {
                high = mid;
            }
            else
            {
                low = mid;
            }
        }

        return high;
    }

    private static bool DetachedNodesClearEachOther(
        double ringRadius,
        int count,
        double startDeg,
        double sweepDeg,
        ItemShape shape,
        DetachedShapeSpec spec,
        double itemGap)
    {
        var origin = new PointDip(0, 0);
        var step = sweepDeg / count;
        var centers = new PointDip[count];
        for (var i = 0; i < count; i++)
        {
            var angleRad = (startDeg + ((i + 0.5) * step)) * DegToRad;
            centers[i] = PointOnRing(origin, ringRadius, angleRad);
        }

        for (var i = 0; i < count; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                var dx = Math.Abs(centers[i].X - centers[j].X);
                var dy = Math.Abs(centers[i].Y - centers[j].Y);

                if (shape is ItemShape.Circle or ItemShape.Hexagon)
                {
                    var minCenterDist = (spec.BoundingRadius * 2.0) + itemGap - 1e-6;
                    if ((dx * dx) + (dy * dy) < minCenterDist * minCenterDist)
                    {
                        return false;
                    }
                }
                else
                {
                    var requiredDx = spec.Width + itemGap - 1e-6;
                    var requiredDy = spec.Height + itemGap - 1e-6;
                    if (dx < requiredDx && dy < requiredDy)
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private static HubGeometry BuildCircularHub(PointDip origin, double innerRadius)
    {
        var btnSize = Math.Clamp(innerRadius * 0.36, 14.0, 22.0);
        var xCenterOffset = Math.Max(btnSize * 0.65, (innerRadius * 0.24));
        var yCenterOffset = innerRadius * 0.28;

        var backCenter = new PointDip(origin.X - xCenterOffset, origin.Y + yCenterOffset);
        var settingsCenter = new PointDip(origin.X + xCenterOffset, origin.Y + yCenterOffset);

        return new HubGeometry
        {
            IsCircular = true,
            Center = origin,
            RadiusDip = innerRadius,
            Bounds = new RectDip(origin.X - innerRadius, origin.Y - innerRadius, innerRadius * 2.0, innerRadius * 2.0),
            BackButtonBounds = new RectDip(backCenter.X - (btnSize * 0.5), backCenter.Y - (btnSize * 0.5), btnSize, btnSize),
            SettingsButtonBounds = new RectDip(settingsCenter.X - (btnSize * 0.5), settingsCenter.Y - (btnSize * 0.5), btnSize, btnSize)
        };
    }

    private static bool IsPointInSlice(PointDip origin, SliceGeometry slice, PointDip point)
    {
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

            case ItemShape.RoundedSquare:
            case ItemShape.Pill:
                return IsPointInRoundedRect(slice.Bounds, slice.CornerRadiusDip, point);

            case ItemShape.Hexagon:
                return slice.PolygonVertices.Count >= 3
                    ? IsPointInPolygon(slice.PolygonVertices, point)
                    : slice.Bounds.Contains(point);

            default:
                return slice.Bounds.Contains(point);
        }
    }

    private static bool IsPointInRoundedRect(RectDip rect, double cornerRadius, PointDip point)
    {
        if (!rect.Contains(point))
        {
            return false;
        }

        var r = Math.Clamp(cornerRadius, 0.0, Math.Min(rect.Width, rect.Height) * 0.5);
        if (r <= 1e-6)
        {
            return true;
        }

        var innerLeft = rect.X + r;
        var innerRight = rect.Right - r;
        var innerTop = rect.Y + r;
        var innerBottom = rect.Bottom - r;

        var cx = point.X < innerLeft ? innerLeft : (point.X > innerRight ? innerRight : point.X);
        var cy = point.Y < innerTop ? innerTop : (point.Y > innerBottom ? innerBottom : point.Y);
        var dx = point.X - cx;
        var dy = point.Y - cy;
        return (dx * dx) + (dy * dy) <= (r * r) + 1e-9;
    }

    private static bool IsPointInPolygon(IReadOnlyList<PointDip> vertices, PointDip point)
    {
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
        const double eps = 1e-6;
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

    private static IReadOnlyList<PointDip> BuildHexagonVertices(PointDip center, double radius)
    {
        var vertices = new PointDip[6];
        for (var k = 0; k < 6; k++)
        {
            var angleRad = (30.0 + (k * 60.0)) * DegToRad;
            vertices[k] = PointOnRing(center, radius, angleRad);
        }

        return vertices;
    }

    private static RectDip ComputeSectorBounds(
        PointDip origin,
        double inner,
        double outer,
        double startDeg,
        double endDeg)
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

    private static SliceGeometry OffsetSlice(SliceGeometry slice, double dx, double dy)
    {
        var shiftedVertices = slice.PolygonVertices.Count == 0
            ? slice.PolygonVertices
            : slice.PolygonVertices.Select(v => new PointDip(v.X + dx, v.Y + dy)).ToArray();

        return new SliceGeometry
        {
            Index = slice.Index,
            EffectiveShape = slice.EffectiveShape,
            Center = new PointDip(slice.Center.X + dx, slice.Center.Y + dy),
            Bounds = new RectDip(slice.Bounds.X + dx, slice.Bounds.Y + dy, slice.Bounds.Width, slice.Bounds.Height),
            StartAngleDeg = slice.StartAngleDeg,
            EndAngleDeg = slice.EndAngleDeg,
            MidAngleDeg = slice.MidAngleDeg,
            InnerRadiusDip = slice.InnerRadiusDip,
            OuterRadiusDip = slice.OuterRadiusDip,
            WidthDip = slice.WidthDip,
            HeightDip = slice.HeightDip,
            CornerRadiusDip = slice.CornerRadiusDip,
            PolygonVertices = shiftedVertices,
            HoverOffsetVector = slice.HoverOffsetVector
        };
    }

    private static HubGeometry OffsetHub(HubGeometry hub, double dx, double dy) => new()
    {
        IsCircular = hub.IsCircular,
        Center = new PointDip(hub.Center.X + dx, hub.Center.Y + dy),
        RadiusDip = hub.RadiusDip,
        Bounds = new RectDip(hub.Bounds.X + dx, hub.Bounds.Y + dy, hub.Bounds.Width, hub.Bounds.Height),
        BackButtonBounds = new RectDip(hub.BackButtonBounds.X + dx, hub.BackButtonBounds.Y + dy, hub.BackButtonBounds.Width, hub.BackButtonBounds.Height),
        SettingsButtonBounds = new RectDip(hub.SettingsButtonBounds.X + dx, hub.SettingsButtonBounds.Y + dy, hub.SettingsButtonBounds.Width, hub.SettingsButtonBounds.Height)
    };

    private static RectDip UnionRect(RectDip a, RectDip b)
    {
        var minX = Math.Min(a.X, b.X);
        var minY = Math.Min(a.Y, b.Y);
        var maxX = Math.Max(a.Right, b.Right);
        var maxY = Math.Max(a.Bottom, b.Bottom);
        return new RectDip(minX, minY, maxX - minX, maxY - minY);
    }

    private static PointDip PointOnRing(PointDip origin, double radius, double angleRad) =>
        new(origin.X + (radius * Math.Sin(angleRad)), origin.Y - (radius * Math.Cos(angleRad)));

    private static double GetEdgeOutwardNormalDeg(EdgeSide side) => side switch
    {
        EdgeSide.Left => 90.0,
        EdgeSide.Right => 270.0,
        EdgeSide.Top => 180.0,
        EdgeSide.Bottom => 0.0,
        _ => 0.0
    };

    private static PointDip GetEdgeBarHoverVector(EdgeSide side) => side switch
    {
        EdgeSide.Left => new PointDip(HoverOffsetDip, 0.0),
        EdgeSide.Right => new PointDip(-HoverOffsetDip, 0.0),
        EdgeSide.Top => new PointDip(0.0, HoverOffsetDip),
        EdgeSide.Bottom => new PointDip(0.0, -HoverOffsetDip),
        _ => new PointDip(0.0, -HoverOffsetDip)
    };

    private static double AlignAlongAxis(
        EdgeAlignment alignment,
        double workStart,
        double workExtent,
        double canvasExtent,
        double edgeOffset,
        double followPosition) => alignment switch
        {
            EdgeAlignment.Start => workStart + edgeOffset,
            EdgeAlignment.End => workStart + workExtent - canvasExtent - edgeOffset,
            EdgeAlignment.FollowCursor => followPosition,
            _ => workStart + ((workExtent - canvasExtent) * 0.5)
        };

    private static double ClampAxis(double pos, double workStart, double workExtent, double canvasExtent) =>
        canvasExtent >= workExtent
            ? workStart
            : Math.Clamp(pos, workStart, workStart + workExtent - canvasExtent);

    private static double NormalizeAngle360(double deg)
    {
        var result = deg % 360.0;
        return result < 0 ? result + 360.0 : result;
    }

    private static double Sanitize(double value, double fallback) =>
        double.IsFinite(value) ? value : fallback;

    private static DetachedShapeSpec GetDetachedShapeSpec(ItemShape shape, double nodeSize, double cornerRadius) => shape switch
    {
        ItemShape.Circle => new DetachedShapeSpec(nodeSize, nodeSize, nodeSize * 0.5, nodeSize * 0.5, nodeSize, 0.0),
        ItemShape.RoundedSquare => new DetachedShapeSpec(
            nodeSize,
            nodeSize,
            Math.Clamp(cornerRadius, 0.0, nodeSize * 0.5),
            nodeSize * 0.5,
            nodeSize,
            0.0),
        ItemShape.Hexagon => new DetachedShapeSpec(
            nodeSize,
            nodeSize * Math.Sqrt(3.0) * 0.5,
            0.0,
            nodeSize * 0.5,
            nodeSize,
            nodeSize * 0.5),
        ItemShape.Pill => new DetachedShapeSpec(
            nodeSize * PillWidthFactor,
            nodeSize * PillHeightFactor,
            nodeSize * PillHeightFactor * 0.5,
            Math.Sqrt(Math.Pow(nodeSize * PillWidthFactor * 0.5, 2) + Math.Pow(nodeSize * PillHeightFactor * 0.5, 2)),
            nodeSize * PillWidthFactor,
            0.0),
        _ => new DetachedShapeSpec(nodeSize, nodeSize, cornerRadius, nodeSize * 0.5, nodeSize, 0.0)
    };

    private readonly record struct DetachedShapeSpec(
        double Width,
        double Height,
        double CornerRadius,
        double BoundingRadius,
        double NominalSpan,
        double HexRadius);
}
