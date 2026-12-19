using System.Windows.Media;

namespace SoundScrollHub.UI;

/// <summary>
/// Pure geometric helpers for the 8-petal radial wheel and circular progress dials.
/// </summary>
internal static class RadialGeometry
{
    public static Geometry CreateAnnularSector(
        double center,
        double innerRadius,
        double outerRadius,
        double startAngleDeg,
        double endAngleDeg,
        double cornerRadius = 4.5)
    {
        var sweepDeg = endAngleDeg - startAngleDeg;
        var radialSpan = outerRadius - innerRadius;
        var r = Math.Clamp(cornerRadius, 0.0, radialSpan * 0.35);

        if (r < 0.25 || sweepDeg <= 1.0)
        {
            return CreateSharpAnnularSector(center, innerRadius, outerRadius, startAngleDeg, endAngleDeg);
        }

        var dOuterDeg = Math.Min((r / outerRadius) * (180.0 / Math.PI), sweepDeg * 0.32);
        var dInnerDeg = Math.Min((r / innerRadius) * (180.0 / Math.PI), sweepDeg * 0.32);

        var outerStartCorner = PolarToCartesian(center, outerRadius, startAngleDeg);
        var outerEndCorner = PolarToCartesian(center, outerRadius, endAngleDeg);
        var innerEndCorner = PolarToCartesian(center, innerRadius, endAngleDeg);
        var innerStartCorner = PolarToCartesian(center, innerRadius, startAngleDeg);

        var outerArcStart = PolarToCartesian(center, outerRadius, startAngleDeg + dOuterDeg);
        var outerArcEnd = PolarToCartesian(center, outerRadius, endAngleDeg - dOuterDeg);
        var endLineStart = PolarToCartesian(center, outerRadius - r, endAngleDeg);
        var endLineEnd = PolarToCartesian(center, innerRadius + r, endAngleDeg);
        var innerArcStart = PolarToCartesian(center, innerRadius, endAngleDeg - dInnerDeg);
        var innerArcEnd = PolarToCartesian(center, innerRadius, startAngleDeg + dInnerDeg);
        var startLineStart = PolarToCartesian(center, innerRadius + r, startAngleDeg);
        var startLineEnd = PolarToCartesian(center, outerRadius - r, startAngleDeg);

        var isOuterLargeArc = (sweepDeg - (2.0 * dOuterDeg)) > 180.0;
        var isInnerLargeArc = (sweepDeg - (2.0 * dInnerDeg)) > 180.0;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(outerArcStart, isFilled: true, isClosed: true);
            ctx.ArcTo(
                outerArcEnd,
                new System.Windows.Size(outerRadius, outerRadius),
                0,
                isOuterLargeArc,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: true);
            ctx.QuadraticBezierTo(outerEndCorner, endLineStart, isStroked: true, isSmoothJoin: true);
            ctx.LineTo(endLineEnd, isStroked: true, isSmoothJoin: true);
            ctx.QuadraticBezierTo(innerEndCorner, innerArcStart, isStroked: true, isSmoothJoin: true);
            ctx.ArcTo(
                innerArcEnd,
                new System.Windows.Size(innerRadius, innerRadius),
                0,
                isInnerLargeArc,
                SweepDirection.Counterclockwise,
                isStroked: true,
                isSmoothJoin: true);
            ctx.QuadraticBezierTo(innerStartCorner, startLineStart, isStroked: true, isSmoothJoin: true);
            ctx.LineTo(startLineEnd, isStroked: true, isSmoothJoin: true);
            ctx.QuadraticBezierTo(outerStartCorner, outerArcStart, isStroked: true, isSmoothJoin: true);
        }

        geometry.Freeze();
        return geometry;
    }

    private static Geometry CreateSharpAnnularSector(
        double center,
        double innerRadius,
        double outerRadius,
        double startAngleDeg,
        double endAngleDeg)
    {
        var outerStart = PolarToCartesian(center, outerRadius, startAngleDeg);
        var outerEnd = PolarToCartesian(center, outerRadius, endAngleDeg);
        var innerEnd = PolarToCartesian(center, innerRadius, endAngleDeg);
        var innerStart = PolarToCartesian(center, innerRadius, startAngleDeg);

        var isLargeArc = (endAngleDeg - startAngleDeg) > 180.0;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(outerStart, isFilled: true, isClosed: true);
            ctx.ArcTo(
                outerEnd,
                new System.Windows.Size(outerRadius, outerRadius),
                0,
                isLargeArc,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
            ctx.LineTo(innerEnd, isStroked: true, isSmoothJoin: false);
            ctx.ArcTo(
                innerStart,
                new System.Windows.Size(innerRadius, innerRadius),
                0,
                isLargeArc,
                SweepDirection.Counterclockwise,
                isStroked: true,
                isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    public static Geometry CreateArc(double center, double radius, double startAngleDeg, double endAngleDeg)
    {
        var start = PolarToCartesian(center, radius, startAngleDeg);
        var end = PolarToCartesian(center, radius, endAngleDeg);
        var isLargeArc = (endAngleDeg - startAngleDeg) > 180.0;

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(start, isFilled: false, isClosed: false);
            ctx.ArcTo(
                end,
                new System.Windows.Size(radius, radius),
                0,
                isLargeArc,
                SweepDirection.Clockwise,
                isStroked: true,
                isSmoothJoin: false);
        }

        geometry.Freeze();
        return geometry;
    }

    public static System.Windows.Point PolarToCartesian(double center, double radius, double angleDeg)
    {
        var rad = angleDeg * Math.PI / 180.0;
        return new System.Windows.Point(
            center + (radius * Math.Cos(rad)),
            center + (radius * Math.Sin(rad)));
    }
}
