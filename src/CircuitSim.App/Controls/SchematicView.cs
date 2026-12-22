using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using CircuitSim.App.Models;
using CircuitSim.App.Services;

namespace CircuitSim.App.Controls;

/// <summary>原理图画布：无节点铅笔布线、跨越跳线、碰撞绕行与右键编辑。</summary>
public sealed class SchematicView : FrameworkElement
{
    private const double NodeHitRadius = 9;
    private const double WireHitDistance = 7;
    private const double CrossingHitDistance = 9;
    private const double PinDrawRadius = 4;
    private const double NodeDrawRadius = 4.5;
    private const double ProbeHitRadius = 14;
    private const int MajorGridEvery = 5;
    private const double MinZoom = 0.25;
    private const double MaxZoom = 4.0;
    private const int MaxNodeArms = 4;
    private const double WiringSnapHysteresisPixels = 2.5;
    private const double WiringAxisSwitchHysteresisPixels = 4.0;
    private const double WiringEraserBacktrackPixels = 4.0;
    private const double WiringPointerDeadbandPixels = 2.0;
    private const double WiringVelocityMinPixelsPerMs = 0.04;
    private const double WiringVelocityAngleToleranceDegrees = 15.0;
    private const double WiringVelocityMinMagnitudeRatio = 0.6;
    private const double WiringVelocityMaxMagnitudeRatio = 1.6;
    private const double WiringVelocityResetGapMs = 220.0;
    private const double WiringVelocitySmoothing = 0.4;

    /// <summary>画面中心点的世界坐标；与旧版默认画布中心保持一致，启动与“回中”都回到这里。</summary>
    public static readonly Point HomePoint = new(500, 250);

    private SchematicDocument _document = new();
    private SchematicDocument? _previewDocument;
    private SchematicComponent? _ghostComponent;
    private SchematicComponent? _selectedComponent;
    private SchematicWire? _selectedWire;
    private IReadOnlyDictionary<string, string>? _pinNodeLabels;
    private SchematicDocument? _cachedPreviewLabelDocument;
    private IReadOnlyDictionary<string, string>? _cachedPreviewLabels;
    private DocumentHistory? _history;

    private ProbeKind? _probeTool;

    // 铅笔布线状态：_wirePoints 只保存起点、拐点与当前头部，不保存中间的共线网格点。
    private bool _isWiring;
    private readonly List<Point> _wirePoints = new();
    private Point _wiringStartPoint;
    private bool _wiringStartIsPin;
    private readonly HashSet<string> _wiringStartWireIds = new(StringComparer.Ordinal);
    private List<Point>? _collisionSnapshot;
    private bool _collisionAwaitingRoute;
    private bool _wiringInvalid;
    private List<Rect> _wiringCollisionRects = new();
    private Point _wiringSnappedTarget;
    private bool _wiringErasing;
    private Vector _wiringForwardDirection;
    private double _wiringForwardExtreme;
    private Point _wiringPointerSample;
    private bool _hasWiringPointerSample;
    private Vector _ctrlCollapsedPreviousDirection;
    private Vector _wiringSmoothedVelocity;
    private Vector _wiringLockedVelocity;
    private Vector _wiringVelocityAxis;
    private long _wiringVelocityTimestamp;
    private bool _hasWiringVelocityTimestamp;
    private bool _hasWiringSmoothedVelocity;
    private Vector _wiringLastPointerMovement;
    private bool _lShapeActive;
    private List<Point>? _lShapePrefix;
    private Vector _lShapeDirection;

    // 拖动状态
    private bool _dragging;
    private string? _dragComponentId;
    private Point _dragStartPoint;
    private double _dragOriginX;
    private double _dragOriginY;

    // 旋转预览
    private bool _rotationPreviewActive;
    private string? _rotationComponentId;
    private int _rotationCandidate;
    private bool _rotationValid;

    // 放置预览
    private SchematicComponent? _placementTemplate;
    private SchematicComponent? _placementCandidate;
    private int _placementRotation;
    private bool _placementValid;

    private Point _lastMousePosition;
    private bool _hasMousePosition;
    private Point _viewCenter = HomePoint;
    private bool _panning;
    private Point _panStartScreen;
    private Point _panStartCenter;
    private double _zoom = 1.0;

    private static readonly Brush CanvasBackground = FrozenBrush(0xFA, 0xFA, 0xFC);
    private static readonly Pen GridPen = FrozenPen(0xEE, 0xF0, 0xF4, 1);
    private static readonly Pen MajorGridPen = FrozenPen(0xDC, 0xE1, 0xE8, 1);
    private static readonly Pen WirePen = FrozenPen(0x1F, 0x4E, 0x79, 2);
    private static readonly Pen SelectedWirePen = FrozenPen(0xE8, 0x6A, 0x17, 3);
    private static readonly Pen PreviewPen = CreatePreviewPen();
    private static readonly Pen InvalidWirePen = FrozenPen(0xE0, 0x9A, 0x00, 3);
    private static readonly Pen SymbolPen = FrozenPen(0x1F, 0x29, 0x37, 2);
    private static readonly Pen ThickSymbolPen = FrozenPen(0x1F, 0x29, 0x37, 2.5);
    private static readonly Pen PinPen = FrozenPen(0x0F, 0x76, 0x6E, 1);
    private static readonly Brush PinFill = FrozenBrush(0x0D, 0x94, 0x88);
    private static readonly Pen NodePen = FrozenPen(0x1D, 0x4E, 0xD8, 1);
    private static readonly Brush NodeFill = FrozenBrush(0x1D, 0x4E, 0xD8);
    private static readonly Pen SelectionPen = CreateSelectionPen();
    private static readonly Pen GhostPen = FrozenPen(0xE0, 0xA0, 0x00, 2);
    private static readonly Pen GhostThickPen = FrozenPen(0xE0, 0xA0, 0x00, 2.5);
    private static readonly Brush LabelBrush = FrozenBrush(0x1F, 0x29, 0x37);
    private static readonly Brush ValueBrush = FrozenBrush(0x4B, 0x55, 0x63);
    private static readonly Brush NodeLabelBrush = FrozenBrush(0x1D, 0x4E, 0xD8);
    private static readonly Brush HintBrush = FrozenBrush(0x6B, 0x72, 0x80);
    private static readonly Brush GhostBrush = FrozenBrush(0xB4, 0x7A, 0x00);
    private static readonly Pen ProbeVoltagePen = FrozenPen(0x0F, 0x76, 0x6E, 2);
    private static readonly Brush ProbeVoltageBrush = FrozenBrush(0x0F, 0x76, 0x6E);
    private static readonly Pen ProbeCurrentPen = FrozenPen(0xC2, 0x41, 0x0C, 2);
    private static readonly Brush ProbeCurrentBrush = FrozenBrush(0xC2, 0x41, 0x0C);

    public SchematicView()
    {
        Focusable = true;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SchematicViewAutomationPeer(this);

    public event EventHandler? DocumentChanged;

    public event EventHandler? SelectionChanged;

    public event Action<string>? HintChanged;

    public event Action<ProbeKind?>? ProbeToolChanged;

    public event Action<SchematicProbe>? ProbeActivated;

    public DocumentHistory? History
    {
        get => _history;
        set => _history = value;
    }

    public SchematicDocument Document
    {
        get => _document;
        set
        {
            _document = value ?? new SchematicDocument();
            bool hadProbeTool = _probeTool is not null;
            ResetTransientState();
            bool hadSelection = _selectedComponent is not null || _selectedWire is not null;
            _selectedComponent = null;
            _selectedWire = null;
            if (hadProbeTool)
            {
                ProbeToolChanged?.Invoke(null);
            }
            if (hadSelection)
            {
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
            InvalidateVisual();
        }
    }

    public SchematicComponent? SelectedComponent => _selectedComponent;

    public SchematicWire? SelectedWire => _selectedWire;

    public ProbeKind? ProbeTool => _probeTool;

    public Point ViewCenter => _viewCenter;

    public double Zoom => _zoom;

    public event Action<double>? ZoomChanged;

    private SchematicDocument ActiveDocument => _previewDocument ?? _document;

    /// <summary>将画面中心点移回固定的世界中心点。</summary>
    public void CenterView()
    {
        _viewCenter = HomePoint;
        RefreshActivePreviewAtCurrentMouse();
        InvalidateVisual();
        HintChanged?.Invoke("已回到画面中心点。");
    }

    /// <summary>按世界坐标增量平移视图中心。</summary>
    public void PanBy(double deltaX, double deltaY)
    {
        _viewCenter = new Point(_viewCenter.X + deltaX, _viewCenter.Y + deltaY);
        RefreshActivePreviewAtCurrentMouse();
        InvalidateVisual();
    }

    public void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, MinZoom, MaxZoom);
        RefreshActivePreviewAtCurrentMouse();
        InvalidateVisual();
        ZoomChanged?.Invoke(_zoom);
    }

    public void Select(SchematicComponent? component, SchematicWire? wire = null)
    {
        ApplySelection(component, wire, true);
    }

    public void NotifyDocumentEdited()
    {
        InvalidateVisual();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetPinNodeLabels(IReadOnlyDictionary<string, string>? labels)
    {
        _pinNodeLabels = labels;
        InvalidateVisual();
    }

    public void SetProbeToolMode(ProbeKind? kind)
    {
        if (_probeTool == kind)
        {
            return;
        }
        if (kind is not null)
        {
            CancelAllInteractions();
        }
        _probeTool = kind;
        InvalidateVisual();
        ProbeToolChanged?.Invoke(kind);
        HintChanged?.Invoke(kind switch
        {
            ProbeKind.Voltage => "电压探针：点击导线或引脚放置；双击探针打开测量窗口；Esc 退出。",
            ProbeKind.Current => "电流探针：点击导线中段放置（箭头为参考方向）；双击探针打开测量窗口；Esc 退出。",
            _ => "已退出探针模式。",
        });
    }

    public void BeginComponentPlacement(SchematicComponent componentTemplate)
    {
        ArgumentNullException.ThrowIfNull(componentTemplate);
        CancelAllInteractions();
        if (_probeTool is not null)
        {
            SetProbeToolMode(null);
        }
        ApplySelection(null, null, true);

        _placementTemplate = componentTemplate.Clone();
        _placementRotation = _placementTemplate.Rotation;
        _placementCandidate = null;
        _previewDocument = null;
        _ghostComponent = null;
        _placementValid = false;

        if (TryGetCurrentMouseWorldPosition(out Point current))
        {
            UpdatePlacementCandidate(current);
        }
        HintChanged?.Invoke("移动鼠标放置元件：左键确认，R 旋转，Esc 取消。");
        InvalidateVisual();
    }

    public void RotateOrPreview()
    {
        if (_placementTemplate is not null)
        {
            _placementRotation = (_placementRotation + 90) % 360;
            if (_placementCandidate is not null)
            {
                UpdatePlacementCandidate(new Point(_placementCandidate.X, _placementCandidate.Y));
            }
            else if (TryGetCurrentMouseWorldPosition(out Point current))
            {
                UpdatePlacementCandidate(current);
            }
            return;
        }

        if (_isWiring || _dragging || _probeTool is not null || _selectedComponent is null)
        {
            return;
        }

        if (_rotationPreviewActive)
        {
            _rotationCandidate = (_rotationCandidate + 90) % 360;
        }
        else
        {
            _rotationPreviewActive = true;
            _rotationComponentId = _selectedComponent.Id;
            _rotationCandidate = (_selectedComponent.Rotation + 90) % 360;
        }

        if (SchematicLayoutEngine.TryPlanComponentChange(
                _document,
                _rotationComponentId!,
                _selectedComponent.X,
                _selectedComponent.Y,
                _rotationCandidate,
                ViewportWorldRect,
                out var plan,
                out _))
        {
            _previewDocument = plan;
            _ghostComponent = null;
            _rotationValid = true;
        }
        else
        {
            _previewDocument = null;
            _rotationValid = false;
            var ghost = _selectedComponent.Clone();
            ghost.Rotation = _rotationCandidate;
            _ghostComponent = ghost;
        }
        InvalidateVisual();
    }

    public void HandleEscape()
    {
        if (_dragging)
        {
            CancelDrag();
            return;
        }
        if (_placementTemplate is not null)
        {
            CancelPlacement();
            return;
        }
        if (_rotationPreviewActive)
        {
            CancelRotation();
            return;
        }
        if (_isWiring)
        {
            CancelWiring("已取消本次布线。");
            return;
        }
        if (_probeTool is not null)
        {
            SetProbeToolMode(null);
            return;
        }
        ApplySelection(null, null, true);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        dc.DrawRectangle(CanvasBackground, null, new Rect(0, 0, width, height));
        Rect viewport = ViewportWorldRect;
        DrawGrid(dc, viewport, width, height);
        dc.PushTransform(new MatrixTransform(
            _zoom,
            0,
            0,
            _zoom,
            width / 2 - _viewCenter.X * _zoom,
            height / 2 - _viewCenter.Y * _zoom));

        var document = ActiveDocument;
        var labels = GetLabelsFor(document);
        bool empty = document.Components.Count == 0 &&
                     !_isWiring &&
                     _placementTemplate is null &&
                     _ghostComponent is null;

        if (!empty)
        {
            for (int wireIndex = 0; wireIndex < document.Wires.Count; wireIndex++)
            {
                var wire = document.Wires[wireIndex];
                var points = SchematicGeometry.Normalize(SchematicGeometry.GetPoints(wire));
                if (points.Count < 2)
                {
                    continue;
                }
                Pen pen = _selectedWire is not null && wire.Id == _selectedWire.Id ? SelectedWirePen : WirePen;
                var bridges = FindJumpers(
                    points,
                    document.Wires.Take(wireIndex)
                        .Select(item => SchematicGeometry.Normalize(SchematicGeometry.GetPoints(item)))
                        .Where(item => item.Count >= 2)
                        .ToList());
                dc.DrawGeometry(null, pen, BuildWireGeometry(points, bridges));
            }

            foreach (var component in document.Components)
            {
                DrawComponent(dc, component, _selectedComponent?.Id, labels);
            }

            foreach (var component in document.Components)
            {
                DrawComponentLabels(dc, component, labels, ghost: false);
            }

            // 元件引脚（始终显示小圆点）。
            foreach (var component in document.Components)
            {
                int pins = ComponentGeometry.PinCount(component.Type);
                for (int pin = 0; pin < pins; pin++)
                {
                    Point position = ComponentGeometry.GetPinWorld(component, pin);
                    dc.DrawEllipse(PinFill, PinPen, position, PinDrawRadius, PinDrawRadius);
                }
            }

            foreach (var probe in document.Probes)
            {
                DrawProbe(dc, probe);
            }

            if (_isWiring)
            {
                DrawActiveWiring(dc, document);
            }

            if (_ghostComponent is not null)
            {
                DrawGhostComponent(dc, _ghostComponent);
            }
        }
        dc.Pop();

        if (empty)
        {
            var hint = MakeText(
                "菜单栏选择元件；点击端口或导线开始布线；滚轮缩放、中键平移；右键退出当前操作。",
                14,
                HintBrush);
            dc.DrawText(hint, new Point(
                Math.Max(0, (width - hint.Width) / 2),
                Math.Max(0, (height - hint.Height) / 2)));
        }
    }

    private void DrawGrid(DrawingContext dc, Rect viewport, double width, double height)
    {
        double grid = ComponentGeometry.GridSize;
        double cellPixels = grid * _zoom;
        int step = cellPixels >= 6 ? 1 : MajorGridEvery;
        int startX = (int)Math.Floor(viewport.Left / (grid * step)) * step;
        int endX = (int)Math.Ceiling(viewport.Right / (grid * step)) * step;
        int startY = (int)Math.Floor(viewport.Top / (grid * step)) * step;
        int endY = (int)Math.Ceiling(viewport.Bottom / (grid * step)) * step;

        for (int index = startX; index <= endX; index += step)
        {
            double worldX = index * grid;
            double screenX = (worldX - _viewCenter.X) * _zoom + width / 2;
            bool major = index % MajorGridEvery == 0;
            if (step > 1 && !major)
            {
                continue;
            }
            dc.DrawLine(major ? MajorGridPen : GridPen, new Point(screenX, 0), new Point(screenX, height));
        }
        for (int index = startY; index <= endY; index += step)
        {
            double worldY = index * grid;
            double screenY = (worldY - _viewCenter.Y) * _zoom + height / 2;
            bool major = index % MajorGridEvery == 0;
            if (step > 1 && !major)
            {
                continue;
            }
            dc.DrawLine(major ? MajorGridPen : GridPen, new Point(0, screenY), new Point(width, screenY));
        }
    }

    private void DrawComponent(
        DrawingContext dc,
        SchematicComponent component,
        string? selectedComponentId,
        IReadOnlyDictionary<string, string>? labels,
        bool ghost = false)
    {
        dc.PushTransform(new MatrixTransform(ComponentGeometry.GetMatrix(component)));
        if (!ghost &&
            selectedComponentId is not null &&
            component.Id == selectedComponentId)
        {
            dc.DrawRectangle(null, SelectionPen, ComponentGeometry.GetLocalBounds(component.Type));
        }

        DrawSymbol(
            dc,
            component,
            ghost ? GhostPen : SymbolPen,
            ghost ? GhostThickPen : ThickSymbolPen,
            ghost ? Brushes.Transparent : Brushes.White);
        dc.Pop();
    }

    private void DrawGhostComponent(DrawingContext dc, SchematicComponent component)
    {
        DrawComponent(dc, component, null, new Dictionary<string, string>(), ghost: true);
        foreach (var pin in Enumerable.Range(0, ComponentGeometry.PinCount(component.Type)))
        {
            Point position = ComponentGeometry.GetPinWorld(component, pin);
            dc.DrawEllipse(Brushes.Transparent, GhostPen, position, PinDrawRadius, PinDrawRadius);
        }
        DrawComponentLabels(dc, component, null, ghost: true);
    }

    private void DrawComponentLabels(
        DrawingContext dc,
        SchematicComponent component,
        IReadOnlyDictionary<string, string>? labels,
        bool ghost)
    {
        foreach (var label in ComponentGeometry.GetLabels(component, ghost ? null : labels))
        {
            Brush brush = ghost
                ? GhostBrush
                : label.Kind switch
                {
                    SchematicLabelKind.Name => LabelBrush,
                    SchematicLabelKind.Value => ValueBrush,
                    _ => NodeLabelBrush,
                };
            dc.DrawText(
                MakeText(label.Text, label.FontSize, brush),
                new Point(label.Rect.X, label.Rect.Y));
        }
    }

    private void DrawSymbol(
        DrawingContext dc,
        SchematicComponent component,
        Pen symbolPen,
        Pen thickPen,
        Brush fill)
    {
        switch (component.Type)
        {
            case ComponentVisualType.Resistor:
                dc.DrawLine(symbolPen, new Point(-40, 0), new Point(-20, 0));
                dc.DrawLine(symbolPen, new Point(20, 0), new Point(40, 0));
                dc.DrawRectangle(fill, symbolPen, new Rect(-20, -10, 40, 20));
                break;

            case ComponentVisualType.Capacitor:
                dc.DrawLine(symbolPen, new Point(-40, 0), new Point(-10, 0));
                dc.DrawLine(symbolPen, new Point(10, 0), new Point(40, 0));
                dc.DrawLine(thickPen, new Point(-10, -20), new Point(-10, 20));
                dc.DrawLine(thickPen, new Point(10, -20), new Point(10, 20));
                break;

            case ComponentVisualType.Inductor:
            {
                dc.DrawLine(symbolPen, new Point(-40, 0), new Point(-20, 0));
                dc.DrawLine(symbolPen, new Point(20, 0), new Point(40, 0));
                var geometry = new StreamGeometry();
                using (var context = geometry.Open())
                {
                    context.BeginFigure(new Point(-20, 0), false, false);
                    for (int i = 0; i < 4; i++)
                    {
                        double x = -20 + i * 10;
                        context.BezierTo(
                            new Point(x + 2.5, -10),
                            new Point(x + 7.5, -10),
                            new Point(x + 10, 0),
                            true,
                            true);
                    }
                }
                geometry.Freeze();
                dc.DrawGeometry(null, symbolPen, geometry);
                break;
            }

            case ComponentVisualType.VoltageSource:
                dc.DrawLine(symbolPen, new Point(-40, 0), new Point(-20, 0));
                dc.DrawLine(symbolPen, new Point(20, 0), new Point(40, 0));
                dc.DrawEllipse(fill, symbolPen, new Point(0, 0), 20, 20);
                dc.DrawText(MakeText("+", 15, symbolPen.Brush), new Point(-10, -15));
                dc.DrawText(MakeText("−", 15, symbolPen.Brush), new Point(5, -15));
                break;

            case ComponentVisualType.CurrentSource:
                dc.DrawLine(symbolPen, new Point(-40, 0), new Point(-20, 0));
                dc.DrawLine(symbolPen, new Point(20, 0), new Point(40, 0));
                dc.DrawEllipse(fill, symbolPen, new Point(0, 0), 20, 20);
                dc.DrawLine(symbolPen, new Point(-10, 0), new Point(10, 0));
                dc.DrawLine(symbolPen, new Point(10, 0), new Point(0, -10));
                dc.DrawLine(symbolPen, new Point(10, 0), new Point(0, 10));
                break;

            case ComponentVisualType.Switch:
                dc.DrawLine(symbolPen, new Point(-40, 0), new Point(-20, 0));
                dc.DrawLine(symbolPen, new Point(20, 0), new Point(40, 0));
                dc.DrawEllipse(fill, symbolPen, new Point(-20, 0), 3, 3);
                dc.DrawEllipse(fill, symbolPen, new Point(20, 0), 3, 3);
                if (component.IsClosed)
                {
                    dc.DrawLine(symbolPen, new Point(-20, 0), new Point(20, 0));
                }
                else
                {
                    dc.DrawLine(symbolPen, new Point(-20, 0), new Point(10, -20));
                }
                break;

            case ComponentVisualType.Ground:
                dc.DrawLine(symbolPen, new Point(0, 0), new Point(0, 20));
                dc.DrawLine(symbolPen, new Point(-20, 20), new Point(20, 20));
                dc.DrawLine(symbolPen, new Point(-10, 30), new Point(10, 30));
                dc.DrawLine(symbolPen, new Point(-10, 40), new Point(10, 40));
                break;

            case ComponentVisualType.Diode:
            case ComponentVisualType.Led:
                dc.DrawLine(symbolPen, new Point(-40, 0), new Point(-10, 0));
                dc.DrawLine(symbolPen, new Point(10, 0), new Point(40, 0));
                dc.DrawLine(symbolPen, new Point(-10, -10), new Point(-10, 10));
                dc.DrawLine(symbolPen, new Point(-10, -10), new Point(10, 0));
                dc.DrawLine(symbolPen, new Point(-10, 10), new Point(10, 0));
                dc.DrawLine(thickPen, new Point(10, -10), new Point(10, 10));
                if (component.Type == ComponentVisualType.Led)
                {
                    dc.DrawLine(symbolPen, new Point(0, -10), new Point(10, -20));
                    dc.DrawLine(symbolPen, new Point(10, -20), new Point(10, -10));
                    dc.DrawLine(symbolPen, new Point(10, 0), new Point(20, -10));
                    dc.DrawLine(symbolPen, new Point(20, -10), new Point(20, 0));
                }
                break;

            case ComponentVisualType.Npn:
            case ComponentVisualType.Pnp:
                dc.DrawLine(symbolPen, new Point(-40, 0), new Point(-20, 0));
                dc.DrawLine(thickPen, new Point(-20, -20), new Point(-20, 20));
                dc.DrawLine(symbolPen, new Point(-20, -10), new Point(40, -20));
                dc.DrawLine(symbolPen, new Point(-20, 10), new Point(40, 20));
                if (component.Type == ComponentVisualType.Npn)
                {
                    DrawArrowHead(dc, symbolPen, new Point(40, 20), new Point(-20, 10));
                }
                else
                {
                    DrawArrowHead(dc, symbolPen, new Point(-20, 10), new Point(40, 20));
                }
                break;

            case ComponentVisualType.Nmos:
            case ComponentVisualType.Pmos:
                dc.DrawLine(symbolPen, new Point(-40, 0), new Point(-20, 0));
                dc.DrawLine(thickPen, new Point(-20, -20), new Point(-20, 20));
                dc.DrawLine(thickPen, new Point(-10, -20), new Point(-10, 20));
                dc.DrawLine(symbolPen, new Point(-10, -10), new Point(40, -20));
                dc.DrawLine(symbolPen, new Point(-10, 10), new Point(40, 20));
                if (component.Type == ComponentVisualType.Nmos)
                {
                    DrawArrowHead(dc, symbolPen, new Point(-2, 2), new Point(-10, 10));
                }
                else
                {
                    DrawArrowHead(dc, symbolPen, new Point(-10, 10), new Point(-2, 2));
                }
                break;

            case ComponentVisualType.Ne555:
                dc.DrawRectangle(fill, symbolPen, new Rect(-40, -50, 80, 100));
                dc.DrawLine(symbolPen, new Point(-60, -30), new Point(-40, -30));
                dc.DrawLine(symbolPen, new Point(-60, -10), new Point(-40, -10));
                dc.DrawLine(symbolPen, new Point(-60, 10), new Point(-40, 10));
                dc.DrawLine(symbolPen, new Point(-60, 30), new Point(-40, 30));
                dc.DrawLine(symbolPen, new Point(40, 30), new Point(60, 30));
                dc.DrawLine(symbolPen, new Point(40, 10), new Point(60, 10));
                dc.DrawLine(symbolPen, new Point(40, -10), new Point(60, -10));
                dc.DrawLine(symbolPen, new Point(40, -30), new Point(60, -30));
                dc.DrawText(MakeText("555", 16, symbolPen.Brush), new Point(-18, -12));
                break;
        }
    }

    private static void DrawArrowHead(DrawingContext dc, Pen pen, Point tip, Point towards)
    {
        Vector direction = tip - towards;
        double length = direction.Length;
        if (length < 1e-6)
        {
            return;
        }
        direction /= length;
        var perpendicular = new Vector(-direction.Y, direction.X);
        dc.DrawLine(pen, tip, tip - direction * 8 + perpendicular * 4);
        dc.DrawLine(pen, tip, tip - direction * 8 - perpendicular * 4);
    }

    private void DrawProbe(DrawingContext dc, SchematicProbe probe)
    {
        var center = new Point(probe.X, probe.Y);
        if (probe.Kind == ProbeKind.Voltage)
        {
            dc.DrawEllipse(Brushes.White, ProbeVoltagePen, center, 6, 6);
            var text = MakeText("V", 9, ProbeVoltageBrush);
            dc.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
            return;
        }

        var direction = new Vector(probe.DirectionX, probe.DirectionY);
        if (direction.Length < 1e-6)
        {
            direction = new Vector(1, 0);
        }
        direction.Normalize();
        Point start = center - direction * 18;
        Point tip = center + direction * 18;
        dc.DrawLine(ProbeCurrentPen, start, tip);
        DrawArrowHead(dc, ProbeCurrentPen, tip, center);
        dc.DrawEllipse(Brushes.White, ProbeCurrentPen, center, 6, 6);
        var label = MakeText("I", 9, ProbeCurrentBrush);
        dc.DrawText(label, new Point(center.X - label.Width / 2, center.Y - label.Height / 2));
    }

    private FormattedText MakeText(string text, double fontSize, Brush brush)
    {
        return new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            fontSize,
            brush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }

    private static StreamGeometry BuildPolyline(IReadOnlyList<Point> points)
    {
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], false, false);
            for (int i = 1; i < points.Count; i++)
            {
                context.LineTo(points[i], true, true);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private readonly record struct JumperBridge(int SegmentIndex, Point Position);

    /// <summary>
    /// 找出当前导线上需要画半圆跳线的位置：与更早导线（或自身更早线段）的“内部×内部”正交交叉。
    /// T 型连接处两个线段都有公共端点，不会被当成跨越。
    /// </summary>
    private static List<JumperBridge> FindJumpers(
        IReadOnlyList<Point> points,
        IReadOnlyList<IReadOnlyList<Point>> earlierWires)
    {
        var bridges = new List<JumperBridge>();
        void AddIfNew(int segmentIndex, Point point)
        {
            if (!bridges.Any(existing =>
                    existing.SegmentIndex == segmentIndex &&
                    SchematicGeometry.SamePoint(existing.Position, point)))
            {
                bridges.Add(new JumperBridge(segmentIndex, point));
            }
        }

        for (int i = 0; i + 1 < points.Count; i++)
        {
            foreach (var earlier in earlierWires)
            {
                for (int j = 0; j + 1 < earlier.Count; j++)
                {
                    var intersection = SchematicGeometry.SegmentIntersection(
                        points[i], points[i + 1], earlier[j], earlier[j + 1]);
                    if (intersection is null)
                    {
                        continue;
                    }
                    if (SchematicGeometry.PointOnSegmentInterior(
                            intersection.Value, points[i], points[i + 1]) &&
                        SchematicGeometry.PointOnSegmentInterior(
                            intersection.Value, earlier[j], earlier[j + 1]))
                    {
                        AddIfNew(i, intersection.Value);
                    }
                }
            }

            // 自身交叉：较新的线段跨过较早的非相邻线段。
            for (int j = 0; j < i - 1; j++)
            {
                var intersection = SchematicGeometry.SegmentIntersection(
                    points[i], points[i + 1], points[j], points[j + 1]);
                if (intersection is not null &&
                    SchematicGeometry.PointOnSegmentInterior(
                        intersection.Value, points[i], points[i + 1]) &&
                    SchematicGeometry.PointOnSegmentInterior(
                        intersection.Value, points[j], points[j + 1]))
                {
                    AddIfNew(i, intersection.Value);
                }
            }
        }
        return bridges;
    }

    private static double Dot(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;

    private static StreamGeometry BuildWireGeometry(
        IReadOnlyList<Point> points,
        IReadOnlyList<JumperBridge> bridges)
    {
        if (bridges.Count == 0)
        {
            return BuildPolyline(points);
        }

        var bySegment = bridges
            .GroupBy(bridge => bridge.SegmentIndex)
            .ToDictionary(group => group.Key, group => group.Select(item => item.Position).ToList());
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(points[0], false, false);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                Point a = points[i];
                Point b = points[i + 1];
                if (!bySegment.TryGetValue(i, out var centers))
                {
                    context.LineTo(b, true, true);
                    continue;
                }

                Vector axis = UnitAxis(b - a);
                if (axis.X == 0 && axis.Y == 0)
                {
                    context.LineTo(b, true, true);
                    continue;
                }
                double length = (b - a).Length;
                var positions = centers
                    .Select(point => Dot(point - a, axis))
                    .Where(value => value > 0.2 && value < length - 0.2)
                    .OrderBy(value => value)
                    .ToList();
                if (positions.Count == 0)
                {
                    context.LineTo(b, true, true);
                    continue;
                }

                Vector bulge = SchematicGeometry.IsHorizontal(a, b)
                    ? new Vector(0, -1)
                    : new Vector(1, 0);
                double cursor = 0;
                for (int k = 0; k < positions.Count; k++)
                {
                    double center = positions[k];
                    double radius = Math.Min(5.0, Math.Min(center, length - center) - 0.1);
                    if (k > 0)
                    {
                        radius = Math.Min(radius, (center - positions[k - 1]) / 2 - 0.1);
                    }
                    if (k + 1 < positions.Count)
                    {
                        radius = Math.Min(radius, (positions[k + 1] - center) / 2 - 0.1);
                    }
                    if (radius <= 0.5)
                    {
                        continue;
                    }

                    double start = center - radius;
                    if (start > cursor + 1e-6)
                    {
                        context.LineTo(a + axis * start, true, true);
                    }
                    for (int step = 0; step <= 8; step++)
                    {
                        double t = -1 + step / 4.0;
                        double along = t * radius;
                        double height = Math.Sqrt(Math.Max(0, radius * radius - along * along));
                        Point arcPoint = a + axis * (center + along) + bulge * height;
                        context.LineTo(arcPoint, true, true);
                    }
                    cursor = center + radius;
                }
                if (cursor < length - 1e-6)
                {
                    context.LineTo(b, true, true);
                }
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private void DrawActiveWiring(DrawingContext dc, SchematicDocument document)
    {
        if (_wirePoints.Count < 2)
        {
            return;
        }
        var points = SchematicGeometry.Normalize(_wirePoints);
        if (points.Count < 2)
        {
            return;
        }
        var earlier = document.Wires
            .Select(wire => SchematicGeometry.Normalize(SchematicGeometry.GetPoints(wire)))
            .Where(item => item.Count >= 2)
            .ToList();
        var bridges = FindJumpers(points, earlier);
        dc.DrawGeometry(null, PreviewPen, BuildWireGeometry(points, bridges));
        if (_wiringInvalid && _wirePoints.Count >= 2)
        {
            Point a = _wirePoints[^2];
            Point b = _wirePoints[^1];
            if (!SchematicGeometry.SamePoint(a, b))
            {
                dc.DrawLine(InvalidWirePen, a, b);
            }
        }
    }

    private IReadOnlyDictionary<string, string>? GetLabelsFor(SchematicDocument document)
    {
        if (ReferenceEquals(document, _document))
        {
            return _pinNodeLabels ?? SchematicLayoutEngine.ComputePinNodeLabels(document);
        }
        if (!ReferenceEquals(_cachedPreviewLabelDocument, document))
        {
            _cachedPreviewLabelDocument = document;
            _cachedPreviewLabels = SchematicLayoutEngine.ComputePinNodeLabels(document);
        }
        return _cachedPreviewLabels;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        if (_panning)
        {
            e.Handled = true;
            return;
        }
        Point position = ScreenToWorld(e.GetPosition(this));
        _lastMousePosition = position;
        _hasMousePosition = true;

        if (_probeTool is not null)
        {
            HandleProbeClick(position, e.ClickCount);
            e.Handled = true;
            return;
        }
        var clickedProbe = HitTestProbe(position);
        if (clickedProbe is not null &&
            !_isWiring && !_dragging &&
            _placementTemplate is null && !_rotationPreviewActive)
        {
            if (e.ClickCount >= 2)
            {
                ProbeActivated?.Invoke(clickedProbe);
            }
            e.Handled = true;
            return;
        }

        if (_placementTemplate is not null)
        {
            TryCommitPlacement();
            e.Handled = true;
            return;
        }
        if (_rotationPreviewActive)
        {
            TryCommitRotation();
            e.Handled = true;
            return;
        }
        if (_isWiring)
        {
            HandleWiringClick(position);
            e.Handled = true;
            return;
        }
        if (TryStartWiringAt(position, out bool wiringTargetFound))
        {
            e.Handled = true;
            return;
        }
        if (wiringTargetFound)
        {
            // 端口/导线存在但当前不可进入（满 4 分支或普通跨越点）：无动作，仅保留提示。
            e.Handled = true;
            return;
        }

        var component = HitTestComponent(position);
        if (component is not null)
        {
            ApplySelection(component, null, true);
            _dragging = true;
            _dragComponentId = component.Id;
            _dragStartPoint = position;
            _dragOriginX = component.X;
            _dragOriginY = component.Y;
            _previewDocument = null;
            _ghostComponent = null;
            CaptureMouse();
            e.Handled = true;
            return;
        }

        var wire = HitTestWire(position);
        if (wire is not null)
        {
            ApplySelection(null, wire, true);
            e.Handled = true;
            return;
        }

        ApplySelection(null, null, true);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point screenPosition = e.GetPosition(this);
        if (_panning && e.MiddleButton == MouseButtonState.Pressed)
        {
            Vector delta = screenPosition - _panStartScreen;
            _viewCenter = new Point(_panStartCenter.X - delta.X, _panStartCenter.Y - delta.Y);
            RefreshActivePreviewAtScreen(screenPosition);
            InvalidateVisual();
            return;
        }

        Point position = ScreenToWorld(screenPosition);
        _lastMousePosition = position;
        _hasMousePosition = true;

        if (_dragging)
        {
            UpdateDragPreview(position);
            return;
        }
        if (_placementTemplate is not null)
        {
            UpdatePlacementCandidate(position);
            return;
        }
        if (_isWiring)
        {
            UpdateWirePreviewFromPointer(position, IsControlDown);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging)
        {
            return;
        }

        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
        string? id = _dragComponentId;
        SchematicDocument? preview = _previewDocument;
        bool committed = false;
        if (id is not null && preview is not null)
        {
            var original = _document.Components.FirstOrDefault(component => component.Id == id);
            var candidate = preview.Components.FirstOrDefault(component => component.Id == id);
            if (original is not null &&
                candidate is not null &&
                (Math.Abs(original.X - candidate.X) > 0.01 || Math.Abs(original.Y - candidate.Y) > 0.01))
            {
                RecordUndo();
                _document.CopyFrom(preview);
                committed = true;
            }
        }

        _dragging = false;
        _dragComponentId = null;
        _previewDocument = null;
        _ghostComponent = null;
        if (id is not null)
        {
            SelectById(id);
        }
        InvalidateVisual();
        if (committed)
        {
            DocumentChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Focus();
        if (TryExitActiveOperationOnRightClick())
        {
            e.Handled = true;
            return;
        }
        if (_panning)
        {
            e.Handled = true;
            return;
        }

        Point position = ScreenToWorld(e.GetPosition(this));
        ContextMenu? menu = null;
        var probe = HitTestProbe(position);
        if (probe is not null)
        {
            menu = new ContextMenu();
            string probeId = probe.Id;
            if (probe.Kind == ProbeKind.Current)
            {
                var flipItem = new MenuItem { Header = "反转电流方向", IsEnabled = true };
                flipItem.Click += (_, _) => FlipProbeDirection(probeId);
                menu.Items.Add(flipItem);
            }
            var deleteItem = new MenuItem { Header = "删除", IsEnabled = true };
            deleteItem.Click += (_, _) => DeleteProbeById(probeId);
            menu.Items.Add(deleteItem);
        }
        else
        {
            var component = HitTestComponent(position);
            if (component is not null)
            {
                string componentId = component.Id;
                var item = new MenuItem { Header = "删除", IsEnabled = true };
                item.Click += (_, _) => DeleteComponentById(componentId);
                menu = new ContextMenu();
                menu.Items.Add(item);
            }
            else
            {
                var wire = HitTestWire(position);
                if (wire is not null)
                {
                    string wireId = wire.Id;
                    var item = new MenuItem { Header = "删除", IsEnabled = true };
                    item.Click += (_, _) => DeleteWireById(wireId);
                    menu = new ContextMenu();
                    menu.Items.Add(item);
                }
            }
        }

        if (menu is not null)
        {
            menu.PlacementTarget = this;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
            e.Handled = true;
        }
    }

    /// <summary>右键在放置/布线/旋转/拖动/探针模式下立即退出当前操作。</summary>
    private bool TryExitActiveOperationOnRightClick()
    {
        if (_dragging)
        {
            CancelDrag();
            HintChanged?.Invoke("已取消拖动，元件保持原位。");
            return true;
        }
        if (_placementTemplate is not null)
        {
            CancelPlacement();
            return true;
        }
        if (_rotationPreviewActive)
        {
            CancelRotation();
            return true;
        }
        if (_isWiring)
        {
            CancelWiring("已取消本次布线。");
            return true;
        }
        if (_probeTool is not null)
        {
            SetProbeToolMode(null);
            HintChanged?.Invoke("已退出探针模式。");
            return true;
        }
        if (_panning)
        {
            return true;
        }
        return false;
    }

    private static bool IsControlDown => (Keyboard.Modifiers & ModifierKeys.Control) != 0;

    private double WireTargetHitRadiusWorld =>
        (WireHitDistance + ComponentGeometry.GridSize * 0.6) / _zoom;

    /// <summary>空闲状态下左键命中的是端口或已有导线的任意位置时，进入布线。</summary>
    private bool TryStartWiringAt(Point position, out bool targetFound)
    {
        targetFound = false;
        if (WiringSupport.TryFindPinTarget(_document, position, NodeHitRadiusWorld, out Point pin))
        {
            targetFound = true;
            if (WiringSupport.CountArmsAt(_document, pin) >= MaxNodeArms)
            {
                HintChanged?.Invoke("当前位置无法开始布线：该端口已有 4 个分支。");
                return false;
            }
            StartWiring(pin);
            _wiringStartIsPin = true;
            _wiringStartWireIds.Clear();
            return true;
        }

        if (WiringSupport.TryFindWireTarget(
                _document,
                position,
                WireTargetHitRadiusWorld,
                out Point wirePoint,
                out IReadOnlyList<string> wireIds))
        {
            targetFound = true;
            if (WiringSupport.IsOrdinaryCrossing(_document, wirePoint))
            {
                HintChanged?.Invoke("当前位置无法开始布线：普通跨越点不能作为起点。");
                return false;
            }
            if (WiringSupport.CountArmsAt(_document, wirePoint) >= MaxNodeArms)
            {
                HintChanged?.Invoke("当前位置无法开始布线：该处已有 4 个分支。");
                return false;
            }
            StartWiring(wirePoint);
            _wiringStartIsPin = false;
            _wiringStartWireIds.Clear();
            foreach (string wireId in wireIds)
            {
                _wiringStartWireIds.Add(wireId);
            }
            return true;
        }
        return false;
    }

    private void StartWiring(Point start)
    {
        _isWiring = true;
        _wirePoints.Clear();
        _wirePoints.Add(start);
        _wiringStartPoint = start;
        _wiringStartIsPin = false;
        _wiringStartWireIds.Clear();
        _collisionSnapshot = null;
        _collisionAwaitingRoute = false;
        _wiringInvalid = false;
        _wiringCollisionRects = new List<Rect>();
        _wiringSnappedTarget = start;
        _wiringPointerSample = start;
        _hasWiringPointerSample = true;
        _ctrlCollapsedPreviousDirection = default;
        _wiringLastPointerMovement = default;
        ExitDiagonalLShape();
        ResetWiringGestureTracking();
        ResetWiringVelocityTracking();
        var labels = GetLabelsFor(_document);
        foreach (var component in _document.Components)
        {
            _wiringCollisionRects.AddRange(
                ComponentGeometry.GetCollisionRects(component, labels, includeMargin: true));
        }
        InvalidateVisual();
        HintChanged?.Invoke(
            "布线中：移动鼠标生成导线，反向移动擦除；左键点击端口或另一根已有导线结束，Esc/右键取消整条导线。");
    }

    private void HandleWiringClick(Point position)
    {
        if (!_isWiring)
        {
            return;
        }
        // 左键只负责结束；先把鼠标当前位置反映到蛇头，但空白点击不会固定拐点或结束。
        UpdateWirePreview(position, IsControlDown);
        if (_wirePoints.Count < 2)
        {
            return;
        }
        if (_wiringInvalid)
        {
            if (_collisionAwaitingRoute || _collisionSnapshot is not null)
            {
                HintChanged?.Invoke("当前导线在碰撞区暂停或与已有导线重合，暂时无法结束。");
            }
            return;
        }

        if (!TryGetFinishingTarget(out bool endIsPin, out string? error))
        {
            return;
        }
        if (error is not null)
        {
            HintChanged?.Invoke(error);
            return;
        }
        CommitWiring(endIsPin);
    }

    private bool TryGetFinishingTarget(out bool endIsPin, out string? error)
    {
        endIsPin = false;
        error = null;
        Point head = _wirePoints[^1];
        if (WiringSupport.SamePoint(head, _wiringStartPoint))
        {
            error = "当前位置无法结束布线：导线不能回到起点形成自交回路。";
            return true;
        }
        if (HeadLiesOnEarlierActivePath())
        {
            error = "当前位置无法结束布线：导线不能接回自身形成回路。";
            return true;
        }

        if (WiringSupport.IsPointOnPin(_document, head))
        {
            endIsPin = true;
            if (WiringSupport.CountArmsAt(_document, head) >= MaxNodeArms)
            {
                error = "当前位置无法结束布线：该端口已有 4 个分支。";
            }
            return true;
        }

        IReadOnlyList<string> wireIds = WiringSupport.GetWireIdsAtPoint(_document, head);
        if (wireIds.Count == 0)
        {
            return false;
        }
        endIsPin = false;
        if (WiringSupport.IsOrdinaryCrossing(_document, head))
        {
            error = "当前位置无法结束布线：普通跨越点不能作为终点。";
            return true;
        }
        if (WiringSupport.CountArmsAt(_document, head) >= MaxNodeArms)
        {
            error = "当前位置无法结束布线：该处已有 4 个分支。";
            return true;
        }
        if (!_wiringStartIsPin &&
            wireIds.Any(wireId => _wiringStartWireIds.Contains(wireId)))
        {
            error = "当前位置无法结束布线：请接入另一根已有导线，不能回到起始导线形成回路。";
            return true;
        }
        return true;
    }

    private bool HeadLiesOnEarlierActivePath()
    {
        if (_wirePoints.Count < 3)
        {
            return false;
        }
        Point head = _wirePoints[^1];
        for (int i = 0; i + 1 < _wirePoints.Count - 1; i++)
        {
            if (SchematicGeometry.PointOnSegment(head, _wirePoints[i], _wirePoints[i + 1]))
            {
                return true;
            }
        }
        return false;
    }

    private void CommitWiring(bool endIsPin)
    {
        var normalized = SchematicGeometry.Normalize(_wirePoints);
        if (normalized.Count < 2)
        {
            CancelWiring("已取消本次布线。");
            return;
        }
        var points = SimplifyCompletedWirePath(normalized);
        bool simplified = points.Count < normalized.Count;
        Point end = points[^1];
        if (!_wiringStartIsPin)
        {
            WiringSupport.EnsureVerticesAt(_document, _wiringStartPoint);
        }
        if (!endIsPin)
        {
            WiringSupport.EnsureVerticesAt(_document, end);
        }
        _document.Wires.Add(new SchematicWire
        {
            Points = points.Select(point => new WirePoint(point.X, point.Y)).ToList(),
        });
        ClearWiringState();
        _isWiring = false;
        InvalidateVisual();
        HintChanged?.Invoke(simplified
            ? "已生成导线并连接，并自动简化了锯齿拐点。"
            : "已生成导线并连接。");
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// 布线结束时的自动修正：在保持起终点不变和几何合法（不进入碰撞区、不与已有导线共线重合、
    /// 不自重合）的前提下，把多段折线贪心替换为 L 形或直线，消除密集锯齿。
    /// </summary>
    private List<Point> SimplifyCompletedWirePath(IReadOnlyList<Point> source)
    {
        var points = source.ToList();
        if (points.Count < 4)
        {
            return points;
        }

        int guard = 0;
        while (guard++ < points.Count)
        {
            bool changed = false;
            for (int i = 0; i + 3 < points.Count && !changed; i++)
            {
                for (int j = points.Count - 1; j >= i + 3 && !changed; j--)
                {
                    Point start = points[i];
                    Point finish = points[j];
                    bool firstHorizontal = !SchematicGeometry.NearlyEqual(points[i + 1].X, start.X);
                    var replacements = new List<List<Point>>();
                    if (SchematicGeometry.NearlyEqual(start.X, finish.X) ||
                        SchematicGeometry.NearlyEqual(start.Y, finish.Y))
                    {
                        replacements.Add(new List<Point> { start, finish });
                    }
                    else
                    {
                        var horizontalFirst = new List<Point>
                        {
                            start,
                            new Point(finish.X, start.Y),
                            finish,
                        };
                        var verticalFirst = new List<Point>
                        {
                            start,
                            new Point(start.X, finish.Y),
                            finish,
                        };
                        if (firstHorizontal)
                        {
                            replacements.Add(horizontalFirst);
                            replacements.Add(verticalFirst);
                        }
                        else
                        {
                            replacements.Add(verticalFirst);
                            replacements.Add(horizontalFirst);
                        }
                    }

                    foreach (var replacement in replacements)
                    {
                        var candidate = new List<Point>();
                        candidate.AddRange(points.Take(i + 1));
                        candidate.AddRange(replacement.Skip(1));
                        candidate.AddRange(points.Skip(j + 1));
                        candidate = SchematicGeometry.Normalize(candidate);
                        if (candidate.Count >= points.Count ||
                            !IsSimplifiedWirePathAllowed(candidate))
                        {
                            continue;
                        }
                        points = candidate;
                        changed = true;
                        break;
                    }
                }
            }
            if (!changed)
            {
                break;
            }
        }
        return points;
    }

    private bool IsSimplifiedWirePathAllowed(IReadOnlyList<Point> points)
    {
        if (points.Count < 2)
        {
            return false;
        }
        for (int i = 0; i + 1 < points.Count; i++)
        {
            Point a = points[i];
            Point b = points[i + 1];
            if (SchematicGeometry.SamePoint(a, b) ||
                (!SchematicGeometry.IsHorizontal(a, b) && !SchematicGeometry.IsVertical(a, b)))
            {
                return false;
            }
            if (SegmentHitsCollision(a, b) || WiringSupport.OverlapsAnyWire(_document, a, b))
            {
                return false;
            }
            for (int j = 0; j + 1 < i; j++)
            {
                if (SchematicGeometry.SegmentsCollinearOverlap(
                        a, b, points[j], points[j + 1]))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private void ClearWiringState()
    {
        _wirePoints.Clear();
        _wiringStartWireIds.Clear();
        _wiringStartIsPin = false;
        _collisionSnapshot = null;
        _collisionAwaitingRoute = false;
        _wiringInvalid = false;
        _wiringCollisionRects = new List<Rect>();
        _wiringSnappedTarget = default;
        _wiringPointerSample = default;
        _hasWiringPointerSample = false;
        _ctrlCollapsedPreviousDirection = default;
        _wiringLastPointerMovement = default;
        ExitDiagonalLShape();
        ResetWiringGestureTracking();
        ResetWiringVelocityTracking();
    }

    private void CancelWiring(string? hint = null)
    {
        if (!_isWiring)
        {
            return;
        }
        ClearWiringState();
        _isWiring = false;
        InvalidateVisual();
        if (hint is not null)
        {
            HintChanged?.Invoke(hint);
        }
    }

    /// <summary>过滤小于约 2 个屏幕像素的鼠标采样；位移从上次已接受的采样累计，不会永久丢失慢速移动。</summary>
    private void UpdateWirePreviewFromPointer(Point position, bool ctrl) =>
        UpdateWirePreviewFromPointerAt(position, ctrl, Environment.TickCount64);

    private void UpdateWirePreviewFromPointerAt(Point position, bool ctrl, long timestampMs)
    {
        if (!_isWiring || _wirePoints.Count == 0)
        {
            return;
        }
        double deadband = Math.Min(WiringPointerDeadbandPixels / _zoom, ComponentGeometry.GridSize * 0.25);
        if (_hasWiringPointerSample &&
            (position - _wiringPointerSample).Length < deadband)
        {
            return;
        }

        Vector pointerMovement = _hasWiringPointerSample
            ? position - _wiringPointerSample
            : default;
        if (_hasWiringPointerSample && _hasWiringVelocityTimestamp)
        {
            long elapsed = timestampMs - _wiringVelocityTimestamp;
            if (elapsed > WiringVelocityResetGapMs || elapsed < 0)
            {
                // 停顿后重新起步：旧速度已经不能代表当前方向。
                ResetWiringVelocityTracking();
            }
            else if (elapsed > 0)
            {
                Vector screenVelocity = (position - _wiringPointerSample) * (_zoom / elapsed);
                UpdateWiringVelocity(screenVelocity);
            }
        }

        _wiringLastPointerMovement = pointerMovement;
        _wiringPointerSample = position;
        _hasWiringPointerSample = true;
        _wiringVelocityTimestamp = timestampMs;
        _hasWiringVelocityTimestamp = true;
        UpdateWirePreview(position, ctrl);
    }

    private void UpdateWirePreview(Point position, bool ctrl)
    {
        if (!_isWiring || _wirePoints.Count == 0)
        {
            return;
        }
        bool wasInvalid = _wiringInvalid;
        Point target = ResolveStabilizedWiringTarget(position);
        if (IsPointInCollision(position))
        {
            // 第一次进入碰撞区时保存完整快照；以后每次返回碰撞区都退回该快照。
            _collisionSnapshot ??= new List<Point>(_wirePoints);
            RestoreCollisionSnapshot();
            ExitDiagonalLShape();
            ResetWiringGestureTracking();
            _collisionAwaitingRoute = true;
            _wiringInvalid = true;
            if (!wasInvalid)
            {
                HintChanged?.Invoke("已进入碰撞区：导线冻结在最后合法位置并标黄；移出后自动绕行。");
            }
            InvalidateVisual();
            return;
        }

        if (_collisionAwaitingRoute)
        {
            ExitDiagonalLShape();
            Point frozenHead = _wirePoints[^1];
            if (SchematicGeometry.SamePoint(frozenHead, target))
            {
                _collisionAwaitingRoute = false;
                _wiringInvalid = false;
                ResetWiringGestureTracking();
                InvalidateVisual();
                return;
            }
            var route = FindCollisionRoute(frozenHead, target);
            if (route is not null && route.Count >= 2)
            {
                if (_collisionSnapshot is not null)
                {
                    _wirePoints.Clear();
                    _wirePoints.AddRange(_collisionSnapshot);
                }
                for (int i = 1; i < route.Count; i++)
                {
                    if (!SchematicGeometry.SamePoint(_wirePoints[^1], route[i]))
                    {
                        _wirePoints.Add(route[i]);
                    }
                }
                _collisionAwaitingRoute = false;
                _wiringInvalid = false;
                ResetWiringGestureTracking();
                InvalidateVisual();
                return;
            }
            // 没有合法路径：保持冻结位置与黄色警告，每次鼠标移动时继续重试。
            _wiringInvalid = true;
            if (!wasInvalid)
            {
                HintChanged?.Invoke("未找到合法绕行路径：导线已暂停并标黄，继续移动鼠标会自动重试。");
            }
            InvalidateVisual();
            return;
        }

        _wiringInvalid = false;
        if (ctrl)
        {
            ExitDiagonalLShape();
            UpdateWiringWithControl(target, position);
        }
        else if (!TryUpdateDiagonalLShape(target))
        {
            UpdateWiringNormally(target, position);
        }
        SynchronizeWiringGestureTracking(position);
        if (_wiringInvalid && !wasInvalid)
        {
            HintChanged?.Invoke("当前位置无法继续走线：导线进入碰撞区或与已有导线重合，已暂停并标黄。");
        }
        InvalidateVisual();
    }

    private void RestoreCollisionSnapshot()
    {
        if (_collisionSnapshot is null)
        {
            return;
        }
        _wirePoints.Clear();
        _wirePoints.AddRange(_collisionSnapshot);
    }

    private bool IsPointInCollision(Point point)
    {
        foreach (var rect in _wiringCollisionRects)
        {
            if (SchematicGeometry.PointInRect(rect, point))
            {
                return true;
            }
        }
        return false;
    }

    private bool SegmentHitsCollision(Point from, Point to)
    {
        foreach (var rect in _wiringCollisionRects)
        {
            if (SchematicGeometry.SegmentIntersectsRect(from, to, rect))
            {
                return true;
            }
        }
        return false;
    }

    private List<Point>? FindCollisionRoute(Point start, Point end)
    {
        try
        {
            var context = SchematicLayoutEngine.BuildRoutingContext(
                _document,
                ViewportWorldRect,
                null,
                GetLabelsFor(_document));
            return CircuitRouter.Route(
                context,
                start,
                end,
                allowEndOnCrossing: true,
                objective: RoutingObjective.ShortestThenCrossings);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>鼠标跨过最近格点中线后，还要再多走几个屏幕像素才切换目标格点，避免临界抖动。</summary>
    private Point ResolveStabilizedWiringTarget(Point position)
    {
        double grid = ComponentGeometry.GridSize;
        double hysteresis = Math.Min(WiringSnapHysteresisPixels / _zoom, grid * 0.35);
        double gx = position.X / grid;
        double gy = position.Y / grid;
        double cx = Math.Round(_wiringSnappedTarget.X / grid);
        double cy = Math.Round(_wiringSnappedTarget.Y / grid);
        double nx = Math.Round(gx);
        double ny = Math.Round(gy);

        if (nx != cx)
        {
            double sign = Math.Sign(nx - cx);
            double boundary = cx + 0.5 * sign;
            if (sign * (gx - boundary) > hysteresis / grid)
            {
                cx = nx;
            }
        }
        if (ny != cy)
        {
            double sign = Math.Sign(ny - cy);
            double boundary = cy + 0.5 * sign;
            if (sign * (gy - boundary) > hysteresis / grid)
            {
                cy = ny;
            }
        }

        _wiringSnappedTarget = new Point(cx * grid, cy * grid);
        return _wiringSnappedTarget;
    }

    private void ResetWiringGestureTracking()
    {
        _wiringErasing = false;
        _wiringForwardDirection = default;
        _wiringForwardExtreme = 0;
    }

    /// <summary>一次走线更新可能刚好在换向后抵达目标；事件结束时同步方向，下一次回退才能正确计迟滞。</summary>
    private void SynchronizeWiringGestureTracking(Point rawMouse)
    {
        Vector current = CurrentDirection();
        if (!SameDirection(current, _wiringForwardDirection))
        {
            _wiringForwardDirection = current;
            _wiringForwardExtreme = ProjectOnDirection(rawMouse, current);
        }
        else if (!_wiringErasing)
        {
            _wiringForwardExtreme = Math.Max(
                _wiringForwardExtreme,
                ProjectOnDirection(rawMouse, current));
        }
    }

    private void ResetWiringVelocityTracking()
    {
        _wiringSmoothedVelocity = default;
        _wiringLockedVelocity = default;
        _wiringVelocityAxis = default;
        _wiringVelocityTimestamp = 0;
        _hasWiringVelocityTimestamp = false;
        _hasWiringSmoothedVelocity = false;
    }

    /// <summary>
    /// 屏幕像素/毫秒的速度矢量。方向与大小都稳定时保留旧锁定矢量；
    /// 任一变化超过阈值才接受新矢量并更新主轴。
    /// </summary>
    private void UpdateWiringVelocity(Vector instantVelocity)
    {
        if (!_hasWiringSmoothedVelocity)
        {
            _wiringSmoothedVelocity = instantVelocity;
            _hasWiringSmoothedVelocity = true;
        }
        else
        {
            _wiringSmoothedVelocity =
                _wiringSmoothedVelocity * (1 - WiringVelocitySmoothing) +
                instantVelocity * WiringVelocitySmoothing;
        }

        double speed = _wiringSmoothedVelocity.Length;
        if (speed < WiringVelocityMinPixelsPerMs)
        {
            _wiringLockedVelocity = default;
            _wiringVelocityAxis = default;
            return;
        }

        bool changed = _wiringLockedVelocity.LengthSquared < 1e-12;
        if (!changed)
        {
            double lockedSpeed = _wiringLockedVelocity.Length;
            double cosine = Dot(_wiringSmoothedVelocity, _wiringLockedVelocity) / (speed * lockedSpeed);
            double ratio = speed / lockedSpeed;
            double cosineThreshold = Math.Cos(
                WiringVelocityAngleToleranceDegrees * Math.PI / 180.0);
            changed = cosine < cosineThreshold ||
                      ratio < WiringVelocityMinMagnitudeRatio ||
                      ratio > WiringVelocityMaxMagnitudeRatio;
        }
        if (changed)
        {
            _wiringLockedVelocity = _wiringSmoothedVelocity;
            _wiringVelocityAxis = DominantVelocityAxis(_wiringLockedVelocity);
        }
    }

    private static Vector DominantVelocityAxis(Vector velocity)
    {
        if (Math.Abs(velocity.X) >= Math.Abs(velocity.Y) && Math.Abs(velocity.X) > 1e-9)
        {
            return new Vector(Math.Sign(velocity.X), 0);
        }
        if (Math.Abs(velocity.Y) > 1e-9)
        {
            return new Vector(0, Math.Sign(velocity.Y));
        }
        return default;
    }

    private double AxisSwitchHysteresisWorld =>
        Math.Min(WiringAxisSwitchHysteresisPixels / _zoom, ComponentGeometry.GridSize * 0.6);

    private double EraserBacktrackWorld =>
        Math.Min(WiringEraserBacktrackPixels / _zoom, ComponentGeometry.GridSize * 0.45);

    private static double ProjectOnDirection(Point point, Vector direction)
    {
        if (direction.X != 0)
        {
            return point.X * direction.X;
        }
        if (direction.Y != 0)
        {
            return point.Y * direction.Y;
        }
        return 0;
    }

    private void ExitDiagonalLShape()
    {
        _lShapeActive = false;
        _lShapePrefix = null;
        _lShapeDirection = default;
    }

    /// <summary>
    /// 先沿当前基准方向把原线段延伸到目标的前向投影，再从末端用一段垂直连接线接到鼠标。
    /// 运动方向与基准方向夹角超过 90° 时退出，交回原来的逐格/擦除逻辑。
    /// </summary>
    private bool TryUpdateDiagonalLShape(Point target)
    {
        Vector movement = _wiringLastPointerMovement;
        if (movement.LengthSquared < 1e-12 && _wirePoints.Count > 0)
        {
            // 直接以目标驱动的预览/点击没有独立鼠标位移时，用“头到目标”的方向作为运动方向的近似。
            movement = target - _wirePoints[^1];
        }
        bool hasMovement = movement.LengthSquared > 1e-12;
        List<Point> prefix;
        Vector baseDirection;
        Point anchor;

        if (_lShapeActive)
        {
            if (_lShapePrefix is null || _lShapePrefix.Count == 0 ||
                (_lShapeDirection.X == 0 && _lShapeDirection.Y == 0))
            {
                ExitDiagonalLShape();
                return false;
            }
            if (hasMovement && Dot(movement, _lShapeDirection) < -1e-6)
            {
                ExitDiagonalLShape();
                return false;
            }
            prefix = _lShapePrefix;
            baseDirection = _lShapeDirection;
            anchor = prefix[^1];
        }
        else
        {
            if (!hasMovement)
            {
                return false;
            }
            if (_wirePoints.Count >= 2)
            {
                Vector current = CurrentDirection();
                if (current.X == 0 && current.Y == 0)
                {
                    return false;
                }
                if (Dot(movement, current) <= 1e-6)
                {
                    return false;
                }
                baseDirection = current;
                anchor = _wirePoints[^2];
                prefix = _wirePoints.Take(_wirePoints.Count - 1).ToList();
            }
            else if (_wirePoints.Count == 1)
            {
                // 第一笔斜向拖动还没有旧方向，以鼠标运动的主轴作为基准方向。
                baseDirection = DominantVelocityAxis(movement);
                if (baseDirection.X == 0 && baseDirection.Y == 0)
                {
                    return false;
                }
                anchor = _wirePoints[0];
                prefix = new List<Point> { anchor };
            }
            else
            {
                return false;
            }
        }

        double forward = Dot(target - anchor, baseDirection);
        Vector perpendicularAxis = new(-baseDirection.Y, baseDirection.X);
        double side = Dot(target - anchor, perpendicularAxis);
        if (forward <= 1e-6)
        {
            if (_lShapeActive)
            {
                ExitDiagonalLShape();
            }
            return false;
        }
        if (!_lShapeActive)
        {
            if (Math.Abs(side) <= 1e-6)
            {
                return false;
            }
            Point head = _wirePoints[^1];
            double headForward = Dot(head - anchor, baseDirection);
            if (forward <= headForward + 1e-6)
            {
                // 只有沿基准方向确实向前延伸时，才进入 L 型模式。
                return false;
            }
        }

        Point baseEnd = anchor + baseDirection * forward;
        var candidate = new List<Point>(prefix) { baseEnd };
        if (!SchematicGeometry.SamePoint(baseEnd, target))
        {
            candidate.Add(target);
        }

        if (!IsDiagonalLShapeCandidateAllowed(prefix, candidate))
        {
            if (_lShapeActive)
            {
                _wiringInvalid = true;
                return true;
            }
            return false;
        }

        if (!_lShapeActive)
        {
            _lShapeActive = true;
            _lShapePrefix = prefix;
            _lShapeDirection = baseDirection;
            ResetWiringGestureTracking();
        }
        _wirePoints.Clear();
        _wirePoints.AddRange(candidate);
        return true;
    }

    private bool IsDiagonalLShapeCandidateAllowed(
        IReadOnlyList<Point> prefix,
        IReadOnlyList<Point> candidate)
    {
        int prefixCount = prefix.Count;
        for (int i = prefixCount - 1; i + 1 < candidate.Count; i++)
        {
            Point a = candidate[i];
            Point b = candidate[i + 1];
            if (SchematicGeometry.SamePoint(a, b))
            {
                continue;
            }
            if (SegmentHitsCollision(a, b) || WiringSupport.OverlapsAnyWire(_document, a, b))
            {
                return false;
            }
            for (int j = 0; j + 1 < prefixCount; j++)
            {
                if (SchematicGeometry.SegmentsCollinearOverlap(
                        a, b, prefix[j], prefix[j + 1]))
                {
                    return false;
                }
            }
        }
        return true;
    }

    private void UpdateWiringNormally(Point target, Point rawMouse)
    {
        int guard = 0;
        while (!SchematicGeometry.SamePoint(_wirePoints[^1], target) && guard++ < 4096)
        {
            Point head = _wirePoints[^1];
            Vector current = CurrentDirection();
            if (!SameDirection(current, _wiringForwardDirection))
            {
                _wiringForwardDirection = current;
                _wiringForwardExtreme = ProjectOnDirection(rawMouse, current);
            }

            bool hasSegment = _wirePoints.Count >= 2 && (current.X != 0 || current.Y != 0);
            double targetProjection = hasSegment
                ? (target.X - head.X) * current.X + (target.Y - head.Y) * current.Y
                : 0;
            if (_wiringErasing && (!hasSegment || targetProjection >= -1e-6))
            {
                _wiringErasing = false;
                _wiringForwardExtreme = ProjectOnDirection(rawMouse, current);
            }
            if (hasSegment && !_wiringErasing)
            {
                double pointerProjection = ProjectOnDirection(rawMouse, current);
                _wiringForwardExtreme = Math.Max(_wiringForwardExtreme, pointerProjection);
                if (targetProjection < -1e-6 &&
                    _wiringForwardExtreme - pointerProjection >= EraserBacktrackWorld)
                {
                    _wiringErasing = true;
                }
            }

            Vector direction = ChooseStepDirection(target, rawMouse, _wiringErasing);
            if (direction.X == 0 && direction.Y == 0)
            {
                break;
            }
            bool reverses = hasSegment && SameDirection(direction, -current);
            if (!TryApplyNormalStep(direction))
            {
                break;
            }
            if (!reverses)
            {
                _wiringErasing = false;
            }
        }
        if (SchematicGeometry.SamePoint(_wirePoints[^1], target))
        {
            // 到达当前鼠标目标后，本次“持续回退”结束；下一次回退重新计算迟滞。
            _wiringErasing = false;
        }
    }

    private Vector ChooseStepDirection(Point target, Point rawMouse, bool allowErase)
    {
        Point head = _wirePoints[^1];
        double dx = target.X - head.X;
        double dy = target.Y - head.Y;
        bool needX = Math.Abs(dx) > 1e-6;
        bool needY = Math.Abs(dy) > 1e-6;
        if (!needX && !needY)
        {
            return default;
        }

        Vector current = CurrentDirection();
        if (_wirePoints.Count >= 2)
        {
            double along = dx * current.X + dy * current.Y;
            if (along < -1e-6)
            {
                // 反向移动优先做橡皮擦，而不是借机拐弯或新建一条路线。
                return allowErase ? new Vector(-current.X, -current.Y) : default;
            }
        }

        bool chooseX;
        if (!needY)
        {
            chooseX = true;
        }
        else if (!needX)
        {
            chooseX = false;
        }
        else
        {
            if (_wiringVelocityAxis.X != 0)
            {
                // 速度方向与大小都稳定：按锁定速度的主轴前进，不让目标格点的细微抖动带着拐弯。
                chooseX = true;
            }
            else if (_wiringVelocityAxis.Y != 0)
            {
                chooseX = false;
            }
            else
            {
                double remainingX = Math.Abs(rawMouse.X - head.X);
                double remainingY = Math.Abs(rawMouse.Y - head.Y);
                double axisLead = AxisSwitchHysteresisWorld;
                if (current.X != 0)
                {
                    // 当前轴保持主导，另一轴明显领先才切换，防止 45° 附近的细小抖动造成台阶翻转。
                    chooseX = remainingX + axisLead >= remainingY;
                }
                else if (current.Y != 0)
                {
                    chooseX = remainingX >= remainingY + axisLead;
                }
                else
                {
                    chooseX = remainingX >= remainingY;
                }
            }
        }
        return chooseX
            ? new Vector(Math.Sign(dx), 0)
            : new Vector(0, Math.Sign(dy));
    }

    private Vector CurrentDirection()
    {
        if (_wirePoints.Count < 2)
        {
            return default;
        }
        Vector delta = _wirePoints[^1] - _wirePoints[^2];
        if (Math.Abs(delta.X) >= Math.Abs(delta.Y))
        {
            return new Vector(Math.Sign(delta.X), 0);
        }
        return new Vector(0, Math.Sign(delta.Y));
    }

    private static Vector UnitAxis(Vector value)
    {
        if (Math.Abs(value.X) >= Math.Abs(value.Y))
        {
            return new Vector(Math.Sign(value.X), 0);
        }
        return new Vector(0, Math.Sign(value.Y));
    }

    private static bool SameDirection(Vector a, Vector b) =>
        Math.Abs(a.X - b.X) < 1e-9 && Math.Abs(a.Y - b.Y) < 1e-9;

    /// <summary>把蛇头向目标移动一个网格；反向则缩短当前段或弹出拐点。</summary>
    private bool TryApplyNormalStep(Vector stepDirection)
    {
        double grid = ComponentGeometry.GridSize;
        Vector step = UnitAxis(stepDirection);
        Point head = _wirePoints[^1];
        if (_wirePoints.Count == 1)
        {
            Point next = head + step * grid;
            if (!ValidateNewWiringSegment(head, next))
            {
                return false;
            }
            _wirePoints.Add(next);
            return true;
        }

        Point previous = _wirePoints[^2];
        Vector current = UnitAxis(head - previous);
        if (SameDirection(step, -current))
        {
            if ((head - previous).Length <= grid + 1e-6)
            {
                _wirePoints.RemoveAt(_wirePoints.Count - 1);
                // Ctrl 折叠产生的零长度段没有实际几何；当前段擦到该锚点后，锚点本身不再留下重复点。
                while (_wirePoints.Count >= 2 &&
                       SchematicGeometry.SamePoint(_wirePoints[^1], _wirePoints[^2]))
                {
                    _wirePoints.RemoveAt(_wirePoints.Count - 1);
                }
                _ctrlCollapsedPreviousDirection = default;
            }
            else
            {
                _wirePoints[^1] = head + step * grid;
            }
            return true;
        }

        Point nextPoint = head + step * grid;
        if (!ValidateNewWiringSegment(head, nextPoint))
        {
            return false;
        }
        if (SameDirection(step, current))
        {
            _wirePoints[^1] = nextPoint;
        }
        else
        {
            _wirePoints.Add(nextPoint);
        }
        return true;
    }

    private bool ValidateNewWiringSegment(Point from, Point to)
    {
        if (SegmentHitsCollision(from, to) || WiringSupport.OverlapsAnyWire(_document, from, to))
        {
            _wiringInvalid = true;
            return false;
        }
        // 自身早先的线段也不可共线重合；最后一段是当前正在延伸的段，下一步的相邻延伸不计重叠。
        for (int i = 0; i + 1 < _wirePoints.Count - 1; i++)
        {
            if (SchematicGeometry.SegmentsCollinearOverlap(from, to, _wirePoints[i], _wirePoints[i + 1]))
            {
                _wiringInvalid = true;
                return false;
            }
        }
        return true;
    }

    private enum CtrlShiftResult
    {
        Applied,
        Blocked,
        Invalid,
    }

    /// <summary>Ctrl：只移动最后一个拐点；沿当前方向延伸/擦除，横向则平移当前段。</summary>
    private void UpdateWiringWithControl(Point target, Point rawMouse)
    {
        int guard = 0;
        bool perpendicularBlocked = false;
        int lastShapeCount = -1;
        Vector lastShapeDirection = default;

        while (guard++ < 4096 && _wirePoints.Count >= 2)
        {
            Point head = _wirePoints[^1];
            Vector current = CurrentDirection();
            if (!SameDirection(current, _wiringForwardDirection))
            {
                _wiringForwardDirection = current;
                _wiringForwardExtreme = ProjectOnDirection(rawMouse, current);
            }
            bool shapeChanged = _wirePoints.Count != lastShapeCount ||
                                !SameDirection(current, lastShapeDirection);
            if (shapeChanged)
            {
                perpendicularBlocked = false;
                lastShapeCount = _wirePoints.Count;
                lastShapeDirection = current;
            }

            Vector difference = target - head;
            Vector perpendicularAxis = new(-current.Y, current.X);
            double along = difference.X * current.X + difference.Y * current.Y;
            double perpendicular = difference.X * perpendicularAxis.X + difference.Y * perpendicularAxis.Y;
            bool hasCorner = _wirePoints.Count >= 3;
            bool reverseAlong = along < -1e-6;
            if (_wiringErasing && !reverseAlong)
            {
                _wiringErasing = false;
                _wiringForwardExtreme = ProjectOnDirection(rawMouse, current);
            }
            if (reverseAlong && !_wiringErasing)
            {
                double pointerProjection = ProjectOnDirection(rawMouse, current);
                _wiringForwardExtreme = Math.Max(_wiringForwardExtreme, pointerProjection);
                if (_wiringForwardExtreme - pointerProjection >= EraserBacktrackWorld)
                {
                    _wiringErasing = true;
                }
            }

            bool needAlong = Math.Abs(along) > 1e-6 && (!reverseAlong || _wiringErasing);
            bool needPerpendicular = hasCorner && !perpendicularBlocked && Math.Abs(perpendicular) > 1e-6;
            if (!needAlong && !needPerpendicular)
            {
                break;
            }

            bool chooseAlong;
            if (needAlong && needPerpendicular)
            {
                if (along < -1e-6)
                {
                    chooseAlong = true;
                }
                else
                {
                    double rawAlong = Math.Abs(
                        (rawMouse.X - head.X) * current.X +
                        (rawMouse.Y - head.Y) * current.Y);
                    double rawPerpendicular = Math.Abs(
                        (rawMouse.X - head.X) * perpendicularAxis.X +
                        (rawMouse.Y - head.Y) * perpendicularAxis.Y);
                    chooseAlong = rawAlong >= rawPerpendicular;
                }
            }
            else
            {
                chooseAlong = needAlong;
            }

            if (chooseAlong)
            {
                Vector step = along >= 0 ? current : -current;
                if (!TryApplyNormalStep(step))
                {
                    break;
                }
            }
            else
            {
                Vector step = perpendicular >= 0 ? perpendicularAxis : -perpendicularAxis;
                CtrlShiftResult result = TryShiftLastCornerWithControl(step);
                if (result == CtrlShiftResult.Invalid)
                {
                    break;
                }
                if (result == CtrlShiftResult.Blocked)
                {
                    perpendicularBlocked = true;
                }
            }
        }
        // Ctrl 的每次鼠标目标是一次完整的拐点移动；下一次回退重新计算迟滞。
        _wiringErasing = false;
    }

    private CtrlShiftResult TryShiftLastCornerWithControl(Vector stepDirection)
    {
        if (_wirePoints.Count < 3)
        {
            return CtrlShiftResult.Blocked;
        }
        double grid = ComponentGeometry.GridSize;
        Vector step = UnitAxis(stepDirection);
        Point b = _wirePoints[^3];
        Point c = _wirePoints[^2];
        Point h = _wirePoints[^1];
        Vector previousDirection = UnitAxis(c - b);
        if (previousDirection.X == 0 && previousDirection.Y == 0)
        {
            // 上一段长度刚缩到 0：C 仍保留在 B 的位置作为消失拐点的锚点，
            // 继续生长时用折叠前的方向判断往 B 的哪一侧伸出。
            previousDirection = _ctrlCollapsedPreviousDirection;
            if (previousDirection.X == 0 && previousDirection.Y == 0)
            {
                return CtrlShiftResult.Blocked;
            }
        }
        if (!SameDirection(step, previousDirection) && !SameDirection(step, -previousDirection))
        {
            return CtrlShiftResult.Blocked;
        }

        // C 和 H 整体平移一格；C 可以到达 B（上一段长度为 0），也可以继续到 B 的另一侧。
        // 原来“最小 1 格 + 跨过 AB 后直接跳到另一侧”的规则由连续过零取代。
        Point newC = c + step * grid;
        Point newH = h + step * grid;
        if (!ValidateCtrlShift(b, newC, newH))
        {
            return CtrlShiftResult.Invalid;
        }
        _wirePoints[^2] = newC;
        _wirePoints[^1] = newH;
        _ctrlCollapsedPreviousDirection = SchematicGeometry.SamePoint(newC, b)
            ? previousDirection
            : default;
        return CtrlShiftResult.Applied;
    }

    private bool ValidateCtrlShift(Point b, Point newC, Point newH)
    {
        var newSegments = new List<(Point A, Point B)>
        {
            (newC, newH),
            (b, newC),
        };
        foreach (var (a1, b1) in newSegments)
        {
            if (SchematicGeometry.SamePoint(a1, b1))
            {
                continue;
            }
            if (SegmentHitsCollision(a1, b1) || WiringSupport.OverlapsAnyWire(_document, a1, b1))
            {
                _wiringInvalid = true;
                return false;
            }
        }

        // 最后两段（B→C 与 C→H）正在被修改；更早的线段仍需检查自身重合。
        // 唯一例外是紧挨 B 的上上段 A→B：BC 缩到 0 时 CD 与它共线/重合，是 Ctrl 过零规则允许的结果。
        for (int i = 0; i + 1 < _wirePoints.Count - 3; i++)
        {
            foreach (var (a1, b1) in newSegments)
            {
                if (SchematicGeometry.SamePoint(a1, b1))
                {
                    continue;
                }
                if (SchematicGeometry.SegmentsCollinearOverlap(
                        a1, b1, _wirePoints[i], _wirePoints[i + 1]))
                {
                    _wiringInvalid = true;
                    return false;
                }
            }
        }
        return true;
    }

    private void HandleNodeToolClick(Point position)
    {
        if (!TryFindNodeToolPoint(position, out Point point))
        {
            return;
        }
        var nodes = ConnectionPointAnalyzer.Analyze(_document);
        if (ConnectionPointAnalyzer.FindNodeAt(nodes, point) is not null)
        {
            return;
        }
        if (_document.ConnectionPoints.Any(existing =>
                SchematicGeometry.SamePoint(new Point(existing.X, existing.Y), point)))
        {
            return;
        }

        RecordUndo();
        SchematicEditService.AddManualConnectionPoint(_document, point);
        InvalidateVisual();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void HandleProbeClick(Point position, int clickCount)
    {
        var existing = HitTestProbe(position);
        if (existing is not null)
        {
            if (clickCount >= 2)
            {
                ProbeActivated?.Invoke(existing);
            }
            return;
        }

        ProbeKind kind = _probeTool ?? ProbeKind.Voltage;
        Point target;
        string? wireId;
        double directionX = 0;
        double directionY = 0;

        if (kind == ProbeKind.Voltage)
        {
            var nodes = ConnectionPointAnalyzer.Analyze(_document);
            var node = ConnectionPointAnalyzer.FindNodeAt(nodes, position, NodeHitRadiusWorld);
            if (node is not null)
            {
                target = node.Position;
                wireId = FindWireContaining(target);
            }
            else if (!TryFindNearestWireProbePoint(
                         position,
                         out target,
                         out string foundWireId,
                         out _,
                         out _))
            {
                HintChanged?.Invoke("电压探针需要放在导线或元件引脚上。");
                return;
            }
            else
            {
                wireId = foundWireId;
            }
        }
        else
        {
            var nodes = ConnectionPointAnalyzer.Analyze(_document);
            if (ConnectionPointAnalyzer.FindNodeAt(nodes, position, NodeHitRadiusWorld) is not null)
            {
                HintChanged?.Invoke("电流探针只能放在导线中段，不能放在节点上。");
                return;
            }
            if (!TryFindNearestWireProbePoint(
                    position,
                    out target,
                    out string foundWireId,
                    out directionX,
                    out directionY))
            {
                HintChanged?.Invoke("电流探针只能放在导线中段。");
                return;
            }
            wireId = foundWireId;
        }

        RecordUndo();
        _document.Probes.Add(new SchematicProbe
        {
            Kind = kind,
            X = target.X,
            Y = target.Y,
            WireId = wireId,
            DirectionX = directionX,
            DirectionY = directionY,
        });
        InvalidateVisual();
        HintChanged?.Invoke(kind == ProbeKind.Voltage
            ? "已放置电压探针；双击探针打开测量窗口。"
            : "已放置电流探针（箭头为参考方向）；双击探针打开测量窗口。");
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private string? FindWireContaining(Point point)
    {
        foreach (var wire in _document.Wires)
        {
            if (SchematicGeometry.PointOnWire(point, wire))
            {
                return wire.Id;
            }
        }
        return null;
    }

    private bool TryFindNearestWireProbePoint(
        Point position,
        out Point target,
        out string wireId,
        out double directionX,
        out double directionY)
    {
        target = default;
        wireId = string.Empty;
        directionX = 0;
        directionY = 0;
        var nodes = ConnectionPointAnalyzer.Analyze(_document);
        double grid = ComponentGeometry.GridSize;
        double bestDistance = WireHitDistanceWorld;
        string? bestWireId = null;
        Point? bestPoint = null;
        double bestX = 0;
        double bestY = 0;

        foreach (var wire in _document.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                Point a = points[i];
                Point b = points[i + 1];
                if (SchematicGeometry.DistancePointToSegment(position, a, b) > WireHitDistanceWorld)
                {
                    continue;
                }

                Point? candidate = null;
                double dx = 0;
                double dy = 0;
                if (SchematicGeometry.IsHorizontal(a, b))
                {
                    double minX = Math.Min(a.X, b.X);
                    double maxX = Math.Max(a.X, b.X);
                    double x = Math.Round(position.X / grid) * grid;
                    if (x <= minX + SchematicGeometry.Epsilon)
                    {
                        x = minX + grid;
                    }
                    if (x >= maxX - SchematicGeometry.Epsilon)
                    {
                        x = maxX - grid;
                    }
                    if (x > minX + SchematicGeometry.Epsilon && x < maxX - SchematicGeometry.Epsilon)
                    {
                        candidate = new Point(x, a.Y);
                        dx = b.X >= a.X ? 1 : -1;
                    }
                }
                else if (SchematicGeometry.IsVertical(a, b))
                {
                    double minY = Math.Min(a.Y, b.Y);
                    double maxY = Math.Max(a.Y, b.Y);
                    double y = Math.Round(position.Y / grid) * grid;
                    if (y <= minY + SchematicGeometry.Epsilon)
                    {
                        y = minY + grid;
                    }
                    if (y >= maxY - SchematicGeometry.Epsilon)
                    {
                        y = maxY - grid;
                    }
                    if (y > minY + SchematicGeometry.Epsilon && y < maxY - SchematicGeometry.Epsilon)
                    {
                        candidate = new Point(a.X, y);
                        dy = b.Y >= a.Y ? 1 : -1;
                    }
                }

                if (candidate is null ||
                    ConnectionPointAnalyzer.FindNodeAt(nodes, candidate.Value) is not null)
                {
                    continue;
                }
                double distance = (candidate.Value - position).Length;
                if (distance <= bestDistance)
                {
                    bestDistance = distance;
                    bestPoint = candidate;
                    bestWireId = wire.Id;
                    bestX = dx;
                    bestY = dy;
                }
            }
        }

        if (bestPoint is null || bestWireId is null)
        {
            return false;
        }
        target = bestPoint.Value;
        wireId = bestWireId;
        directionX = bestX;
        directionY = bestY;
        return true;
    }

    private SchematicProbe? HitTestProbe(Point position)
    {
        double radius = ProbeHitRadiusWorld;
        SchematicProbe? nearest = null;
        double nearestDistance = double.MaxValue;
        for (int i = _document.Probes.Count - 1; i >= 0; i--)
        {
            var probe = _document.Probes[i];
            var center = new Point(probe.X, probe.Y);
            double distance = (center - position).Length;
            if (distance <= radius && distance < nearestDistance)
            {
                nearest = probe;
                nearestDistance = distance;
            }
        }
        if (nearest is not null)
        {
            return nearest;
        }

        foreach (var probe in _document.Probes)
        {
            var center = new Point(probe.X, probe.Y);
            if (probe.Kind == ProbeKind.Current)
            {
                var direction = new Vector(probe.DirectionX, probe.DirectionY);
                if (direction.Length < 1e-6)
                {
                    direction = new Vector(1, 0);
                }
                direction.Normalize();
                if (SchematicGeometry.DistancePointToSegment(
                        position,
                        center - direction * 18,
                        center + direction * 18) <= radius)
                {
                    return probe;
                }
            }
        }
        return null;
    }

    private void DeleteProbeById(string probeId)
    {
        var probe = _document.Probes.FirstOrDefault(item => item.Id == probeId);
        if (probe is null)
        {
            return;
        }
        RecordUndo();
        _document.Probes.Remove(probe);
        InvalidateVisual();
        HintChanged?.Invoke("已删除探针。");
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void FlipProbeDirection(string probeId)
    {
        var probe = _document.Probes.FirstOrDefault(item => item.Id == probeId);
        if (probe is null || probe.Kind != ProbeKind.Current)
        {
            return;
        }
        RecordUndo();
        probe.DirectionX = -probe.DirectionX;
        probe.DirectionY = -probe.DirectionY;
        if (Math.Abs(probe.DirectionX) < 1e-9 && Math.Abs(probe.DirectionY) < 1e-9)
        {
            probe.DirectionX = 1;
        }
        InvalidateVisual();
        HintChanged?.Invoke("已反转电流探针参考方向。");
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool TryFindNodeToolPoint(Point position, out Point point)
    {
        point = default;
        var nodes = ConnectionPointAnalyzer.Analyze(_document);

        // 已有连接点：点击无效。
        if (ConnectionPointAnalyzer.FindNodeAt(nodes, position, NodeHitRadiusWorld) is not null)
        {
            return false;
        }

        var segments = new List<(Point A, Point B)>();
        foreach (var wire in _document.Wires)
        {
            var points = SchematicGeometry.Normalize(SchematicGeometry.GetPoints(wire));
            for (int i = 0; i + 1 < points.Count; i++)
            {
                segments.Add((points[i], points[i + 1]));
            }
        }

        // 优先找导线交叉点。
        Point? bestCrossing = null;
        double bestCrossingDistance = CrossingHitDistanceWorld;
        for (int i = 0; i < segments.Count; i++)
        {
            for (int j = i + 1; j < segments.Count; j++)
            {
                var intersection = SchematicGeometry.SegmentIntersection(
                    segments[i].A, segments[i].B, segments[j].A, segments[j].B);
                if (intersection is null)
                {
                    continue;
                }
                Point candidate = intersection.Value;
                if (!SchematicGeometry.PointOnSegmentInterior(candidate, segments[i].A, segments[i].B) ||
                    !SchematicGeometry.PointOnSegmentInterior(candidate, segments[j].A, segments[j].B))
                {
                    continue;
                }
                if (ConnectionPointAnalyzer.FindNodeAt(nodes, candidate) is not null)
                {
                    continue;
                }
                double distance = (candidate - position).Length;
                if (distance <= bestCrossingDistance)
                {
                    bestCrossingDistance = distance;
                    bestCrossing = candidate;
                }
            }
        }
        if (bestCrossing is not null)
        {
            point = bestCrossing.Value;
            return true;
        }

        // 否则找最近的导线内部网格点。
        Point? bestWirePoint = null;
        double bestWireDistance = WireHitDistanceWorld;
        double grid = ComponentGeometry.GridSize;
        foreach (var (a, b) in segments)
        {
            if (SchematicGeometry.DistancePointToSegment(position, a, b) > WireHitDistanceWorld)
            {
                continue;
            }

            Point? candidate = null;
            if (SchematicGeometry.IsHorizontal(a, b))
            {
                double minX = Math.Min(a.X, b.X);
                double maxX = Math.Max(a.X, b.X);
                double x = Math.Round(position.X / grid) * grid;
                if (x <= minX + SchematicGeometry.Epsilon)
                {
                    x = minX + grid;
                }
                if (x >= maxX - SchematicGeometry.Epsilon)
                {
                    x = maxX - grid;
                }
                if (x > minX + SchematicGeometry.Epsilon && x < maxX - SchematicGeometry.Epsilon)
                {
                    candidate = new Point(x, a.Y);
                }
            }
            else if (SchematicGeometry.IsVertical(a, b))
            {
                double minY = Math.Min(a.Y, b.Y);
                double maxY = Math.Max(a.Y, b.Y);
                double y = Math.Round(position.Y / grid) * grid;
                if (y <= minY + SchematicGeometry.Epsilon)
                {
                    y = minY + grid;
                }
                if (y >= maxY - SchematicGeometry.Epsilon)
                {
                    y = maxY - grid;
                }
                if (y > minY + SchematicGeometry.Epsilon && y < maxY - SchematicGeometry.Epsilon)
                {
                    candidate = new Point(a.X, y);
                }
            }

            if (candidate is null)
            {
                continue;
            }
            double distance = (candidate.Value - position).Length;
            if (distance <= bestWireDistance &&
                ConnectionPointAnalyzer.FindNodeAt(nodes, candidate.Value) is null)
            {
                bestWireDistance = distance;
                bestWirePoint = candidate;
            }
        }

        if (bestWirePoint is not null)
        {
            point = bestWirePoint.Value;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 布线终点若落在导线上：优先吸附到不含节点的导线交叉点，否则取最近的导线内部网格点。
    /// 已存在的节点由节点命中逻辑处理，这里不返回节点位置。
    /// </summary>
    private bool TryFindWireConnectionTarget(Point position, out Point point)
    {
        point = default;
        var nodes = ConnectionPointAnalyzer.Analyze(_document);
        var segments = new List<(Point A, Point B)>();
        foreach (var wire in _document.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                segments.Add((points[i], points[i + 1]));
            }
        }

        Point? bestCrossing = null;
        double bestCrossingDistance = CrossingHitDistanceWorld;
        for (int i = 0; i < segments.Count; i++)
        {
            for (int j = i + 1; j < segments.Count; j++)
            {
                var intersection = SchematicGeometry.SegmentIntersection(
                    segments[i].A, segments[i].B, segments[j].A, segments[j].B);
                if (intersection is null ||
                    !SchematicGeometry.PointOnSegmentInterior(intersection.Value, segments[i].A, segments[i].B) ||
                    !SchematicGeometry.PointOnSegmentInterior(intersection.Value, segments[j].A, segments[j].B) ||
                    ConnectionPointAnalyzer.FindNodeAt(nodes, intersection.Value) is not null)
                {
                    continue;
                }
                double distance = (intersection.Value - position).Length;
                if (distance <= bestCrossingDistance)
                {
                    bestCrossingDistance = distance;
                    bestCrossing = intersection;
                }
            }
        }
        if (bestCrossing is not null)
        {
            point = bestCrossing.Value;
            return true;
        }

        Point? bestWirePoint = null;
        double bestWireDistance = WireHitDistanceWorld;
        double grid = ComponentGeometry.GridSize;
        foreach (var (a, b) in segments)
        {
            if (SchematicGeometry.DistancePointToSegment(position, a, b) > WireHitDistanceWorld)
            {
                continue;
            }

            Point? candidate = null;
            if (SchematicGeometry.IsHorizontal(a, b))
            {
                double minX = Math.Min(a.X, b.X);
                double maxX = Math.Max(a.X, b.X);
                double x = Math.Round(position.X / grid) * grid;
                if (x <= minX + SchematicGeometry.Epsilon)
                {
                    x = minX + grid;
                }
                if (x >= maxX - SchematicGeometry.Epsilon)
                {
                    x = maxX - grid;
                }
                if (x > minX + SchematicGeometry.Epsilon && x < maxX - SchematicGeometry.Epsilon)
                {
                    candidate = new Point(x, a.Y);
                }
            }
            else if (SchematicGeometry.IsVertical(a, b))
            {
                double minY = Math.Min(a.Y, b.Y);
                double maxY = Math.Max(a.Y, b.Y);
                double y = Math.Round(position.Y / grid) * grid;
                if (y <= minY + SchematicGeometry.Epsilon)
                {
                    y = minY + grid;
                }
                if (y >= maxY - SchematicGeometry.Epsilon)
                {
                    y = maxY - grid;
                }
                if (y > minY + SchematicGeometry.Epsilon && y < maxY - SchematicGeometry.Epsilon)
                {
                    candidate = new Point(a.X, y);
                }
            }

            if (candidate is null ||
                ConnectionPointAnalyzer.FindNodeAt(nodes, candidate.Value) is not null)
            {
                continue;
            }
            double distance = (candidate.Value - position).Length;
            if (distance <= bestWireDistance)
            {
                bestWireDistance = distance;
                bestWirePoint = candidate;
            }
        }

        if (bestWirePoint is not null)
        {
            point = bestWirePoint.Value;
            return true;
        }
        return false;
    }

    private bool TryResolveWireConnectionTarget(
        Point lastFixed,
        RoutingContext context,
        Point rawTarget,
        out Point finalTarget,
        out Point? crossingPoint,
        out List<Point>? route)
    {
        finalTarget = rawTarget;
        crossingPoint = null;
        route = null;
        var nodes = ConnectionPointAnalyzer.Analyze(_document);
        var wiresAtTarget = WiresPassingThroughInterior(rawTarget);
        if (wiresAtTarget.Count < 2 ||
            ConnectionPointAnalyzer.FindNodeAt(nodes, rawTarget) is not null)
        {
            route = CircuitRouter.Route(context, lastFixed, rawTarget, allowEndOnCrossing: true);
            return route is not null && route.Count >= 2;
        }

        // 无节点的交叉处已经有 4 条导线臂；90° 正交线无法再从这里进入。
        // 先让交叉处自身连接全部交叉导线，再把新线接到相邻网格点上的导线（形成 3 臂 T 节点）。
        double grid = ComponentGeometry.GridSize;
        var candidates = new[]
        {
            new Point(rawTarget.X + grid, rawTarget.Y),
            new Point(rawTarget.X - grid, rawTarget.Y),
            new Point(rawTarget.X, rawTarget.Y + grid),
            new Point(rawTarget.X, rawTarget.Y - grid),
        }.OrderBy(point => (point - lastFixed).Length).ToList();

        foreach (var candidate in candidates)
        {
            if (WiresPassingThroughInterior(candidate).Count == 0 ||
                ConnectionPointAnalyzer.FindNodeAt(nodes, candidate) is not null)
            {
                continue;
            }
            var candidateRoute = CircuitRouter.Route(context, lastFixed, candidate, allowEndOnCrossing: true);
            if (candidateRoute is null || candidateRoute.Count < 2)
            {
                continue;
            }
            finalTarget = candidate;
            crossingPoint = rawTarget;
            route = candidateRoute;
            return true;
        }
        return false;
    }

    private List<SchematicWire> WiresPassingThroughInterior(Point point)
    {
        var result = new List<SchematicWire>();
        foreach (var wire in _document.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                if (SchematicGeometry.PointOnSegmentInterior(point, points[i], points[i + 1]))
                {
                    result.Add(wire);
                    break;
                }
            }
        }
        return result;
    }

    private void UpdateDragPreview(Point position)
    {
        if (_dragComponentId is null)
        {
            return;
        }
        var component = _document.Components.FirstOrDefault(item => item.Id == _dragComponentId);
        if (component is null)
        {
            return;
        }

        double grid = ComponentGeometry.GridSize;
        double x = Math.Round((_dragOriginX + position.X - _dragStartPoint.X) / grid) * grid;
        double y = Math.Round((_dragOriginY + position.Y - _dragStartPoint.Y) / grid) * grid;

        if (SchematicLayoutEngine.TryPlanComponentChange(
                _document,
                _dragComponentId,
                x,
                y,
                component.Rotation,
                ViewportWorldRect,
                out var plan,
                out _))
        {
            _previewDocument = plan;
            _ghostComponent = null;
        }
        else
        {
            var ghost = component.Clone();
            ghost.X = x;
            ghost.Y = y;
            _ghostComponent = ghost;
        }
        InvalidateVisual();
    }

    private void UpdatePlacementCandidate(Point position)
    {
        if (_placementTemplate is null)
        {
            return;
        }
        Point snapped = SchematicGeometry.Snap(position);
        var candidate = _placementTemplate.Clone();
        candidate.X = snapped.X;
        candidate.Y = snapped.Y;
        candidate.Rotation = _placementRotation;
        _placementCandidate = candidate;

        if (SchematicLayoutEngine.TryPlanNewComponent(
                _document,
                candidate,
                ViewportWorldRect,
                out var plan,
                out _))
        {
            _previewDocument = plan;
            _ghostComponent = null;
            _placementValid = true;
        }
        else
        {
            _previewDocument = null;
            _ghostComponent = candidate;
            _placementValid = false;
        }
        InvalidateVisual();
    }

    private void TryCommitPlacement()
    {
        if (_placementTemplate is null || _placementCandidate is null ||
            !_placementValid || _previewDocument is null)
        {
            return;
        }

        string newId = _placementCandidate.Id;
        RecordUndo();
        _document.CopyFrom(_previewDocument);
        _placementTemplate = null;
        _placementCandidate = null;
        _previewDocument = null;
        _ghostComponent = null;
        _placementValid = false;
        SelectById(newId);
        InvalidateVisual();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TryCommitRotation()
    {
        if (!_rotationPreviewActive || !_rotationValid || _previewDocument is null)
        {
            return;
        }
        string? id = _rotationComponentId;
        if (id is null)
        {
            CancelRotation();
            return;
        }
        var original = _document.Components.FirstOrDefault(component => component.Id == id);
        if (original is null)
        {
            CancelRotation();
            return;
        }
        if (_rotationCandidate == original.Rotation)
        {
            CancelRotation();
            return;
        }

        RecordUndo();
        _document.CopyFrom(_previewDocument);
        _rotationPreviewActive = false;
        _rotationComponentId = null;
        _rotationValid = false;
        _previewDocument = null;
        _ghostComponent = null;
        SelectById(id);
        InvalidateVisual();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CancelAllInteractions()
    {
        if (_dragging)
        {
            CancelDrag();
        }
        if (_placementTemplate is not null)
        {
            CancelPlacement();
        }
        if (_rotationPreviewActive)
        {
            CancelRotation();
        }
        if (_isWiring)
        {
            CancelWiring("已取消本次布线。");
        }
    }

    private void CancelDrag()
    {
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
        _dragging = false;
        _dragComponentId = null;
        _previewDocument = null;
        _ghostComponent = null;
        InvalidateVisual();
    }

    private void CancelPlacement()
    {
        _placementTemplate = null;
        _placementCandidate = null;
        _previewDocument = null;
        _ghostComponent = null;
        _placementValid = false;
        InvalidateVisual();
        HintChanged?.Invoke("已取消放置元件。");
    }

    private void CancelRotation()
    {
        _rotationPreviewActive = false;
        _rotationComponentId = null;
        _rotationValid = false;
        _previewDocument = null;
        _ghostComponent = null;
        InvalidateVisual();
        HintChanged?.Invoke("已取消旋转。");
    }

    private void ResetTransientState()
    {
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
        _panning = false;
        _isWiring = false;
        ClearWiringState();
        _dragging = false;
        _dragComponentId = null;
        _rotationPreviewActive = false;
        _rotationComponentId = null;
        _rotationValid = false;
        _placementTemplate = null;
        _placementCandidate = null;
        _placementValid = false;
        _previewDocument = null;
        _ghostComponent = null;
        _cachedPreviewLabelDocument = null;
        _cachedPreviewLabels = null;
        _probeTool = null;
    }

    private void RecordUndo() => _history?.Record(_document);

    private void ApplySelection(SchematicComponent? component, SchematicWire? wire, bool notify)
    {
        bool changed = !ReferenceEquals(_selectedComponent, component) ||
                       !ReferenceEquals(_selectedWire, wire);
        _selectedComponent = component;
        _selectedWire = wire;
        if (changed && notify)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
        InvalidateVisual();
    }

    private void SelectById(string? componentId, string? wireId = null)
    {
        var component = componentId is null
            ? null
            : _document.Components.FirstOrDefault(item => item.Id == componentId);
        var wire = wireId is null
            ? null
            : _document.Wires.FirstOrDefault(item => item.Id == wireId);
        ApplySelection(component, wire, true);
    }

    private void ClearSelectionIfMissing()
    {
        bool changed = false;
        if (_selectedComponent is not null &&
            !_document.Components.Any(component => component.Id == _selectedComponent.Id))
        {
            _selectedComponent = null;
            changed = true;
        }
        if (_selectedWire is not null &&
            !_document.Wires.Any(wire => wire.Id == _selectedWire.Id))
        {
            _selectedWire = null;
            changed = true;
        }
        if (changed)
        {
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            InvalidateVisual();
        }
    }

    private void ExecuteNodeAction(ConnectionNode node)
    {
        if (node.Action == ConnectionPointAction.None)
        {
            return;
        }
        if (node.Action == ConnectionPointAction.Delete)
        {
            RecordUndo();
            SchematicEditService.TryDeleteConnectionNode(_document, node);
            HintChanged?.Invoke("已删除连接点。");
        }
        else if (node.Action == ConnectionPointAction.Disconnect)
        {
            RecordUndo();
            SchematicEditService.TryDisconnect(_document, node);
            HintChanged?.Invoke("已断开连接点，各分支生成断路端口。");
        }
        else
        {
            return;
        }

        ClearSelectionIfMissing();
        InvalidateVisual();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void DeleteComponentById(string componentId)
    {
        if (!_document.Components.Any(component => component.Id == componentId))
        {
            return;
        }
        RecordUndo();
        SchematicEditService.TryDeleteComponent(_document, componentId);
        ClearSelectionIfMissing();
        InvalidateVisual();
        HintChanged?.Invoke("已删除元件。");
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void DeleteWireById(string wireId)
    {
        if (!_document.Wires.Any(wire => wire.Id == wireId))
        {
            return;
        }
        RecordUndo();
        SchematicEditService.TryDeleteWire(_document, wireId);
        ClearSelectionIfMissing();
        InvalidateVisual();
        HintChanged?.Invoke("已删除导线。");
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private SchematicComponent? HitTestComponent(Point position)
    {
        var labels = GetLabelsFor(_document);
        for (int i = _document.Components.Count - 1; i >= 0; i--)
        {
            var component = _document.Components[i];
            if (ComponentGeometry.HitTest(component, position))
            {
                return component;
            }
            foreach (var rect in ComponentGeometry.GetCollisionRects(component, labels))
            {
                if (SchematicGeometry.PointInRect(rect, position))
                {
                    return component;
                }
            }
        }
        return null;
    }

    private SchematicWire? HitTestWire(Point position)
    {
        for (int i = _document.Wires.Count - 1; i >= 0; i--)
        {
            var wire = _document.Wires[i];
            if (SchematicGeometry.DistancePointToWire(position, wire) <= WireHitDistanceWorld)
            {
                return wire;
            }
        }
        return null;
    }

    private Rect ViewportWorldRect
    {
        get
        {
            Point topLeft = ScreenToWorld(new Point(0, 0));
            Point bottomRight = ScreenToWorld(new Point(Math.Max(1, ActualWidth), Math.Max(1, ActualHeight)));
            return new Rect(topLeft, bottomRight);
        }
    }

    private double NodeHitRadiusWorld => NodeHitRadius / _zoom;

    private double WireHitDistanceWorld => WireHitDistance / _zoom;

    private double CrossingHitDistanceWorld => CrossingHitDistance / _zoom;

    private double ProbeHitRadiusWorld => ProbeHitRadius / _zoom;

    private Point ScreenToWorld(Point screen) => new(
        (screen.X - ActualWidth / 2) / _zoom + _viewCenter.X,
        (screen.Y - ActualHeight / 2) / _zoom + _viewCenter.Y);

    private Point WorldToScreen(Point world) => new(
        (world.X - _viewCenter.X) * _zoom + ActualWidth / 2,
        (world.Y - _viewCenter.Y) * _zoom + ActualHeight / 2);

    private bool IsScreenPointInView(Point screen) =>
        screen.X >= 0 && screen.Y >= 0 && screen.X <= ActualWidth && screen.Y <= ActualHeight;

    private bool TryGetCurrentMouseWorldPosition(out Point world)
    {
        if (PresentationSource.FromVisual(this) is not null)
        {
            Point screen = Mouse.GetPosition(this);
            if (IsScreenPointInView(screen))
            {
                world = ScreenToWorld(screen);
                return true;
            }
            world = default;
            return false;
        }
        if (_hasMousePosition)
        {
            world = _lastMousePosition;
            return true;
        }
        world = default;
        return false;
    }

    private void RefreshActivePreviewAtScreen(Point screenPosition)
    {
        if (!IsScreenPointInView(screenPosition))
        {
            return;
        }
        Point world = ScreenToWorld(screenPosition);
        _lastMousePosition = world;
        _hasMousePosition = true;
        if (_dragging)
        {
            UpdateDragPreview(world);
        }
        else if (_placementTemplate is not null)
        {
            UpdatePlacementCandidate(world);
        }
        else if (_isWiring)
        {
            // 缩放/平移不是鼠标移动：更新采样基准，避免把视图变化误判成运动方向。
            _wiringPointerSample = world;
            _hasWiringPointerSample = true;
            _wiringLastPointerMovement = default;
            ResetWiringVelocityTracking();
            UpdateWirePreview(world, IsControlDown);
        }
    }

    private void RefreshActivePreviewAtCurrentMouse()
    {
        if (PresentationSource.FromVisual(this) is null)
        {
            return;
        }
        Point screen = Mouse.GetPosition(this);
        if (IsScreenPointInView(screen))
        {
            RefreshActivePreviewAtScreen(screen);
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton != MouseButton.Middle || _dragging)
        {
            return;
        }
        _panning = true;
        _panStartScreen = e.GetPosition(this);
        _panStartCenter = _viewCenter;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Middle || !_panning)
        {
            return;
        }
        _panning = false;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        Point screen = e.GetPosition(this);
        Point worldBefore = ScreenToWorld(screen);
        double factor = e.Delta > 0 ? 1.1 : 1 / 1.1;
        double newZoom = Math.Clamp(_zoom * factor, MinZoom, MaxZoom);
        if (Math.Abs(newZoom - _zoom) < 1e-9)
        {
            e.Handled = true;
            return;
        }
        _zoom = newZoom;
        _viewCenter = new Point(
            worldBefore.X - (screen.X - ActualWidth / 2) / _zoom,
            worldBefore.Y - (screen.Y - ActualHeight / 2) / _zoom);
        RefreshActivePreviewAtScreen(screen);
        InvalidateVisual();
        ZoomChanged?.Invoke(_zoom);
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_panning && !_dragging)
        {
            _hasMousePosition = false;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _panning = false;
    }

    private static Brush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(byte r, byte g, byte b, double thickness)
    {
        var pen = new Pen(FrozenBrush(r, g, b), thickness);
        pen.Freeze();
        return pen;
    }

    private static Pen CreateSelectionPen()
    {
        var pen = new Pen(FrozenBrush(0xF5, 0x9E, 0x0B), 1.5)
        {
            DashStyle = DashStyles.Dash,
        };
        pen.Freeze();
        return pen;
    }

    private static Pen CreatePreviewPen()
    {
        var pen = new Pen(FrozenBrush(0x0E, 0x74, 0x90), 2)
        {
            DashStyle = DashStyles.Dash,
        };
        pen.Freeze();
        return pen;
    }

    private sealed class SchematicViewAutomationPeer : FrameworkElementAutomationPeer
    {
        public SchematicViewAutomationPeer(SchematicView owner) : base(owner)
        {
        }

        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

        protected override string GetClassNameCore() => nameof(SchematicView);

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;
    }
}
