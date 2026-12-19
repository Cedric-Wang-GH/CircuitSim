using System.Windows;
using CircuitSim.App.Models;

namespace CircuitSim.App.Services;

/// <summary>导线折线与连接点的纯几何工具。</summary>
public static class SchematicGeometry
{
    public const double Epsilon = 1e-6;

    public static Point ToPoint(WirePoint point) => new(point.X, point.Y);

    public static WirePoint ToWirePoint(Point point) => new(point.X, point.Y);

    public static bool NearlyEqual(double a, double b, double epsilon = Epsilon) =>
        Math.Abs(a - b) <= epsilon;

    public static bool SamePoint(Point a, Point b, double epsilon = Epsilon) =>
        NearlyEqual(a.X, b.X, epsilon) && NearlyEqual(a.Y, b.Y, epsilon);

    public static Point Snap(Point point, double grid = ComponentGeometry.GridSize) =>
        new(Math.Round(point.X / grid) * grid, Math.Round(point.Y / grid) * grid);

    public static List<Point> GetPoints(SchematicWire wire)
    {
        var points = new List<Point>();
        if (wire.Points is null)
        {
            return points;
        }
        foreach (var point in wire.Points)
        {
            points.Add(new Point(point.X, point.Y));
        }
        return points;
    }

    public static void SetPoints(SchematicWire wire, IEnumerable<Point> points)
    {
        wire.Points = points.Select(point => new WirePoint(point.X, point.Y)).ToList();
    }

    /// <summary>去除相邻重复点与共线的中间点。</summary>
    public static List<Point> Normalize(IEnumerable<Point> source)
    {
        var result = new List<Point>();
        foreach (var raw in source)
        {
            Point point = raw;
            if (result.Count > 0 && SamePoint(result[^1], point))
            {
                continue;
            }

            while (result.Count >= 2)
            {
                Point a = result[^2];
                Point b = result[^1];
                bool collinearHorizontal =
                    NearlyEqual(a.Y, b.Y) && NearlyEqual(b.Y, point.Y);
                bool collinearVertical =
                    NearlyEqual(a.X, b.X) && NearlyEqual(b.X, point.X);
                if (!collinearHorizontal && !collinearVertical)
                {
                    break;
                }
                result.RemoveAt(result.Count - 1);
            }
            result.Add(point);
        }
        return result;
    }

    /// <summary>去重并压缩共线点，但保留 protectedPoints 中的点（例如分支节点/固定锚点）。</summary>
    public static List<Point> NormalizePreserving(
        IEnumerable<Point> source,
        IEnumerable<Point> protectedPoints)
    {
        var protectedList = protectedPoints.ToList();
        bool IsProtected(Point point) =>
            protectedList.Any(item => SamePoint(item, point));

        var result = new List<Point>();
        foreach (var raw in source)
        {
            Point point = raw;
            if (result.Count > 0 && SamePoint(result[^1], point))
            {
                continue;
            }

            while (result.Count >= 2)
            {
                Point a = result[^2];
                Point b = result[^1];
                bool collinearHorizontal =
                    NearlyEqual(a.Y, b.Y) && NearlyEqual(b.Y, point.Y);
                bool collinearVertical =
                    NearlyEqual(a.X, b.X) && NearlyEqual(b.X, point.X);
                if ((!collinearHorizontal && !collinearVertical) || IsProtected(b))
                {
                    break;
                }
                result.RemoveAt(result.Count - 1);
            }
            result.Add(point);
        }
        return result;
    }

    public static IEnumerable<(Point A, Point B)> GetSegments(IReadOnlyList<Point> points)
    {
        for (int i = 0; i + 1 < points.Count; i++)
        {
            yield return (points[i], points[i + 1]);
        }
    }

    public static IEnumerable<(Point A, Point B)> GetSegments(SchematicWire wire) =>
        GetSegments(GetPoints(wire));

    public static bool IsHorizontal(Point a, Point b) => NearlyEqual(a.Y, b.Y);
    public static bool IsVertical(Point a, Point b) => NearlyEqual(a.X, b.X);

    public static bool PointOnSegment(Point point, Point a, Point b, double epsilon = Epsilon)
    {
        if (IsHorizontal(a, b))
        {
            return NearlyEqual(point.Y, a.Y, epsilon) &&
                   point.X >= Math.Min(a.X, b.X) - epsilon &&
                   point.X <= Math.Max(a.X, b.X) + epsilon;
        }
        if (IsVertical(a, b))
        {
            return NearlyEqual(point.X, a.X, epsilon) &&
                   point.Y >= Math.Min(a.Y, b.Y) - epsilon &&
                   point.Y <= Math.Max(a.Y, b.Y) + epsilon;
        }

        // 非正交线段（正常不会出现）使用通用公式兜底。
        double cross = (b.X - a.X) * (point.Y - a.Y) - (b.Y - a.Y) * (point.X - a.X);
        if (Math.Abs(cross) > epsilon)
        {
            return false;
        }
        double dot = (point.X - a.X) * (b.X - a.X) + (point.Y - a.Y) * (b.Y - a.Y);
        double lengthSquared = (b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y);
        return lengthSquared > 0 && dot >= -epsilon && dot <= lengthSquared + epsilon;
    }

    public static bool PointOnSegmentInterior(Point point, Point a, Point b, double epsilon = Epsilon)
    {
        if (!PointOnSegment(point, a, b, epsilon))
        {
            return false;
        }
        return !SamePoint(point, a, epsilon) && !SamePoint(point, b, epsilon);
    }

    public static bool PointOnWire(Point point, SchematicWire wire, double epsilon = Epsilon)
    {
        var points = GetPoints(wire);
        for (int i = 0; i + 1 < points.Count; i++)
        {
            if (PointOnSegment(point, points[i], points[i + 1], epsilon))
            {
                return true;
            }
        }
        return false;
    }

    public static bool PointOnWireInterior(Point point, SchematicWire wire)
    {
        var points = GetPoints(wire);
        for (int i = 0; i + 1 < points.Count; i++)
        {
            if (PointOnSegmentInterior(point, points[i], points[i + 1]))
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsWireVertex(Point point, SchematicWire wire)
    {
        foreach (var vertex in GetPoints(wire))
        {
            if (SamePoint(vertex, point))
            {
                return true;
            }
        }
        return false;
    }

    public static int FindVertexIndex(IReadOnlyList<Point> points, Point point)
    {
        for (int i = 0; i < points.Count; i++)
        {
            if (SamePoint(points[i], point))
            {
                return i;
            }
        }
        return -1;
    }

    public static double DistancePointToSegment(Point point, Point a, Point b)
    {
        double dx = b.X - a.X;
        double dy = b.Y - a.Y;
        if (Math.Abs(dx) < 1e-9 && Math.Abs(dy) < 1e-9)
        {
            return (point - a).Length;
        }
        double t = ((point.X - a.X) * dx + (point.Y - a.Y) * dy) / (dx * dx + dy * dy);
        t = Math.Max(0, Math.Min(1, t));
        var projection = new Point(a.X + t * dx, a.Y + t * dy);
        return (point - projection).Length;
    }

    public static double DistancePointToWire(Point point, SchematicWire wire)
    {
        double best = double.MaxValue;
        var points = GetPoints(wire);
        for (int i = 0; i + 1 < points.Count; i++)
        {
            best = Math.Min(best, DistancePointToSegment(point, points[i], points[i + 1]));
        }
        return best;
    }

    /// <summary>两条线段的交点（仅处理水平/垂直线段；共线时返回 null）。</summary>
    public static Point? SegmentIntersection(Point a, Point b, Point c, Point d)
    {
        bool firstHorizontal = IsHorizontal(a, b);
        bool firstVertical = IsVertical(a, b);
        bool secondHorizontal = IsHorizontal(c, d);
        bool secondVertical = IsVertical(c, d);

        if (firstHorizontal && secondHorizontal)
        {
            return null;
        }
        if (firstVertical && secondVertical)
        {
            return null;
        }

        Point horizontalStart, horizontalEnd, verticalStart, verticalEnd;
        if (firstHorizontal && secondVertical)
        {
            horizontalStart = a;
            horizontalEnd = b;
            verticalStart = c;
            verticalEnd = d;
        }
        else if (firstVertical && secondHorizontal)
        {
            horizontalStart = c;
            horizontalEnd = d;
            verticalStart = a;
            verticalEnd = b;
        }
        else
        {
            return null;
        }

        var intersection = new Point(verticalStart.X, horizontalStart.Y);
        double minX = Math.Min(horizontalStart.X, horizontalEnd.X) - Epsilon;
        double maxX = Math.Max(horizontalStart.X, horizontalEnd.X) + Epsilon;
        double minY = Math.Min(verticalStart.Y, verticalEnd.Y) - Epsilon;
        double maxY = Math.Max(verticalStart.Y, verticalEnd.Y) + Epsilon;
        if (intersection.X < minX || intersection.X > maxX || intersection.Y < minY || intersection.Y > maxY)
        {
            return null;
        }
        return intersection;
    }

    public static bool SegmentsCollinearOverlap(Point a, Point b, Point c, Point d)
    {
        if (IsHorizontal(a, b) && IsHorizontal(c, d) && NearlyEqual(a.Y, c.Y))
        {
            double left = Math.Max(Math.Min(a.X, b.X), Math.Min(c.X, d.X));
            double right = Math.Min(Math.Max(a.X, b.X), Math.Max(c.X, d.X));
            return right - left > Epsilon;
        }
        if (IsVertical(a, b) && IsVertical(c, d) && NearlyEqual(a.X, c.X))
        {
            double top = Math.Max(Math.Min(a.Y, b.Y), Math.Min(c.Y, d.Y));
            double bottom = Math.Min(Math.Max(a.Y, b.Y), Math.Max(c.Y, d.Y));
            return bottom - top > Epsilon;
        }
        return false;
    }

    public static bool PointInRect(Rect rect, Point point, double epsilon = Epsilon) =>
        point.X >= rect.Left - epsilon && point.X <= rect.Right + epsilon &&
        point.Y >= rect.Top - epsilon && point.Y <= rect.Bottom + epsilon;

    public static bool SegmentIntersectsRect(Point a, Point b, Rect rect)
    {
        // 线段与矩形（含边界）是否相交；只用于正交网格路径的边缘检查。
        Rect segmentBounds = new(
            Math.Min(a.X, b.X), Math.Min(a.Y, b.Y),
            Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        Rect inflated = new(rect.X, rect.Y, rect.Width, rect.Height);
        // 先做包围盒快速排除（允许与矩形边界接触）。
        if (segmentBounds.Right < inflated.Left - Epsilon ||
            segmentBounds.Left > inflated.Right + Epsilon ||
            segmentBounds.Bottom < inflated.Top - Epsilon ||
            segmentBounds.Top > inflated.Bottom + Epsilon)
        {
            return false;
        }

        if (IsHorizontal(a, b))
        {
            double y = a.Y;
            if (y < inflated.Top - Epsilon || y > inflated.Bottom + Epsilon)
            {
                return false;
            }
            double left = Math.Max(Math.Min(a.X, b.X), inflated.Left);
            double right = Math.Min(Math.Max(a.X, b.X), inflated.Right);
            return right >= left - Epsilon;
        }
        if (IsVertical(a, b))
        {
            double x = a.X;
            if (x < inflated.Left - Epsilon || x > inflated.Right + Epsilon)
            {
                return false;
            }
            double top = Math.Max(Math.Min(a.Y, b.Y), inflated.Top);
            double bottom = Math.Min(Math.Max(a.Y, b.Y), inflated.Bottom);
            return bottom >= top - Epsilon;
        }

        return SegmentIntersectsRectIterative(a, b, inflated);
    }

    private static bool SegmentIntersectsRectIterative(Point a, Point b, Rect rect)
    {
        // 非正交线段兜底：采样近似。
        for (int i = 0; i <= 50; i++)
        {
            double t = i / 50.0;
            Point point = new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
            if (PointInRect(rect, point))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 从折线起点开始，沿路径前进指定距离，返回剩余折线；若距离耗尽全部路径则返回空列表。
    /// </summary>
    public static List<Point> TrimStart(IReadOnlyList<Point> points, double distance)
    {
        var normalized = Normalize(points);
        if (normalized.Count < 2)
        {
            return normalized;
        }
        double remaining = distance;
        for (int i = 0; i + 1 < normalized.Count; i++)
        {
            Point a = normalized[i];
            Point b = normalized[i + 1];
            double length = (b - a).Length;
            if (length < Epsilon)
            {
                continue;
            }
            if (remaining >= length - Epsilon)
            {
                remaining -= length;
                continue;
            }
            if (remaining <= Epsilon)
            {
                return normalized.Skip(i).ToList();
            }

            double t = remaining / length;
            var newStart = new Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
            var result = new List<Point> { newStart };
            result.AddRange(normalized.Skip(i + 1));
            return Normalize(result);
        }
        return new List<Point>();
    }

    /// <summary>
    /// 在某个点把折线拆成从该点出发的臂（最多两条）。点的位置可以是端点、拐角或线段内部。
    /// </summary>
    public static List<List<Point>> SplitAtPoint(IReadOnlyList<Point> points, Point splitPoint)
    {
        var normalized = Normalize(points);
        var arms = new List<List<Point>>();
        if (normalized.Count == 0)
        {
            return arms;
        }
        if (SamePoint(normalized[0], splitPoint))
        {
            arms.Add(normalized);
            return arms;
        }
        if (SamePoint(normalized[^1], splitPoint))
        {
            var reversed = normalized.ToList();
            reversed.Reverse();
            arms.Add(reversed);
            return arms;
        }

        for (int i = 1; i < normalized.Count - 1; i++)
        {
            if (SamePoint(normalized[i], splitPoint))
            {
                arms.Add(normalized.Skip(i).ToList());
                var left = normalized.Take(i + 1).ToList();
                left.Reverse();
                arms.Add(left);
                return arms;
            }
        }

        for (int i = 0; i + 1 < normalized.Count; i++)
        {
            if (!PointOnSegmentInterior(splitPoint, normalized[i], normalized[i + 1]))
            {
                continue;
            }

            var right = new List<Point> { splitPoint };
            right.AddRange(normalized.Skip(i + 1));
            arms.Add(Normalize(right));

            var left = new List<Point> { splitPoint };
            left.AddRange(normalized.Take(i + 1).Reverse());
            arms.Add(Normalize(left));
            return arms;
        }

        return arms;
    }

    /// <summary>点在折线上的路径距离（从起点算起）；不在折线上返回 -1。</summary>
    public static double DistanceAlongWireToPoint(SchematicWire wire, Point point)
    {
        var points = Normalize(GetPoints(wire));
        double distance = 0;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            Point a = points[i];
            Point b = points[i + 1];
            double length = (b - a).Length;
            if (PointOnSegment(point, a, b))
            {
                if (SamePoint(point, a))
                {
                    return distance;
                }
                if (SamePoint(point, b))
                {
                    return distance + length;
                }
                if (IsHorizontal(a, b))
                {
                    return distance + Math.Abs(point.X - a.X);
                }
                if (IsVertical(a, b))
                {
                    return distance + Math.Abs(point.Y - a.Y);
                }
            }
            distance += length;
        }
        return -1;
    }
}
