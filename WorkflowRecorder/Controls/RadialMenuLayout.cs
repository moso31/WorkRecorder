using System.Windows;
using System.Windows.Media;

namespace WorkflowRecorder.Controls;

// 所有坐标以节点中心为原点，角度在屏幕上顺时针增加。
internal readonly record struct RadialSector(double InnerRadius, double OuterRadius, double StartAngle, double EndAngle)
{
    public double MidAngle => (StartAngle + EndAngle) / 2;
    public Point LabelCenter => Polar((InnerRadius + OuterRadius) / 2, MidAngle);
    public Point Hinge => Polar(InnerRadius, MidAngle);

    public static Point Polar(double radius, double angle)
    {
        double radians = angle * Math.PI / 180;
        return new Point(radius * Math.Cos(radians), radius * Math.Sin(radians));
    }

    public StreamGeometry CreateGeometry(double cornerRadius)
    {
        double span = EndAngle - StartAngle;
        double corner = Math.Min(cornerRadius, (OuterRadius - InnerRadius) / 2);
        if (span < 180 && corner > 0)
        {
            // 限制窄扇区的倒角，使同一圆弧两端的切点不会交叉。
            double sinHalf = Math.Sin(span * Math.PI / 360);
            corner = Math.Min(corner, Math.Min(OuterRadius * sinHalf / (1 + sinHalf),
                InnerRadius * sinHalf / (1 - sinHalf)));
        }

        // 倒角圆心到径向边的距离为 corner，到共同圆心的距离分别为 R-c 和 r+c。
        double outerCenter = OuterRadius - corner;
        double innerCenter = InnerRadius + corner;
        double outerTrim = Math.Asin(corner / outerCenter) * 180 / Math.PI;
        double innerTrim = Math.Asin(corner / innerCenter) * 180 / Math.PI;
        double outerEdge = Math.Sqrt(outerCenter * outerCenter - corner * corner);
        double innerEdge = Math.Sqrt(innerCenter * innerCenter - corner * corner);

        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        var first = Polar(OuterRadius, StartAngle + outerTrim);
        path.BeginFigure(first, isFilled: true, isClosed: true);
        path.ArcTo(Polar(OuterRadius, EndAngle - outerTrim), new Size(OuterRadius, OuterRadius),
            0, span - 2 * outerTrim > 180, SweepDirection.Clockwise, true, true);
        CornerTo(Polar(outerEdge, EndAngle));
        path.LineTo(Polar(innerEdge, EndAngle), true, true);
        CornerTo(Polar(InnerRadius, EndAngle - innerTrim));
        path.ArcTo(Polar(InnerRadius, StartAngle + innerTrim), new Size(InnerRadius, InnerRadius),
            0, span - 2 * innerTrim > 180, SweepDirection.Counterclockwise, true, true);
        CornerTo(Polar(innerEdge, StartAngle));
        path.LineTo(Polar(outerEdge, StartAngle), true, true);
        CornerTo(first);
        return geometry;

        void CornerTo(Point end)
        {
            if (corner > 0)
                path.ArcTo(end, new Size(corner, corner), 0, false, SweepDirection.Clockwise, true, true);
        }
    }
}

internal static class RadialMenuLayout
{
    public static double RingRadius(Size cardSize, Rect content)
    {
        double x = Math.Max(Math.Abs(content.Left), Math.Abs(content.Right));
        double y = Math.Max(Math.Abs(content.Top), Math.Abs(content.Bottom));
        double cardRadius = Math.Max(cardSize.Width, cardSize.Height) / 2 + 12;
        double contentRadius = Math.Sqrt(x * x + y * y) + 4;
        return Math.Max(46, Math.Max(cardRadius, contentRadius));
    }

    public static RadialSector[] RootSectors(double ringRadius, int count)
    {
        double span = count switch { 2 => 84, 3 => 114, 4 => 140, _ => 158 };
        double inner = ringRadius + 5;
        return Divide(inner, inner + 62, -span / 2, span, 3, count);
    }

    public static RadialSector[] SubmenuSectors(RadialSector parent, int count)
    {
        double inner = parent.OuterRadius + 5;
        double outer = inner + 74;
        const double gap = 2.4;
        double angle = Math.Clamp(38 / ((inner + outer) / 2) * 180 / Math.PI, 17.5, 28);
        double span = count * angle + (count - 1) * gap;
        double start = Math.Clamp(parent.MidAngle - span / 2, -104, 104 - span);
        return Divide(inner, outer, start, span, gap, count);
    }

    private static RadialSector[] Divide(double inner, double outer, double start, double span, double gap, int count)
    {
        var sectors = new RadialSector[count];
        double sweep = (span - gap * (count - 1)) / count;
        for (int i = 0; i < count; i++)
        {
            double angle = start + i * (sweep + gap);
            sectors[i] = new RadialSector(inner, outer, angle, angle + sweep);
        }
        return sectors;
    }
}
