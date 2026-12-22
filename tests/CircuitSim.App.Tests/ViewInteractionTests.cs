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
