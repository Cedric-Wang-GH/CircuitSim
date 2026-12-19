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

/// <summary>原理图画布：自由布线、连接点、碰撞避让与右键编辑。</summary>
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

    private bool _nodeToolActive;
    private ProbeKind? _probeTool;

    // 布线状态
    private bool _isWiring;
    private readonly List<Point> _wirePoints = new();
    private readonly Stack<int> _wireChunkStarts = new();
    private readonly List<Point> _previewPath = new();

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

    public event Action<bool>? NodeToolModeChanged;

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
            bool wasNodeTool = _nodeToolActive;
            _nodeToolActive = false;
            if (wasNodeTool)
            {
                NodeToolModeChanged?.Invoke(false);
            }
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

    public bool NodeToolActive => _nodeToolActive;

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

    public void SetNodeToolMode(bool active)
    {
        if (_nodeToolActive == active)
        {
            return;
        }
        if (active)
        {
            if (_probeTool is not null)
            {
                _probeTool = null;
                ProbeToolChanged?.Invoke(null);
            }
            CancelAllInteractions();
        }
        _nodeToolActive = active;
        InvalidateVisual();
        NodeToolModeChanged?.Invoke(active);
        HintChanged?.Invoke(active
            ? "连接点模式：点击导线或导线交叉处放置连接点，Esc 退出。"
            : "就绪：点击连接点开始布线；右键操作元件/导线/连接点。");
    }

    public void SetProbeToolMode(ProbeKind? kind)
    {
        if (_probeTool == kind)
        {
            return;
        }
        if (kind is not null)
        {
            if (_nodeToolActive)
            {
                _nodeToolActive = false;
                NodeToolModeChanged?.Invoke(false);
            }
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
        if (_nodeToolActive)
        {
            SetNodeToolMode(false);
        }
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

        if (_isWiring || _dragging || _nodeToolActive || _probeTool is not null || _selectedComponent is null)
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
            FinishWiringOnEscape();
            return;
        }
        if (_nodeToolActive)
        {
            SetNodeToolMode(false);
            return;
        }
        if (_probeTool is not null)
        {
            SetProbeToolMode(null);
            return;
        }
        ApplySelection(null, null, true);
    }

    public bool TryHandleUndo()
    {
        if (_dragging)
        {
            CancelDrag();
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
            if (_wireChunkStarts.Count > 0)
            {
                int start = _wireChunkStarts.Pop();
                if (start < _wirePoints.Count)
                {
                    _wirePoints.RemoveRange(start, _wirePoints.Count - start);
                }
                _previewPath.Clear();
                InvalidateVisual();
                HintChanged?.Invoke("已撤销上一个固定拐点。");
                return true;
            }
            ExitWiring();
            return true;
        }
        return false;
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
        var nodes = ConnectionPointAnalyzer.Analyze(document);
        bool empty = document.Components.Count == 0 &&
                     !_isWiring &&
                     _placementTemplate is null &&
                     _ghostComponent is null;

        if (!empty)
        {
            foreach (var wire in document.Wires)
            {
                var points = SchematicGeometry.Normalize(SchematicGeometry.GetPoints(wire));
                if (points.Count < 2)
                {
                    continue;
                }
                Pen pen = _selectedWire is not null && wire.Id == _selectedWire.Id ? SelectedWirePen : WirePen;
                dc.DrawGeometry(null, pen, BuildPolyline(points));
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

            // 自动连接点圆点（手动连接点、端口、3 分支及以上的拐角）。
            foreach (var node in nodes)
            {
                if (!node.IsPin && node.ShowsDot)
                {
                    dc.DrawEllipse(NodeFill, NodePen, node.Position, NodeDrawRadius, NodeDrawRadius);
                }
            }

            foreach (var probe in document.Probes)
            {
                DrawProbe(dc, probe);
            }

            if (_isWiring)
            {
                if (_wirePoints.Count >= 2)
                {
                    dc.DrawGeometry(null, WirePen, BuildPolyline(_wirePoints));
                }
                if (_previewPath.Count >= 2)
                {
                    dc.DrawGeometry(null, PreviewPen, BuildPolyline(_previewPath));
                }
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
                "菜单栏选择元件；点击连接点布线；滚轮缩放、中键平移；右键退出当前操作。",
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
            !_isWiring && !_dragging && !_nodeToolActive &&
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
        if (_nodeToolActive)
        {
            HandleNodeToolClick(position);
            e.Handled = true;
            return;
        }

        var nodes = ConnectionPointAnalyzer.Analyze(_document);
        var node = ConnectionPointAnalyzer.FindNodeAt(nodes, position, NodeHitRadiusWorld);
        if (node is not null)
        {
            if (node.ArmCount >= MaxNodeArms)
            {
                HintChanged?.Invoke("该节点已有 4 个分支，不能再接入导线；请在导线旁侧点击连接。");
                e.Handled = true;
                return;
            }
            StartWiring(node.Position);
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
            UpdateWirePreview(position);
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
            var nodes = ConnectionPointAnalyzer.Analyze(_document);
            var node = ConnectionPointAnalyzer.FindNodeAt(nodes, position, NodeHitRadiusWorld);
            if (node is not null)
            {
                var item = new MenuItem { Header = node.ActionText, IsEnabled = node.ActionEnabled };
                item.Click += (_, _) => ExecuteNodeAction(node);
                menu = new ContextMenu();
                menu.Items.Add(item);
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
            FinishWiringOnEscape();
            HintChanged?.Invoke("已退出布线。");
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

    private void StartWiring(Point start)
    {
        _isWiring = true;
        _wirePoints.Clear();
        _wirePoints.Add(start);
        _wireChunkStarts.Clear();
        _previewPath.Clear();
        _nodeToolActive = false;
        InvalidateVisual();
        HintChanged?.Invoke("布线中：左键点击空白固定拐点，点击连接点或导线结束；右键退出并保留固定段。");
    }

    private void HandleWiringClick(Point position)
    {
        var nodes = ConnectionPointAnalyzer.Analyze(_document);
        var node = ConnectionPointAnalyzer.FindNodeAt(nodes, position, NodeHitRadiusWorld);
        var context = SchematicLayoutEngine.BuildRoutingContext(_document, ViewportWorldRect, null, GetLabelsFor(_document));
        Point lastFixed = _wirePoints[^1];

        if (node is not null)
        {
            if (node.ArmCount >= MaxNodeArms)
            {
                HintChanged?.Invoke("该节点已有 4 个分支，不能再接入导线；请在导线旁侧点击连接。");
                return;
            }
            if (SchematicGeometry.SamePoint(node.Position, lastFixed))
            {
                return;
            }
            var route = CircuitRouter.Route(context, lastFixed, node.Position);
            if (route is null || route.Count == 0)
            {
                HintChanged?.Invoke("无法绕行到该连接点。");
                return;
            }
            if (route.Count > 1)
            {
                _wirePoints.AddRange(route.Skip(1));
            }
            CommitWiring();
            return;
        }

        // 点击元件内部无效；点击导线中段（无连接点）则自动接入并生成节点。
        if (HitTestComponent(position) is not null)
        {
            return;
        }
        if (TryFindWireConnectionTarget(position, out Point wireTarget))
        {
            if (SchematicGeometry.SamePoint(wireTarget, lastFixed))
            {
                return;
            }
            if (!TryResolveWireConnectionTarget(
                    lastFixed,
                    context,
                    wireTarget,
                    out Point finalTarget,
                    out Point? crossingPoint,
                    out List<Point>? wireRoute) ||
                wireRoute is null)
            {
                HintChanged?.Invoke("当前位置无法接入该导线。");
                return;
            }
            _wirePoints.AddRange(wireRoute.Skip(1));
            CommitWiring(finalTarget, crossingPoint);
            if (crossingPoint is not null)
            {
                HintChanged?.Invoke("交叉点已有 4 个分支：交叉处全部导线已连通，新导线接入相邻网格点。");
            }
            return;
        }

        Point snapped = SchematicGeometry.Snap(position);
        if (!CircuitRouter.IsFreeTargetPoint(context, snapped))
        {
            return;
        }
        if (SchematicGeometry.SamePoint(snapped, lastFixed))
        {
            return;
        }

        var path = CircuitRouter.Route(context, lastFixed, snapped);
        if (path is null || path.Count < 2)
        {
            HintChanged?.Invoke("当前位置无法布出合法路径。");
            return;
        }

        int chunkStart = _wirePoints.Count;
        _wirePoints.AddRange(path.Skip(1));
        _wireChunkStarts.Push(chunkStart);
        _previewPath.Clear();
        InvalidateVisual();
    }

    private void UpdateWirePreview(Point position)
    {
        if (!_isWiring)
        {
            return;
        }
        Point lastFixed = _wirePoints[^1];
        var nodes = ConnectionPointAnalyzer.Analyze(_document);
        var node = ConnectionPointAnalyzer.FindNodeAt(nodes, position, NodeHitRadiusWorld);
        var context = SchematicLayoutEngine.BuildRoutingContext(_document, ViewportWorldRect, null, GetLabelsFor(_document));

        Point target;
        bool targetIsWire = false;
        List<Point>? resolvedRoute = null;
        if (node is not null)
        {
            if (node.ArmCount >= MaxNodeArms)
            {
                _previewPath.Clear();
                InvalidateVisual();
                HintChanged?.Invoke("该节点已有 4 个分支，不能再接入导线；请在导线旁侧点击连接。");
                return;
            }
            target = node.Position;
        }
        else if (TryFindWireConnectionTarget(position, out Point wireTarget))
        {
            targetIsWire = true;
            if (!TryResolveWireConnectionTarget(
                    lastFixed,
                    context,
                    wireTarget,
                    out target,
                    out _,
                    out resolvedRoute) ||
                resolvedRoute is null)
            {
                _previewPath.Clear();
                InvalidateVisual();
                return;
            }
        }
        else if (!CircuitRouter.TryClampToFreeTarget(context, position, out target))
        {
            _previewPath.Clear();
            InvalidateVisual();
            return;
        }

        if (SchematicGeometry.SamePoint(target, lastFixed))
        {
            _previewPath.Clear();
            InvalidateVisual();
            return;
        }

        var route = resolvedRoute ?? CircuitRouter.Route(context, lastFixed, target, allowEndOnCrossing: targetIsWire);
        _previewPath.Clear();
        if (route is not null && route.Count >= 2)
        {
            _previewPath.AddRange(route);
        }
        InvalidateVisual();
    }

    private void CommitWiring(Point? autoJunctionPoint = null, Point? crossingJunctionPoint = null)
    {
        var points = SchematicGeometry.Normalize(_wirePoints);
        if (points.Count < 2)
        {
            ExitWiring();
            return;
        }

        RecordUndo();
        if (autoJunctionPoint is not null)
        {
            InsertJunctionVertices(autoJunctionPoint.Value);
        }
        if (crossingJunctionPoint is not null)
        {
            InsertJunctionVertices(crossingJunctionPoint.Value);
        }
        _document.Wires.Add(new SchematicWire
        {
            Points = points.Select(point => new WirePoint(point.X, point.Y)).ToList(),
        });
        ExitWiring();
        InvalidateVisual();
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void InsertJunctionVertices(Point target)
    {
        foreach (var wire in _document.Wires)
        {
            var points = SchematicGeometry.GetPoints(wire);
            for (int i = 0; i + 1 < points.Count; i++)
            {
                if (!SchematicGeometry.PointOnSegmentInterior(target, points[i], points[i + 1]))
                {
                    continue;
                }
                points.Insert(i + 1, target);
                SchematicGeometry.SetPoints(wire, points);
                break;
            }
        }
    }

    private void FinishWiringOnEscape()
    {
        if (_wireChunkStarts.Count > 0 && _wirePoints.Count >= 2)
        {
            CommitWiring();
        }
        else
        {
            ExitWiring();
        }
    }

    private void ExitWiring()
    {
        _isWiring = false;
        _wirePoints.Clear();
        _wireChunkStarts.Clear();
        _previewPath.Clear();
        InvalidateVisual();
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
            FinishWiringOnEscape();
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
        _wirePoints.Clear();
        _wireChunkStarts.Clear();
        _previewPath.Clear();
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
            UpdateWirePreview(world);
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
