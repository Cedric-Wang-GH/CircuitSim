using System.IO;
using System.Linq;
using CircuitSim.App.Models;
using CircuitSim.App.Services;
using CircuitSim.Core;
using Xunit;

namespace CircuitSim.App.Tests;

public class AppServicesTests
{
    private static void AssertClose(double expected, double actual, double tolerance = 1e-9)
    {
        double difference = Math.Abs(expected - actual);
        Assert.True(
            difference <= tolerance,
            $"期望值 {expected:G12}，实际值 {actual:G12}，差值 {difference:G4}，容差 {tolerance:G4}。");
    }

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

    private static bool IsOnGrid(double value)
    {
        double cells = value / ComponentGeometry.GridSize;
        return Math.Abs(cells - Math.Round(cells)) < 1e-9;
    }

    private static SchematicDocument CreateDividerDocument()
    {
        var document = new SchematicDocument();
        document.Components.AddRange(new[]
        {
            Component("v1", "V1", ComponentVisualType.VoltageSource, 100, 100, 10),
            Component("r1", "R1", ComponentVisualType.Resistor, 300, 100, 1000),
            Component("r2", "R2", ComponentVisualType.Resistor, 500, 100, 1000),
            Component("gnd", "GND1", ComponentVisualType.Ground, 80, 300),
        });
        document.Wires.AddRange(new[]
        {
            Wire((60, 100), (60, 40), (260, 40), (260, 100)),
            Wire((340, 100), (460, 100)),
            Wire((540, 100), (540, 20), (140, 20), (140, 100)),
            Wire((140, 100), (140, 300), (80, 300)),
        });
        return document;
    }

    [Theory]
    [InlineData("4.7k", 4700)]
    [InlineData("10u", 1e-5)]
    [InlineData("1meg", 1e6)]
    [InlineData("5V", 5)]
    [InlineData("1m", 1e-3)]
    [InlineData("2.2M", 2.2e6)]
    [InlineData("100n", 1e-7)]
    public void EngineeringUnits_ParsesPrefixes(string text, double expected)
    {
        Assert.True(EngineeringUnits.TryParse(text, out double value));
        AssertClose(expected, value, Math.Abs(expected) * 1e-12 + 1e-15);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1..2k")]
    public void EngineeringUnits_RejectsInvalidText(string text)
    {
        Assert.False(EngineeringUnits.TryParse(text, out _));
    }

    [Fact]
    public void EngineeringUnits_FormatsWithPrefixes()
    {
        Assert.Equal("4.7 kΩ", EngineeringUnits.Format(4700, "Ω"));
        Assert.Equal("1 mA", EngineeringUnits.Format(0.001, "A"));
        Assert.Equal("1 µF", EngineeringUnits.Format(1e-6, "F"));
        Assert.Equal("0 V", EngineeringUnits.Format(0, "V"));
    }

    [Fact]
    public void ComponentGeometry_RotatesPinsAndHitTests()
    {
        var resistor = new SchematicComponent
        {
            Type = ComponentVisualType.Resistor,
            X = 100,
            Y = 100,
            Rotation = 90,
        };

        var pin0 = ComponentGeometry.GetPinWorld(resistor, 0);
        var pin1 = ComponentGeometry.GetPinWorld(resistor, 1);

        AssertClose(100, pin0.X);
        AssertClose(60, pin0.Y);
        AssertClose(100, pin1.X);
        AssertClose(140, pin1.Y);
        Assert.True(ComponentGeometry.HitTest(resistor, new System.Windows.Point(100, 100)));
        Assert.False(ComponentGeometry.HitTest(resistor, new System.Windows.Point(200, 100)));
    }

    [Fact]
    public void ComponentCollision_IncludesBodyAndLabels()
    {
        var resistor = new SchematicComponent
        {
            Id = "r1",
            Name = "R1",
            Type = ComponentVisualType.Resistor,
            X = 100,
            Y = 100,
            Value = 1000,
        };
        var labels = new Dictionary<string, string> { ["r1:0"] = "1", ["r1:1"] = "2" };
        var rects = ComponentGeometry.GetCollisionRects(resistor, labels);
        Assert.True(rects.Count >= 3); // 本体 + 名称/数值 + 节点编号
        Assert.Contains(rects, rect => rect.Contains(new System.Windows.Point(100, 100)));
        Assert.Contains(rects, rect => rect.Contains(new System.Windows.Point(76, 54))); // 名称标签附近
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
    public void ComponentBody_IsAlignedToGrid(ComponentVisualType type)
    {
        var body = ComponentGeometry.GetBodyLocalRect(type);

        Assert.True(IsOnGrid(body.X), $"{type} 本体 Left 不在网格上：{body.X}");
        Assert.True(IsOnGrid(body.Y), $"{type} 本体 Top 不在网格上：{body.Y}");
        Assert.True(IsOnGrid(body.Width), $"{type} 本体宽度不在网格上：{body.Width}");
        Assert.True(IsOnGrid(body.Height), $"{type} 本体高度不在网格上：{body.Height}");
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
    public void ComponentLabels_StartOnGrid_ForAllRotations(ComponentVisualType type)
    {
        for (int rotation = 0; rotation < 360; rotation += 90)
        {
            var component = Component(
                "c1",
                "C1",
                type,
                500,
                250,
                1000,
                rotation);
            var nodes = new Dictionary<string, string> { ["c1:0"] = "1", ["c1:1"] = "2" };
            foreach (var label in ComponentGeometry.GetLabels(component, nodes))
            {
                Assert.True(
                    IsOnGrid(label.Rect.X) && IsOnGrid(label.Rect.Y),
                    $"{type} 旋转 {rotation} 的标签 {label.Text} 起点不在网格上：({label.Rect.X}, {label.Rect.Y})");
            }
        }
    }

    [Fact]
    public void NetlistBuilder_TranslatesSchematicToWorkingNetlist()
    {
        var document = CreateDividerDocument();

        var netlist = NetlistBuilder.Build(document);
        var result = CircuitSolver.Simulate(netlist, new SimulationSettings());

        Assert.NotNull(result.OperatingPoint);
        AssertClose(10, result.OperatingPoint!.NodeVoltages["1"]);
        AssertClose(5, result.OperatingPoint.NodeVoltages["2"]);
        AssertClose(-0.005, result.OperatingPoint.ElementCurrents["V1"]);
    }

    [Fact]
    public void NetlistBuilder_InvalidWireWithoutPoints_Throws()
    {
        var document = new SchematicDocument();
        document.Components.Add(
            new SchematicComponent { Id = "r1", Name = "R1", Type = ComponentVisualType.Resistor, Value = 1000 });
        document.Wires.Add(new SchematicWire());

        Assert.Throws<CircuitValidationException>(() => NetlistBuilder.Build(document));
    }

    [Fact]
    public void NetlistBuilder_ReturnsPinToNodeMapping()
    {
        var document = CreateDividerDocument();

        var schematicNetlist = NetlistBuilder.BuildWithNodeMap(document);

        Assert.Equal("1", schematicNetlist.PinNodes["v1:0"]);
        Assert.Equal("0", schematicNetlist.PinNodes["v1:1"]);
        Assert.Equal("2", schematicNetlist.PinNodes["r1:1"]);
        Assert.Equal("0", schematicNetlist.PinNodes["gnd:0"]);
    }

    [Fact]
    public void SchematicFile_RoundTripsPathPointsAndConnectionPoints()
    {
        var document = new SchematicDocument();
        document.Components.Add(new SchematicComponent
        {
            Id = "r1",
            Name = "R1",
            Type = ComponentVisualType.Resistor,
            Value = 4700,
            X = 120,
            Y = 80,
            Rotation = 90,
        });
        document.Wires.Add(Wire((120, 40), (120, 80), (200, 80)));
        document.ConnectionPoints.Add(new SchematicConnectionPoint
        {
            X = 120,
            Y = 80,
            Kind = ConnectionPointKind.Manual,
        });

        string path = Path.Combine(Path.GetTempPath(), $"circuitsim-test-{Guid.NewGuid():N}.circ.json");
        try
        {
            SchematicFileService.Save(document, path);
            var loaded = SchematicFileService.Load(path);
            Assert.Single(loaded.Components);
            Assert.Equal("R1", loaded.Components[0].Name);
            Assert.Equal(4700, loaded.Components[0].Value);
            Assert.Equal(90, loaded.Components[0].Rotation);
            Assert.Single(loaded.Wires);
            Assert.Equal(3, loaded.Wires[0].Points.Count);
            Assert.Null(loaded.Wires[0].ComponentA);
            Assert.Single(loaded.ConnectionPoints);
            Assert.Equal(ConnectionPointKind.Manual, loaded.ConnectionPoints[0].Kind);
            Assert.Equal(3, loaded.Version);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("voltage-divider.circ.json", 4)]
    [InlineData("rc-charging.circ.json", 5)]
    [InlineData("rl-transient.circ.json", 5)]
    [InlineData("connection-points.circ.json", 5)]
    [InlineData("probe-demo.circ.json", 5)]
    public void SampleFiles_LoadAndBuildNetlist(string fileName, int expectedComponentCount)
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !Directory.Exists(Path.Combine(directory, "samples")))
        {
            directory = Directory.GetParent(directory)?.FullName;
        }
        Assert.NotNull(directory);

        var document = SchematicFileService.Load(Path.Combine(directory!, "samples", fileName));
        Assert.Equal(expectedComponentCount, document.Components.Count);
        Assert.Equal(3, document.Version);
        Assert.All(document.Wires, wire => Assert.True(wire.Points.Count >= 2));
        Assert.All(document.Wires, wire => Assert.Null(wire.ComponentA));
        var netlist = NetlistBuilder.Build(document);
        Assert.NotEmpty(netlist.Elements);
    }

    [Fact]
    public void RcSample_SimulatesToSourceVoltage()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !Directory.Exists(Path.Combine(directory, "samples")))
        {
            directory = Directory.GetParent(directory)?.FullName;
        }
        Assert.NotNull(directory);

        var document = SchematicFileService.Load(Path.Combine(directory!, "samples", "rc-charging.circ.json"));
        var netlist = NetlistBuilder.Build(document);
        var result = CircuitSolver.Simulate(
            netlist,
            new SimulationSettings
            {
                Analysis = AnalysisKind.Transient,
                StepSize = 1e-5,
                StopTime = 5e-3,
                ComputeDcOperatingPoint = false,
            });

        Assert.NotNull(result.Transient);
        AssertClose(5, result.Transient!.NodeVoltages["2"][^1], 0.05);
    }

    [Fact]
    public void RlSample_SimulatesCurrentRise()
    {
        string? directory = AppContext.BaseDirectory;
        while (directory is not null && !Directory.Exists(Path.Combine(directory, "samples")))
        {
            directory = Directory.GetParent(directory)?.FullName;
        }
        Assert.NotNull(directory);

        var document = SchematicFileService.Load(Path.Combine(directory!, "samples", "rl-transient.circ.json"));
        var netlist = NetlistBuilder.Build(document);
        Assert.True(EngineeringUnits.TryParse("10u", out double step));
        Assert.True(EngineeringUnits.TryParse("5m", out double stop));
        var result = CircuitSolver.Simulate(
            netlist,
            new SimulationSettings
            {
                Analysis = AnalysisKind.Transient,
                StepSize = step,
                StopTime = stop,
                ComputeDcOperatingPoint = false,
            });

        Assert.NotNull(result.Transient);
        AssertClose(0, result.Transient!.ElementCurrents["L1"][0], 1e-9);
        AssertClose(0.005, result.Transient.ElementCurrents["L1"][^1], 5e-5);
    }
}
