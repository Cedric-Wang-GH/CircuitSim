using System.Globalization;
using System.Windows;
using CircuitSim.App.Models;
using CircuitSim.Core;

namespace CircuitSim.App.Services;

public sealed class SchematicNetlist
{
    public required CircuitNetlist Netlist { get; init; }

    /// <summary>键为 "元件Id:引脚序号"，值为该引脚所属节点名。</summary>
    public required IReadOnlyDictionary<string, string> PinNodes { get; init; }

    /// <summary>电压探针 Id → 所测节点名。</summary>
    public IReadOnlyDictionary<string, string> ProbeNodes { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>电流探针 Id → 网表中 0 V 测量源元件名。</summary>
    public IReadOnlyDictionary<string, string> ProbeCurrentElements { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>把原理图的几何连接关系转换成求解器使用的网表。</summary>
public static class NetlistBuilder
{
    public static CircuitNetlist Build(SchematicDocument document) => BuildWithNodeMap(document).Netlist;

    public static SchematicNetlist BuildWithNodeMap(SchematicDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        var components = document.Components ?? new List<SchematicComponent>();
        if (components.Count == 0)
        {
            throw new CircuitValidationException("电路为空，请先添加元件。");
        }

        var indexById = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < components.Count; i++)
        {
            var component = components[i];
            if (string.IsNullOrWhiteSpace(component.Id))
            {
                throw new CircuitValidationException("存在缺少 Id 的元件，电路文件可能已损坏。");
            }
            if (!indexById.TryAdd(component.Id, i))
            {
                throw new CircuitValidationException($"元件 Id 重复：{component.Id}。");
            }
        }

        var wires = document.Wires ?? new List<SchematicWire>();
        var probes = document.Probes ?? new List<SchematicProbe>();
        for (int i = 0; i < wires.Count; i++)
        {
            if (wires[i].Points is null || wires[i].Points.Count < 2)
            {
                throw new CircuitValidationException("存在缺少路径点的导线，电路文件可能已损坏。");
            }
        }

        var nodeCache = ConnectionPointAnalyzer.Analyze(document);
        foreach (var probe in probes)
        {
            if (probe.Kind != ProbeKind.Current)
            {
                continue;
            }
            var point = new Point(probe.X, probe.Y);
            if (nodeCache.Any(node => SchematicGeometry.SamePoint(node.Position, point)))
            {
                throw new CircuitValidationException(
                    "电流探针只能放在导线内部，不能放在导线端点、拐角或引脚等节点上；请将探针沿导线移动一小段距离。");
            }
        }

        var pinBase = new int[components.Count];
        var pinPositions = new List<Point>[components.Count];
        int pinCount = 0;
        for (int i = 0; i < components.Count; i++)
        {
            var component = components[i];
            int count = ComponentGeometry.PinCount(component.Type);
            pinBase[i] = pinCount;
            pinCount += count;
            var positions = new Point[count];
            for (int pin = 0; pin < count; pin++)
            {
                positions[pin] = ComponentGeometry.GetPinWorld(component, pin);
            }
            pinPositions[i] = positions.ToList();
        }

        var pinsAtPoint = new Dictionary<PointKey, List<int>>();
        for (int i = 0; i < components.Count; i++)
        {
            for (int pin = 0; pin < pinPositions[i].Count; pin++)
            {
                var key = PointKey.From(pinPositions[i][pin]);
                if (!pinsAtPoint.TryGetValue(key, out var list))
                {
                    pinsAtPoint[key] = list = new List<int>();
                }
                list.Add(pinBase[i] + pin);
            }
        }

        var currentProbes = probes.Where(probe => probe.Kind == ProbeKind.Current).ToList();
        var probeCuts = new Dictionary<string, ProbeCut>(StringComparer.Ordinal);
        var segments = new List<WireSegment>();

        for (int wireIndex = 0; wireIndex < wires.Count; wireIndex++)
        {
            var wire = wires[wireIndex];
            var rawPoints = SchematicGeometry.GetPoints(wire);
            if (rawPoints.Count < 2)
            {
                throw new CircuitValidationException("存在缺少路径点的导线，电路文件可能已损坏。");
            }

            var cuts = new List<ProbeCut>();
            foreach (var probe in currentProbes.Where(probe => probe.WireId == wire.Id))
            {
                var point = new Point(probe.X, probe.Y);
                if (!TryFindProbeCut(point, rawPoints, out double directionX, out double directionY))
                {
                    throw new CircuitValidationException(
                        $"电流探针位于节点或导线端点上了，无法串入测量支路：请将探针移动导线中段。");
                }
                if (cuts.Any(existing => SchematicGeometry.SamePoint(existing.Position, point)))
                {
                    throw new CircuitValidationException("同一位置不能放置多个电流探针。");
                }
                if (probeCuts.ContainsKey(probe.Id))
                {
                    throw new CircuitValidationException($"电流探针 Id 重复：{probe.Id}。");
                }

                var cut = new ProbeCut
                {
                    Probe = probe,
                    Position = point,
                    DirectionX = directionX,
                    DirectionY = directionY,
                };
                cuts.Add(cut);
                probeCuts[probe.Id] = cut;
            }

            for (int pointIndex = 0; pointIndex + 1 < rawPoints.Count; pointIndex++)
            {
                Point start = rawPoints[pointIndex];
                Point end = rawPoints[pointIndex + 1];
                var segmentCuts = cuts
                    .Where(cut => SchematicGeometry.PointOnSegmentInterior(cut.Position, start, end))
                    .OrderBy(cut => (cut.Position - start).Length)
                    .ToList();

                var pieceCuts = segmentCuts.Cast<ProbeCut?>().Append(null).ToList();
                Point cursor = start;
                bool cursorIsCut = false;
                ProbeCut? previousCut = null;
                foreach (ProbeCut? cut in pieceCuts)
                {
                    Point next = cut?.Position ?? end;
                    int nodeId = pinCount + segments.Count;
                    segments.Add(new WireSegment
                    {
                        NodeId = nodeId,
                        WireId = wire.Id,
                        WireOrder = wireIndex,
                        Start = cursor,
                        End = next,
                        StartIsCut = cursorIsCut,
                        EndIsCut = cut is not null,
                        StartIsWireEndpoint = pointIndex == 0 && previousCut is null,
                        EndIsWireEndpoint = pointIndex + 2 == rawPoints.Count && cut is null,
                    });

                    if (previousCut is not null)
                    {
                        previousCut.RightNodeId = nodeId;
                    }
                    if (cut is not null)
                    {
                        cut.LeftNodeId = nodeId;
                    }

                    previousCut = cut;
                    cursor = next;
                    cursorIsCut = cut is not null;
                }
            }
        }

        foreach (var probe in currentProbes)
        {
            if (probe.WireId is null || !probeCuts.TryGetValue(probe.Id, out var cut) ||
                cut.LeftNodeId < 0 || cut.RightNodeId < 0)
            {
                throw new CircuitValidationException(
                    "电流探针不在功率导线的有效位置上，无法建立测量支路；请删除后重新放置。");
            }
        }

        int groundMarker = pinCount + segments.Count;
        var unionFind = new UnionFind(groundMarker + 1);

        // 所有接地元件的引脚连到同一个参考点。
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i].Type == ComponentVisualType.Ground)
            {
                for (int pin = 0; pin < pinPositions[i].Count; pin++)
                {
                    unionFind.Union(pinBase[i] + pin, groundMarker);
                }
            }
        }

        // 同一坐标上的多个引脚仍然互连。
        foreach (var pinList in pinsAtPoint)
        {
            for (int i = 1; i < pinList.Value.Count; i++)
            {
                unionFind.Union(pinList.Value[0], pinList.Value[i]);
            }
        }

        // 同一根导线沿路径连续导通；电流探针割点两侧故意不合并。
        for (int i = 1; i < segments.Count; i++)
        {
            WireSegment previous = segments[i - 1];
            WireSegment current = segments[i];
            if (previous.WireId == current.WireId &&
                !previous.EndIsCut && !current.StartIsCut &&
                SchematicGeometry.SamePoint(previous.End, current.Start))
            {
                unionFind.Union(previous.NodeId, current.NodeId);
            }
        }

        // 无节点连接只由导线端点形成：端点碰到引脚、或碰到绘制它时已经存在的导线任一点（T 型入口）。
        // 一根更晚绘制的导线从已有端点/拐角上方越过时没有点击端点，因此保持跨越、不导通。
        var wireEndpoints = new List<(Point Position, int NodeId, int WireOrder)>();
        foreach (var segment in segments)
        {
            if (segment.StartIsWireEndpoint)
            {
                wireEndpoints.Add((segment.Start, segment.NodeId, segment.WireOrder));
            }
            if (segment.EndIsWireEndpoint)
            {
                wireEndpoints.Add((segment.End, segment.NodeId, segment.WireOrder));
            }
        }

        foreach (var (position, nodeId, wireOrder) in wireEndpoints)
        {
            if (pinsAtPoint.TryGetValue(PointKey.From(position), out var pinsAtEndpoint))
            {
                foreach (int pin in pinsAtEndpoint)
                {
                    unionFind.Union(nodeId, pin);
                }
            }
            foreach (var segment in segments)
            {
                if (segment.WireOrder <= wireOrder &&
                    SchematicGeometry.PointOnSegment(position, segment.Start, segment.End))
                {
                    unionFind.Union(nodeId, segment.NodeId);
                }
            }
        }

        int groundRoot = unionFind.Find(groundMarker);
        var dsuNodeNames = new Dictionary<int, string> { [groundRoot] = "0" };
        int nextNode = 1;

        string NodeName(int dsuNode)
        {
            int root = unionFind.Find(dsuNode);
            if (dsuNodeNames.TryGetValue(root, out string? name))
            {
                return name;
            }
            name = nextNode.ToString(CultureInfo.InvariantCulture);
            nextNode++;
            dsuNodeNames[root] = name;
            return name;
        }

        var netlist = new CircuitNetlist { GroundNode = "0" };
        for (int i = 0; i < components.Count; i++)
        {
            var component = components[i];
            if (component.Type == ComponentVisualType.Ground)
            {
                continue;
            }

            ElementType? elementTypeNullable = ComponentLibrary.GetElementType(component.Type);
            if (elementTypeNullable is null)
            {
                throw new CircuitValidationException($"不支持的元件类型：{component.Type}。");
            }
            ElementType elementType = elementTypeNullable.Value;
            int count = ComponentGeometry.PinCount(component.Type);
            string[] nodeNames = new string[count];
            for (int pin = 0; pin < count; pin++)
            {
                nodeNames[pin] = NodeName(pinBase[i] + pin);
            }

            CircuitElement element;
            if (count == 2)
            {
                element = netlist.Add(
                    component.Name,
                    elementType,
                    nodeNames[0],
                    nodeNames[1],
                    component.Value,
                    component.IsClosed,
                    component.InitialValue);
            }
            else
            {
                element = netlist.AddMultiterminal(component.Name, elementType, component.Value, nodeNames);
            }
            ComponentLibrary.ApplyModel(ComponentLibrary.FindModel(component.Type, component.Model), element);
        }

        var pinNodes = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < components.Count; i++)
        {
            var component = components[i];
            int pins = ComponentGeometry.PinCount(component.Type);
            for (int pin = 0; pin < pins; pin++)
            {
                pinNodes[$"{component.Id}:{pin}"] = NodeName(pinBase[i] + pin);
            }
        }

        var probeNodes = new Dictionary<string, string>(StringComparer.Ordinal);
        var probeCurrentElements = new Dictionary<string, string>(StringComparer.Ordinal);
        var usedNames = new HashSet<string>(
            netlist.Elements.Select(element => element.Name),
            StringComparer.OrdinalIgnoreCase);

        // 先建立电流探针的 0 V 串联测量源，再映射电压探针（节点编号在此时保持稳定）。
        foreach (var probe in currentProbes)
        {
            ProbeCut cut = probeCuts[probe.Id];
            double dot = probe.DirectionX * cut.DirectionX + probe.DirectionY * cut.DirectionY;
            int nodeA = dot >= 0 ? cut.LeftNodeId : cut.RightNodeId;
            int nodeB = dot >= 0 ? cut.RightNodeId : cut.LeftNodeId;
            string nodeAName = NodeName(nodeA);
            string nodeBName = NodeName(nodeB);
            if (string.Equals(nodeAName, nodeBName, StringComparison.Ordinal))
            {
                throw new CircuitValidationException(
                    "电流探针两端属于同一电路节点（可能存在并联的理想导线），该处电流无法唯一测量。");
            }

            string baseName = "__IPROBE_" + probe.Id;
            string elementName = baseName;
            int suffix = 2;
            while (!usedNames.Add(elementName))
            {
                elementName = baseName + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                suffix++;
            }
            netlist.AddVoltageSource(elementName, nodeAName, nodeBName, 0);
            probeCurrentElements[probe.Id] = elementName;
        }

        foreach (var probe in probes.Where(probe => probe.Kind == ProbeKind.Voltage))
        {
            var point = new Point(probe.X, probe.Y);
            int dsuNode = -1;
            if (!string.IsNullOrWhiteSpace(probe.WireId))
            {
                foreach (var segment in segments)
                {
                    if (segment.WireId == probe.WireId &&
                        SchematicGeometry.PointOnSegment(point, segment.Start, segment.End))
                    {
                        dsuNode = segment.NodeId;
                        break;
                    }
                }
            }
            if (dsuNode < 0 && pinsAtPoint.TryGetValue(PointKey.From(point), out var pins))
            {
                dsuNode = pins[0];
            }
            if (dsuNode >= 0)
            {
                probeNodes[probe.Id] = NodeName(dsuNode);
            }
        }

        return new SchematicNetlist
        {
            Netlist = netlist,
            PinNodes = pinNodes,
            ProbeNodes = probeNodes,
            ProbeCurrentElements = probeCurrentElements,
        };
    }

    private static bool TryFindProbeCut(
        Point point,
        IReadOnlyList<Point> rawPoints,
        out double directionX,
        out double directionY)
    {
        for (int i = 0; i + 1 < rawPoints.Count; i++)
        {
            Point a = rawPoints[i];
            Point b = rawPoints[i + 1];
            if (!SchematicGeometry.PointOnSegmentInterior(point, a, b))
            {
                continue;
            }
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < SchematicGeometry.Epsilon)
            {
                continue;
            }
            directionX = dx / length;
            directionY = dy / length;
            return true;
        }
        directionX = 0;
        directionY = 0;
        return false;
    }

    private sealed class WireSegment
    {
        public required string WireId { get; init; }

        public required int WireOrder { get; init; }

        public required int NodeId { get; init; }

        public required Point Start { get; init; }

        public required Point End { get; init; }

        public required bool StartIsCut { get; init; }

        public required bool EndIsCut { get; init; }

        public required bool StartIsWireEndpoint { get; init; }

        public required bool EndIsWireEndpoint { get; init; }
    }

    private sealed class ProbeCut
    {
        public required SchematicProbe Probe { get; init; }

        public required Point Position { get; init; }

        public required double DirectionX { get; init; }

        public required double DirectionY { get; init; }

        public int LeftNodeId { get; set; } = -1;

        public int RightNodeId { get; set; } = -1;
    }

    private readonly record struct PointKey(long X, long Y)
    {
        public static PointKey From(Point point) =>
            new((long)Math.Round(point.X * 1000), (long)Math.Round(point.Y * 1000));

        public static Point ToPoint(PointKey key) =>
            new(key.X / 1000.0, key.Y / 1000.0);
    }

    private sealed class UnionFind
    {
        private readonly int[] _parent;

        public UnionFind(int count)
        {
            _parent = new int[count];
            for (int i = 0; i < count; i++)
            {
                _parent[i] = i;
            }
        }

        public int Find(int x)
        {
            while (_parent[x] != x)
            {
                _parent[x] = _parent[_parent[x]];
                x = _parent[x];
            }
            return x;
        }

        public void Union(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b)
            {
                _parent[b] = a;
            }
        }
    }
}
