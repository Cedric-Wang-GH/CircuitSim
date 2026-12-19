using System.Windows;
using CircuitSim.App.Models;

namespace CircuitSim.App.Services;

/// <summary>右键删除、断开等就地编辑操作。</summary>
public static class SchematicEditService
{
    public static bool TryDeleteComponent(SchematicDocument document, string componentId)
    {
        var component = document.Components.FirstOrDefault(item => item.Id == componentId);
        if (component is null)
        {
            return false;
        }

        int pinCount = ComponentGeometry.PinCount(component.Type);
        var pinPositions = new List<Point>();
        for (int pin = 0; pin < pinCount; pin++)
        {
            pinPositions.Add(ComponentGeometry.GetPinWorld(component, pin));
        }

        // 与元件引脚相连的导线一并删除。
        document.Wires.RemoveAll(wire =>
        {
            foreach (var point in SchematicGeometry.GetPoints(wire))
            {
                if (pinPositions.Any(pin => SchematicGeometry.SamePoint(pin, point)))
                {
                    return true;
                }
            }
            return false;
        });
        document.Components.Remove(component);
        CleanOrphanConnectionPoints(document);
        CleanOrphanProbes(document);
        return true;
    }

    public static bool TryDeleteWire(SchematicDocument document, string wireId)
    {
        var wire = document.Wires.FirstOrDefault(item => item.Id == wireId);
        if (wire is null)
        {
            return false;
        }

        // 只删除这根导线独有的连接点：仍在其他导线上的共享连接点保留。
        document.Wires.Remove(wire);
        CleanOrphanConnectionPoints(document);
        CleanOrphanProbes(document);
        return true;
    }

    public static bool TryDeleteConnectionNode(SchematicDocument document, ConnectionNode node)
    {
        if (node.Action != ConnectionPointAction.Delete || node.IsPin)
        {
            return false;
        }

        // 只删除手动连接点；端口/引脚不在此路径删除。
        document.ConnectionPoints.RemoveAll(point =>
            point.Kind == ConnectionPointKind.Manual &&
            SchematicGeometry.SamePoint(new Point(point.X, point.Y), node.Position));
        return true;
    }

    public static bool TryDisconnect(SchematicDocument document, ConnectionNode node)
    {
        if (node.IsPin || node.Action != ConnectionPointAction.Disconnect)
        {
            return false;
        }

        Point splitPoint = node.Position;
        bool hasMarker = node.HasManual || node.HasPort;
        var originalWires = document.Wires.ToList();

        // 先移除该点上的连接点实体（节点消失）。
        document.ConnectionPoints.RemoveAll(point =>
            SchematicGeometry.SamePoint(new Point(point.X, point.Y), splitPoint));

        var newWires = new List<SchematicWire>();
        var newPorts = new List<SchematicConnectionPoint>();
        var remainingWires = new List<SchematicWire>();

        foreach (var wire in originalWires)
        {
            bool participates;
            if (hasMarker)
            {
                participates = SchematicGeometry.PointOnWire(splitPoint, wire);
            }
            else
            {
                participates = SchematicGeometry.GetPoints(wire)
                    .Any(vertex => SchematicGeometry.SamePoint(vertex, splitPoint));
            }

            if (!participates)
            {
                remainingWires.Add(wire);
                continue;
            }

            var points = SchematicGeometry.Normalize(SchematicGeometry.GetPoints(wire));
            var arms = SchematicGeometry.SplitAtPoint(points, splitPoint);
            foreach (var arm in arms)
            {
                var trimmed = SchematicGeometry.TrimStart(arm, ComponentGeometry.GridSize);
                if (trimmed.Count < 2)
                {
                    continue;
                }

                var newWire = new SchematicWire
                {
                    Points = trimmed.Select(point => new WirePoint(point.X, point.Y)).ToList(),
                };
                newWires.Add(newWire);

                var portPoint = trimmed[0];
                bool alreadyHasMarker = document.ConnectionPoints.Any(point =>
                    SchematicGeometry.SamePoint(new Point(point.X, point.Y), portPoint)) ||
                                        newPorts.Any(point =>
                    SchematicGeometry.SamePoint(new Point(point.X, point.Y), portPoint));
                if (!alreadyHasMarker)
                {
                    newPorts.Add(new SchematicConnectionPoint
                    {
                        X = portPoint.X,
                        Y = portPoint.Y,
                        Kind = ConnectionPointKind.Port,
                    });
                }
            }
        }

        document.Wires = remainingWires.Concat(newWires).ToList();
        document.ConnectionPoints.AddRange(newPorts);
        CleanOrphanConnectionPoints(document);
        CleanOrphanProbes(document);
        return true;
    }

    /// <summary>删除不在任何导线上的连接点/端口。</summary>
    public static void CleanOrphanConnectionPoints(SchematicDocument document)
    {
        var wires = document.Wires;
        document.ConnectionPoints.RemoveAll(point =>
        {
            var position = new Point(point.X, point.Y);
            return !wires.Any(wire => SchematicGeometry.PointOnWire(position, wire));
        });
    }

    public static void AddManualConnectionPoint(SchematicDocument document, Point position)
    {
        document.ConnectionPoints.Add(new SchematicConnectionPoint
        {
            X = position.X,
            Y = position.Y,
            Kind = ConnectionPointKind.Manual,
        });
    }

    /// <summary>删除已经脱离导线/引脚的探针（例如所属导线被删除、元件被删除或断开重排）。</summary>
    public static void CleanOrphanProbes(SchematicDocument document)
    {
        var pinPositions = new List<Point>();
        foreach (var component in document.Components)
        {
            int pinCount = ComponentGeometry.PinCount(component.Type);
            for (int pin = 0; pin < pinCount; pin++)
            {
                pinPositions.Add(ComponentGeometry.GetPinWorld(component, pin));
            }
        }

        document.Probes.RemoveAll(probe =>
        {
            var position = new Point(probe.X, probe.Y);
            if (probe.Kind == ProbeKind.Current)
            {
                return probe.WireId is null ||
                       !document.Wires.Any(wire =>
                           wire.Id == probe.WireId && SchematicGeometry.PointOnWire(position, wire));
            }
            return !document.Wires.Any(wire => SchematicGeometry.PointOnWire(position, wire)) &&
                   !pinPositions.Any(pin => SchematicGeometry.SamePoint(pin, position));
        });
    }
}
