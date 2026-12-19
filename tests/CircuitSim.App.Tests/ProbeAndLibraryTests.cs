using System.IO;
using System.Linq;
using CircuitSim.App.Models;
using CircuitSim.App.Services;
using CircuitSim.Core;
using Xunit;

namespace CircuitSim.App.Tests;

public class ProbeAndLibraryTests
{
    private static SchematicDocument CreateDividerDocument()
    {
        var document = new SchematicDocument();
        document.Components.AddRange(new[]
        {
            new SchematicComponent
            {
                Id = "v1", Name = "V1", Type = ComponentVisualType.VoltageSource,
                X = 100, Y = 100, Value = 10,
            },
            new SchematicComponent
            {
                Id = "r1", Name = "R1", Type = ComponentVisualType.Resistor,
                X = 300, Y = 100, Value = 1000,
            },
            new SchematicComponent
            {
                Id = "r2", Name = "R2", Type = ComponentVisualType.Resistor,
                X = 500, Y = 100, Value = 1000,
            },
            new SchematicComponent
            {
                Id = "gnd", Name = "GND1", Type = ComponentVisualType.Ground,
                X = 80, Y = 300,
            },
        });
        document.Wires.AddRange(new[]
        {
            Wire("w1", (60, 100), (60, 40), (260, 40), (260, 100)),
            Wire("w2", (340, 100), (460, 100)),
            Wire("w3", (540, 100), (540, 20), (140, 20), (140, 100)),
            Wire("w4", (140, 100), (140, 300), (80, 300)),
        });
        return document;
    }

    private static SchematicWire Wire(string id, params (double X, double Y)[] points) => new()
    {
        Id = id,
        Points = points.Select(point => new WirePoint(point.X, point.Y)).ToList(),
    };

    [Fact]
    public void CurrentProbe_OnWire_MeasuresCurrentInReferenceDirection()
    {
        var document = CreateDividerDocument();
        var currentProbe = new SchematicProbe
        {
            Id = "ip1",
            Kind = ProbeKind.Current,
            X = 400,
            Y = 100,
            WireId = "w2",
            DirectionX = 1,
            DirectionY = 0,
        };
        var voltageProbe = new SchematicProbe
        {
            Id = "vp1",
            Kind = ProbeKind.Voltage,
            X = 430,
            Y = 100,
            WireId = "w2",
        };
        document.Probes.Add(currentProbe);
        document.Probes.Add(voltageProbe);

        var schematicNetlist = NetlistBuilder.BuildWithNodeMap(document);

        Assert.True(schematicNetlist.ProbeCurrentElements.TryGetValue("ip1", out string? probeElement));
        Assert.True(schematicNetlist.ProbeNodes.TryGetValue("vp1", out string? probeNode));
        Assert.NotEqual("0", probeNode);
        Assert.Contains(schematicNetlist.Netlist.Elements, element => element.Name == probeElement && element.Type == ElementType.VoltageSource);

        var result = CircuitSolver.Simulate(schematicNetlist.Netlist, new SimulationSettings());
        var op = result.OperatingPoint!;
        Assert.Equal(0.005, op.ElementCurrents[probeElement!], 9);
        Assert.Equal(5.0, op.NodeVoltages[probeNode!], 9);
    }

    [Fact]
    public void CurrentProbe_ReversedReferenceDirection_NegatesMeasuredCurrent()
    {
        var document = CreateDividerDocument();
        document.Probes.Add(new SchematicProbe
        {
            Id = "ip1",
            Kind = ProbeKind.Current,
            X = 400,
            Y = 100,
            WireId = "w2",
            DirectionX = -1,
            DirectionY = 0,
        });

        var schematicNetlist = NetlistBuilder.BuildWithNodeMap(document);
        var result = CircuitSolver.Simulate(schematicNetlist.Netlist, new SimulationSettings());
        string probeElement = schematicNetlist.ProbeCurrentElements["ip1"];

        Assert.Equal(-0.005, result.OperatingPoint!.ElementCurrents[probeElement], 9);
    }

    [Fact]
    public void CurrentProbe_AtExistingNode_IsRejected()
    {
        var document = CreateDividerDocument();
        document.Probes.Add(new SchematicProbe
        {
            Id = "ip1",
            Kind = ProbeKind.Current,
            X = 340,
            Y = 100,
            WireId = "w2",
            DirectionX = 1,
        });

        Assert.Throws<CircuitValidationException>(() => NetlistBuilder.BuildWithNodeMap(document));
    }

    [Fact]
    public void ComponentLibrary_SearchByModelCategoryAndKeyword()
    {
        Assert.Contains(ComponentLibrary.Categories, category => category == "晶体管");
        Assert.Contains(ComponentLibrary.Categories, category => category == "IC");
        Assert.Contains(ComponentLibrary.All, definition => definition.Type == ComponentVisualType.Ne555);
        Assert.Contains(ComponentLibrary.All, definition => definition.Type == ComponentVisualType.Nmos);
        Assert.Contains(ComponentLibrary.All, definition => definition.Type == ComponentVisualType.Pmos);

        var transistor = ComponentLibrary.Search("2n2222").Single();
        Assert.Equal(ComponentVisualType.Npn, transistor.Type);
        Assert.Equal("晶体管", transistor.Category);

        var timer = ComponentLibrary.Search("555").Single();
        Assert.Equal(ComponentVisualType.Ne555, timer.Type);

        var led = ComponentLibrary.Search("发光二极管").ToList();
        Assert.True(led.Count >= 1);
        Assert.All(led, definition => Assert.Equal(ComponentVisualType.Led, definition.Type));
    }

    [Fact]
    public void Favorites_PersistAndLoad()
    {
        string originalPath = ComponentFavorites.FilePath;
        string path = Path.Combine(Path.GetTempPath(), $"circuitsim-favorites-{Guid.NewGuid():N}.json");
        try
        {
            ComponentFavorites.FilePath = path;
            ComponentFavorites.Save(new[] { "resistor", "npn-2n2222", "ic-ne555" });

            var loaded = ComponentFavorites.Load();

            Assert.Contains("resistor", loaded);
            Assert.Contains("npn-2n2222", loaded);
            Assert.Contains("ic-ne555", loaded);
            Assert.DoesNotContain("capacitor", loaded);
        }
        finally
        {
            ComponentFavorites.FilePath = originalPath;
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public void NewComponentTypes_AreMappedToNetlistElementsAndPinCounts()
    {
        var document = new SchematicDocument();
        document.Components.AddRange(new[]
        {
            new SchematicComponent { Id = "q1", Name = "Q1", Type = ComponentVisualType.Npn, Model = "2N2222", X = 200, Y = 200 },
            new SchematicComponent { Id = "m1", Name = "M1", Type = ComponentVisualType.Nmos, Model = "2N7000", X = 400, Y = 200 },
            new SchematicComponent { Id = "u1", Name = "U1", Type = ComponentVisualType.Ne555, Model = "NE555", X = 700, Y = 200 },
        });

        var schematicNetlist = NetlistBuilder.BuildWithNodeMap(document);

        Assert.Equal(3, schematicNetlist.Netlist.Elements.Count);
        var q1 = schematicNetlist.Netlist.Elements.Single(element => element.Name == "Q1");
        Assert.Equal(ElementType.Npn, q1.Type);
        Assert.Equal(3, q1.TerminalCount);
        Assert.Equal(200, q1.BetaForward);
        var m1 = schematicNetlist.Netlist.Elements.Single(element => element.Name == "M1");
        Assert.Equal(ElementType.Nmos, m1.Type);
        Assert.Equal(3, m1.TerminalCount);
        var u1 = schematicNetlist.Netlist.Elements.Single(element => element.Name == "U1");
        Assert.Equal(ElementType.Ne555, u1.Type);
        Assert.Equal(8, u1.TerminalCount);
        Assert.Equal("NE555", u1.Model);
        Assert.Equal(3 + 3 + 8, schematicNetlist.PinNodes.Count);
    }
}
