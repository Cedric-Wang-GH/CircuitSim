using System.Windows;
using CircuitSim.App.Models;

namespace CircuitSim.App.Services;

/// <summary>
/// 无节点铅笔布线的几何支持：分支计数、跨越点识别、端口/导线目标吸附与导线顶点插入。
/// 这里不依赖手动连接点；连接只由落在端口或已有导线上的导线端点形成。
/// </summary>
public static class WiringSupport
{
    public const int MaxBranchArms = 4;

    public static bool SamePoint(Point a, Point b) => SchematicGeometry.SamePoint(a, b);

    /// <summary>统计某点已经接出的导线臂数；端口本身不计为一条臂。</summary>
    public static int CountArmsAt(SchematicDocument document, Point point)
    {
        int arms = 0;
        foreach (var wire in document.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            bool isVertex = false;
            for (int i = 0; i < points.Count; i++)
            {
                if (!SamePoint(points[i], point))
                {
                    continue;
                }
                isVertex = true;
                arms += i == 0 || i == points.Count - 1 ? 1 : 2;
            }
            if (isVertex)
            {
                continue;
            }

            for (int i = 0; i + 1 < points.Count; i++)
            {
                if (SchematicGeometry.PointOnSegmentInterior(point, points[i], points[i + 1]))
                {
                    arms += 2;
                    break;
                }
            }
        }
        return arms;
    }

    /// <summary>
    /// 该点是否是普通跨越点（包括导线自交、拐角落在另一根导线内部等情况）。
    /// 普通跨越点既不能作为新导线的起点，也不能作为终点。
    /// </summary>
    public static bool IsOrdinaryCrossing(SchematicDocument document, Point point)
    {
        int interiorSegments = 0;
        int wiresThroughPoint = 0;

        foreach (var wire in document.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            bool touches = false;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                if (SchematicGeometry.PointOnSegmentInterior(point, points[i], points[i + 1]))
                {
                    interiorSegments++;
                    touches = true;
                }
            }
            if (touches || SchematicGeometry.IsWireVertex(point, wire))
            {
                wiresThroughPoint++;
            }
        }

        if (interiorSegments >= 2)
        {
            return true;
        }
        if (interiorSegments == 1 && wiresThroughPoint > 1)
        {
            // 一根导线从内部经过，另一根导线在此处拐角/端点相接——不是新式 T 节点，按跨越处理。
            return true;
        }

        foreach (var wire in document.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                for (int j = i + 2; j + 1 < points.Count; j++)
                {
                    var intersection = SchematicGeometry.SegmentIntersection(
                        points[i], points[i + 1], points[j], points[j + 1]);
                    if (intersection is not null && SamePoint(intersection.Value, point))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    public static bool TryFindPinTarget(
        SchematicDocument document,
        Point position,
        double tolerance,
        out Point target)
    {
        target = default;
        double best = double.MaxValue;
        bool found = false;
        foreach (var component in document.Components)
        {
            int pinCount = ComponentGeometry.PinCount(component.Type);
            for (int pin = 0; pin < pinCount; pin++)
            {
                Point candidate = ComponentGeometry.GetPinWorld(component, pin);
                double distance = (candidate - position).Length;
                if (distance <= tolerance && distance < best)
                {
                    best = distance;
                    target = candidate;
                    found = true;
                }
            }
        }
        return found;
    }

    /// <summary>查找离鼠标最近的导线网格点；返回值可能落在普通跨越点上，由调用方拒绝。</summary>
    public static bool TryFindWireTarget(
        SchematicDocument document,
        Point position,
        double tolerance,
        out Point target,
        out IReadOnlyList<string> wireIds)
    {
        target = default;
        wireIds = Array.Empty<string>();
        double grid = ComponentGeometry.GridSize;
        double best = double.MaxValue;
        bool found = false;

        foreach (var wire in document.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                Point a = points[i];
                Point b = points[i + 1];
                Point? candidate = null;
                if (SchematicGeometry.IsHorizontal(a, b))
                {
                    double minX = Math.Min(a.X, b.X);
                    double maxX = Math.Max(a.X, b.X);
                    double x = Math.Clamp(Math.Round(position.X / grid) * grid, minX, maxX);
                    candidate = new Point(x, a.Y);
                }
                else if (SchematicGeometry.IsVertical(a, b))
                {
                    double minY = Math.Min(a.Y, b.Y);
                    double maxY = Math.Max(a.Y, b.Y);
                    double y = Math.Clamp(Math.Round(position.Y / grid) * grid, minY, maxY);
                    candidate = new Point(a.X, y);
                }
                if (candidate is null)
                {
                    continue;
                }

                double distance = (candidate.Value - position).Length;
                if (distance <= tolerance && distance < best)
                {
                    best = distance;
                    target = candidate.Value;
                    found = true;
                }
            }
        }

        if (found)
        {
            wireIds = GetWireIdsAtPoint(document, target);
        }
        return found;
    }

    public static IReadOnlyList<string> GetWireIdsAtPoint(SchematicDocument document, Point point)
    {
        var result = new List<string>();
        foreach (var wire in document.Wires)
        {
            if (SchematicGeometry.PointOnWire(point, wire))
            {
                result.Add(wire.Id);
            }
        }
        return result;
    }

    public static bool IsPointOnPin(SchematicDocument document, Point point)
    {
        foreach (var component in document.Components)
        {
            int pinCount = ComponentGeometry.PinCount(component.Type);
            for (int pin = 0; pin < pinCount; pin++)
            {
                if (SamePoint(ComponentGeometry.GetPinWorld(component, pin), point))
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static bool TryInsertVertex(SchematicWire wire, Point point)
    {
        var points = SchematicGeometry.GetPoints(wire);
        if (points.Any(existing => SamePoint(existing, point)))
        {
            return false;
        }
        for (int i = 0; i + 1 < points.Count; i++)
        {
            if (!SchematicGeometry.PointOnSegmentInterior(point, points[i], points[i + 1]))
            {
                continue;
            }
            points.Insert(i + 1, point);
            SchematicGeometry.SetPoints(wire, points);
            return true;
        }
        return false;
    }

    public static void EnsureVerticesAt(SchematicDocument document, Point point)
    {
        foreach (var wire in document.Wires)
        {
            TryInsertVertex(wire, point);
        }
    }

    public static bool OverlapsAnyWire(SchematicDocument document, Point a, Point b)
    {
        foreach (var wire in document.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                if (SchematicGeometry.SegmentsCollinearOverlap(a, b, points[i], points[i + 1]))
                {
                    return true;
                }
            }
        }
        return false;
    }

    public static Point SnapWirePoint(Point position, Point a, Point b)
    {
        double grid = ComponentGeometry.GridSize;
        if (SchematicGeometry.IsHorizontal(a, b))
        {
            double minX = Math.Min(a.X, b.X);
            double maxX = Math.Max(a.X, b.X);
            double x = Math.Clamp(Math.Round(position.X / grid) * grid, minX, maxX);
            return new Point(x, a.Y);
        }
        if (SchematicGeometry.IsVertical(a, b))
        {
            double minY = Math.Min(a.Y, b.Y);
            double maxY = Math.Max(a.Y, b.Y);
            double y = Math.Clamp(Math.Round(position.Y / grid) * grid, minY, maxY);
            return new Point(a.X, y);
        }
        return SchematicGeometry.Snap(position);
    }
}
