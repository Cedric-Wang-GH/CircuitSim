using System.Windows;
using CircuitSim.App.Models;

namespace CircuitSim.App.Services;

public enum ConnectionPointAction
{
    None,
    Delete,
    Disconnect,
}

/// <summary>某个几何点上的连接点信息。</summary>
public sealed class ConnectionNode
{
    public Point Position { get; init; }

    public bool IsPin { get; set; }

    public bool HasManual { get; set; }

    public bool HasPort { get; set; }

    public int ArmCount { get; set; }

    public List<string> WireIds { get; } = new();

    public List<SchematicConnectionPoint> Markers { get; } = new();

    public ConnectionPointAction Action { get; set; }

    public bool ShowsDot => IsPin || HasManual || HasPort || ArmCount >= 3;

    public string ActionText => Action == ConnectionPointAction.Disconnect ? "断开" : "删除";

    public bool ActionEnabled => Action != ConnectionPointAction.None;
}

/// <summary>
/// 从导线几何中汇总连接点：引脚、导线顶点（拐角/端点）、手动连接点、端口。
/// 分支数按从该点引出的导线臂数计算。
/// </summary>
public static class ConnectionPointAnalyzer
{
    public static List<ConnectionNode> Analyze(SchematicDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var nodes = new Dictionary<PointKey, ConnectionNode>();
        var wires = document.Wires ?? new List<SchematicWire>();

        ConnectionNode GetNode(Point point)
        {
            var key = PointKey.From(point);
            if (!nodes.TryGetValue(key, out var node))
            {
                node = new ConnectionNode { Position = point };
                nodes[key] = node;
            }
            return node;
        }

        // 导线顶点（端点/拐角）贡献分支臂。
        var normalizedWires = new List<(SchematicWire Wire, List<Point> Points)>();
        foreach (var wire in wires)
        {
            // 保留插入的共线顶点：智能布线会在目标导线中插入顶点来形成节点。
            var points = SchematicGeometry.GetPoints(wire);
            normalizedWires.Add((wire, points));
            for (int i = 0; i < points.Count; i++)
            {
                var node = GetNode(points[i]);
                if (!node.WireIds.Contains(wire.Id))
                {
                    node.WireIds.Add(wire.Id);
                }
                node.ArmCount += i == 0 || i == points.Count - 1 ? 1 : 2;
            }
        }

        // 引脚。
        foreach (var component in document.Components ?? new List<SchematicComponent>())
        {
            int pinCount = ComponentGeometry.PinCount(component.Type);
            for (int pin = 0; pin < pinCount; pin++)
            {
                var node = GetNode(ComponentGeometry.GetPinWorld(component, pin));
                node.IsPin = true;
            }
        }

        // 手动连接点与端口。
        foreach (var connectionPoint in document.ConnectionPoints ?? new List<SchematicConnectionPoint>())
        {
            var node = GetNode(new Point(connectionPoint.X, connectionPoint.Y));
            if (connectionPoint.Kind == ConnectionPointKind.Port)
            {
                node.HasPort = true;
            }
            else
            {
                node.HasManual = true;
            }
            node.Markers.Add(connectionPoint);
        }

        // 如果连接点位于导线内部（不在顶点上），该导线经过此点再贡献 2 条臂。
        foreach (var node in nodes.Values)
        {
            if (!node.HasManual && !node.HasPort)
            {
                continue;
            }
            var point = node.Position;
            foreach (var (wire, points) in normalizedWires)
            {
                bool isVertex = points.Any(vertex => SchematicGeometry.SamePoint(vertex, point));
                if (isVertex)
                {
                    continue;
                }
                if (SchematicGeometry.PointOnWire(point, wire))
                {
                    if (!node.WireIds.Contains(wire.Id))
                    {
                        node.WireIds.Add(wire.Id);
                    }
                    node.ArmCount += 2;
                }
            }
        }

        // 动作判定：
        // 引脚：不可删除/不可断开。
        // 3 条及以上分支：断开。
        // 仅在单根导线上、分支少于 3 的手动连接点：删除。
        // 其他（普通拐角、悬空线端、端口）：不可用。
        foreach (var node in nodes.Values)
        {
            if (node.IsPin)
            {
                node.Action = ConnectionPointAction.None;
            }
            else if (node.ArmCount >= 3)
            {
                node.Action = ConnectionPointAction.Disconnect;
            }
            else if (node.HasManual && !node.HasPort && node.WireIds.Count == 1 && node.ArmCount < 3)
            {
                node.Action = ConnectionPointAction.Delete;
            }
            else
            {
                node.Action = ConnectionPointAction.None;
            }
        }

        return nodes.Values.ToList();
    }

    public static ConnectionNode? FindNodeAt(
        IEnumerable<ConnectionNode> nodes,
        Point position,
        double radius)
    {
        ConnectionNode? best = null;
        double bestDistance = double.MaxValue;
        foreach (var node in nodes)
        {
            double distance = (node.Position - position).Length;
            if (distance <= radius && distance < bestDistance)
            {
                best = node;
                bestDistance = distance;
            }
        }
        return best;
    }

    public static ConnectionNode? FindNodeAt(List<ConnectionNode> nodes, Point position)
    {
        foreach (var node in nodes)
        {
            if (SchematicGeometry.SamePoint(node.Position, position))
            {
                return node;
            }
        }
        return null;
    }

    private readonly record struct PointKey(long X, long Y)
    {
        public static PointKey From(Point point) =>
            new((long)Math.Round(point.X * 1000), (long)Math.Round(point.Y * 1000));
    }
}
