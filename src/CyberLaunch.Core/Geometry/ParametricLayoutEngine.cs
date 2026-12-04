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
    public LayoutGeometryResult ComputeLayout(IReadOnlyList<SliceItem> items, LayoutConfig config, double glowMarginDip = 24.0)
        => ComputeLayout(items?.Count ?? 0, config, glowMarginDip);

    public LayoutGeometryResult ComputeLayout(int sliceCount, LayoutConfig config, double glowMarginDip = 24.0)
    {
        // Baseline stub for frozen contract; core-dev will implement full parametric geometry across all 3 topologies & 5 shapes.
        var count = Math.Clamp(sliceCount, 0, 12);
        var effectiveShape = config.Mode == LayoutMode.EdgeBar && config.ItemShape == ItemShape.Sector
            ? ItemShape.RoundedSquare
            : config.ItemShape;
        var outer = Math.Max(120, config.OuterRadiusDip);
        var inner = Math.Clamp(config.InnerRadiusDip, 28, outer - 24);
        var size = (outer + glowMarginDip) * 2.0;
        var origin = new PointDip(size * 0.5, size * 0.5);

        var slices = new List<SliceGeometry>(count);
        if (count > 0)
        {
            var step = 360.0 / count;
            for (var i = 0; i < count; i++)
            {
                var start = config.StartAngleOffsetDeg + (i * step);
                var end = start + step;
                var mid = (start + end) * 0.5;
                var rad = mid * Math.PI / 180.0;
                var midR = (inner + outer) * 0.5;
                var center = new PointDip(origin.X + (midR * Math.Sin(rad)), origin.Y - (midR * Math.Cos(rad)));
                slices.Add(new SliceGeometry
                {
                    Index = i,
                    EffectiveShape = effectiveShape,
                    Center = center,
                    Bounds = new RectDip(center.X - 24, center.Y - 24, 48, 48),
                    StartAngleDeg = start,
                    EndAngleDeg = end,
                    MidAngleDeg = mid,
                    InnerRadiusDip = inner,
                    OuterRadiusDip = outer,
                    WidthDip = config.NodeSizeDip,
                    HeightDip = config.NodeSizeDip,
                    CornerRadiusDip = config.CornerRadiusDip,
                    HoverOffsetVector = new PointDip(Math.Sin(rad) * 6.0, -Math.Cos(rad) * 6.0)
                });
            }
        }

        var hub = new HubGeometry
        {
            IsCircular = true,
            Center = origin,
            RadiusDip = inner,
            Bounds = new RectDip(origin.X - inner, origin.Y - inner, inner * 2, inner * 2),
            BackButtonBounds = new RectDip(origin.X - 24, origin.Y - 12, 20, 20),
            SettingsButtonBounds = new RectDip(origin.X + 4, origin.Y - 12, 20, 20)
        };

        return new LayoutGeometryResult(HitTest)
        {
            Mode = config.Mode,
            RequestedShape = config.ItemShape,
            EffectiveShape = effectiveShape,
            CanvasSize = new SizeDip(size, size),
            Origin = origin,
            EffectiveInnerRadiusDip = inner,
            EffectiveOuterRadiusDip = outer,
            GlowMarginDip = glowMarginDip,
            Hub = hub,
            Slices = slices
        };
    }

    public HitTestResult HitTest(LayoutGeometryResult layout, PointDip point)
    {
        if (layout.Hub.BackButtonBounds.Contains(point))
        {
            return new HitTestResult(HitRegionKind.BackButton, -1);
        }

        if (layout.Hub.SettingsButtonBounds.Contains(point))
        {
            return new HitTestResult(HitRegionKind.SettingsButton, -1);
        }

        var dx = point.X - layout.Origin.X;
        var dy = point.Y - layout.Origin.Y;
        if (Math.Sqrt((dx * dx) + (dy * dy)) <= layout.EffectiveInnerRadiusDip)
        {
            return new HitTestResult(HitRegionKind.CenterHub, -1);
        }

        foreach (var slice in layout.Slices)
        {
            if (slice.Bounds.Contains(point))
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
        var workDip = monitor.WorkAreaDip;
        var left = workDip.X + ((workDip.Width - layout.CanvasSize.Width) * 0.5);
        var top = workDip.Y + ((workDip.Height - layout.CanvasSize.Height) * 0.5);
        var rectDip = new RectDip(left, top, layout.CanvasSize.Width, layout.CanvasSize.Height);

        var pxX = (int)Math.Round(rectDip.X * monitor.ScaleX);
        var pxY = (int)Math.Round(rectDip.Y * monitor.ScaleY);
        var pxW = (int)Math.Round(rectDip.Width * monitor.ScaleX);
        var pxH = (int)Math.Round(rectDip.Height * monitor.ScaleY);
        var warpPx = new PointPx(
            pxX + (int)Math.Round(layout.Origin.X * monitor.ScaleX),
            pxY + (int)Math.Round(layout.Origin.Y * monitor.ScaleY));

        return new WindowPlacementResult(rectDip, new RectPx(pxX, pxY, pxW, pxH), warpPx);
    }
}
