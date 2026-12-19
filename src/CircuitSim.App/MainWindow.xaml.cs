using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using CircuitSim.App.Controls;
using CircuitSim.App.Models;
using CircuitSim.App.Services;
using CircuitSim.Core;
using Microsoft.Win32;

namespace CircuitSim.App;

public partial class MainWindow : Window
{
    private static readonly Dictionary<ComponentVisualType, string> TypeNames = new()
    {
        [ComponentVisualType.Resistor] = "电阻",
        [ComponentVisualType.Capacitor] = "电容",
        [ComponentVisualType.Inductor] = "电感",
        [ComponentVisualType.VoltageSource] = "电压源",
        [ComponentVisualType.CurrentSource] = "电流源",
        [ComponentVisualType.Switch] = "开关",
        [ComponentVisualType.Ground] = "接地",
        [ComponentVisualType.Diode] = "二极管",
        [ComponentVisualType.Led] = "LED",
        [ComponentVisualType.Npn] = "NPN 三极管",
        [ComponentVisualType.Pnp] = "PNP 三极管",
        [ComponentVisualType.Nmos] = "NMOS",
        [ComponentVisualType.Pmos] = "PMOS",
        [ComponentVisualType.Ne555] = "NE555 定时器",
    };

    private SchematicDocument _document = new();
    private string? _currentPath;
    private bool _isDirty;
    private bool _updatingProperties;
    private bool _isRunning;
    private CancellationTokenSource? _cancellation;
    private SimulationResult? _lastResult;
    private readonly DocumentHistory _history = new();
    private bool _updatingNodeTool;
    private readonly HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ProbeWindow> _probeWindows = new(StringComparer.Ordinal);
    private SchematicNetlist? _lastSchematicNetlist;
    private bool _updatingProbeTools;
    private bool _searchShowAll;
    private List<ComponentSearchItem> _componentSearchItems = new();

    public MainWindow() : this(null)
    {
    }

    public MainWindow(string? fileToOpen)
    {
        InitializeComponent();

        _favorites = ComponentFavorites.Load();
        BuildComponentMenus();
        BuildFavoritesMenu();
        Schematic.History = _history;
        Schematic.Document = _document;
        Schematic.SelectionChanged += (_, _) => UpdatePropertyPanel();
        Schematic.DocumentChanged += (_, _) =>
        {
            OnDocumentChanged();
            UpdatePropertyPanel();
        };
        Schematic.HintChanged += message => StatusText.Text = message;
        Schematic.NodeToolModeChanged += OnNodeToolModeChanged;
        Schematic.ProbeToolChanged += OnProbeToolModeChanged;
        Schematic.ProbeActivated += OnProbeActivated;
        Schematic.ZoomChanged += OnZoomChanged;

        AnalysisCombo.SelectedIndex = 0;
        MethodCombo.SelectedIndex = 0;
        TransientPanel.Visibility = Visibility.Collapsed;

        UpdateTitle();
        UpdatePropertyPanel();
        UpdateNodeLabels();
        StatusText.Text = "就绪：滚轮缩放、中键平移；右键退出放置/布线/旋转/拖动；探针双击打开测量窗口。";
        UpdateZoomText();

        if (!string.IsNullOrWhiteSpace(fileToOpen))
        {
            string path = fileToOpen;
            Loaded += (_, _) => LoadDocumentFromPath(path);
        }
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_isRunning)
        {
            e.Cancel = true;
            StatusText.Text = "仿真正在运行，请先停止或等待完成后再关闭窗口。";
            return;
        }
        if (!ConfirmDiscardChanges())
        {
            e.Cancel = true;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.S)
            {
                SaveDocument(saveAs: false);
                e.Handled = true;
                return;
            }
            if (e.Key == Key.O)
            {
                OpenDocument();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.N)
            {
                NewDocument();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Z && Keyboard.FocusedElement is not TextBoxBase)
            {
                Undo();
                e.Handled = true;
                return;
            }
        }

        if (_isRunning || Keyboard.FocusedElement is TextBoxBase)
        {
            return;
        }

        if (e.Key == Key.Home)
        {
            Schematic.CenterView();
            e.Handled = true;
        }
        else if (e.Key == Key.R)
        {
            Schematic.RotateOrPreview();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Schematic.HandleEscape();
        }
    }

    private void AddResistor_Click(object sender, RoutedEventArgs e) => AddComponent(ComponentVisualType.Resistor);

    private void AddCapacitor_Click(object sender, RoutedEventArgs e) => AddComponent(ComponentVisualType.Capacitor);

    private void AddInductor_Click(object sender, RoutedEventArgs e) => AddComponent(ComponentVisualType.Inductor);

    private void AddVoltageSource_Click(object sender, RoutedEventArgs e) => AddComponent(ComponentVisualType.VoltageSource);

    private void AddCurrentSource_Click(object sender, RoutedEventArgs e) => AddComponent(ComponentVisualType.CurrentSource);

    private void AddSwitch_Click(object sender, RoutedEventArgs e) => AddComponent(ComponentVisualType.Switch);

    private void AddGround_Click(object sender, RoutedEventArgs e) => AddComponent(ComponentVisualType.Ground);

    private void RotateButton_Click(object sender, RoutedEventArgs e) => Schematic.RotateOrPreview();

    private void RecenterButton_Click(object sender, RoutedEventArgs e) => Schematic.CenterView();

    private void NodeToolButton_Checked(object sender, RoutedEventArgs e)
    {
        if (_updatingNodeTool)
        {
            return;
        }
        if (_isRunning)
        {
            _updatingNodeTool = true;
            NodeToolButton.IsChecked = false;
            _updatingNodeTool = false;
            return;
        }
        Schematic.SetNodeToolMode(true);
    }

    private void NodeToolButton_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_updatingNodeTool)
        {
            return;
        }
        Schematic.SetNodeToolMode(false);
    }

    private void OnNodeToolModeChanged(bool active)
    {
        _updatingNodeTool = true;
        NodeToolButton.IsChecked = active;
        _updatingNodeTool = false;
    }

    private void VoltageProbeButton_Checked(object sender, RoutedEventArgs e)
    {
        if (_updatingProbeTools)
        {
            return;
        }
        if (_isRunning)
        {
            _updatingProbeTools = true;
            VoltageProbeButton.IsChecked = false;
            _updatingProbeTools = false;
            return;
        }
        Schematic.SetProbeToolMode(ProbeKind.Voltage);
    }

    private void VoltageProbeButton_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_updatingProbeTools)
        {
            return;
        }
        if (Schematic.ProbeTool == ProbeKind.Voltage)
        {
            Schematic.SetProbeToolMode(null);
        }
    }

    private void CurrentProbeButton_Checked(object sender, RoutedEventArgs e)
    {
        if (_updatingProbeTools)
        {
            return;
        }
        if (_isRunning)
        {
            _updatingProbeTools = true;
            CurrentProbeButton.IsChecked = false;
            _updatingProbeTools = false;
            return;
        }
        Schematic.SetProbeToolMode(ProbeKind.Current);
    }

    private void CurrentProbeButton_Unchecked(object sender, RoutedEventArgs e)
    {
        if (_updatingProbeTools)
        {
            return;
        }
        if (Schematic.ProbeTool == ProbeKind.Current)
        {
            Schematic.SetProbeToolMode(null);
        }
    }

    private void OnProbeToolModeChanged(ProbeKind? kind)
    {
        _updatingProbeTools = true;
        VoltageProbeButton.IsChecked = kind == ProbeKind.Voltage;
        CurrentProbeButton.IsChecked = kind == ProbeKind.Current;
        _updatingProbeTools = false;
    }

    private void BuildComponentMenus()
    {
        var menus = new Dictionary<string, MenuItem>
        {
            ["电阻"] = ResistorMenu,
            ["电容"] = CapacitorMenu,
            ["电感"] = InductorMenu,
            ["二极管"] = DiodeMenu,
            ["晶体管"] = TransistorMenu,
            ["电源"] = PowerMenu,
            ["开关"] = SwitchMenu,
            ["IC"] = IcMenu,
        };
        foreach (var (category, menu) in menus)
        {
            menu.Items.Clear();
            var definitions = ComponentLibrary.All.Where(definition => definition.Category == category).ToList();
            if (definitions.Count == 0)
            {
                menu.Items.Add(new MenuItem { Header = "（暂无）", IsEnabled = false });
                continue;
            }
            foreach (var definition in definitions)
            {
                var item = new MenuItem
                {
                    Header = definition.DisplayName,
                    ToolTip = definition.Description,
                };
                item.Click += (_, _) => AddComponent(definition);
                menu.Items.Add(item);
            }
        }
    }

    private void BuildFavoritesMenu()
    {
        FavoritesMenu.Items.Clear();
        var definitions = ComponentLibrary.All
            .Where(definition => _favorites.Contains(definition.Key))
            .ToList();
        if (definitions.Count == 0)
        {
            FavoritesMenu.Items.Add(new MenuItem
            {
                Header = "（空）在搜索结果中点击 ☆ 添加",
                IsEnabled = false,
            });
            return;
        }

        foreach (var definition in definitions)
        {
            var item = new MenuItem
            {
                Header = definition.DisplayName,
                ToolTip = definition.Description,
            };
            item.Click += (_, _) => AddComponent(definition);
            FavoritesMenu.Items.Add(item);
        }
    }

    private void ComponentSearchBox_GotFocus(object sender, RoutedEventArgs e)
    {
        _searchShowAll = true;
        RefreshSearchResults();
    }

    private void ComponentSearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchShowAll = false;
        RefreshSearchResults();
    }

    private void ComponentSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && _componentSearchItems.Count > 0)
        {
            SelectSearchResult(_componentSearchItems[0]);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            ComponentSearchPopup.IsOpen = false;
            e.Handled = true;
        }
    }

    private void RefreshSearchResults()
    {
        string query = ComponentSearchBox.Text.Trim();
        if (query.Length == 0 && !_searchShowAll)
        {
            _componentSearchItems = new List<ComponentSearchItem>();
            ComponentSearchList.ItemsSource = null;
            ComponentSearchPopup.IsOpen = false;
            return;
        }

        bool wasOpen = ComponentSearchPopup.IsOpen;
        var definitions = ComponentLibrary.Search(
            query.Length == 0 ? null : query,
            category: null,
            favorites: _favorites).ToList();
        _componentSearchItems = definitions.Select(definition => new ComponentSearchItem(
            definition,
            $"{definition.DisplayName}    [{definition.Category}]",
            _favorites.Contains(definition.Key) ? "★" : "☆")).ToList();
        ComponentSearchList.ItemsSource = _componentSearchItems;
        ComponentSearchPopup.IsOpen = _componentSearchItems.Count > 0 &&
                                      (wasOpen || ComponentSearchBox.IsKeyboardFocusWithin);
    }

    private void SearchPlaceButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ComponentSearchItem item)
        {
            SelectSearchResult(item);
        }
    }

    private void SelectSearchResult(ComponentSearchItem item)
    {
        ComponentSearchPopup.IsOpen = false;
        ComponentSearchBox.Text = string.Empty;
        AddComponent(item.Definition);
    }

    private void SearchFavoriteButton_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ComponentSearchItem item)
        {
            return;
        }
        if (!_favorites.Remove(item.Definition.Key))
        {
            _favorites.Add(item.Definition.Key);
        }
        ComponentFavorites.Save(_favorites);
        BuildFavoritesMenu();
        RefreshSearchResults();
    }

    private void ZoomInButton_Click(object sender, RoutedEventArgs e) => Schematic.SetZoom(Schematic.Zoom * 1.25);

    private void ZoomOutButton_Click(object sender, RoutedEventArgs e) => Schematic.SetZoom(Schematic.Zoom / 1.25);

    private void ZoomResetButton_Click(object sender, RoutedEventArgs e) => Schematic.SetZoom(1.0);

    private void OnZoomChanged(double zoom) => UpdateZoomText();

    private void UpdateZoomText()
    {
        if (ZoomText is not null)
        {
            ZoomText.Text = $"缩放 {Schematic.Zoom * 100:0}%";
        }
    }

    private void GeneralAnalysisMenuItem_Click(object sender, RoutedEventArgs e)
    {
        AnalysisCombo.SelectedIndex = 0;
    }

    private void TransientAnalysisMenuItem_Click(object sender, RoutedEventArgs e)
    {
        AnalysisCombo.SelectedIndex = 1;
    }

    private void RunMenuItem_Click(object sender, RoutedEventArgs e)
    {
        RunButton_Click(sender, e);
    }

    private void StopMenuItem_Click(object sender, RoutedEventArgs e)
    {
        StopButton_Click(sender, e);
    }

    private void UndoMenuItem_Click(object sender, RoutedEventArgs e)
    {
        Undo();
    }

    private void NewButton_Click(object sender, RoutedEventArgs e) => NewDocument();

    private void OpenButton_Click(object sender, RoutedEventArgs e) => OpenDocument();

    private void SaveButton_Click(object sender, RoutedEventArgs e) => SaveDocument(saveAs: false);

    private void AddComponent(ComponentVisualType type)
    {
        var definition = ComponentLibrary.FindModel(type, null);
        if (definition is not null)
        {
            AddComponent(definition);
        }
    }

    private void AddComponent(ComponentDefinition definition)
    {
        if (_isRunning)
        {
            StatusText.Text = "仿真正在运行，请稍候。";
            return;
        }

        string name = NextName(definition.NamePrefix);
        var component = ComponentLibrary.CreateComponent(definition, name);
        Schematic.BeginComponentPlacement(component);
        StatusText.Text = $"放置 {name}：移动鼠标，左键确认，R 旋转，Esc 或右键取消。";
    }

    private string NextName(string prefix)
    {
        var used = new HashSet<string>(
            _document.Components.Select(component => component.Name),
            StringComparer.OrdinalIgnoreCase);
        int index = 1;
        while (used.Contains(prefix + index))
        {
            index++;
        }
        return prefix + index;
    }

    private void OnDocumentChanged()
    {
        _isDirty = true;
        UpdateTitle();
        ClearResults();
        UpdateNodeLabels();
        StatusText.Text = $"电路已修改：{_document.Components.Count} 个元件，{_document.Wires.Count} 根导线。";
    }

    private void UpdateNodeLabels()
    {
        try
        {
            var schematicNetlist = NetlistBuilder.BuildWithNodeMap(_document);
            Schematic.SetPinNodeLabels(schematicNetlist.PinNodes);
        }
        catch
        {
            Schematic.SetPinNodeLabels(null);
        }
    }

    private void UpdateTitle()
    {
        string fileName = _currentPath is null ? "未命名" : System.IO.Path.GetFileName(_currentPath);
        Title = $"CircuitSim - {fileName}{(_isDirty ? " *" : string.Empty)}";
    }

    private void ClearResults()
    {
        _lastResult = null;
        _lastSchematicNetlist = null;
        CloseProbeWindows();
    }

    private void CloseProbeWindows()
    {
        if (_probeWindows.Count == 0)
        {
            return;
        }
        var windows = _probeWindows.Values.ToList();
        _probeWindows.Clear();
        foreach (var window in windows)
        {
            try
            {
                window.Close();
            }
            catch
            {
                // 窗口可能已被用户关闭。
            }
        }
    }

    private void OnProbeActivated(SchematicProbe probe)
    {
        if (_isRunning)
        {
            StatusText.Text = "仿真正在运行，请稍候。";
            return;
        }
        if (_probeWindows.TryGetValue(probe.Id, out var existing))
        {
            existing.Activate();
            return;
        }

        string title = probe.Kind == ProbeKind.Voltage ? "电压探针" : "电流探针";
        ProbeWindow window;
        if (_lastResult is null || _lastSchematicNetlist is null)
        {
            window = ProbeWindow.CreateValueWindow(
                title,
                "尚未运行仿真。请先运行一般仿真或瞬态仿真，再双击探针查看测量结果。",
                "—");
        }
        else if (_lastResult.Transient is not null)
        {
            var transient = _lastResult.Transient;
            if (TryGetProbeSeries(probe, transient, out string description, out string seriesName, out double[] values))
            {
                window = ProbeWindow.CreateChartWindow(
                    title,
                    description,
                    transient.TimePoints,
                    values,
                    seriesName);
            }
            else
            {
                window = ProbeWindow.CreateValueWindow(title, "当前探针无法对应到仿真节点。", "—");
            }
        }
        else if (_lastResult.OperatingPoint is not null &&
                 TryGetProbeValue(probe, _lastResult.OperatingPoint, out string description, out double value, out string unit))
        {
            window = ProbeWindow.CreateValueWindow(
                title,
                description,
                EngineeringUnits.Format(value, unit));
        }
        else
        {
            window = ProbeWindow.CreateValueWindow(title, "当前探针无法对应到仿真节点。", "—");
        }

        window.Closed += (_, _) => _probeWindows.Remove(probe.Id);
        _probeWindows[probe.Id] = window;
        int offset = ((_probeWindows.Count - 1) % 6) * 26;
        window.Left = Left + 120 + offset;
        window.Top = Top + 100 + offset;
        window.Show();
    }

    private bool TryGetProbeValue(
        SchematicProbe probe,
        OperatingPoint operatingPoint,
        out string description,
        out double value,
        out string unit)
    {
        description = string.Empty;
        value = 0;
        unit = probe.Kind == ProbeKind.Voltage ? "V" : "A";
        if (_lastSchematicNetlist is null)
        {
            return false;
        }
        if (probe.Kind == ProbeKind.Voltage)
        {
            if (!_lastSchematicNetlist.ProbeNodes.TryGetValue(probe.Id, out string? node) ||
                !operatingPoint.NodeVoltages.TryGetValue(node, out value))
            {
                return false;
            }
            description = $"节点 {node} 对地电压（大地为参考点）";
            return true;
        }

        if (!_lastSchematicNetlist.ProbeCurrentElements.TryGetValue(probe.Id, out string? elementName) ||
            !operatingPoint.ElementCurrents.TryGetValue(elementName, out value))
        {
            return false;
        }
        description = $"沿导线参考方向的电流（{DirectionArrow(probe)}）";
        return true;
    }

    private bool TryGetProbeSeries(
        SchematicProbe probe,
        TransientSolution transient,
        out string description,
        out string seriesName,
        out double[] values)
    {
        description = string.Empty;
        seriesName = string.Empty;
        values = Array.Empty<double>();
        if (_lastSchematicNetlist is null)
        {
            return false;
        }
        if (probe.Kind == ProbeKind.Voltage)
        {
            if (!_lastSchematicNetlist.ProbeNodes.TryGetValue(probe.Id, out string? node) ||
                !transient.NodeVoltages.TryGetValue(node, out double[]? series))
            {
                return false;
            }
            description = $"节点 {node} 对地电压随时间变化（大地为参考点）";
            seriesName = $"V({node})";
            values = series;
            return true;
        }

        if (!_lastSchematicNetlist.ProbeCurrentElements.TryGetValue(probe.Id, out string? elementName) ||
            !transient.ElementCurrents.TryGetValue(elementName, out double[]? currentSeries))
        {
            return false;
        }
        description = $"沿导线参考方向的电流随时间变化（{DirectionArrow(probe)}）";
        seriesName = "I(probe)";
        values = currentSeries;
        return true;
    }

    private static string DirectionArrow(SchematicProbe probe)
    {
        if (Math.Abs(probe.DirectionX) >= Math.Abs(probe.DirectionY))
        {
            return probe.DirectionX >= 0 ? "→" : "←";
        }
        return probe.DirectionY >= 0 ? "↓" : "↑";
    }

    private void UpdatePropertyPanel()
    {
        _updatingProperties = true;
        try
        {
            var component = Schematic.SelectedComponent;
            if (component is null)
            {
                PropertyFields.Visibility = Visibility.Collapsed;
                NoSelectionText.Visibility = Visibility.Visible;
                NoSelectionText.Text = Schematic.SelectedWire is not null
                    ? "已选中导线；右键导线可删除。"
                    : "未选中对象。左键点击元件可编辑属性；右键对象可删除/断开。";
                return;
            }

            NoSelectionText.Visibility = Visibility.Collapsed;
            PropertyFields.Visibility = Visibility.Visible;
            string typeName = TypeNames.TryGetValue(component.Type, out string? knownName)
                ? knownName
                : component.Type.ToString();
            TypeText.Text = string.IsNullOrWhiteSpace(component.Model)
                ? typeName
                : $"{typeName} · {component.Model}";
            NameBox.Text = component.Name;

            bool hasValue = component.Type is
                ComponentVisualType.Resistor or ComponentVisualType.Capacitor or ComponentVisualType.Inductor or
                ComponentVisualType.VoltageSource or ComponentVisualType.CurrentSource;
            ValuePanel.Visibility = hasValue ? Visibility.Visible : Visibility.Collapsed;
            ValueLabel.Text = component.Type switch
            {
                ComponentVisualType.Resistor => "阻值 (Ω)",
                ComponentVisualType.Capacitor => "电容 (F)",
                ComponentVisualType.Inductor => "电感 (H)",
                ComponentVisualType.VoltageSource => "电压值 (V，引脚1为正)",
                ComponentVisualType.CurrentSource => "电流值 (A，从引脚1流向引脚2)",
                _ => "数值",
            };
            ValueBox.Text = component.Value.ToString("G6", CultureInfo.InvariantCulture);

            bool hasInitial = component.Type is ComponentVisualType.Capacitor or ComponentVisualType.Inductor;
            InitialValuePanel.Visibility = hasInitial ? Visibility.Visible : Visibility.Collapsed;
            InitialValueLabel.Text = component.Type == ComponentVisualType.Capacitor
                ? "初始电压 (V)"
                : "初始电流 (A)";
            InitialValueBox.Text = component.InitialValue.ToString("G6", CultureInfo.InvariantCulture);

            ClosedCheck.Visibility = component.Type == ComponentVisualType.Switch
                ? Visibility.Visible
                : Visibility.Collapsed;
            ClosedCheck.IsChecked = component.IsClosed;

            RotationText.Text =
                $"引脚：{ComponentGeometry.PinCount(component.Type)} 个；旋转：{component.Rotation}°（按 R 或“旋转”按钮）。";
        }
        finally
        {
            _updatingProperties = false;
        }
    }

    private void NameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_updatingProperties)
        {
            ApplyName();
        }
    }

    private void ValueBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_updatingProperties)
        {
            ApplyValue();
        }
    }

    private void InitialValueBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!_updatingProperties)
        {
            ApplyInitialValue();
        }
    }

    private void PropertyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || _updatingProperties)
        {
            return;
        }
        if (ReferenceEquals(sender, NameBox))
        {
            ApplyName();
        }
        else if (ReferenceEquals(sender, ValueBox))
        {
            ApplyValue();
        }
        else if (ReferenceEquals(sender, InitialValueBox))
        {
            ApplyInitialValue();
        }
        e.Handled = true;
    }

    private void ClosedCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_updatingProperties)
        {
            return;
        }
        var component = Schematic.SelectedComponent;
        if (component is null || component.Type != ComponentVisualType.Switch)
        {
            return;
        }
        bool closed = ClosedCheck.IsChecked == true;
        if (closed == component.IsClosed)
        {
            return;
        }
        _history.Record(_document);
        component.IsClosed = closed;
        Schematic.NotifyDocumentEdited();
    }

    private void ApplyName()
    {
        var component = Schematic.SelectedComponent;
        if (component is null)
        {
            return;
        }
        string name = NameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            ShowError("元件名称不能为空。");
            UpdatePropertyPanel();
            return;
        }
        if (_document.Components.Any(other =>
                !ReferenceEquals(other, component) &&
                string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            ShowError($"元件名称 {name} 已被使用。");
            UpdatePropertyPanel();
            return;
        }
        if (name == component.Name)
        {
            return;
        }
        _history.Record(_document);
        component.Name = name;
        Schematic.NotifyDocumentEdited();
        UpdatePropertyPanel();
    }

    private void ApplyValue()
    {
        var component = Schematic.SelectedComponent;
        if (component is null)
        {
            return;
        }
        if (!EngineeringUnits.TryParse(ValueBox.Text, out double value))
        {
            ShowError($"无法解析数值：{ValueBox.Text}。示例：4.7k、10u、1meg。");
            UpdatePropertyPanel();
            return;
        }
        if (component.Type == ComponentVisualType.Resistor && value <= 0)
        {
            ShowError("电阻值必须大于 0。");
            UpdatePropertyPanel();
            return;
        }
        if ((component.Type is ComponentVisualType.Capacitor or ComponentVisualType.Inductor) && value <= 0)
        {
            ShowError("电容值和电感值必须大于 0。");
            UpdatePropertyPanel();
            return;
        }
        if (value == component.Value)
        {
            return;
        }
        _history.Record(_document);
        component.Value = value;
        Schematic.NotifyDocumentEdited();
        UpdatePropertyPanel();
    }

    private void ApplyInitialValue()
    {
        var component = Schematic.SelectedComponent;
        if (component is null)
        {
            return;
        }
        if (component.Type is not (ComponentVisualType.Capacitor or ComponentVisualType.Inductor))
        {
            return;
        }
        if (!EngineeringUnits.TryParse(InitialValueBox.Text, out double value))
        {
            ShowError($"无法解析初始值：{InitialValueBox.Text}。");
            UpdatePropertyPanel();
            return;
        }
        if (value == component.InitialValue)
        {
            return;
        }
        _history.Record(_document);
        component.InitialValue = value;
        Schematic.NotifyDocumentEdited();
        UpdatePropertyPanel();
    }

    private void AnalysisCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || TransientPanel is null)
        {
            return;
        }
        TransientPanel.Visibility = AnalysisCombo.SelectedIndex == 1
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void RunButton_Click(object sender, RoutedEventArgs e)
    {
        if (_isRunning)
        {
            return;
        }
        Schematic.HandleEscape();

        if (AnalysisCombo.SelectedIndex == 1 && _document.Probes.Count == 0)
        {
            ShowError("瞬态仿真必须先在画布上放置至少一个电压探针或电流探针。");
            return;
        }

        SchematicNetlist schematicNetlist;
        try
        {
            schematicNetlist = NetlistBuilder.BuildWithNodeMap(_document);
        }
        catch (Exception ex)
        {
            ShowError("无法生成网表：" + ex.Message);
            return;
        }

        if (!TryBuildSettings(out SimulationSettings settings, out string error))
        {
            ShowError(error);
            return;
        }

        if (settings.Analysis == AnalysisKind.Transient)
        {
            bool hasValidProbe = _document.Probes.Any(probe =>
                probe.Kind == ProbeKind.Voltage
                    ? schematicNetlist.ProbeNodes.ContainsKey(probe.Id)
                    : schematicNetlist.ProbeCurrentElements.ContainsKey(probe.Id));
            if (!hasValidProbe)
            {
                ShowError("瞬态仿真至少需要一个有效探针；请将探针放在导线或引脚上。");
                return;
            }
        }

        ClearResults();
        _isRunning = true;
        RunButton.IsEnabled = false;
        StopButton.IsEnabled = true;
        _cancellation = new CancellationTokenSource();
        StatusText.Text = settings.Analysis == AnalysisKind.DcOperatingPoint
            ? "正在计算直流工作点..."
            : "正在计算瞬态响应...";

        try
        {
            var token = _cancellation.Token;
            var result = await Task.Run(
                () => CircuitSolver.Simulate(schematicNetlist.Netlist, settings, token),
                token);
            _lastResult = result;
            _lastSchematicNetlist = schematicNetlist;
            StatusText.Text = settings.Analysis == AnalysisKind.DcOperatingPoint
                ? "一般仿真完成：双击探针查看电压/电流。"
                : $"瞬态仿真完成：{result.Transient!.TimePoints.Length} 个时间点；双击探针查看时间曲线。";
        }
        catch (OperationCanceledException)
        {
            StatusText.Text = "仿真已取消。";
        }
        catch (Exception ex)
        {
            ShowError("仿真失败：" + ex.Message);
        }
        finally
        {
            _isRunning = false;
            RunButton.IsEnabled = true;
            StopButton.IsEnabled = false;
            _cancellation?.Dispose();
            _cancellation = null;
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        _cancellation?.Cancel();
        StatusText.Text = "正在停止仿真...";
    }

    private bool TryBuildSettings(out SimulationSettings settings, out string error)
    {
        settings = new SimulationSettings();
        error = string.Empty;
        if (AnalysisCombo.SelectedIndex == 0)
        {
            settings.Analysis = AnalysisKind.DcOperatingPoint;
            return true;
        }

        settings.Analysis = AnalysisKind.Transient;
        if (!EngineeringUnits.TryParse(StepBox.Text, out double step) || step <= 0)
        {
            error = "步长必须是大于 0 的数值，例如 10u。";
            return false;
        }
        if (!EngineeringUnits.TryParse(StopTimeBox.Text, out double stop) || stop < 0)
        {
            error = "终止时间必须是大于等于 0 的数值，例如 5m。";
            return false;
        }

        settings.StepSize = step;
        settings.StopTime = stop;
        settings.Method = MethodCombo.SelectedIndex == 1
            ? IntegrationMethod.BackwardEuler
            : IntegrationMethod.Trapezoidal;
        settings.ComputeDcOperatingPoint = SkipDcCheck.IsChecked != true;
        return true;
    }

    private void NewDocument()
    {
        if (_isRunning)
        {
            StatusText.Text = "仿真正在运行，请稍候。";
            return;
        }
        if (!ConfirmDiscardChanges())
        {
            return;
        }

        _document = new SchematicDocument();
        _history.Clear();
        _currentPath = null;
        _isDirty = false;
        Schematic.Document = _document;
        Schematic.CenterView();
        ClearResults();
        UpdateTitle();
        UpdatePropertyPanel();
        UpdateNodeLabels();
        StatusText.Text = "已新建空白电路。";
    }

    private void OpenDocument()
    {
        if (_isRunning)
        {
            StatusText.Text = "仿真正在运行，请稍候。";
            return;
        }
        if (!ConfirmDiscardChanges())
        {
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "打开电路",
            Filter = "电路文件 (*.circ.json;*.json)|*.circ.json;*.json|所有文件 (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        LoadDocumentFromPath(dialog.FileName);
    }

    private void LoadDocumentFromPath(string path)
    {
        try
        {
            var document = SchematicFileService.Load(path);
            _history.Clear();
            _document = document;
            _currentPath = path;
            _isDirty = false;
            Schematic.Document = _document;
            Schematic.CenterView();
            ClearResults();
            UpdateTitle();
            UpdatePropertyPanel();
            UpdateNodeLabels();
            StatusText.Text = $"已打开：{path}";
        }
        catch (Exception ex)
        {
            ShowError("打开失败：" + ex.Message);
        }
    }

    private bool SaveDocument(bool saveAs)
    {
        if (_isRunning)
        {
            StatusText.Text = "仿真正在运行，请稍候。";
            return false;
        }
        Schematic.HandleEscape();

        string? path = _currentPath;
        if (saveAs || string.IsNullOrEmpty(path))
        {
            var dialog = new SaveFileDialog
            {
                Title = "保存电路",
                Filter = "电路文件 (*.circ.json)|*.circ.json|JSON 文件 (*.json)|*.json|所有文件 (*.*)|*.*",
                DefaultExt = ".circ.json",
                FileName = string.IsNullOrEmpty(_currentPath)
                    ? "circuit.circ.json"
                    : System.IO.Path.GetFileName(_currentPath),
                AddExtension = true,
            };
            if (dialog.ShowDialog(this) != true)
            {
                return false;
            }
            path = dialog.FileName;
        }

        try
        {
            SchematicFileService.Save(_document, path);
            _currentPath = path;
            _isDirty = false;
            UpdateTitle();
            StatusText.Text = $"已保存：{path}";
            return true;
        }
        catch (Exception ex)
        {
            ShowError("保存失败：" + ex.Message);
            return false;
        }
    }

    private bool ConfirmDiscardChanges()
    {
        if (!_isDirty)
        {
            return true;
        }

        var result = MessageBox.Show(
            this,
            "当前电路有未保存的修改，是否保存？",
            "未保存的修改",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Question);
        if (result == MessageBoxResult.Cancel)
        {
            return false;
        }
        if (result == MessageBoxResult.Yes)
        {
            return SaveDocument(saveAs: false);
        }
        return true;
    }

    private void ShowError(string message)
    {
        StatusText.Text = message;
        MessageBox.Show(this, message, "提示", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void Undo()
    {
        if (_isRunning)
        {
            return;
        }
        if (Schematic.TryHandleUndo())
        {
            return;
        }
        if (!_history.TryUndo(out SchematicDocument restored))
        {
            StatusText.Text = "没有可撤销的操作。";
            return;
        }

        _document = restored;
        _isDirty = true;
        Schematic.Document = _document;
        ClearResults();
        UpdateTitle();
        UpdatePropertyPanel();
        UpdateNodeLabels();
        StatusText.Text = "已撤销上一步操作。";
    }
}

public sealed record ComponentSearchItem(
    ComponentDefinition Definition,
    string DisplayName,
    string FavoriteGlyph);
