using System.Windows;
using CircuitSim.App.Models;

namespace CircuitSim.App.Services;

/// <summary>一次布线/重算使用的静态障碍上下文。</summary>
public sealed class RoutingContext
{
    public Rect Bounds { get; init; }

    public double Grid { get; init; } = ComponentGeometry.GridSize;

    public int MinX { get; init; }

    public int MinY { get; init; }

    public int MaxX { get; init; }

    public int MaxY { get; init; }

    public List<Rect> Obstacles { get; init; } = new();

    public HashSet<GridCell> BlockedCells { get; init; } = new();

    public HashSet<GridCell> CrossingCells { get; init; } = new();

    /// <summary>经过一个导线内部网格点时要计的跨越次数（同一格可能被多根导线占用）。</summary>
    public Dictionary<GridCell, int> CrossingWeights { get; init; } = new();

    public HashSet<GridEdge> BlockedEdges { get; init; } = new();

    public int ToCellX(double x) => (int)Math.Round(x / Grid);

    public int ToCellY(double y) => (int)Math.Round(y / Grid);
}

public readonly record struct GridCell(int X, int Y);

public readonly record struct GridEdge(int X1, int Y1, int X2, int Y2)
{
    public static GridEdge Create(GridCell a, GridCell b)
    {
        if (a.X > b.X || (a.X == b.X && a.Y > b.Y))
        {
            (a, b) = (b, a);
        }
        return new GridEdge(a.X, a.Y, b.X, b.Y);
    }
}

public sealed class RoutingContextBuilder
{
    public static RoutingContext Build(
        SchematicDocument document,
        Rect bounds,
        IReadOnlyDictionary<string, string>? pinNodeLabels,
        string? excludeWireId = null)
    {
        double grid = ComponentGeometry.GridSize;
        int boundsMinX = (int)Math.Floor(bounds.Left / grid);
        int boundsMinY = (int)Math.Floor(bounds.Top / grid);
        int boundsMaxX = (int)Math.Floor(bounds.Right / grid);
        int boundsMaxY = (int)Math.Floor(bounds.Bottom / grid);
        var context = new RoutingContext
        {
            Bounds = bounds,
            Grid = grid,
            MinX = boundsMinX,
            MinY = boundsMinY,
            MaxX = Math.Max(boundsMinX, boundsMaxX),
            MaxY = Math.Max(boundsMinY, boundsMaxY),
        };

        // 元件碰撞体积（含安全间距）。
        foreach (var component in document.Components)
        {
            foreach (var rect in ComponentGeometry.GetCollisionRects(component, pinNodeLabels, includeMargin: true))
            {
                context.Obstacles.Add(rect);
                int minX = (int)Math.Floor(rect.Left / grid);
                int maxX = (int)Math.Ceiling(rect.Right / grid);
                int minY = (int)Math.Floor(rect.Top / grid);
                int maxY = (int)Math.Ceiling(rect.Bottom / grid);
                for (int x = minX; x <= maxX; x++)
                {
                    for (int y = minY; y <= maxY; y++)
                    {
                        if (ComponentGeometryGridPointInRect(new Point(x * grid, y * grid), rect))
                        {
                            context.BlockedCells.Add(new GridCell(x, y));
                        }
                    }
                }
            }
        }

        // 引脚：除起点/终点外不可穿过。
        foreach (var component in document.Components)
        {
            int pins = ComponentGeometry.PinCount(component.Type);
            for (int pin = 0; pin < pins; pin++)
            {
                var position = ComponentGeometry.GetPinWorld(component, pin);
                context.BlockedCells.Add(new GridCell(context.ToCellX(position.X), context.ToCellY(position.Y)));
            }
        }

        // 其他导线：顶点阻塞；内部单元仅允许直线穿过；已有线段本身禁止共线重叠。
        foreach (var wire in document.Wires)
        {
            if (excludeWireId is not null && wire.Id == excludeWireId)
            {
                continue;
            }
            var points = SchematicGeometry.Normalize(SchematicGeometry.GetPoints(wire));
            if (points.Count < 2)
            {
                continue;
            }
            foreach (var point in points)
            {
                context.BlockedCells.Add(new GridCell(context.ToCellX(point.X), context.ToCellY(point.Y)));
            }
            for (int i = 0; i + 1 < points.Count; i++)
            {
                MarkWireSegment(context, points[i], points[i + 1]);
            }
        }

        return context;
    }

    private static bool ComponentGeometryGridPointInRect(Point point, Rect rect) =>
        point.X >= rect.Left - SchematicGeometry.Epsilon &&
        point.X <= rect.Right + SchematicGeometry.Epsilon &&
        point.Y >= rect.Top - SchematicGeometry.Epsilon &&
        point.Y <= rect.Bottom + SchematicGeometry.Epsilon;

    private static void MarkWireSegment(RoutingContext context, Point a, Point b)
    {
        double grid = context.Grid;
        int ax = context.ToCellX(a.X);
        int ay = context.ToCellY(a.Y);
        int bx = context.ToCellX(b.X);
        int by = context.ToCellY(b.Y);

        if (SchematicGeometry.IsHorizontal(a, b))
        {
            int min = Math.Min(ax, bx);
            int max = Math.Max(ax, bx);
            for (int x = min; x < max; x++)
            {
                context.BlockedEdges.Add(GridEdge.Create(new GridCell(x, ay), new GridCell(x + 1, ay)));
            }
            for (int x = min + 1; x < max; x++)
            {
                var cell = new GridCell(x, ay);
                context.CrossingCells.Add(cell);
                context.CrossingWeights[cell] = context.CrossingWeights.GetValueOrDefault(cell) + 1;
            }
        }
        else if (SchematicGeometry.IsVertical(a, b))
        {
            int min = Math.Min(ay, by);
            int max = Math.Max(ay, by);
            for (int y = min; y < max; y++)
            {
                context.BlockedEdges.Add(GridEdge.Create(new GridCell(ax, y), new GridCell(ax, y + 1)));
            }
            for (int y = min + 1; y < max; y++)
            {
                var cell = new GridCell(ax, y);
                context.CrossingCells.Add(cell);
                context.CrossingWeights[cell] = context.CrossingWeights.GetValueOrDefault(cell) + 1;
            }
        }
    }
}

/// <summary>布线绕行的字典序目标。</summary>
public enum RoutingObjective
{
    /// <summary>布线绕行：路径长度最短第一，跨越已有导线次数第二。</summary>
    ShortestThenCrossings,

    /// <summary>元件拖动/旋转后的重布线：跨越次数最少第一，路径最短第二。</summary>
    FewerCrossingsThenShortest,
}

/// <summary>90° 网格 A* 路由器。</summary>
public static class CircuitRouter
{
    private static readonly (int X, int Y)[] Directions =
    {
        (1, 0), (-1, 0), (0, 1), (0, -1),
    };

    private const int MaxExpansions = 250_000;

    public static List<Point>? Route(
        RoutingContext context,
        Point start,
        Point end,
        IEnumerable<Point>? extraBlockedPoints = null,
        bool allowEndOnCrossing = false,
        RoutingObjective objective = RoutingObjective.ShortestThenCrossings)
    {
        double grid = context.Grid;
        if (!IsOnGrid(start, grid) || !IsOnGrid(end, grid))
        {
            return null;
        }

        var startCell = new GridCell(context.ToCellX(start.X), context.ToCellY(start.Y));
        var endCell = new GridCell(context.ToCellX(end.X), context.ToCellY(end.Y));
        if (!InBounds(context, startCell) || !InBounds(context, endCell))
        {
            return null;
        }
        if (startCell == endCell)
        {
            return new List<Point> { start };
        }
        if (!allowEndOnCrossing &&
            context.CrossingCells.Contains(endCell) &&
            !context.BlockedCells.Contains(endCell))
        {
            return null;
        }

        var extraBlocked = new HashSet<GridCell>();
        if (extraBlockedPoints is not null)
        {
            foreach (var point in extraBlockedPoints)
            {
                var cell = new GridCell(context.ToCellX(point.X), context.ToCellY(point.Y));
                if (cell != startCell && cell != endCell)
                {
                    extraBlocked.Add(cell);
                }
            }
        }

        var startState = new SearchState(startCell.X, startCell.Y, -1);
        var frontier = new PriorityQueue<SearchState, RouteCost>();
        var cameFrom = new Dictionary<SearchState, SearchState?>();
        var gScore = new Dictionary<SearchState, RouteCost>();
        var closed = new HashSet<SearchState>();

        RouteCost Heuristic(int x, int y)
        {
            int manhattan = Math.Abs(x - endCell.X) + Math.Abs(y - endCell.Y);
            // 两个目标下长度都是代价的一部分；曼哈顿距离是剩余长度的下界，且不会高估跨越次数。
            return new RouteCost(manhattan, 0, 0, objective);
        }

        var startCost = new RouteCost(0, 0, 0, objective);
        gScore[startState] = startCost;
        cameFrom[startState] = null;
        frontier.Enqueue(startState, Heuristic(startCell.X, startCell.Y));

        SearchState? finalState = null;
        int expansions = 0;
        while (frontier.Count > 0 && expansions < MaxExpansions)
        {
            var state = frontier.Dequeue();
            expansions++;
            if (!closed.Add(state))
            {
                continue;
            }
            var cell = new GridCell(state.X, state.Y);
            RouteCost currentG = gScore[state];

            if (cell == endCell)
            {
                finalState = state;
                break;
            }

            // 在导线内部交叉点：只能直行穿过，不能转弯或停留。
            bool isCrossingOnly = context.CrossingCells.Contains(cell) &&
                                  !context.BlockedCells.Contains(cell) &&
                                  cell != startCell;

            for (int dir = 0; dir < Directions.Length; dir++)
            {
                if (isCrossingOnly && state.Direction >= 0 && dir != state.Direction)
                {
                    continue;
                }
                if (state.Direction >= 0 && dir == (state.Direction ^ 1))
                {
                    continue; // 不走回头路
                }

                int nx = state.X + Directions[dir].X;
                int ny = state.Y + Directions[dir].Y;
                var next = new GridCell(nx, ny);
                if (!InBounds(context, next))
                {
                    continue;
                }
                if (next == startCell)
                {
                    continue;
                }

                bool isEnd = next == endCell;
                if (!isEnd && (context.BlockedCells.Contains(next) || extraBlocked.Contains(next)))
                {
                    continue;
                }
                if (contentIsCrossing(context, next) && isEnd && !allowEndOnCrossing)
                {
                    // 交叉处没有节点时不能作为终点；有节点时该单元会出现在 BlockedCells 中。
                    if (!context.BlockedCells.Contains(next))
                    {
                        continue;
                    }
                }

                var edge = GridEdge.Create(cell, next);
                if (context.BlockedEdges.Contains(edge))
                {
                    continue;
                }
                var from = new Point(cell.X * grid, cell.Y * grid);
                var to = new Point(next.X * grid, next.Y * grid);
                if (SegmentHitsObstacle(context.Obstacles, from, to))
                {
                    continue;
                }

                int crossingCount = 0;
                if (isCrossingOnly)
                {
                    // 离开一个导线内部交叉格才算完成一次跨越；终点/起点不计。
                    crossingCount = context.CrossingWeights.GetValueOrDefault(cell, 1);
                }
                int turnCount = state.Direction >= 0 && dir != state.Direction ? 1 : 0;
                RouteCost tentative = currentG.AddStep(1, crossingCount, turnCount);
                var nextState = new SearchState(nx, ny, dir);
                if (gScore.TryGetValue(nextState, out RouteCost known) && known.CompareTo(tentative) <= 0)
                {
                    continue;
                }

                closed.Remove(nextState);
                gScore[nextState] = tentative;
                cameFrom[nextState] = state;
                frontier.Enqueue(nextState, tentative + Heuristic(nx, ny));
            }
        }

        if (finalState is null)
        {
            return null;
        }

        var cells = new List<Point>();
        SearchState? cursor = finalState;
        var seen = new HashSet<SearchState>();
        while (cursor.HasValue)
        {
            var state = cursor.Value;
            if (!seen.Add(state))
            {
                break;
            }
            cells.Add(new Point(state.X * grid, state.Y * grid));
            cursor = cameFrom.TryGetValue(state, out var parent) ? parent : null;
        }
        cells.Reverse();
        if (cells.Count == 0)
        {
            return null;
        }
        cells[0] = start;
        cells[^1] = end;
        return SchematicGeometry.Normalize(cells);
    }

    private static bool contentIsCrossing(RoutingContext context, GridCell cell) =>
        context.CrossingCells.Contains(cell);

    private static bool IsOnGrid(Point point, double grid)
    {
        double rx = point.X / grid;
        double ry = point.Y / grid;
        return Math.Abs(rx - Math.Round(rx)) < 1e-6 && Math.Abs(ry - Math.Round(ry)) < 1e-6;
    }

    private static bool InBounds(RoutingContext context, GridCell cell) =>
        cell.X >= context.MinX && cell.Y >= context.MinY &&
        cell.X <= context.MaxX && cell.Y <= context.MaxY;

    private static bool SegmentHitsObstacle(IReadOnlyList<Rect> obstacles, Point from, Point to)
    {
        foreach (var rect in obstacles)
        {
            if (SchematicGeometry.SegmentIntersectsRect(from, to, rect))
            {
                return true;
            }
        }
        return false;
    }

    private static bool IsFreeTargetCell(RoutingContext context, GridCell cell)
    {
        if (!InBounds(context, cell))
        {
            return false;
        }
        if (context.BlockedCells.Contains(cell) || context.CrossingCells.Contains(cell))
        {
            return false;
        }
        return true;
    }

    public static bool IsFreeTargetPoint(RoutingContext context, Point point)
    {
        if (!IsOnGrid(point, context.Grid))
        {
            return false;
        }
        var cell = new GridCell(context.ToCellX(point.X), context.ToCellY(point.Y));
        return IsFreeTargetCell(context, cell);
    }

    /// <summary>
    /// 将光标位置收拢到最近的合法自由点（用于光标位于元件碰撞区或导线上时的预览）。
    /// 找不到时返回 false。
    /// </summary>
    public static bool TryClampToFreeTarget(RoutingContext context, Point raw, out Point result)
    {
        double grid = context.Grid;
        raw = SchematicGeometry.Snap(raw, grid);
        var rawCell = new GridCell(context.ToCellX(raw.X), context.ToCellY(raw.Y));
        if (IsFreeTargetCell(context, rawCell))
        {
            result = new Point(rawCell.X * grid, rawCell.Y * grid);
            return true;
        }

        var visited = new HashSet<GridCell> { rawCell };
        var queue = new PriorityQueue<GridCell, double>();
        queue.Enqueue(rawCell, 0);
        while (queue.Count > 0)
        {
            var cell = queue.Dequeue();
            if (IsFreeTargetCell(context, cell))
            {
                result = new Point(cell.X * grid, cell.Y * grid);
                return true;
            }
            foreach (var (dx, dy) in Directions)
            {
                var next = new GridCell(cell.X + dx, cell.Y + dy);
                if (!InBounds(context, next) || !visited.Add(next))
                {
                    continue;
                }
                double dxp = next.X - rawCell.X;
                double dyp = next.Y - rawCell.Y;
                queue.Enqueue(next, dxp * dxp + dyp * dyp);
            }
        }
        result = default;
        return false;
    }

    private readonly record struct SearchState(int X, int Y, int Direction);

    /// <summary>A* 的字典序代价：根据 RoutingObjective 决定长度与跨越次数的优先级，拐点数作最终平局。</summary>
    private readonly struct RouteCost : IComparable<RouteCost>
    {
        public readonly int Length;
        public readonly int Crossings;
        public readonly int Turns;
        public readonly RoutingObjective Objective;

        public RouteCost(int length, int crossings, int turns, RoutingObjective objective)
        {
            Length = length;
            Crossings = crossings;
            Turns = turns;
            Objective = objective;
        }

        public RouteCost AddStep(int length, int crossings, int turns) =>
            new(Length + length, Crossings + crossings, Turns + turns, Objective);

        public int CompareTo(RouteCost other)
        {
            int comparison;
            if (Objective == RoutingObjective.ShortestThenCrossings)
            {
                comparison = Length.CompareTo(other.Length);
                if (comparison != 0) return comparison;
                comparison = Crossings.CompareTo(other.Crossings);
                if (comparison != 0) return comparison;
            }
            else
            {
                comparison = Crossings.CompareTo(other.Crossings);
                if (comparison != 0) return comparison;
                comparison = Length.CompareTo(other.Length);
                if (comparison != 0) return comparison;
            }
            return Turns.CompareTo(other.Turns);
        }

        public static RouteCost operator +(RouteCost left, RouteCost right) =>
            new(left.Length + right.Length, left.Crossings + right.Crossings,
                left.Turns + right.Turns, left.Objective);
    }
}
