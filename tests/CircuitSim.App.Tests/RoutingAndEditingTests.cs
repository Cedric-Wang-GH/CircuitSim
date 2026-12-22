using System.Linq;
using System.Windows;
using CircuitSim.App.Models;
using CircuitSim.App.Services;
using Xunit;

namespace CircuitSim.App.Tests;

public class RoutingAndEditingTests
{
    private static SchematicComponent Component(
        string id,
        string name,
        ComponentVisualType type,
        double x,
        double y,
        double value = 0,
        int rotation = 0) => new()
    {
        Id = id,
        Name = name,
        Type = type,
        X = x,
        Y = y,
        Value = value,
        Rotation = rotation,
    };

    private static SchematicWire Wire(params (double X, double Y)[] points) => new()
    {
        Points = points.Select(point => new WirePoint(point.X, point.Y)).ToList(),
    };

    private static SchematicDocument CreateCrossingDocument()
    {
        var document = new SchematicDocument();
        document.Components.AddRange(new[]
        {
            Component("ra", "RA", ComponentVisualType.Resistor, 100, 100, 1000),
            Component("rb", "RB", ComponentVisualType.Resistor, 400, 100, 1000),
            Component("rc", "RC", ComponentVisualType.Resistor, 250, 300, 1000, 90),
            Component("rd", "RD", ComponentVisualType.Resistor, 250, 0, 1000, 90),
        });
        document.Wires.Add(Wire((140, 100), (360, 100))); // RA.pin1 -> RB.pin0
        document.Wires.Add(Wire((250, 260), (250, 40)));  // RC.pin0 -> RD.pin1，穿过上方导线
        return document;
    }

    [Theory]
    [InlineData(ComponentVisualType.Resistor)]
    [InlineData(ComponentVisualType.Capacitor)]
    [InlineData(ComponentVisualType.Inductor)]
    [InlineData(ComponentVisualType.VoltageSource)]
    [InlineData(ComponentVisualType.CurrentSource)]
    [InlineData(ComponentVisualType.Switch)]
    [InlineData(ComponentVisualType.Ground)]
    [InlineData(ComponentVisualType.Diode)]
    [InlineData(ComponentVisualType.Led)]
    [InlineData(ComponentVisualType.Npn)]
    [InlineData(ComponentVisualType.Pnp)]
    [InlineData(ComponentVisualType.Nmos)]
    [InlineData(ComponentVisualType.Pmos)]
    [InlineData(ComponentVisualType.Ne555)]
    public void ComponentPins_AreOutsideOwnCollisionVolume_ForAllRotations(ComponentVisualType type)
    {
        for (int rotation = 0; rotation < 360; rotation += 90)
        {
            var component = new SchematicComponent
            {
                Id = "c1",
                Name = "C1",
                Type = type,
                X = 200,
                Y = 200,
                Value = 1000,
                Rotation = rotation,
            };
            var labels = new Dictionary<string, string>();
            var rects = ComponentGeometry.GetCollisionRects(component, labels, includeMargin: true);
            for (int pin = 0; pin < ComponentGeometry.PinCount(type); pin++)
            {
                var position = ComponentGeometry.GetPinWorld(component, pin);
                Assert.DoesNotContain(rects, rect => SchematicGeometry.PointInRect(rect, position));
            }
        }
    }

    [Fact]
    public void Router_AvoidsComponentCollisionRectangles()
    {
        var document = new SchematicDocument();
        var component = Component("r1", "R1", ComponentVisualType.Resistor, 150, 100, 1000);
        document.Components.Add(component);
        var labels = SchematicLayoutEngine.ComputePinNodeLabels(document);
        var context = RoutingContextBuilder.Build(document, new Rect(0, 0, 400, 300), labels);

        var path = CircuitRouter.Route(context, new Point(20, 100), new Point(380, 100));

        Assert.NotNull(path);
        Assert.True(path!.Count >= 2);
        Assert.Contains(path!, point => Math.Abs(point.Y - 100) > 0.1);
        var obstacles = ComponentGeometry.GetCollisionRects(component, labels, includeMargin: true);
        for (int i = 0; i + 1 < path.Count; i++)
        {
            foreach (var rect in obstacles)
            {
                Assert.False(
                    SchematicGeometry.SegmentIntersectsRect(path[i], path[i + 1], rect),
                    $"路径段 {path[i]} -> {path[i + 1]} 与碰撞矩形 {rect} 相交。");
            }
        }
    }

    [Fact]
    public void Router_AllowsCrossingWireInterior_AndDoesNotOverlapCollinearly()
    {
        var document = new SchematicDocument();
        document.Wires.Add(Wire((0, 100), (200, 100)));
        var context = RoutingContextBuilder.Build(document, new Rect(0, 0, 400, 300), null);

        // 垂直穿过已有导线内部：允许（不连接、不相交于端点或拐点）。
        var cross = CircuitRouter.Route(context, new Point(50, 0), new Point(50, 200));
        Assert.NotNull(cross);
        Assert.Contains(cross!, point => point.X == 50 && point.Y == 0);
        Assert.Contains(cross, point => point.X == 50 && point.Y == 200);

        // 沿已有导线方向穿过会产生共线重叠，必须绕行。
        var detour = CircuitRouter.Route(context, new Point(50, 100), new Point(250, 100));
        Assert.NotNull(detour);
        for (int i = 0; i + 1 < detour!.Count; i++)
        {
            Assert.False(
                SchematicGeometry.SegmentsCollinearOverlap(
                    detour[i], detour[i + 1], new Point(0, 100), new Point(200, 100)),
                $"路由结果与已有导线共线重叠：{detour[i]} -> {detour[i + 1]}");
        }
    }

    [Fact]
    public void Router_SupportsNegativeWorldBounds()
    {
        var document = new SchematicDocument();
        var component = Component("r1", "R1", ComponentVisualType.Resistor, -100, 0, 1000);
        document.Components.Add(component);
        var labels = SchematicLayoutEngine.ComputePinNodeLabels(document);
        var context = RoutingContextBuilder.Build(document, new Rect(-300, -200, 600, 400), labels);

        var path = CircuitRouter.Route(context, new Point(-180, 0), new Point(-20, 0));

        Assert.NotNull(path);
        Assert.Contains(path!, point => Math.Abs(point.Y) > 0.1);
        foreach (var point in path)
        {
            Assert.True(point.X <= -20);
            Assert.True(point.X >= -180);
        }
    }

    [Fact]
    public void LayoutEngine_MoveComponent_ReroutesConnectedWiresAndPreservesEndpoints()
    {
        var document = new SchematicDocument();
        document.Components.AddRange(new[]
        {
            Component("v1", "V1", ComponentVisualType.VoltageSource, 100, 200, 10),
            Component("r1", "R1", ComponentVisualType.Resistor, 400, 200, 1000),
            Component("gnd", "GND1", ComponentVisualType.Ground, 80, 300),
        });
        document.Wires.Add(Wire((60, 200), (60, 100), (360, 100), (360, 200)));
        document.Wires.Add(Wire((140, 200), (140, 300), (80, 300)));

        bool planned = SchematicLayoutEngine.TryPlanComponentChange(
            document,
            "v1",
            100,
            100,
            0,
            new Rect(0, 0, 800, 600),
            out var plan,
            out string reason);

        Assert.True(planned, reason);
        var moved = plan.Components.First(component => component.Id == "v1");
        Assert.Equal(100, moved.X);
        Assert.Equal(100, moved.Y);
        var wireA = plan.Wires.First(wire => wire.Points[^1].X == 360);
        var wireB = plan.Wires.First(wire => wire.Points[^1].X == 80);
        Assert.Equal(60, wireA.Points[0].X);
        Assert.Equal(100, wireA.Points[0].Y);
        Assert.Equal(140, wireB.Points[0].X);
        Assert.Equal(100, wireB.Points[0].Y);

        var labels = SchematicLayoutEngine.ComputePinNodeLabels(plan);
        var obstacles = ComponentGeometry.GetCollisionRects(moved, labels, includeMargin: true);
        foreach (var wire in plan.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                foreach (var rect in obstacles)
                {
                    Assert.False(
                        SchematicGeometry.SegmentIntersectsRect(points[i], points[i + 1], rect),
                        $"移动后导线与元件碰撞矩形相交：{points[i]} -> {points[i + 1]}");
                }
            }
        }
    }

    [Fact]
    public void LayoutEngine_MoveOntoAnotherComponent_IsRejected()
    {
        var document = new SchematicDocument();
        document.Components.AddRange(new[]
        {
            Component("v1", "V1", ComponentVisualType.VoltageSource, 100, 200, 10),
            Component("r1", "R1", ComponentVisualType.Resistor, 400, 200, 1000),
        });

        bool planned = SchematicLayoutEngine.TryPlanComponentChange(
            document,
            "v1",
            400,
            200,
            0,
            new Rect(0, 0, 800, 600),
            out _,
            out _);

        Assert.False(planned);
    }

    [Fact]
    public void LayoutEngine_MoveComponent_FarOutsideOldCanvasBounds_IsAllowed()
    {
        var document = new SchematicDocument();
        document.Components.Add(Component("r1", "R1", ComponentVisualType.Resistor, 100, 100, 1000));

        bool planned = SchematicLayoutEngine.TryPlanComponentChange(
            document,
            "r1",
            5000,
            -3000,
            0,
            new Rect(0, 0, 900, 600),
            out var plan,
            out string reason);

        Assert.True(planned, reason);
        var moved = plan.Components.Single(component => component.Id == "r1");
        Assert.Equal(5000, moved.X);
        Assert.Equal(-3000, moved.Y);
    }
}
