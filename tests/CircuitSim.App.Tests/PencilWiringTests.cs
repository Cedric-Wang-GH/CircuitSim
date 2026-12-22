using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using CircuitSim.App.Controls;
using CircuitSim.App.Models;
using CircuitSim.App.Services;
using Xunit;

namespace CircuitSim.App.Tests;

public class PencilWiringTests
{
    private static readonly BindingFlags PrivateInstance =
        BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly BindingFlags PrivateStatic =
        BindingFlags.Static | BindingFlags.NonPublic;

    private static void RunOnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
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
    }

    private static SchematicView CreateView(SchematicDocument document)
    {
        var view = new SchematicView { Width = 900, Height = 600 };
        view.Measure(new Size(900, 600));
        view.Arrange(new Rect(0, 0, 900, 600));
        view.Document = document;
        view.SetPinNodeLabels(SchematicLayoutEngine.ComputePinNodeLabels(document));
        return view;
    }

    private static SchematicWire Wire(string id, params (double X, double Y)[] points) => new()
    {
        Id = id,
        Points = points.Select(point => new WirePoint(point.X, point.Y)).ToList(),
    };

    private static SchematicDocument CreateWireDocument(params SchematicWire[] wires)
    {
        var document = new SchematicDocument();
        document.Wires.AddRange(wires);
        return document;
    }

    private static object? InvokePrivate(object target, string name, params object?[] arguments)
    {
        var method = target.GetType().GetMethod(name, PrivateInstance)
                     ?? throw new MissingMethodException(target.GetType().Name, name);
        try
        {
            return method.Invoke(target, arguments);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private static T GetField<T>(object target, string name)
    {
        var field = target.GetType().GetField(name, PrivateInstance)
                    ?? throw new MissingFieldException(target.GetType().Name, name);
        return (T)field.GetValue(target)!;
    }

    private static bool TryStart(SchematicView view, Point point, out bool targetFound)
    {
        object?[] arguments = { point, false };
        bool started = (bool)InvokePrivate(view, "TryStartWiringAt", arguments)!;
        targetFound = (bool)arguments[1]!;
        return started;
    }

    private static void Move(SchematicView view, Point point, bool ctrl = false) =>
        InvokePrivate(view, "UpdateWirePreview", point, ctrl);

    private static void MoveFiltered(SchematicView view, Point point, bool ctrl = false) =>
        InvokePrivate(view, "UpdateWirePreviewFromPointer", point, ctrl);

    private static void MoveFilteredAt(
        SchematicView view,
        Point point,
        long timestampMs,
        bool ctrl = false) =>
        InvokePrivate(view, "UpdateWirePreviewFromPointerAt", point, ctrl, timestampMs);

    private static void Click(SchematicView view, Point point) =>
        InvokePrivate(view, "HandleWiringClick", point);

    private static List<Point> ActivePoints(SchematicView view) =>
        GetField<List<Point>>(view, "_wirePoints");

    private static bool IsWiring(SchematicView view) => GetField<bool>(view, "_isWiring");

    private static bool IsInvalid(SchematicView view) => GetField<bool>(view, "_wiringInvalid");

    private static SchematicDocument StaircaseDocument() =>
        CreateWireDocument(Wire("w1", (100, 100), (300, 100)));

    [Fact]
    public void DirectTargetUpdate_DiagonalTargetUsesDominantAxisAndLShape()
    {
        RunOnSta(() =>
        {
            var document = StaircaseDocument();
            var view = CreateView(document);

            Assert.True(TryStart(view, new Point(100, 100), out bool found));
            Assert.True(found);
            Move(view, new Point(140, 150));

            Assert.Equal(new[]
            {
                new Point(100, 100),
                new Point(100, 150),
                new Point(140, 150),
            }, ActivePoints(view));
            Assert.All(ActivePoints(view), point =>
            {
                Assert.Equal(0, point.X % 10);
                Assert.Equal(0, point.Y % 10);
            });
            Assert.True(GetField<bool>(view, "_lShapeActive"));
            Assert.True(IsWiring(view));
            Assert.Single(document.Wires);
        });
    }

    [Fact]
    public void Pencil_ReverseErasesOnlyActiveWire_ThenRegrowsAfterReachingStart()
    {
        RunOnSta(() =>
        {
            var document = StaircaseDocument();
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            Move(view, new Point(140, 150));

            Move(view, new Point(100, 100));

            Assert.True(IsWiring(view));
            Assert.Equal(new[] { new Point(100, 100) }, ActivePoints(view));
            Assert.Single(document.Wires);

            Move(view, new Point(100, 40));

            Assert.True(IsWiring(view));
            Assert.True(ActivePoints(view).Count >= 2);
            Assert.Equal(new Point(100, 40), ActivePoints(view)[^1]);
            Assert.Single(document.Wires);
        });
    }

    [Fact]
    public void Pencil_EscapeAndRightClickCancelWholeActiveWire()
    {
        RunOnSta(() =>
        {
            var document = StaircaseDocument();
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            Move(view, new Point(140, 150));

            view.HandleEscape();

            Assert.False(IsWiring(view));
            Assert.Empty(ActivePoints(view));
            Assert.Single(document.Wires);

            Assert.True(TryStart(view, new Point(100, 100), out _));
            Move(view, new Point(140, 150));
            bool exited = (bool)InvokePrivate(view, "TryExitActiveOperationOnRightClick")!;

            Assert.True(exited);
            Assert.False(IsWiring(view));
            Assert.Empty(ActivePoints(view));
            Assert.Single(document.Wires);
        });
    }

    [Fact]
    public void Pencil_BlankClickDoesNotFixCornerOrFinish()
    {
        RunOnSta(() =>
        {
            var document = StaircaseDocument();
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            Move(view, new Point(140, 150));
            var before = ActivePoints(view).ToList();

            Click(view, new Point(140, 150));

            Assert.True(IsWiring(view));
            Assert.Single(document.Wires);
            Assert.Equal(before, ActivePoints(view));
        });
    }

    [Fact]
    public void Pencil_EndingOnAnotherWire_CreatesImplicitTJunctionAndSplitsHost()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(
                Wire("w1", (100, 100), (300, 100)),
                Wire("w2", (250, 0), (250, 300)));
            document.Components.Add(new SchematicComponent
            {
                Id = "r1", Name = "R1", Type = ComponentVisualType.Resistor,
                X = 60, Y = 100, Value = 1000,
            });
            document.Components.Add(new SchematicComponent
            {
                Id = "r2", Name = "R2", Type = ComponentVisualType.Resistor,
                X = 210, Y = 0, Value = 2000,
            });
            var view = CreateView(document);

            Assert.True(TryStart(view, new Point(150, 100), out _));
            Move(view, new Point(150, 150));
            Move(view, new Point(250, 150));
            Click(view, new Point(250, 150));

            Assert.False(IsWiring(view));
            Assert.Equal(3, document.Wires.Count);
            var created = document.Wires[2];
            Assert.Equal(new[]
            {
                new Point(150, 100),
                new Point(150, 150),
                new Point(250, 150),
            }, SchematicGeometry.GetPoints(created));
            Assert.Contains(SchematicGeometry.GetPoints(document.Wires[0]),
                point => SchematicGeometry.SamePoint(point, new Point(150, 100)));
            Assert.Contains(SchematicGeometry.GetPoints(document.Wires[1]),
                point => SchematicGeometry.SamePoint(point, new Point(250, 150)));
            Assert.Equal(3, WiringSupport.CountArmsAt(document, new Point(250, 150)));
            Assert.Empty(document.ConnectionPoints);
            var schematicNetlist = NetlistBuilder.BuildWithNodeMap(document);
            Assert.Equal(schematicNetlist.PinNodes["r1:1"], schematicNetlist.PinNodes["r2:1"]);
        });
    }

    [Fact]
    public void Pencil_CannotFinishBackOnStartingWire()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("w1", (100, 100), (300, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(150, 100), out _));
            Move(view, new Point(150, 50));
            Move(view, new Point(200, 50));
            Move(view, new Point(200, 100));

            Click(view, new Point(200, 100));

            Assert.True(IsWiring(view));
            Assert.Single(document.Wires);
        });
    }

    [Fact]
    public void Pencil_RejectsCrossingStart_AndRecoversFromOverlap()
    {
        RunOnSta(() =>
        {
            var crossDocument = CreateWireDocument(
                Wire("h", (0, 100), (300, 100)),
                Wire("v", (100, 0), (100, 300)));
            var crossView = CreateView(crossDocument);

            Assert.False(TryStart(crossView, new Point(100, 100), out bool crossingFound));

            Assert.True(crossingFound);
            Assert.False(IsWiring(crossView));
            Assert.Empty(ActivePoints(crossView));

            var document = CreateWireDocument(Wire("vertical", (100, 100), (100, 300)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            Move(view, new Point(100, 200));

            Assert.True(IsInvalid(view));
            Assert.Equal(new[] { new Point(100, 100) }, ActivePoints(view));

            Move(view, new Point(150, 100));

            Assert.False(IsInvalid(view));
            Assert.Equal(new Point(150, 100), ActivePoints(view)[^1]);
            Assert.True(ActivePoints(view).Count > 1);
        });
    }

    [Fact]
    public void Pencil_RejectsStartingAtComponentPinWithFourArms()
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
            Point pin = ComponentGeometry.GetPinWorld(component, 0);
            document.Wires.Add(Wire("a", (pin.X, pin.Y), (pin.X + 100, pin.Y)));
            document.Wires.Add(Wire("b", (pin.X, pin.Y), (pin.X - 100, pin.Y)));
            document.Wires.Add(Wire("c", (pin.X, pin.Y), (pin.X, pin.Y + 100)));
            document.Wires.Add(Wire("d", (pin.X, pin.Y), (pin.X, pin.Y - 100)));
            var view = CreateView(document);

            Assert.Equal(4, WiringSupport.CountArmsAt(document, pin));
            Assert.False(TryStart(view, pin, out bool found));
            Assert.True(found);
            Assert.False(IsWiring(view));
        });
    }

    [Fact]
    public void Collision_FreezesAtSnapshot_RoutesAfterLeaving_AndRestoresSnapshotOnReentry()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("w1", (100, 300), (200, 300)));
            var component = new SchematicComponent
            {
                Id = "r1",
                Name = "R1",
                Type = ComponentVisualType.Resistor,
                X = 400,
                Y = 300,
                Value = 1000,
            };
            document.Components.Add(component);
            var rects = ComponentGeometry.GetCollisionRects(
                component,
                SchematicLayoutEngine.ComputePinNodeLabels(document),
                includeMargin: true);
            Assert.DoesNotContain(rects, rect => SchematicGeometry.PointInRect(rect, new Point(300, 300)));
            Assert.Contains(rects, rect => SchematicGeometry.PointInRect(rect, new Point(400, 300)));
            var view = CreateView(document);

            Assert.True(TryStart(view, new Point(200, 300), out _));
            Move(view, new Point(300, 300));
            Assert.False(IsInvalid(view));
            Assert.Equal(new Point(300, 300), ActivePoints(view)[^1]);
            var snapshot = ActivePoints(view).ToList();

            Move(view, new Point(400, 300));

            Assert.True(IsInvalid(view));
            Assert.Equal(snapshot, ActivePoints(view));
            Assert.True(GetField<bool>(view, "_collisionAwaitingRoute"));

            Move(view, new Point(500, 300));

            Assert.False(IsInvalid(view));
            Assert.False(GetField<bool>(view, "_collisionAwaitingRoute"));
            Assert.Equal(new Point(500, 300), ActivePoints(view)[^1]);
            Assert.True(ActivePoints(view).Count > snapshot.Count);
            Assert.Equal(snapshot[0], ActivePoints(view)[0]);
            Assert.Equal(snapshot[1], ActivePoints(view)[1]);

            Move(view, new Point(400, 300));

            Assert.True(IsInvalid(view));
            Assert.Equal(snapshot, ActivePoints(view));
            Assert.True(GetField<bool>(view, "_collisionAwaitingRoute"));
        });
    }

    [Fact]
    public void Control_ShiftsLastCornerAndTranslatesCurrentSegment()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("w1", (0, 400), (100, 400)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 400), out _));
            Move(view, new Point(200, 400));
            Move(view, new Point(200, 500));
            Move(view, new Point(250, 500));
            Assert.Equal(new[]
            {
                new Point(100, 400), new Point(200, 400),
                new Point(200, 500), new Point(250, 500),
            }, ActivePoints(view));

            Move(view, new Point(250, 490), ctrl: true);

            Assert.Equal(new[]
            {
                new Point(100, 400), new Point(200, 400),
                new Point(200, 490), new Point(250, 490),
            }, ActivePoints(view));
            Assert.False(IsInvalid(view));
        });
    }

    [Fact]
    public void Control_ShrinksPreviousSegmentToZero_ThenContinuesGrowingFromSameAnchor()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("w1", (0, 400), (100, 400)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 400), out _));
            Move(view, new Point(200, 400));
            Move(view, new Point(200, 500));
            Move(view, new Point(250, 500));

            for (int y = 490; y >= 410; y -= 10)
            {
                Move(view, new Point(250, y), ctrl: true);
            }

            Assert.Equal(new Point(200, 410), ActivePoints(view)[^2]);
            Assert.Equal(new Point(250, 410), ActivePoints(view)[^1]);

            Move(view, new Point(250, 400), ctrl: true);

            // BC 长度到 0：C 与 B 重合，B→C 消失，CD 与 AB 共线并接成一条直线。
            Assert.Equal(new[]
            {
                new Point(100, 400), new Point(200, 400),
                new Point(200, 400), new Point(250, 400),
            }, ActivePoints(view));
            Assert.False(IsInvalid(view));

            Move(view, new Point(250, 390), ctrl: true);

            // 越过后仍以记录的 B 点为锚点继续生长，不再瞬移到另一侧。
            Assert.Equal(new Point(200, 390), ActivePoints(view)[^2]);
            Assert.Equal(new Point(250, 390), ActivePoints(view)[^1]);
            Assert.Equal(new Point(200, 400), ActivePoints(view)[1]);
            Assert.Equal(4, ActivePoints(view).Count);
            Assert.False(IsInvalid(view));
        });
    }

    [Fact]
    public void Control_ZeroLengthAllowsCurrentSegmentToOverlapUpperSegment_AndRegrowsFromAnchor()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("w1", (0, 400), (100, 400)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 400), out _));
            Move(view, new Point(200, 400));
            Move(view, new Point(200, 300));
            Move(view, new Point(150, 300));
            Assert.Equal(new[]
            {
                new Point(100, 400), new Point(200, 400),
                new Point(200, 300), new Point(150, 300),
            }, ActivePoints(view));

            Move(view, new Point(150, 400), ctrl: true);

            Assert.False(IsInvalid(view));
            Assert.Equal(4, ActivePoints(view).Count);
            Assert.Equal(new Point(200, 400), ActivePoints(view)[1]);
            Assert.Equal(new Point(200, 400), ActivePoints(view)[2]);
            Assert.Equal(new Point(150, 400), ActivePoints(view)[^1]);

            // 继续向下移动时，上一段从同一个 B 锚点向另一侧重新长出。
            Move(view, new Point(150, 410), ctrl: true);

            Assert.False(IsInvalid(view));
            Assert.Equal(new Point(200, 400), ActivePoints(view)[1]);
            Assert.Equal(new Point(200, 410), ActivePoints(view)[2]);
            Assert.Equal(new Point(150, 410), ActivePoints(view)[^1]);
        });
    }

    [Fact]
    public void Control_WithoutCorner_IgnoresLateralMovementAndExtendsAlongCurrentDirection()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("w1", (0, 400), (100, 400)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 400), out _));
            Move(view, new Point(200, 400));

            Move(view, new Point(180, 450), ctrl: true);
            Assert.Equal(new Point(180, 400), ActivePoints(view)[^1]);
            Assert.Equal(2, ActivePoints(view).Count);

            Move(view, new Point(220, 450), ctrl: true);
            Assert.Equal(new Point(220, 400), ActivePoints(view)[^1]);
            Assert.Equal(2, ActivePoints(view).Count);
        });
    }

    [Fact]
    public void Control_TinyBackwardJitterDoesNotErase_IntentionalRetreatDoes()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("w1", (0, 400), (100, 400)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 400), out _));
            Move(view, new Point(200, 400));
            Move(view, new Point(200, 500));
            Move(view, new Point(250, 500));

            Move(view, new Point(244, 500), ctrl: true);
            Assert.Equal(new Point(250, 500), ActivePoints(view)[^1]);

            Move(view, new Point(239, 500), ctrl: true);
            Assert.Equal(new Point(240, 500), ActivePoints(view)[^1]);
        });
    }

    [Fact]
    public void InputFilter_SubDeadbandSamplesAreIgnoredUntilAccumulatedMovementIsAccepted()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("stub", (0, 100), (100, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            MoveFiltered(view, new Point(110, 100));
            Assert.Equal(new[] { new Point(100, 100), new Point(110, 100) }, ActivePoints(view));

            // 已接受的采样点在 117.2；此时目标仍为 110（越过中线 2.2px，未超过 2.5px 迟滞）。
            MoveFiltered(view, new Point(117.2, 100));
            Assert.Equal(new Point(110, 100), ActivePoints(view)[^1]);

            // 只比上一个已接受采样远 1px：忽略；若不过滤，这个点已经足以切换目标到 120。
            MoveFiltered(view, new Point(118.2, 100));
            Assert.Equal(new Point(110, 100), ActivePoints(view)[^1]);

            // 相对上一个已接受采样移动 2.3px，累计位移达标，才接受并走到 120。
            MoveFiltered(view, new Point(119.5, 100));
            Assert.Equal(new Point(120, 100), ActivePoints(view)[^1]);
        });
    }

    [Fact]
    public void VelocityState_TracksStableThenChangedVector_WhileForwardDiagonalUsesLShape()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("stub", (0, 100), (100, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));

            // 第一帧建立速度基准。
            MoveFilteredAt(view, new Point(110, 90), 16);
            Assert.Equal(new[]
            {
                new Point(100, 100), new Point(110, 100), new Point(110, 90),
            }, ActivePoints(view));

            // 第二帧与上一帧都是向右上 45°，速度方向/大小不变；
            // 同时斜向运动改用 L 型：原水平线继续延伸，再由末端垂直连接到鼠标。
            MoveFilteredAt(view, new Point(120, 80), 32);
            Assert.Equal(new[]
            {
                new Point(100, 100), new Point(120, 100), new Point(120, 80),
            }, ActivePoints(view));
            Vector stableAxis = GetField<Vector>(view, "_wiringVelocityAxis");
            Assert.NotEqual(0, stableAxis.X);
            Assert.Equal(0, stableAxis.Y);

            // 第三帧改为向上的快速运动：角度与速度都大幅变化，锁定方向应更新为 Y。
            MoveFilteredAt(view, new Point(130, 20), 48);
            Vector changedAxis = GetField<Vector>(view, "_wiringVelocityAxis");
            Assert.Equal(0, changedAxis.X);
            Assert.NotEqual(0, changedAxis.Y);
            Assert.Equal(new[]
            {
                new Point(100, 100), new Point(130, 100), new Point(130, 20),
            }, ActivePoints(view));
            Assert.Equal(new Point(130, 20), ActivePoints(view)[^1]);
        });
    }

    [Fact]
    public void DiagonalForwardMovement_ExtendsOriginalSegmentThenUsesPerpendicularConnector()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("stub", (0, 100), (100, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            MoveFilteredAt(view, new Point(130, 100), 16);
            Assert.Equal(new[] { new Point(100, 100), new Point(130, 100) }, ActivePoints(view));

            MoveFilteredAt(view, new Point(160, 70), 32);
            Assert.Equal(new[]
            {
                new Point(100, 100), new Point(160, 100), new Point(160, 70),
            }, ActivePoints(view));

            MoveFilteredAt(view, new Point(180, 50), 48);
            Assert.Equal(new[]
            {
                new Point(100, 100), new Point(180, 100), new Point(180, 50),
            }, ActivePoints(view));
            Assert.True(GetField<bool>(view, "_lShapeActive"));
            Assert.False(IsInvalid(view));
        });
    }

    [Fact]
    public void DiagonalFirstStroke_FromNoPreviousDirection_UsesDominantMovementAxisAsBase()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("stub", (0, 100), (100, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));

            MoveFilteredAt(view, new Point(130, 80), 16);

            Assert.Equal(new[]
            {
                new Point(100, 100), new Point(130, 100), new Point(130, 80),
            }, ActivePoints(view));
            Assert.True(GetField<bool>(view, "_lShapeActive"));
        });
    }

    [Fact]
    public void DiagonalMovementBeyondNinetyDegrees_ExitsLShapeInsteadOfKeepingConnector()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("stub", (0, 100), (100, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            MoveFilteredAt(view, new Point(130, 100), 16);
            MoveFilteredAt(view, new Point(160, 70), 32);
            MoveFilteredAt(view, new Point(180, 50), 48);
            Assert.True(GetField<bool>(view, "_lShapeActive"));

            // 运动向量从右上转为左上，与基准方向（向右）夹角约 135°，退出 L 型。
            MoveFilteredAt(view, new Point(150, 80), 64);

            Assert.False(GetField<bool>(view, "_lShapeActive"));
            // 退出 L 型后回到原来的逐格逻辑：先把垂直连接段从 y=50 回缩到 y=80，再转向目标。
            Assert.Equal(new[]
            {
                new Point(100, 100), new Point(180, 100),
                new Point(180, 80), new Point(150, 80),
            }, ActivePoints(view));
        });
    }

    [Fact]
    public void Commit_AutoSimplifiesMonotoneStaircaseToLShape()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("stub", (0, 100), (100, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            var active = ActivePoints(view);
            active.Clear();
            active.AddRange(new[]
            {
                new Point(100, 100), new Point(110, 100), new Point(110, 110),
                new Point(120, 110), new Point(120, 120), new Point(130, 120),
                new Point(130, 130), new Point(140, 130), new Point(140, 140),
                new Point(150, 140), new Point(150, 150), new Point(160, 150),
                new Point(160, 160),
            });

            InvokePrivate(view, "CommitWiring", false);

            Assert.Equal(2, document.Wires.Count);
            var simplified = SchematicGeometry.GetPoints(document.Wires[1]);
            Assert.Equal(new[]
            {
                new Point(100, 100), new Point(160, 100), new Point(160, 160),
            }, simplified);
            Assert.False(IsWiring(view));
        });
    }

    [Fact]
    public void Router_Objectives_ChooseShortestOrFewestCrossings()
    {
        var document = CreateWireDocument(Wire("barrier", (100, 0), (100, 200)));
        var barrier = document.Wires[0];
        var context = RoutingContextBuilder.Build(
            document,
            new Rect(0, -100, 300, 400),
            null);
        var start = new Point(50, 100);
        var end = new Point(150, 100);
        Assert.Contains(new GridCell(10, 10), context.CrossingCells);
        Assert.Equal(1, context.CrossingWeights.GetValueOrDefault(new GridCell(10, 10)));

        var shortest = CircuitRouter.Route(
            context,
            start,
            end,
            objective: RoutingObjective.ShortestThenCrossings);
        var fewest = CircuitRouter.Route(
            context,
            start,
            end,
            objective: RoutingObjective.FewerCrossingsThenShortest);

        Assert.NotNull(shortest);
        Assert.NotNull(fewest);
        Assert.True(CrossesWireInterior(shortest!, barrier));
        Assert.False(CrossesWireInterior(fewest!, barrier));
        Assert.True(PathLength(fewest!) > PathLength(shortest!));
    }

    private static bool CrossesWireInterior(IReadOnlyList<Point> route, SchematicWire wire)
    {
        var wirePoints = SchematicGeometry.Normalize(SchematicGeometry.GetPoints(wire));
        for (int i = 0; i + 1 < route.Count; i++)
        {
            for (int j = 0; j + 1 < wirePoints.Count; j++)
            {
                var intersection = SchematicGeometry.SegmentIntersection(
                    route[i], route[i + 1], wirePoints[j], wirePoints[j + 1]);
                if (intersection is not null &&
                    SchematicGeometry.PointOnSegmentInterior(intersection.Value, route[i], route[i + 1]) &&
                    SchematicGeometry.PointOnSegmentInterior(
                        intersection.Value, wirePoints[j], wirePoints[j + 1]))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static double PathLength(IReadOnlyList<Point> points)
    {
        double length = 0;
        for (int i = 0; i + 1 < points.Count; i++)
        {
            length += (points[i + 1] - points[i]).Length;
        }
        return length;
    }

    [Fact]
    public void Jumpers_AreOnlyAddedAtInteriorCrossings()
    {
        var method = typeof(SchematicView).GetMethod("FindJumpers", PrivateStatic)
                     ?? throw new MissingMethodException(nameof(SchematicView), "FindJumpers");
        var crossing = (System.Collections.ICollection)method.Invoke(null, new object[]
        {
            new List<Point> { new(0, 100), new(200, 100) },
            new List<IReadOnlyList<Point>>
            {
                new List<Point> { new(100, 0), new(100, 200) },
            },
        })!;
        var tJunction = (System.Collections.ICollection)method.Invoke(null, new object[]
        {
            new List<Point> { new(100, 0), new(100, 100) },
            new List<IReadOnlyList<Point>>
            {
                new List<Point> { new(0, 100), new(200, 100) },
            },
        })!;

        Assert.Single(crossing.Cast<object>());
        Assert.Empty(tJunction.Cast<object>());
    }

    [Fact]
    public void Netlist_PureWireCrossingRemainsTwoSeparateNets()
    {
        var document = new SchematicDocument();
        document.Components.Add(new SchematicComponent
        {
            Id = "r1", Name = "R1", Type = ComponentVisualType.Resistor,
            X = 100, Y = 100, Value = 1000,
        });
        document.Components.Add(new SchematicComponent
        {
            Id = "r2", Name = "R2", Type = ComponentVisualType.Resistor,
            X = 100, Y = 300, Value = 1000,
        });
        document.Wires.Add(Wire("a", (140, 100), (300, 100)));
        document.Wires.Add(Wire("b", (140, 300), (140, 200), (200, 200), (200, 0)));

        var schematicNetlist = NetlistBuilder.BuildWithNodeMap(document);

        Assert.NotEqual(schematicNetlist.PinNodes["r1:1"], schematicNetlist.PinNodes["r2:1"]);
    }

    [Fact]
    public void Netlist_LaterWirePassingOverExistingEndpointDoesNotConnect()
    {
        var document = new SchematicDocument();
        document.Components.Add(new SchematicComponent
        {
            Id = "r1", Name = "R1", Type = ComponentVisualType.Resistor,
            X = 100, Y = 100, Value = 1000,
        });
        document.Components.Add(new SchematicComponent
        {
            Id = "r2", Name = "R2", Type = ComponentVisualType.Resistor,
            X = 100, Y = 300, Value = 1000,
        });
        document.Wires.Add(Wire("earlier", (140, 100), (300, 100)));
        // 后画的导线从 r1:1 与 earlier 的端点上方直接穿过，没有端点/点击落在这里。
        document.Wires.Add(Wire("later", (140, 300), (140, 50)));

        var schematicNetlist = NetlistBuilder.BuildWithNodeMap(document);

        Assert.NotEqual(schematicNetlist.PinNodes["r1:1"], schematicNetlist.PinNodes["r2:1"]);
    }

    [Fact]
    public void SteadyFollowing_GridBoundaryJitterDoesNotSwitchTargetUntilHysteresisIsCleared()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("stub", (0, 100), (100, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            Move(view, new Point(160, 100));
            Assert.Equal(new[] { new Point(100, 100), new Point(160, 100) }, ActivePoints(view));

            // 160,106 的最近格点是 160,110，但只越过中线 1px，不应抖动出一段竖线。
            Move(view, new Point(160, 106));
            Assert.Equal(new[] { new Point(100, 100), new Point(160, 100) }, ActivePoints(view));

            // 再越过中线 3px，才确认切换到下一格。
            Move(view, new Point(160, 108));
            Assert.Equal(new[]
            {
                new Point(100, 100),
                new Point(160, 100),
                new Point(160, 110),
            }, ActivePoints(view));
        });
    }

    [Fact]
    public void DiagonalForwardMovement_ConnectorFollowsMouseAcrossBaseLine()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("stub", (0, 100), (100, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));

            MoveFilteredAt(view, new Point(130, 100), 16);
            MoveFilteredAt(view, new Point(160, 70), 32);
            Assert.Equal(new[]
            {
                new Point(100, 100), new Point(160, 100), new Point(160, 70),
            }, ActivePoints(view));

            // 鼠标从基准线（y=100）上方移到下方，仍在向右的 90° 运动扇区内：
            // 原线段继续延伸到 x=180，垂直连接线改接到鼠标所在的 y=120。
            MoveFilteredAt(view, new Point(180, 120), 48);

            Assert.Equal(new[]
            {
                new Point(100, 100),
                new Point(180, 100),
                new Point(180, 120),
            }, ActivePoints(view));
            Assert.True(GetField<bool>(view, "_lShapeActive"));
        });
    }

    [Fact]
    public void SteadyFollowing_TinyPointerBacktrackDoesNotErase_IntentionalRetreatDoes()
    {
        RunOnSta(() =>
        {
            var document = CreateWireDocument(Wire("stub", (0, 100), (100, 100)));
            var view = CreateView(document);
            Assert.True(TryStart(view, new Point(100, 100), out _));
            Move(view, new Point(160, 100));
            var straight = ActivePoints(view).ToList();

            // 154 的最近格点虽然是 150，但未越过带迟滞的切换边界，不应擦除。
            Move(view, new Point(154, 100));
            Assert.Equal(straight, ActivePoints(view));

            // 回退到 149 后越过迟滞边界，才开始擦一格。
            Move(view, new Point(149, 100));
            Assert.Equal(new[] { new Point(100, 100), new Point(150, 100) }, ActivePoints(view));
        });
    }
}
