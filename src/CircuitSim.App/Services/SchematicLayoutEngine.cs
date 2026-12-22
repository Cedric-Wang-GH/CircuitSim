using System.Windows;
using CircuitSim.App.Models;

namespace CircuitSim.App.Services;

/// <summary>
/// 元件几何变化（移动、旋转、新增）后的布局维护：
/// 检查碰撞、重算受影响导线、保留/取消固定点。
/// </summary>
public static class SchematicLayoutEngine
{
    /// <summary>动态规划路由范围在内容/可视区域之外预留的边距。</summary>
    private const double PlanningMargin = 400;

    public static IReadOnlyDictionary<string, string> ComputePinNodeLabels(SchematicDocument document)
    {
        try
        {
            return NetlistBuilder.BuildWithNodeMap(document).PinNodes;
        }
        catch
        {
            return new Dictionary<string, string>();
        }
    }

    public static RoutingContext BuildRoutingContext(
        SchematicDocument document,
        Rect viewportHint,
        string? excludeWireId = null,
        IReadOnlyDictionary<string, string>? pinNodeLabels = null)
    {
        pinNodeLabels ??= ComputePinNodeLabels(document);
        Rect planningBounds = ComputePlanningBounds(document, viewportHint);
        return RoutingContextBuilder.Build(document, planningBounds, pinNodeLabels, excludeWireId);
    }

    /// <summary>
    /// 画布是无限世界坐标，路由仍需要有限的搜索范围。
    /// 这里按全部元件、导线、连接点、可视区域和额外点计算搜索范围，并留出绕行边距。
    /// 元件位置本身不受此范围限制。
    /// </summary>
    public static Rect ComputePlanningBounds(
        SchematicDocument document,
        Rect viewportHint,
        IEnumerable<Point>? extraPoints = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;
        bool hasBounds = false;

        void IncludeRect(Rect rect)
        {
            if (rect.Width <= 0 && rect.Height <= 0)
            {
                return;
            }
            minX = Math.Min(minX, rect.Left);
            minY = Math.Min(minY, rect.Top);
            maxX = Math.Max(maxX, rect.Right);
            maxY = Math.Max(maxY, rect.Bottom);
            hasBounds = true;
        }

        void IncludePoint(Point point)
        {
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
            hasBounds = true;
        }

        IncludeRect(viewportHint);
        foreach (var component in document.Components)
        {
            foreach (var rect in ComponentGeometry.GetCollisionRects(component, null, includeMargin: true))
            {
                IncludeRect(rect);
            }
            int pins = ComponentGeometry.PinCount(component.Type);
            for (int pin = 0; pin < pins; pin++)
            {
                IncludePoint(ComponentGeometry.GetPinWorld(component, pin));
            }
        }
        foreach (var wire in document.Wires)
        {
            foreach (var point in SchematicGeometry.GetPoints(wire))
            {
                IncludePoint(point);
            }
        }
        foreach (var connectionPoint in document.ConnectionPoints)
        {
            IncludePoint(new Point(connectionPoint.X, connectionPoint.Y));
        }
        if (extraPoints is not null)
        {
            foreach (var point in extraPoints)
            {
                IncludePoint(point);
            }
        }

        if (!hasBounds)
        {
            return new Rect(
                -PlanningMargin,
                -PlanningMargin,
                PlanningMargin * 2,
                PlanningMargin * 2);
        }

        return new Rect(
            minX - PlanningMargin,
            minY - PlanningMargin,
            maxX - minX + PlanningMargin * 2,
            maxY - minY + PlanningMargin * 2);
    }

    public static bool TryPlanComponentChange(
        SchematicDocument source,
        string componentId,
        double newX,
        double newY,
        int newRotation,
        Rect viewportHint,
        out SchematicDocument plan,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(source);
        plan = source.Clone();
        reason = string.Empty;

        var component = plan.Components.FirstOrDefault(item => item.Id == componentId);
        if (component is null)
        {
            reason = "找不到要移动的元件。";
            return false;
        }

        int pinCount = ComponentGeometry.PinCount(component.Type);
        var oldPins = new Point[pinCount];
        for (int pin = 0; pin < pinCount; pin++)
        {
            oldPins[pin] = ComponentGeometry.GetPinWorld(component, pin);
        }

        component.X = newX;
        component.Y = newY;
        component.Rotation = ((newRotation % 360) + 360) % 360;

        var newPins = new Point[pinCount];
        for (int pin = 0; pin < pinCount; pin++)
        {
            newPins[pin] = ComponentGeometry.GetPinWorld(component, pin);
        }

        // 端点接在被移动元件引脚上的导线，端点跟随引脚移动。
        var connectedWireIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var wire in plan.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            if (points.Count < 2)
            {
                continue;
            }

            bool changed = false;
            for (int endpointIndex = 0; endpointIndex < 2; endpointIndex++)
            {
                int index = endpointIndex == 0 ? 0 : points.Count - 1;
                for (int pin = 0; pin < pinCount; pin++)
                {
                    if (!SchematicGeometry.SamePoint(points[index], oldPins[pin]))
                    {
                        continue;
                    }
                    points[index] = newPins[pin];
                    changed = true;
                    connectedWireIds.Add(wire.Id);
                    break;
                }
            }
            if (changed)
            {
                // 不压缩共线点：这些点可能是其他导线的 T 型接入节点。
                SchematicGeometry.SetPoints(wire, points);
            }
        }

        var labels = ComputePinNodeLabels(plan);
        if (!IsComponentPlacementLegal(plan, component, labels, out reason))
        {
            return false;
        }

        if (!RerouteAffectedWires(plan, component, connectedWireIds, viewportHint, labels, out reason))
        {
            return false;
        }

        return true;
    }

    public static bool TryPlanNewComponent(
        SchematicDocument source,
        SchematicComponent componentTemplate,
        Rect viewportHint,
        out SchematicDocument plan,
        out string reason)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(componentTemplate);
        plan = source.Clone();
        reason = string.Empty;

        if (plan.Components.Any(component => component.Id == componentTemplate.Id))
        {
            reason = "元件 Id 重复。";
            return false;
        }

        var component = componentTemplate.Clone();
        component.Rotation = ((component.Rotation % 360) + 360) % 360;
        plan.Components.Add(component);

        var labels = ComputePinNodeLabels(plan);
        if (!IsComponentPlacementLegal(plan, component, labels, out reason))
        {
            return false;
        }

        if (!RerouteAffectedWires(plan, component, new HashSet<string>(), viewportHint, labels, out reason))
        {
            return false;
        }

        return true;
    }

    private static bool IsComponentPlacementLegal(
        SchematicDocument plan,
        SchematicComponent component,
        IReadOnlyDictionary<string, string> labels,
        out string reason)
    {
        reason = string.Empty;
        var candidateRects = ComponentGeometry.GetCollisionRects(component, labels);

        foreach (var other in plan.Components)
        {
            if (ReferenceEquals(other, component) || other.Id == component.Id)
            {
                continue;
            }
            var otherRects = ComponentGeometry.GetCollisionRects(other, labels);
            foreach (var a in candidateRects)
            {
                foreach (var b in otherRects)
                {
                    if (RectsOverlap(a, b))
                    {
                        reason = $"元件与 {other.Name} 的碰撞体积重叠。";
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private static bool RerouteAffectedWires(
        SchematicDocument plan,
        SchematicComponent changedComponent,
        IReadOnlySet<string> connectedWireIds,
        Rect viewportHint,
        IReadOnlyDictionary<string, string> labels,
        out string reason)
    {
        reason = string.Empty;
        var conflictRects = ComponentGeometry.GetCollisionRects(changedComponent, labels, includeMargin: true);

        var affected = new HashSet<string>(connectedWireIds, StringComparer.Ordinal);
        foreach (var wire in plan.Wires)
        {
            if (WireIntersectsRects(wire, conflictRects))
            {
                affected.Add(wire.Id);
            }
        }

        var nodes = ConnectionPointAnalyzer.Analyze(plan);
        foreach (var node in nodes)
        {
            if (!node.IsPin &&
                node.Action == ConnectionPointAction.Disconnect &&
                PointInRects(node.Position, conflictRects))
            {
                reason = "有分支的连接点位于元件碰撞区域内，无法移动。";
                return false;
            }
        }

        if (affected.Count == 0)
        {
            return true;
        }

        foreach (var wire in plan.Wires.ToList())
        {
            if (!affected.Contains(wire.Id))
            {
                continue;
            }
            if (!TryRerouteWire(plan, wire, viewportHint, labels, conflictRects, nodes, out reason))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryRerouteWire(
        SchematicDocument plan,
        SchematicWire wire,
        Rect viewportHint,
        IReadOnlyDictionary<string, string> labels,
        IReadOnlyList<Rect> conflictRects,
        List<ConnectionNode> nodes,
        out string reason)
    {
        reason = string.Empty;
        var points = SchematicGeometry.GetPoints(wire);
        if (points.Count < 2)
        {
            reason = "存在无效导线，无法重算。";
            return false;
        }

        var cumulative = new double[points.Count];
        for (int i = 1; i < points.Count; i++)
        {
            cumulative[i] = cumulative[i - 1] + (points[i] - points[i - 1]).Length;
        }

        var anchors = new List<Anchor>();
        var markersToRemove = new HashSet<string>(StringComparer.Ordinal);

        void AddAnchor(Point point, double distance)
        {
            if (!anchors.Any(anchor => SchematicGeometry.SamePoint(anchor.Point, point)))
            {
                anchors.Add(new Anchor(point, distance));
            }
        }

        // 1. 顶点（端点、拐角）。
        for (int i = 0; i < points.Count; i++)
        {
            var point = points[i];
            bool endpoint = i == 0 || i == points.Count - 1;
            bool conflict = PointInRects(point, conflictRects);

            if (endpoint)
            {
                if (conflict)
                {
                    reason = "导线端点落入元件碰撞区域，无法移动。";
                    return false;
                }
                AddAnchor(point, cumulative[i]);
                continue;
            }

            if (!conflict)
            {
                AddAnchor(point, cumulative[i]);
                continue;
            }

            var node = ConnectionPointAnalyzer.FindNodeAt(nodes, point);
            if (node is null)
            {
                // 普通拐角：取消这个固定点，后续由路由器重算。
                continue;
            }
            if (node.IsPin || node.Action == ConnectionPointAction.Disconnect)
            {
                reason = "有分支的连接点位于元件碰撞区域内，无法移动。";
                return false;
            }
            if (node.Action == ConnectionPointAction.Delete)
            {
                foreach (var marker in node.Markers)
                {
                    markersToRemove.Add(marker.Id);
                }
                continue;
            }
            if (node.HasManual || node.HasPort)
            {
                reason = "连接点位于元件碰撞区域内，且不可取消。";
                return false;
            }
            // 普通拐角（node 存在但动作不可用同样只是几何拐角），取消。
        }

        // 2. 位于导线段内部的手动连接点/端口。
        foreach (var marker in plan.ConnectionPoints.ToList())
        {
            var point = new Point(marker.X, marker.Y);
            if (!SchematicGeometry.PointOnWire(point, wire))
            {
                continue;
            }
            bool atVertex = points.Any(vertex => SchematicGeometry.SamePoint(vertex, point));
            if (atVertex)
            {
                continue;
            }

            if (PointInRects(point, conflictRects))
            {
                var node = ConnectionPointAnalyzer.FindNodeAt(nodes, point);
                if (node is null || node.IsPin || node.Action == ConnectionPointAction.Disconnect)
                {
                    reason = "有分支的连接点位于元件碰撞区域内，无法移动。";
                    return false;
                }
                if (node.Action == ConnectionPointAction.Delete && node.HasManual)
                {
                    markersToRemove.Add(marker.Id);
                    continue;
                }
                reason = "连接点位于元件碰撞区域内，且不可取消。";
                return false;
            }

            double distance = SchematicGeometry.DistanceAlongWireToPoint(wire, point);
            if (distance >= 0)
            {
                AddAnchor(point, distance);
            }
        }

        if (markersToRemove.Count > 0)
        {
            plan.ConnectionPoints.RemoveAll(marker => markersToRemove.Contains(marker.Id));
        }

        var sortedAnchors = anchors.OrderBy(anchor => anchor.PathDistance).ToList();
        var distinctAnchors = new List<Anchor>();
        foreach (var anchor in sortedAnchors)
        {
            if (!distinctAnchors.Any(existing => SchematicGeometry.SamePoint(existing.Point, anchor.Point)))
            {
                distinctAnchors.Add(anchor);
            }
        }
        anchors = distinctAnchors;

        if (anchors.Count < 2)
        {
            reason = "导线缺少可用的固定端点，无法重算。";
            return false;
        }

        var planningBounds = ComputePlanningBounds(plan, viewportHint);
        var context = RoutingContextBuilder.Build(plan, planningBounds, labels, wire.Id);
        var routed = new List<Point>();
        for (int i = 0; i < anchors.Count; i++)
        {
            if (i == 0)
            {
                routed.Add(anchors[0].Point);
                continue;
            }

            Point start = anchors[i - 1].Point;
            Point end = anchors[i].Point;
            var extraBlocked = anchors
                .Where(anchor =>
                    !SchematicGeometry.SamePoint(anchor.Point, start) &&
                    !SchematicGeometry.SamePoint(anchor.Point, end))
                .Select(anchor => anchor.Point);
            var leg = CircuitRouter.Route(
                context,
                start,
                end,
                extraBlocked,
                objective: RoutingObjective.FewerCrossingsThenShortest);
            if (leg is null || leg.Count == 0)
            {
                reason = "找不到绕开元件的合法路径，位置不可用。";
                return false;
            }
            if (i == 1)
            {
                routed.Clear();
                routed.AddRange(leg);
            }
            else
            {
                routed.AddRange(leg.Skip(1));
            }
        }

        if (routed.Count < 2)
        {
            reason = "导线重算结果无效。";
            return false;
        }
        SchematicGeometry.SetPoints(
            wire,
            SchematicGeometry.NormalizePreserving(routed, anchors.Select(anchor => anchor.Point)));
        return true;
    }

    private static bool WireIntersectsRects(SchematicWire wire, IReadOnlyList<Rect> rects)
    {
        var points = SchematicGeometry.GetPoints(wire);
        if (points.Count == 0)
        {
            return false;
        }
        foreach (var point in points)
        {
            if (PointInRects(point, rects))
            {
                return true;
            }
        }
        for (int i = 0; i + 1 < points.Count; i++)
        {
            foreach (var rect in rects)
            {
                if (SchematicGeometry.SegmentIntersectsRect(points[i], points[i + 1], rect))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static bool PointInRects(Point point, IReadOnlyList<Rect> rects)
    {
        foreach (var rect in rects)
        {
            if (SchematicGeometry.PointInRect(rect, point))
            {
                return true;
            }
        }
        return false;
    }

    private static bool RectsOverlap(Rect a, Rect b) =>
        a.Left < b.Right - SchematicGeometry.Epsilon &&
        a.Right > b.Left + SchematicGeometry.Epsilon &&
        a.Top < b.Bottom - SchematicGeometry.Epsilon &&
        a.Bottom > b.Top + SchematicGeometry.Epsilon;

    private readonly record struct Anchor(Point Point, double PathDistance);
}
