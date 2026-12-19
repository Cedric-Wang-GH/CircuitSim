using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using CircuitSim.App.Controls;
using CircuitSim.App.Models;
using CircuitSim.App.Services;
using Xunit;

namespace CircuitSim.App.Tests;

public class ViewInteractionTests
{
    private static readonly BindingFlags PrivateInstance =
        BindingFlags.Instance | BindingFlags.NonPublic;

    private static T RunOnSta<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception exception)
            {
                error = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
        return result;
    }

    private static void RunOnSta(Action action) => RunOnSta(() =>
    {
        action();
        return 0;
    });

    private static SchematicView CreateView(SchematicDocument document, DocumentHistory history)
    {
        var view = new SchematicView
        {
            Width = 900,
            Height = 600,
            History = history,
        };
        view.Measure(new Size(900, 600));
        view.Arrange(new Rect(0, 0, 900, 600));
        view.Document = document;
        view.SetPinNodeLabels(SchematicLayoutEngine.ComputePinNodeLabels(document));
        return view;
    }

    private static void InvokePrivate(object target, string methodName, params object[] arguments)
    {
        var method = target.GetType().GetMethod(methodName, PrivateInstance)
                     ?? throw new MissingMethodException(target.GetType().Name, methodName);
        method.Invoke(target, arguments);
    }

    private static T GetPrivateField<T>(object target, string fieldName)
    {
        var field = target.GetType().GetField(fieldName, PrivateInstance)
                    ?? throw new MissingFieldException(target.GetType().Name, fieldName);
        return (T)field.GetValue(target)!;
    }

    private static SchematicDocument CreateTwoComponentDocument()
    {
        var document = new SchematicDocument();
        document.Components.Add(new SchematicComponent
        {
            Id = "v1",
            Name = "V1",
            Type = ComponentVisualType.VoltageSource,
            X = 100,
            Y = 200,
            Value = 10,
        });
        document.Components.Add(new SchematicComponent
        {
            Id = "r1",
            Name = "R1",
            Type = ComponentVisualType.Resistor,
            X = 400,
            Y = 200,
            Value = 1000,
        });
        return document;
    }

    private static SchematicDocument CreateWiringDocument(params SchematicWire[] wires)
    {
        var document = new SchematicDocument();
        document.Components.Add(new SchematicComponent
        {
            Id = "v1",
            Name = "V1",
            Type = ComponentVisualType.VoltageSource,
            X = 100,
            Y = 300,
            Value = 10,
        });
        document.Wires.AddRange(wires);
        return document;
    }

    private static SchematicWire Wire(string id, params (double X, double Y)[] points) => new()
    {
        Id = id,
        Points = points.Select(point => new WirePoint(point.X, point.Y)).ToList(),
    };

    [Fact]
    public void Wiring_FixedPointThenTargetPin_CreatesWireWithRecordedUndo()
    {
        RunOnSta(() =>
        {
            var document = CreateTwoComponentDocument();
            var history = new DocumentHistory();
            var view = CreateView(document, history);
            var start = new Point(60, 200);   // V1 引脚 1
            var fixedPoint = new Point(60, 400);
            var target = new Point(360, 200); // R1 引脚 1

            InvokePrivate(view, "StartWiring", start);
            InvokePrivate(view, "HandleWiringClick", fixedPoint);
            InvokePrivate(view, "HandleWiringClick", target);

            Assert.Single(view.Document.Wires);
            var points = view.Document.Wires[0].Points;
            Assert.True(points.Count >= 3);
            Assert.Equal(60, points[0].X);
            Assert.Equal(200, points[0].Y);
            Assert.Equal(360, points[^1].X);
            Assert.Equal(200, points[^1].Y);
            Assert.Equal(1, history.Count);
        });
    }

    [Fact]
    public void Escape_WithoutFixedPoint_DoesNotCreateWire()
    {
        RunOnSta(() =>
        {
            var document = CreateTwoComponentDocument();
            var history = new DocumentHistory();
            var view = CreateView(document, history);

            InvokePrivate(view, "StartWiring", new Point(60, 200));
            view.HandleEscape();

            Assert.Empty(view.Document.Wires);
            Assert.Equal(0, history.Count);
        });
    }

    [Fact]
    public void Escape_WithFixedPoint_KeepsFixedSegmentsAsWire()
    {
        RunOnSta(() =>
        {
            var document = CreateTwoComponentDocument();
            var history = new DocumentHistory();
            var view = CreateView(document, history);

            InvokePrivate(view, "StartWiring", new Point(60, 200));
            InvokePrivate(view, "HandleWiringClick", new Point(60, 400));
            view.HandleEscape();

            Assert.Single(view.Document.Wires);
            Assert.Equal(1, history.Count);
            var points = view.Document.Wires[0].Points;
            Assert.Equal(60, points[0].X);
            Assert.Equal(200, points[0].Y);
        });
    }

    [Fact]
    public void UndoDuringWiring_RemovesLastFixedPoint()
    {
        RunOnSta(() =>
        {
            var document = CreateTwoComponentDocument();
            var history = new DocumentHistory();
            var view = CreateView(document, history);

            InvokePrivate(view, "StartWiring", new Point(60, 200));
            InvokePrivate(view, "HandleWiringClick", new Point(60, 400));

            var wirePointsField = typeof(SchematicView).GetField("_wirePoints", PrivateInstance)!;
            var wirePoints = (List<Point>)wirePointsField.GetValue(view)!;
            Assert.True(wirePoints.Count >= 2);

            Assert.True(view.TryHandleUndo());
            Assert.Single(wirePoints);
            view.HandleEscape();
            Assert.Empty(view.Document.Wires);
            Assert.Equal(0, history.Count);
        });
    }

    [Fact]
    public void NodeTool_PlacesManualConnectionPointOnWireAndIgnoresDuplicateClick()
    {
        RunOnSta(() =>
        {
            var document = new SchematicDocument();
            document.Wires.Add(new SchematicWire
            {
                Points = new List<WirePoint> { new(100, 100), new(300, 100) },
            });
            var view = CreateView(document, new DocumentHistory());

            view.SetNodeToolMode(true);
            InvokePrivate(view, "HandleNodeToolClick", new Point(200, 100));
            InvokePrivate(view, "HandleNodeToolClick", new Point(200, 100));

            Assert.Single(view.Document.ConnectionPoints);
            var marker = view.Document.ConnectionPoints[0];
            Assert.Equal(200, marker.X);
            Assert.Equal(100, marker.Y);
            Assert.Equal(ConnectionPointKind.Manual, marker.Kind);
        });
    }

    [Fact]
    public void RotationPreview_IsAppliedOnlyAfterConfirmation()
    {
        RunOnSta(() =>
        {
            var document = new SchematicDocument();
            var component = new SchematicComponent
            {
                Id = "r1",
                Name = "R1",
                Type = ComponentVisualType.Resistor,
                X = 200,
                Y = 200,
                Value = 1000,
            };
            document.Components.Add(component);
            var history = new DocumentHistory();
            var view = CreateView(document, history);
            view.Select(component);

            view.RotateOrPreview();
            Assert.Equal(0, view.Document.Components[0].Rotation);

            InvokePrivate(view, "TryCommitRotation");
            Assert.Equal(90, view.Document.Components[0].Rotation);
            Assert.Equal(1, history.Count);
        });
    }

    [Fact]
    public void ComponentPlacement_ValidPosition_IsCommittedOnlyOnTryCommit()
    {
        RunOnSta(() =>
        {
            var document = new SchematicDocument();
            var history = new DocumentHistory();
            var view = CreateView(document, history);
            var template = new SchematicComponent
            {
                Id = "r1",
                Name = "R1",
                Type = ComponentVisualType.Resistor,
                Value = 1000,
            };

            view.BeginComponentPlacement(template);
            InvokePrivate(view, "UpdatePlacementCandidate", new Point(300, 200));
            Assert.Empty(view.Document.Components);

            InvokePrivate(view, "TryCommitPlacement");
            Assert.Single(view.Document.Components);
            var placed = view.Document.Components[0];
            Assert.Equal("r1", placed.Id);
            Assert.Equal(300, placed.X);
            Assert.Equal(200, placed.Y);
            Assert.Equal(1, history.Count);
        });
    }

    [Fact]
    public void Viewport_StartsAtHomeCenter_AndPanRecenterRestoresIt()
    {
        RunOnSta(() =>
        {
            var view = CreateView(new SchematicDocument(), new DocumentHistory());

            Assert.Equal(SchematicView.HomePoint, view.ViewCenter);

            view.PanBy(125, -75);
            Assert.Equal(SchematicView.HomePoint.X + 125, view.ViewCenter.X);
            Assert.Equal(SchematicView.HomePoint.Y - 75, view.ViewCenter.Y);

            view.CenterView();
            Assert.Equal(SchematicView.HomePoint, view.ViewCenter);
        });
    }

    [Fact]
    public void Viewport_MouseWorldMapping_PutsWorldCenterAtViewCenter()
    {
        RunOnSta(() =>
        {
            var view = CreateView(new SchematicDocument(), new DocumentHistory());
            var toWorld = typeof(SchematicView).GetMethod(
                "ScreenToWorld",
                PrivateInstance);

            Assert.NotNull(toWorld);
            var world = (Point)toWorld!.Invoke(view, new object[] { new Point(450, 300) })!;
            Assert.Equal(SchematicView.HomePoint, world);
        });
    }

    [Fact]
    public void Zoom_ScalesScreenToWorldAroundViewCenter()
    {
        RunOnSta(() =>
        {
            var view = CreateView(new SchematicDocument(), new DocumentHistory());
            view.SetZoom(2);

            var toWorld = typeof(SchematicView).GetMethod("ScreenToWorld", PrivateInstance)!;
            var center = (Point)toWorld.Invoke(view, new object[] { new Point(450, 300) })!;
            var east = (Point)toWorld.Invoke(view, new object[] { new Point(550, 300) })!;

            Assert.Equal(2, view.Zoom);
            Assert.Equal(SchematicView.HomePoint, center);
            Assert.Equal(SchematicView.HomePoint.X + 50, east.X, 6);
            Assert.Equal(SchematicView.HomePoint.Y, east.Y, 6);

            view.SetZoom(100);
            Assert.Equal(4.0, view.Zoom);
            view.SetZoom(0.001);
            Assert.Equal(0.25, view.Zoom);
        });
    }

    [Fact]
    public void Wiring_EndingOnWire_InsertsVertexAndCreatesJunction()
    {
        RunOnSta(() =>
        {
            var document = CreateWiringDocument(Wire("w1", (100, 100), (300, 100)));
            var history = new DocumentHistory();
            var view = CreateView(document, history);

            InvokePrivate(view, "StartWiring", new Point(140, 300));
            InvokePrivate(view, "HandleWiringClick", new Point(200, 100));

            Assert.Equal(2, view.Document.Wires.Count);
            Assert.Equal(1, history.Count);
            var host = view.Document.Wires.Single(wire => wire.Id == "w1");
            Assert.Contains(host.Points, point => point.X == 200 && point.Y == 100);
            var newNode = ConnectionPointAnalyzer.FindNodeAt(
                ConnectionPointAnalyzer.Analyze(view.Document),
                new Point(200, 100));
            Assert.NotNull(newNode);
            Assert.Equal(3, newNode!.ArmCount);
            Assert.True(newNode.ShowsDot);
            Assert.Equal(ConnectionPointAction.Disconnect, newNode.Action);
        });
    }

    [Fact]
    public void Wiring_EndingOnCrossing_ConnectsAllWiresWithOneUndo()
    {
        RunOnSta(() =>
        {
            var document = CreateWiringDocument(
                Wire("w1", (100, 100), (300, 100)),
                Wire("w2", (200, 0), (200, 200)));
            var history = new DocumentHistory();
            var view = CreateView(document, history);

            InvokePrivate(view, "StartWiring", new Point(140, 300));
            InvokePrivate(view, "HandleWiringClick", new Point(200, 100));

            Assert.Equal(3, view.Document.Wires.Count);
            Assert.Equal(1, history.Count);
            Assert.All(view.Document.Wires.Take(2), wire =>
                Assert.Contains(wire.Points, point => point.X == 200 && point.Y == 100));
            var newWire = view.Document.Wires[2];
            var newEnd = new Point(newWire.Points[^1].X, newWire.Points[^1].Y);
            Assert.True(
                (Math.Abs(newEnd.X - 210) < 0.01 && Math.Abs(newEnd.Y - 100) < 0.01) ||
                (Math.Abs(newEnd.X - 190) < 0.01 && Math.Abs(newEnd.Y - 100) < 0.01) ||
                (Math.Abs(newEnd.X - 200) < 0.01 && Math.Abs(newEnd.Y - 110) < 0.01) ||
                (Math.Abs(newEnd.X - 200) < 0.01 && Math.Abs(newEnd.Y - 90) < 0.01),
                $"交叉点满 4 分支时新线应接入相邻网格点，实际终点为 {newEnd}。");
            var node = ConnectionPointAnalyzer.FindNodeAt(
                ConnectionPointAnalyzer.Analyze(view.Document),
                new Point(200, 100));
            Assert.NotNull(node);
            Assert.Equal(4, node!.ArmCount);
            var nearNode = ConnectionPointAnalyzer.FindNodeAt(
                ConnectionPointAnalyzer.Analyze(view.Document),
                newEnd);
            Assert.NotNull(nearNode);
            Assert.Equal(3, nearNode!.ArmCount);
        });
    }

    [Fact]
    public void Wiring_EndingOnFourBranchNode_IsIgnored_ButClickingBesideConnects()
    {
        RunOnSta(() =>
        {
            var document = CreateWiringDocument(
                Wire("w1", (100, 100), (300, 100)),
                Wire("w2", (200, 0), (200, 200)));
            document.ConnectionPoints.Add(new SchematicConnectionPoint
            {
                X = 200,
                Y = 100,
                Kind = ConnectionPointKind.Manual,
            });
            var history = new DocumentHistory();
            var view = CreateView(document, history);

            InvokePrivate(view, "StartWiring", new Point(140, 300));
            InvokePrivate(view, "HandleWiringClick", new Point(200, 100));
            Assert.Equal(2, view.Document.Wires.Count);
            Assert.Equal(0, history.Count);

            InvokePrivate(view, "HandleWiringClick", new Point(220, 100));
            Assert.Equal(3, view.Document.Wires.Count);
            Assert.Equal(1, history.Count);
            var host = view.Document.Wires.Single(wire => wire.Id == "w1");
            Assert.Contains(host.Points, point => point.X == 220 && point.Y == 100);
        });
    }

    [Fact]
    public void ProbeTool_PlacesCurrentProbeOnWireAndVoltageProbeOnPin()
    {
        RunOnSta(() =>
        {
            var document = CreateWiringDocument(Wire("w1", (100, 100), (300, 100)));
            var view = CreateView(document, new DocumentHistory());

            view.SetProbeToolMode(ProbeKind.Current);
            InvokePrivate(view, "HandleProbeClick", new Point(200, 100), 1);
            var currentProbe = Assert.Single(view.Document.Probes);
            Assert.Equal(ProbeKind.Current, currentProbe.Kind);
            Assert.Equal("w1", currentProbe.WireId);
            Assert.Equal(1, currentProbe.DirectionX);
            Assert.Equal(0, currentProbe.DirectionY);

            view.SetProbeToolMode(ProbeKind.Voltage);
            InvokePrivate(view, "HandleProbeClick", new Point(140, 300), 1);
            Assert.Equal(2, view.Document.Probes.Count);
            var voltageProbe = view.Document.Probes[1];
            Assert.Equal(ProbeKind.Voltage, voltageProbe.Kind);
            Assert.Equal(140, voltageProbe.X);
            Assert.Equal(300, voltageProbe.Y);
        });
    }

    [Fact]
    public void RightClickExit_ExitsPlacementAndCommitsFixedWireSegments()
    {
        RunOnSta(() =>
        {
            var document = CreateTwoComponentDocument();
            var history = new DocumentHistory();
            var view = CreateView(document, history);
            view.BeginComponentPlacement(new SchematicComponent
            {
                Id = "r2",
                Name = "R2",
                Type = ComponentVisualType.Resistor,
                Value = 1000,
            });
            InvokePrivate(view, "TryExitActiveOperationOnRightClick");
            Assert.Null(GetPrivateField<object?>(view, "_placementTemplate"));
            Assert.Empty(view.Document.Components.Skip(2));

            InvokePrivate(view, "StartWiring", new Point(60, 200));
            InvokePrivate(view, "HandleWiringClick", new Point(60, 400));
            Assert.True(GetPrivateField<bool>(view, "_isWiring"));
            InvokePrivate(view, "TryExitActiveOperationOnRightClick");
            Assert.False(GetPrivateField<bool>(view, "_isWiring"));
            Assert.Single(view.Document.Wires);
            Assert.Equal(1, history.Count);
        });
    }

    [Fact]
    public void RightClickExit_CancelsRotationAndExitsProbeTool()
    {
        RunOnSta(() =>
        {
            var document = new SchematicDocument();
            var component = new SchematicComponent
            {
                Id = "r1",
                Name = "R1",
                Type = ComponentVisualType.Resistor,
                X = 200,
                Y = 200,
                Value = 1000,
            };
            document.Components.Add(component);
            var history = new DocumentHistory();
            var view = CreateView(document, history);
            view.Select(component);
            view.RotateOrPreview();
            Assert.True(GetPrivateField<bool>(view, "_rotationPreviewActive"));
            InvokePrivate(view, "TryExitActiveOperationOnRightClick");
            Assert.False(GetPrivateField<bool>(view, "_rotationPreviewActive"));
            Assert.Equal(0, view.Document.Components[0].Rotation);

            view.SetProbeToolMode(ProbeKind.Voltage);
            Assert.Equal(ProbeKind.Voltage, view.ProbeTool);
            InvokePrivate(view, "TryExitActiveOperationOnRightClick");
            Assert.Null(view.ProbeTool);
        });
    }
}
