namespace CircuitSim.Core;

/// <summary>电路中的元件类型。</summary>
public enum ElementType
{
    Resistor,
    Capacitor,
    Inductor,
    VoltageSource,
    CurrentSource,
    Switch,
    Diode,
    Led,
    Npn,
    Pnp,
    Nmos,
    Pmos,
    Ne555,
}

/// <summary>
/// 电路中的一个元件。端子按 <see cref="TerminalCount"/> 使用；
/// 两端的电阻/电源沿用 NodeA/NodeB，非线性器件使用全部端子。
/// 节点名为字符串，参考节点由 <see cref="CircuitNetlist.GroundNode"/> 指定。
/// 电压源的 NodeA 为正端；电流源的 Value 表示从 NodeA 流向 NodeB 的电流。
/// </summary>
public sealed class CircuitElement
{
    private readonly string[] _nodes = Enumerable.Repeat("0", 8).ToArray();

    public string Name { get; set; } = string.Empty;

    public ElementType Type { get; set; }

    /// <summary>器件型号（如 2N2222、1N4148、LED-RED、NE555），仅用于标签和模型默认值。</summary>
    public string Model { get; set; } = string.Empty;

    public string NodeA
    {
        get => _nodes[0];
        set => _nodes[0] = value;
    }

    public string NodeB
    {
        get => _nodes[1];
        set => _nodes[1] = value;
    }

    public string NodeC
    {
        get => _nodes[2];
        set => _nodes[2] = value;
    }

    public string NodeD
    {
        get => _nodes[3];
        set => _nodes[3] = value;
    }

    public string NodeE
    {
        get => _nodes[4];
        set => _nodes[4] = value;
    }

    public string NodeF
    {
        get => _nodes[5];
        set => _nodes[5] = value;
    }

    public string NodeG
    {
        get => _nodes[6];
        set => _nodes[6] = value;
    }

    public string NodeH
    {
        get => _nodes[7];
        set => _nodes[7] = value;
    }

    /// <summary>电阻(Ω)、电容(F)、电感(H)、电压(V)或电流(A)。开关与半导体器件忽略该值。</summary>
    public double Value { get; set; }

    /// <summary>开关是否闭合。</summary>
    public bool IsClosed { get; set; } = true;

    /// <summary>跳过直流工作点时，电容的初始电压(V)或电感的初始电流(A)。</summary>
    public double InitialValue { get; set; }

    /// <summary>二极管/LED 的反向饱和电流(A)，也用于 BJT 的饱和电流。</summary>
    public double SaturationCurrent { get; set; } = 1e-14;

    /// <summary>PN 结理想因子。</summary>
    public double IdealityFactor { get; set; } = 1.0;

    public double BetaForward { get; set; } = 100;

    public double BetaReverse { get; set; } = 1;

    /// <summary>MOSFET 阈值电压的绝对值(V)。</summary>
    public double ThresholdVoltage { get; set; } = 2.0;

    /// <summary>MOSFET 跨导参数(A/V²)。</summary>
    public double Transconductance { get; set; } = 0.02;

    /// <summary>MOSFET 沟道长度调制系数(1/V)。</summary>
    public double ChannelLengthModulation { get; set; } = 0.02;

    public int TerminalCount => ElementTerminalCount(Type);

    public string GetNode(int index) => _nodes[index];

    public void SetNodes(params string[] nodes)
    {
        Array.Clear(_nodes);
        Array.Fill(_nodes, "0");
        for (int i = 0; i < nodes.Length && i < _nodes.Length; i++)
        {
            _nodes[i] = nodes[i];
        }
    }

    public static int ElementTerminalCount(ElementType type) => type switch
    {
        ElementType.Npn or ElementType.Pnp => 3,
        ElementType.Nmos or ElementType.Pmos => 3,
        ElementType.Ne555 => 8,
        _ => 2,
    };

    public static bool IsNonlinear(ElementType type) => type is
        ElementType.Diode or ElementType.Led or ElementType.Npn or ElementType.Pnp or ElementType.Nmos or ElementType.Pmos;

    public CircuitElement Clone()
    {
        var clone = new CircuitElement
        {
            Name = Name,
            Type = Type,
            Model = Model,
            Value = Value,
            IsClosed = IsClosed,
            InitialValue = InitialValue,
            SaturationCurrent = SaturationCurrent,
            IdealityFactor = IdealityFactor,
            BetaForward = BetaForward,
            BetaReverse = BetaReverse,
            ThresholdVoltage = ThresholdVoltage,
            Transconductance = Transconductance,
            ChannelLengthModulation = ChannelLengthModulation,
            NodeA = _nodes[0],
            NodeB = _nodes[1],
            NodeC = _nodes[2],
            NodeD = _nodes[3],
            NodeE = _nodes[4],
            NodeF = _nodes[5],
            NodeG = _nodes[6],
            NodeH = _nodes[7],
        };
        return clone;
    }
}

/// <summary>电路的网表描述。</summary>
public sealed class CircuitNetlist
{
    public string GroundNode { get; set; } = "0";

    public List<CircuitElement> Elements { get; } = new();

    public CircuitElement Add(
        string name,
        ElementType type,
        string nodeA,
        string nodeB,
        double value,
        bool isClosed = true,
        double initialValue = 0)
    {
        var element = new CircuitElement
        {
            Name = name,
            Type = type,
            NodeA = nodeA,
            NodeB = nodeB,
            Value = value,
            IsClosed = isClosed,
            InitialValue = initialValue,
        };
        Elements.Add(element);
        return element;
    }

    public CircuitElement AddMultiterminal(
        string name,
        ElementType type,
        double value,
        params string[] nodes)
    {
        var element = new CircuitElement
        {
            Name = name,
            Type = type,
            Value = value,
        };
        element.SetNodes(nodes);
        Elements.Add(element);
        return element;
    }

    public CircuitElement AddResistor(string name, string nodeA, string nodeB, double resistance) =>
        Add(name, ElementType.Resistor, nodeA, nodeB, resistance);

    public CircuitElement AddCapacitor(string name, string nodeA, string nodeB, double capacitance, double initialVoltage = 0) =>
        Add(name, ElementType.Capacitor, nodeA, nodeB, capacitance, true, initialVoltage);

    public CircuitElement AddInductor(string name, string nodeA, string nodeB, double inductance, double initialCurrent = 0) =>
        Add(name, ElementType.Inductor, nodeA, nodeB, inductance, true, initialCurrent);

    public CircuitElement AddVoltageSource(string name, string positiveNode, string negativeNode, double voltage) =>
        Add(name, ElementType.VoltageSource, positiveNode, negativeNode, voltage);

    public CircuitElement AddCurrentSource(string name, string nodeA, string nodeB, double current) =>
        Add(name, ElementType.CurrentSource, nodeA, nodeB, current);

    public CircuitElement AddSwitch(string name, string nodeA, string nodeB, bool closed = true) =>
        Add(name, ElementType.Switch, nodeA, nodeB, 0, closed);

    public CircuitElement AddDiode(string name, string anode, string cathode) =>
        Add(name, ElementType.Diode, anode, cathode, 0);

    public CircuitElement AddLed(string name, string anode, string cathode) =>
        Add(name, ElementType.Led, anode, cathode, 0);

    /// <summary>三极管端子顺序：C、B、E。</summary>
    public CircuitElement AddBjt(string name, ElementType type, string collector, string baseNode, string emitter) =>
        AddMultiterminal(name, type, 0, collector, baseNode, emitter);

    /// <summary>MOSFET 端子顺序：D、G、S。</summary>
    public CircuitElement AddMosfet(string name, ElementType type, string drain, string gate, string source) =>
        AddMultiterminal(name, type, 0, drain, gate, source);

    /// <summary>NE555 端子顺序：GND、TRIG、OUT、RESET、CTRL、THRES、DISCH、VCC。</summary>
    public CircuitElement AddNe555(
        string name,
        string ground,
        string trigger,
        string output,
        string reset,
        string control,
        string threshold,
        string discharge,
        string supply) =>
        AddMultiterminal(name, ElementType.Ne555, 0, ground, trigger, output, reset, control, threshold, discharge, supply);
}
