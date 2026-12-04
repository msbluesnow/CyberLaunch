using System.Windows;
using System.Windows.Media;
using CyberLaunch.Core.Config;

namespace CyberLaunch.App.Overlay.Controls;

/// <summary>
/// Provides frozen 24x24 vector <see cref="StreamGeometry"/> icons for built-in actions,
/// system commands, and overlay chrome controls with zero allocation during render.
/// </summary>
public static class BuiltInVectorIcons
{
    public static StreamGeometry EmptyPlus { get; } = Create(ctx =>
    {
        Line(ctx, 12, 5.5, 12, 18.5);
        Line(ctx, 5.5, 12, 18.5, 12);
    });

    public static StreamGeometry BackArrow { get; } = Create(ctx =>
    {
        Line(ctx, 19, 12, 5.5, 12);
        Polyline(ctx, false, (11, 6.5), (5.5, 12), (11, 17.5));
    });

    public static StreamGeometry ChevronRight { get; } = Create(ctx =>
    {
        Polyline(ctx, false, (9, 6.5), (15, 12), (9, 17.5));
    });

    public static StreamGeometry SettingsGear { get; } = Create(ctx =>
    {
        // 8-tooth gear contour around (12, 12)
        const double cx = 12;
        const double cy = 12;
        const double rOuter = 9.2;
        const double rInner = 6.9;
        const int teeth = 8;

        var points = new List<Point>(teeth * 4);
        for (var i = 0; i < teeth; i++)
        {
            var baseAngle = i * (2 * Math.PI / teeth);
            var step = 2 * Math.PI / teeth;
            points.Add(Polar(cx, cy, rInner, baseAngle - step * 0.34));
            points.Add(Polar(cx, cy, rOuter, baseAngle - step * 0.17));
            points.Add(Polar(cx, cy, rOuter, baseAngle + step * 0.17));
            points.Add(Polar(cx, cy, rInner, baseAngle + step * 0.34));
        }

        ctx.BeginFigure(points[0], isFilled: false, isClosed: true);
        ctx.PolyLineTo(points.Skip(1).ToArray(), isStroked: true, isSmoothJoin: true);
        Circle(ctx, cx, cy, 3.0);
    });

    public static StreamGeometry LaunchApp { get; } = Create(ctx =>
    {
        RoundedRect(ctx, 3.5, 4.5, 17, 15, 2.5);
        Line(ctx, 3.5, 9.0, 20.5, 9.0);
        Line(ctx, 9.5, 16.5, 15.5, 11.5);
        Polyline(ctx, false, (11.5, 11.5), (15.5, 11.5), (15.5, 15.5));
    });

    public static StreamGeometry OpenFolder { get; } = Create(ctx =>
    {
        Polyline(ctx, true,
            (3.0, 6.5),
            (9.2, 6.5),
            (11.4, 9.0),
            (21.0, 9.0),
            (21.0, 18.5),
            (3.0, 18.5));
    });

    public static StreamGeometry OpenUrl { get; } = Create(ctx =>
    {
        Circle(ctx, 12, 12, 8.5);
        Line(ctx, 3.5, 12, 20.5, 12);
        // Left meridian arc
        ctx.BeginFigure(new Point(12, 3.5), false, false);
        ctx.ArcTo(new Point(12, 20.5), new Size(4.2, 8.5), 0, false, SweepDirection.Counterclockwise, true, false);
        // Right meridian arc
        ctx.BeginFigure(new Point(12, 3.5), false, false);
        ctx.ArcTo(new Point(12, 20.5), new Size(4.2, 8.5), 0, false, SweepDirection.Clockwise, true, false);
    });

    public static StreamGeometry Submenu { get; } = Create(ctx =>
    {
        RoundedRect(ctx, 4, 4, 6.5, 6.5, 1.5);
        RoundedRect(ctx, 13.5, 4, 6.5, 6.5, 1.5);
        RoundedRect(ctx, 4, 13.5, 6.5, 6.5, 1.5);
        RoundedRect(ctx, 13.5, 13.5, 6.5, 6.5, 1.5);
    });

    public static StreamGeometry SendShortcut { get; } = Create(ctx =>
    {
        RoundedRect(ctx, 3, 5.5, 18, 13, 2.5);
        Line(ctx, 6.5, 10, 8.5, 10);
        Line(ctx, 11, 10, 13, 10);
        Line(ctx, 15.5, 10, 17.5, 10);
        Line(ctx, 7.5, 14.5, 16.5, 14.5);
    });

    public static StreamGeometry SystemLock { get; } = Create(ctx =>
    {
        RoundedRect(ctx, 5.5, 10.5, 13, 9.5, 2.0);
        ctx.BeginFigure(new Point(8.5, 10.5), false, false);
        ctx.LineTo(new Point(8.5, 7.5), true, false);
        ctx.ArcTo(new Point(15.5, 7.5), new Size(3.5, 3.5), 0, false, SweepDirection.Clockwise, true, false);
        ctx.LineTo(new Point(15.5, 10.5), true, false);
        Line(ctx, 12, 14.0, 12, 16.5);
    });

    public static StreamGeometry SystemSleep { get; } = Create(ctx =>
    {
        ctx.BeginFigure(new Point(14.8, 4.2), false, true);
        ctx.ArcTo(new Point(19.8, 15.6), new Size(8.2, 8.2), 0, true, SweepDirection.Counterclockwise, true, false);
        ctx.ArcTo(new Point(14.8, 4.2), new Size(6.4, 6.4), 0, false, SweepDirection.Clockwise, true, false);
    });

    public static StreamGeometry SystemTaskManager { get; } = Create(ctx =>
    {
        RoundedRect(ctx, 3.5, 4.5, 17, 15, 2.2);
        Polyline(ctx, false,
            (5.5, 13.0),
            (8.2, 13.0),
            (10.3, 8.2),
            (13.2, 16.2),
            (15.6, 11.2),
            (17.0, 13.0),
            (18.5, 13.0));
    });

    public static StreamGeometry SystemWindowsSettings { get; } = Create(ctx =>
    {
        Line(ctx, 4.5, 7.5, 19.5, 7.5);
        Circle(ctx, 9.0, 7.5, 1.8);
        Line(ctx, 4.5, 12.0, 19.5, 12.0);
        Circle(ctx, 15.0, 12.0, 1.8);
        Line(ctx, 4.5, 16.5, 19.5, 16.5);
        Circle(ctx, 10.5, 16.5, 1.8);
    });

    public static StreamGeometry SystemRunDialog { get; } = Create(ctx =>
    {
        RoundedRect(ctx, 3.5, 5.0, 17, 14, 2.2);
        Polyline(ctx, false, (7.0, 9.5), (10.5, 12.0), (7.0, 14.5));
        Line(ctx, 12.5, 14.5, 17.0, 14.5);
    });

    public static StreamGeometry SystemRestartExplorer { get; } = Create(ctx =>
    {
        ctx.BeginFigure(new Point(17.5, 8.5), false, false);
        ctx.ArcTo(new Point(5.8, 13.8), new Size(7.2, 7.2), 0, true, SweepDirection.Counterclockwise, true, false);
        Polyline(ctx, false, (14.2, 8.5), (17.5, 8.5), (17.5, 5.2));

        ctx.BeginFigure(new Point(6.5, 15.5), false, false);
        ctx.ArcTo(new Point(18.2, 10.2), new Size(7.2, 7.2), 0, true, SweepDirection.Counterclockwise, true, false);
        Polyline(ctx, false, (9.8, 15.5), (6.5, 15.5), (6.5, 18.8));
    });

    public static StreamGeometry GetIconForSlice(SliceItem? item)
    {
        if (item is null)
        {
            return EmptyPlus;
        }

        return item.ActionType switch
        {
            ActionType.Empty => EmptyPlus,
            ActionType.OpenFolder => OpenFolder,
            ActionType.OpenUrl => OpenUrl,
            ActionType.Submenu => Submenu,
            ActionType.SendShortcut => SendShortcut,
            ActionType.SystemCommand => GetSystemCommandIcon(item.Target),
            ActionType.LaunchApp => LaunchApp,
            _ => LaunchApp
        };
    }

    public static StreamGeometry GetSystemCommandIcon(string? target)
    {
        if (Enum.TryParse<SystemCommandKind>(target, ignoreCase: true, out var kind))
        {
            return kind switch
            {
                SystemCommandKind.Lock => SystemLock,
                SystemCommandKind.Sleep => SystemSleep,
                SystemCommandKind.TaskManager => SystemTaskManager,
                SystemCommandKind.OpenWindowsSettings => SystemWindowsSettings,
                SystemCommandKind.RunDialog => SystemRunDialog,
                SystemCommandKind.RestartExplorer => SystemRestartExplorer,
                _ => SettingsGear
            };
        }

        return SettingsGear;
    }

    private static StreamGeometry Create(Action<StreamGeometryContext> build)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            build(ctx);
        }

        geometry.Freeze();
        return geometry;
    }

    private static void Line(StreamGeometryContext ctx, double x1, double y1, double x2, double y2)
    {
        ctx.BeginFigure(new Point(x1, y1), isFilled: false, isClosed: false);
        ctx.LineTo(new Point(x2, y2), isStroked: true, isSmoothJoin: false);
    }

    private static void Polyline(StreamGeometryContext ctx, bool closed, params (double X, double Y)[] pts)
    {
        if (pts.Length == 0)
        {
            return;
        }

        ctx.BeginFigure(new Point(pts[0].X, pts[0].Y), isFilled: false, isClosed: closed);
        for (var i = 1; i < pts.Length; i++)
        {
            ctx.LineTo(new Point(pts[i].X, pts[i].Y), isStroked: true, isSmoothJoin: true);
        }
    }

    private static void Circle(StreamGeometryContext ctx, double cx, double cy, double r)
    {
        ctx.BeginFigure(new Point(cx - r, cy), isFilled: false, isClosed: true);
        ctx.ArcTo(new Point(cx + r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        ctx.ArcTo(new Point(cx - r, cy), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
    }

    private static void RoundedRect(StreamGeometryContext ctx, double x, double y, double w, double h, double r)
    {
        r = Math.Min(r, Math.Min(w, h) * 0.5);
        ctx.BeginFigure(new Point(x + r, y), isFilled: false, isClosed: true);
        ctx.LineTo(new Point(x + w - r, y), true, false);
        ctx.ArcTo(new Point(x + w, y + r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        ctx.LineTo(new Point(x + w, y + h - r), true, false);
        ctx.ArcTo(new Point(x + w - r, y + h), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        ctx.LineTo(new Point(x + r, y + h), true, false);
        ctx.ArcTo(new Point(x, y + h - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
        ctx.LineTo(new Point(x, y + r), true, false);
        ctx.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
    }

    private static Point Polar(double cx, double cy, double radius, double angleRad) =>
        new(cx + (radius * Math.Sin(angleRad)), cy - (radius * Math.Cos(angleRad)));
}
