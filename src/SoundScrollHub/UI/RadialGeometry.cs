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
