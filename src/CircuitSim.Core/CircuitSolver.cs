namespace CircuitSim.Core;

/// <summary>
/// 基于改进节点电压法（MNA）的电路求解器。
/// 线性元件包括 R、C、L、独立电压/电流源和开关；二极管、LED、BJT、MOSFET
/// 使用牛顿迭代线性化，NE555 使用状态相关的行为宏模型。
/// </summary>
public static class CircuitSolver
{
    private const double SwitchOnResistance = 1e-3;
    private const double SwitchOffResistance = 1e9;
    private const int MaxTimeSteps = 500_000;
    private const int MaxNewtonIterations = 100;
    private const double ThermalVoltage = 0.025851999;
    private const double NonlinearGmin = 1e-12;
    private const double Ne555Gmin = 1e-9;
    private const double Ne555ReferenceResistance = 5000;
    private const double Ne555ReferenceBottomResistance = 10000;
    private const double Ne555ResetPullUpResistance = 100000;
    private const double Ne555OutputResistance = 20;
    private const double Ne555DischargeResistance = 20;

    private enum SystemKind
    {
        DcOperatingPoint,
        InitialConditions,
        TransientStep,
    }

    private readonly record struct SolvedSystem(LinearSystem System, double[] Solution);

    private sealed class Context
    {
        public Context(CircuitNetlist circuit)
        {
            Circuit = circuit;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var names = new List<string>();
            foreach (var element in circuit.Elements)
            {
                for (int terminal = 0; terminal < element.TerminalCount; terminal++)
                {
                    string node = element.GetNode(terminal);
                    if (!IsGround(node) && seen.Add(node))
                    {
                        names.Add(node);
                    }
                }
            }

            NodeNames = names.ToArray();
            NodeIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < NodeNames.Length; i++)
            {
                NodeIndex[NodeNames[i]] = i;
            }
        }

        public CircuitNetlist Circuit { get; }

        public string[] NodeNames { get; }

        public Dictionary<string, int> NodeIndex { get; }

        public int NodeCount => NodeNames.Length;

        public bool IsGround(string node) =>
            string.Equals(node, Circuit.GroundNode, StringComparison.OrdinalIgnoreCase);

        public int NodeIndexOf(string node) => IsGround(node) ? -1 : NodeIndex[node];
    }

    private sealed class LinearSystem
    {
        public required double[,] A { get; init; }

        public required double[] B { get; init; }

        /// <summary>元件下标 → 支路未知量槽位；不需要支路电流的元件为 -1。</summary>
        public required int[] BranchByElement { get; init; }
    }

    private sealed class TransientState
    {
        public double[] CapacitorVoltages { get; set; } = Array.Empty<double>();

        public double[] CapacitorCurrents { get; set; } = Array.Empty<double>();

        public double[] InductorCurrents { get; set; } = Array.Empty<double>();

        public double[] InductorVoltages { get; set; } = Array.Empty<double>();
    }

    public static SimulationResult Simulate(
        CircuitNetlist circuit,
        SimulationSettings settings,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(circuit);
        ArgumentNullException.ThrowIfNull(settings);

        ValidateCircuit(circuit);
        var context = new Context(circuit);

        if (settings.Analysis == AnalysisKind.DcOperatingPoint)
        {
            return new SimulationResult
            {
                Settings = settings,
                OperatingPoint = SolveDc(context, settings),
            };
        }

        if (settings.Analysis != AnalysisKind.Transient)
        {
            throw new CircuitValidationException($"不支持的分析类型：{settings.Analysis}。");
        }

        return new SimulationResult
        {
            Settings = settings,
            Transient = SolveTransient(context, settings, cancellationToken),
        };
    }

    public static OperatingPoint SolveOperatingPoint(CircuitNetlist circuit)
    {
        ArgumentNullException.ThrowIfNull(circuit);
        ValidateCircuit(circuit);
        return SolveDc(new Context(circuit), new SimulationSettings());
    }

    private static void ValidateCircuit(CircuitNetlist circuit)
    {
        if (circuit.Elements.Count == 0)
        {
            throw new CircuitValidationException("电路为空，请至少添加一个元件。");
        }
        if (string.IsNullOrWhiteSpace(circuit.GroundNode))
        {
            throw new CircuitValidationException("参考节点名称不能为空。");
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var element in circuit.Elements)
        {
            if (string.IsNullOrWhiteSpace(element.Name))
            {
                throw new CircuitValidationException("存在名称为空的元件。");
            }
            if (!names.Add(element.Name))
            {
                throw new CircuitValidationException($"元件名称重复：{element.Name}。");
            }
            for (int terminal = 0; terminal < element.TerminalCount; terminal++)
            {
                if (string.IsNullOrWhiteSpace(element.GetNode(terminal)))
                {
                    throw new CircuitValidationException($"元件 {element.Name} 的引脚 {terminal + 1} 未连接到任何节点。");
                }
            }
            if (element.TerminalCount == 2 &&
                string.Equals(element.NodeA, element.NodeB, StringComparison.OrdinalIgnoreCase))
            {
                throw new CircuitValidationException($"元件 {element.Name} 的两个引脚连接到同一个节点 {element.NodeA}，请检查连线。");
            }
            if (!double.IsFinite(element.Value))
            {
                throw new CircuitValidationException($"元件 {element.Name} 的数值无效。");
            }
            if (!double.IsFinite(element.InitialValue))
            {
                throw new CircuitValidationException($"元件 {element.Name} 的初始值无效。");
            }
            if (!double.IsFinite(element.SaturationCurrent) || element.SaturationCurrent <= 0 ||
                !double.IsFinite(element.IdealityFactor) || element.IdealityFactor <= 0 ||
                !double.IsFinite(element.BetaForward) || element.BetaForward <= 0 ||
                !double.IsFinite(element.BetaReverse) || element.BetaReverse <= 0 ||
                !double.IsFinite(element.ThresholdVoltage) ||
                !double.IsFinite(element.Transconductance) || element.Transconductance <= 0 ||
                !double.IsFinite(element.ChannelLengthModulation))
            {
                throw new CircuitValidationException($"元件 {element.Name} 的模型参数无效。");
            }

            switch (element.Type)
            {
                case ElementType.Resistor:
                    if (element.Value <= 0)
                    {
                        throw new CircuitValidationException($"电阻 {element.Name} 的阻值必须大于 0。");
                    }
                    break;
                case ElementType.Capacitor:
                    if (element.Value <= 0)
                    {
                        throw new CircuitValidationException($"电容 {element.Name} 的电容值必须大于 0。");
                    }
                    break;
                case ElementType.Inductor:
                    if (element.Value <= 0)
                    {
                        throw new CircuitValidationException($"电感 {element.Name} 的电感值必须大于 0。");
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// 检查每个节点是否能到达参考地。开关在矩阵中以有限导通/关断电阻建模，两态都视为导电。
    /// 电流源不提供电压约束；半导体器件与 555 的端子带有 gmin 对地泄漏，按可到地处理。
    /// </summary>
    private static void EnsureConnectivity(
        Context context,
        bool capacitorsConductive,
        bool inductorsConductive,
        string modeDescription)
    {
        var ground = context.Circuit.GroundNode;
        var adjacency = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        void AddEdge(string a, string b)
        {
            if (!adjacency.TryGetValue(a, out var la))
            {
                adjacency[a] = la = new List<string>();
            }
            if (!adjacency.TryGetValue(b, out var lb))
            {
                adjacency[b] = lb = new List<string>();
            }
            la.Add(b);
            lb.Add(a);
        }

        foreach (var element in context.Circuit.Elements)
        {
            bool conductive = element.Type switch
            {
                ElementType.Resistor => true,
                ElementType.VoltageSource => true,
                ElementType.Switch => true,
                ElementType.Diode => true,
                ElementType.Led => true,
                ElementType.Inductor => inductorsConductive,
                ElementType.Capacitor => capacitorsConductive,
                ElementType.CurrentSource => false,
                _ => false,
            };
            if (conductive)
            {
                AddEdge(element.NodeA, element.NodeB);
            }

            if (CircuitElement.IsNonlinear(element.Type) || element.Type == ElementType.Ne555)
            {
                for (int terminal = 0; terminal < element.TerminalCount; terminal++)
                {
                    AddEdge(element.GetNode(terminal), ground);
                }
            }
        }

        var reachable = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ground };
        var queue = new Queue<string>();
        queue.Enqueue(ground);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (!adjacency.TryGetValue(node, out var neighbors))
            {
                continue;
            }
            foreach (var neighbor in neighbors)
            {
                if (reachable.Add(neighbor))
                {
                    queue.Enqueue(neighbor);
                }
            }
        }

        var floating = context.NodeNames.Where(node => !reachable.Contains(node)).ToList();
        if (floating.Count > 0)
        {
            throw new CircuitTopologyException(
                $"以下节点在{modeDescription}中没有到参考地的导电路径（悬空）：{string.Join("、", floating)}。" +
                "请检查是否漏接参考地，或为这些节点添加电阻、电压源、闭合开关等通路。");
        }
    }

    private static OperatingPoint SolveDc(Context context, SimulationSettings settings)
    {
        EnsureConnectivity(context, capacitorsConductive: false, inductorsConductive: true, modeDescription: "直流工作点");
        var solved = SolveSystemWithNewton(
            context,
            SystemKind.DcOperatingPoint,
            settings,
            null,
            0,
            null,
            null,
            "直流工作点");
        return BuildOperatingPoint(
            context,
            solved.System,
            solved.Solution,
            SystemKind.DcOperatingPoint,
            null,
            settings.Method,
            0);
    }

    private static double[] SolveSystem(LinearSystem system, string description)
    {
        try
        {
            return DenseLinearSolver.Solve(system.A, system.B);
        }
        catch (SingularMatrixException ex)
        {
            throw new CircuitSimulationException(
                $"{description}方程奇异，无法求解（第 {ex.PivotIndex + 1} 个未知量处主元为零）。" +
                "常见原因：理想电压源/电感构成的闭合回路、重复的约束或悬空节点；请检查电路连接。", ex);
        }
    }

    /// <summary>
    /// 非线性器件通过牛顿迭代线性化；不含非线性器件时退化为一次线性求解。
    /// </summary>
    private static SolvedSystem SolveSystemWithNewton(
        Context context,
        SystemKind kind,
        SimulationSettings settings,
        TransientState? state,
        double dt,
        double[]? initialGuess,
        bool[]? ne555States,
        string description)
    {
        bool hasNonlinear = context.Circuit.Elements.Any(element => CircuitElement.IsNonlinear(element.Type));
        if (!hasNonlinear)
        {
            var linearSystem = BuildSystem(context, kind, settings, state, dt, initialGuess, ne555States);
            return new SolvedSystem(linearSystem, SolveSystem(linearSystem, description));
        }

        var sizeSystem = BuildSystem(context, kind, settings, state, dt, initialGuess, ne555States);
        int size = sizeSystem.A.GetLength(0);
        double[] guess = initialGuess is not null && initialGuess.Length == size
            ? (double[])initialGuess.Clone()
            : new double[size];

        for (int iteration = 0; iteration < MaxNewtonIterations; iteration++)
        {
            var system = BuildSystem(context, kind, settings, state, dt, guess, ne555States);
            var solution = SolveSystem(system, description);
            double maxDifference = 0;
            double maxAbs = 0;
            for (int i = 0; i < solution.Length; i++)
            {
                maxDifference = Math.Max(maxDifference, Math.Abs(solution[i] - guess[i]));
                maxAbs = Math.Max(maxAbs, Math.Abs(solution[i]));
            }

            guess = solution;
            double tolerance = 1e-7 * (1 + maxAbs);
            if (maxDifference <= tolerance)
            {
                return new SolvedSystem(system, solution);
            }
        }

        throw new CircuitSimulationException(
            $"{description}的非线性迭代不收敛。请检查二极管/晶体管电路是否缺少限流电阻、是否存在悬空节点，或降低瞬态步长。");
    }

    private static LinearSystem BuildSystem(
        Context context,
        SystemKind kind,
        SimulationSettings settings,
        TransientState? state,
        double dt,
        double[]? guess,
        bool[]? ne555States)
    {
        var elements = context.Circuit.Elements;
        var branchIndex = new int[elements.Count];
        Array.Fill(branchIndex, -1);

        int branchCount = 0;
        for (int i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            bool needsBranch = element.Type switch
            {
                ElementType.VoltageSource => true,
                ElementType.Inductor => kind != SystemKind.InitialConditions,
                ElementType.Capacitor => kind == SystemKind.InitialConditions,
                _ => false,
            };
            if (needsBranch)
            {
                branchIndex[i] = branchCount++;
            }
        }

        int nodeCount = context.NodeCount;
        int size = nodeCount + branchCount;
        var a = new double[size, size];
        var b = new double[size];

        for (int i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            int n1 = context.NodeIndexOf(element.NodeA);
            int n2 = context.NodeIndexOf(element.NodeB);
            int branchSlot = branchIndex[i];
            int branchColumn = branchSlot >= 0 ? nodeCount + branchSlot : -1;

            switch (element.Type)
            {
                case ElementType.Resistor:
                    StampConductance(a, n1, n2, 1.0 / element.Value);
                    break;

                case ElementType.Switch:
                    StampConductance(
                        a,
                        n1,
                        n2,
                        1.0 / (element.IsClosed ? SwitchOnResistance : SwitchOffResistance));
                    break;

                case ElementType.CurrentSource:
                    StampCurrentSource(b, n1, n2, element.Value);
                    break;

                case ElementType.VoltageSource:
                    StampBranch(a, b, n1, n2, branchColumn, 0, element.Value);
                    break;

                case ElementType.Capacitor:
                    if (kind == SystemKind.DcOperatingPoint)
                    {
                        break; // 直流工作点下电容开路。
                    }

                    if (kind == SystemKind.InitialConditions)
                    {
                        StampBranch(a, b, n1, n2, branchColumn, 0, element.InitialValue);
                    }
                    else
                    {
                        bool trapezoidal = settings.Method == IntegrationMethod.Trapezoidal;
                        double g = trapezoidal ? 2.0 * element.Value / dt : element.Value / dt;
                        StampConductance(a, n1, n2, g);
                        double history = g * state!.CapacitorVoltages[i]
                                         + (trapezoidal ? state.CapacitorCurrents[i] : 0);
                        StampCurrentSource(b, n1, n2, -history);
                    }
                    break;

                case ElementType.Inductor:
                    if (kind == SystemKind.InitialConditions)
                    {
                        // 电感以初始电流源参与初始条件求解。
                        StampCurrentSource(b, n1, n2, element.InitialValue);
                    }
                    else if (kind == SystemKind.DcOperatingPoint)
                    {
                        StampBranch(a, b, n1, n2, branchColumn, 0, 0); // 直流下电感短路。
                    }
                    else
                    {
                        double coeff;
                        double rhs;
                        if (settings.Method == IntegrationMethod.Trapezoidal)
                        {
                            double factor = 2.0 * element.Value / dt;
                            coeff = -factor;
                            rhs = -state!.InductorVoltages[i] - factor * state.InductorCurrents[i];
                        }
                        else
                        {
                            double factor = element.Value / dt;
                            coeff = -factor;
                            rhs = -factor * state!.InductorCurrents[i];
                        }
                        StampBranch(a, b, n1, n2, branchColumn, coeff, rhs);
                    }
                    break;

                case ElementType.Diode:
                case ElementType.Led:
                {
                    double vd = GuessNodeVoltage(context, guess, n1) - GuessNodeVoltage(context, guess, n2);
                    var diode = EvaluateDiode(vd, element.SaturationCurrent, element.IdealityFactor);
                    StampConductance(a, n1, n2, diode.Conductance);
                    StampCurrentSource(b, n1, n2, diode.Current - diode.Conductance * vd);
                    StampTerminalGmin(a, new[] { n1, n2 }, NonlinearGmin);
                    break;
                }

                case ElementType.Npn:
                case ElementType.Pnp:
                {
                    int nc = context.NodeIndexOf(element.NodeA);
                    int nb = context.NodeIndexOf(element.NodeB);
                    int ne = context.NodeIndexOf(element.NodeC);
                    double vc = GuessNodeVoltage(context, guess, nc);
                    double vb = GuessNodeVoltage(context, guess, nb);
                    double ve = GuessNodeVoltage(context, guess, ne);
                    EvaluateBjt(element, vc, vb, ve, out double[] currents, out double[,] jacobian);
                    StampThreeTerminal(a, b, new[] { nc, nb, ne }, new[] { vc, vb, ve }, currents, jacobian);
                    StampTerminalGmin(a, new[] { nc, nb, ne }, NonlinearGmin);
                    break;
                }

                case ElementType.Nmos:
                case ElementType.Pmos:
                {
                    int nd = context.NodeIndexOf(element.NodeA);
                    int ng = context.NodeIndexOf(element.NodeB);
                    int ns = context.NodeIndexOf(element.NodeC);
                    double vd = GuessNodeVoltage(context, guess, nd);
                    double vg = GuessNodeVoltage(context, guess, ng);
                    double vs = GuessNodeVoltage(context, guess, ns);
                    EvaluateMosfet(element, vd, vg, vs, out double[] currents, out double[,] jacobian);
                    StampThreeTerminal(a, b, new[] { nd, ng, ns }, new[] { vd, vg, vs }, currents, jacobian);
                    StampTerminalGmin(a, new[] { nd, ng, ns }, NonlinearGmin);
                    break;
                }

                case ElementType.Ne555:
                {
                    int gnd = context.NodeIndexOf(element.NodeA);
                    int trig = context.NodeIndexOf(element.NodeB);
                    int output = context.NodeIndexOf(element.NodeC);
                    int reset = context.NodeIndexOf(element.NodeD);
                    int control = context.NodeIndexOf(element.NodeE);
                    int threshold = context.NodeIndexOf(element.NodeF);
                    int discharge = context.NodeIndexOf(element.NodeG);
                    int supply = context.NodeIndexOf(element.NodeH);
                    bool isSet = ne555States is not null && i < ne555States.Length && ne555States[i];

                    // 内部基准分压：VCC --5k-- CTRL --10k-- GND（等效于 2/3 VCC 抽头）。
                    StampConductance(a, supply, control, 1.0 / Ne555ReferenceResistance);
                    StampConductance(a, control, gnd, 1.0 / Ne555ReferenceBottomResistance);
                    // RESET 上拉，避免悬空；外部强下拉仍可复位。
                    StampConductance(a, reset, supply, 1.0 / Ne555ResetPullUpResistance);
                    // 推挽输出：高电平接 VCC，低电平接 GND。
                    if (isSet)
                    {
                        StampConductance(a, output, supply, 1.0 / Ne555OutputResistance);
                    }
                    else
                    {
                        StampConductance(a, output, gnd, 1.0 / Ne555OutputResistance);
                    }
                    // 放电管：输出低时导通。
                    if (!isSet)
                    {
                        StampConductance(a, discharge, gnd, 1.0 / Ne555DischargeResistance);
                    }
                    StampTerminalGmin(
                        a,
                        new[] { gnd, trig, output, reset, control, threshold, discharge, supply },
                        Ne555Gmin);
                    break;
                }
            }
        }

        return new LinearSystem { A = a, B = b, BranchByElement = branchIndex };
    }

    private static double GuessNodeVoltage(Context context, double[]? guess, int nodeIndex) =>
        nodeIndex < 0 || guess is null || nodeIndex >= guess.Length ? 0 : guess[nodeIndex];

    private static void StampTerminalGmin(double[,] a, IEnumerable<int> nodeIndices, double gmin)
    {
        foreach (int node in nodeIndices)
        {
            if (node >= 0)
            {
                a[node, node] += gmin;
            }
        }
    }

    private static void StampThreeTerminal(
        double[,] a,
        double[] b,
        int[] nodeIndices,
        double[] nodeVoltages,
        double[] terminalCurrents,
        double[,] jacobian)
    {
        for (int p = 0; p < 3; p++)
        {
            int nodeP = nodeIndices[p];
            if (nodeP < 0)
            {
                continue;
            }
            double equivalent = terminalCurrents[p];
            for (int q = 0; q < 3; q++)
            {
                int nodeQ = nodeIndices[q];
                if (nodeQ < 0)
                {
                    continue;
                }
                a[nodeP, nodeQ] += jacobian[p, q];
                equivalent -= jacobian[p, q] * nodeVoltages[q];
            }
            b[nodeP] -= equivalent;
        }
    }

    private static OperatingPoint BuildOperatingPoint(
        Context context,
        LinearSystem system,
        double[] x,
        SystemKind kind,
        TransientState? state,
        IntegrationMethod method,
        double dt)
    {
        var elements = context.Circuit.Elements;

        double Voltage(string node) =>
            context.IsGround(node) ? 0 : x[context.NodeIndex[node]];

        var nodeVoltages = new Dictionary<string, double>(context.NodeCount);
        for (int i = 0; i < context.NodeCount; i++)
        {
            nodeVoltages[context.NodeNames[i]] = x[i];
        }

        var currents = new Dictionary<string, double>(elements.Count);
        for (int i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            int branchSlot = system.BranchByElement[i];
            double voltageDifference = Voltage(element.NodeA) - Voltage(element.NodeB);
            double current;

            switch (element.Type)
            {
                case ElementType.Resistor:
                    current = voltageDifference / element.Value;
                    break;

                case ElementType.Switch:
                    current = voltageDifference / (element.IsClosed ? SwitchOnResistance : SwitchOffResistance);
                    break;

                case ElementType.VoltageSource:
                    current = x[context.NodeCount + branchSlot];
                    break;

                case ElementType.CurrentSource:
                    current = element.Value;
                    break;

                case ElementType.Inductor:
                    current = kind == SystemKind.InitialConditions
                        ? element.InitialValue
                        : x[context.NodeCount + branchSlot];
                    break;

                case ElementType.Capacitor:
                    if (kind == SystemKind.DcOperatingPoint)
                    {
                        current = 0;
                    }
                    else if (kind == SystemKind.InitialConditions)
                    {
                        current = x[context.NodeCount + branchSlot];
                    }
                    else
                    {
                        bool trapezoidal = method == IntegrationMethod.Trapezoidal;
                        double g = trapezoidal ? 2.0 * element.Value / dt : element.Value / dt;
                        current = g * voltageDifference
                                  - g * state!.CapacitorVoltages[i]
                                  - (trapezoidal ? state.CapacitorCurrents[i] : 0);
                    }
                    break;

                case ElementType.Diode:
                case ElementType.Led:
                {
                    var diode = EvaluateDiode(
                        Voltage(element.NodeA) - Voltage(element.NodeB),
                        element.SaturationCurrent,
                        element.IdealityFactor);
                    current = diode.Current;
                    break;
                }

                case ElementType.Npn:
                case ElementType.Pnp:
                {
                    EvaluateBjt(
                        element,
                        Voltage(element.NodeA),
                        Voltage(element.NodeB),
                        Voltage(element.NodeC),
                        out double[] terminalCurrents,
                        out _);
                    current = terminalCurrents[0];
                    break;
                }

                case ElementType.Nmos:
                case ElementType.Pmos:
                {
                    EvaluateMosfet(
                        element,
                        Voltage(element.NodeA),
                        Voltage(element.NodeB),
                        Voltage(element.NodeC),
                        out double[] terminalCurrents,
                        out _);
                    current = terminalCurrents[0];
                    break;
                }

                case ElementType.Ne555:
                    current = 0;
                    break;

                default:
                    current = 0;
                    break;
            }

            currents[element.Name] = current;
        }

        return new OperatingPoint { NodeVoltages = nodeVoltages, ElementCurrents = currents };
    }

    private static (double Current, double Conductance) EvaluateDiode(
        double voltage,
        double saturationCurrent,
        double idealityFactor)
    {
        double vt = ThermalVoltage * Math.Max(idealityFactor, 0.1);
        double saturation = Math.Max(saturationCurrent, 1e-30);
        double argument = voltage / vt;

        if (argument > 40)
        {
            double exponentialAtLimit = Math.Exp(40);
            double extended = exponentialAtLimit * (1 + argument - 40);
            return (saturation * (extended - 1), saturation / vt * exponentialAtLimit);
        }
        if (argument < -80)
        {
            return (-saturation, 0);
        }

        double exponential = Math.Exp(argument);
        return (saturation * (exponential - 1), saturation / vt * exponential);
    }

    private static void EvaluateBjt(
        CircuitElement element,
        double vC,
        double vB,
        double vE,
        out double[] currents,
        out double[,] jacobian)
    {
        bool pnp = element.Type == ElementType.Pnp;
        double vbeModel = pnp ? vE - vB : vB - vE;
        double vbcModel = pnp ? vC - vB : vB - vC;
        var forward = EvaluateDiode(vbeModel, element.SaturationCurrent, element.IdealityFactor);
        var reverse = EvaluateDiode(vbcModel, element.SaturationCurrent, element.IdealityFactor);
        double betaForward = Math.Max(element.BetaForward, 1e-3);
        double betaReverse = Math.Max(element.BetaReverse, 1e-3);
        double alphaForward = betaForward / (betaForward + 1);
        double alphaReverse = betaReverse / (betaReverse + 1);
        double sign = pnp ? -1 : 1;

        double jcModel = alphaForward * forward.Current - reverse.Current;
        double jbModel = (1 - alphaForward) * forward.Current + (1 - alphaReverse) * reverse.Current;
        double jeModel = -forward.Current + alphaReverse * reverse.Current;
        currents = new[]
        {
            sign * jcModel,
            sign * jbModel,
            sign * jeModel,
        };

        var modelDerivatives = new double[3, 2];
        modelDerivatives[0, 0] = alphaForward * forward.Conductance;
        modelDerivatives[0, 1] = -reverse.Conductance;
        modelDerivatives[1, 0] = (1 - alphaForward) * forward.Conductance;
        modelDerivatives[1, 1] = (1 - alphaReverse) * reverse.Conductance;
        modelDerivatives[2, 0] = -forward.Conductance;
        modelDerivatives[2, 1] = alphaReverse * reverse.Conductance;

        // vbeModel / vbcModel 对物理端子电压的系数。
        double vbeToB = pnp ? -1 : 1;
        double vbeToE = pnp ? 1 : -1;
        double vbcToB = pnp ? -1 : 1;
        double vbcToC = pnp ? 1 : -1;

        jacobian = new double[3, 3];
        for (int p = 0; p < 3; p++)
        {
            jacobian[p, 0] = sign * modelDerivatives[p, 1] * vbcToC;
            jacobian[p, 1] = sign * (modelDerivatives[p, 0] * vbeToB + modelDerivatives[p, 1] * vbcToB);
            jacobian[p, 2] = sign * modelDerivatives[p, 0] * vbeToE;
        }
    }

    private static void EvaluateMosfet(
        CircuitElement element,
        double vD,
        double vG,
        double vS,
        out double[] currents,
        out double[,] jacobian)
    {
        jacobian = new double[3, 3];
        currents = new double[3];
        double threshold = Math.Abs(element.ThresholdVoltage);
        double k = Math.Max(element.Transconductance, 0);
        double lambda = element.ChannelLengthModulation;
        bool pmos = element.Type == ElementType.Pmos;

        if (!pmos)
        {
            if (vD - vS >= 0)
            {
                var state = EvaluateMosChannel(vG - vS, vD - vS, threshold, k, lambda);
                currents[0] = state.Current;
                currents[2] = -state.Current;
                jacobian[0, 0] = state.Gds;
                jacobian[0, 1] = state.Gm;
                jacobian[0, 2] = -(state.Gm + state.Gds);
                jacobian[2, 0] = -state.Gds;
                jacobian[2, 1] = -state.Gm;
                jacobian[2, 2] = state.Gm + state.Gds;
            }
            else
            {
                // 对称：交换 D/S 使用统一的 N 沟道公式。
                var state = EvaluateMosChannel(vG - vD, vS - vD, threshold, k, lambda);
                currents[2] = state.Current;
                currents[0] = -state.Current;
                jacobian[2, 1] = state.Gm;
                jacobian[2, 2] = state.Gds;
                jacobian[2, 0] = -(state.Gm + state.Gds);
                jacobian[0, 0] = state.Gm + state.Gds;
                jacobian[0, 1] = -state.Gm;
                jacobian[0, 2] = -state.Gds;
            }
        }
        else
        {
            if (vS - vD >= 0)
            {
                // 源极到漏极导通：id 从源极流向漏极。
                var state = EvaluateMosChannel(vS - vG, vS - vD, threshold, k, lambda);
                currents[2] = state.Current;
                currents[0] = -state.Current;
                jacobian[2, 2] = state.Gm + state.Gds;
                jacobian[2, 1] = -state.Gm;
                jacobian[2, 0] = -state.Gds;
                jacobian[0, 0] = state.Gm + state.Gds;
                jacobian[0, 1] = -state.Gm;
                jacobian[0, 2] = -state.Gds;
            }
            else
            {
                // 对称：交换 S/D。
                var state = EvaluateMosChannel(vD - vG, vD - vS, threshold, k, lambda);
                currents[0] = state.Current;
                currents[2] = -state.Current;
                jacobian[0, 0] = state.Gm + state.Gds;
                jacobian[0, 1] = -state.Gm;
                jacobian[0, 2] = -state.Gds;
                jacobian[2, 0] = -(state.Gm + state.Gds);
                jacobian[2, 1] = state.Gm;
                jacobian[2, 2] = state.Gds;
            }
        }
    }

    private static (double Current, double Gm, double Gds) EvaluateMosChannel(
        double vgs,
        double vds,
        double threshold,
        double k,
        double lambda)
    {
        double overdrive = vgs - threshold;
        if (overdrive <= 0 || vds < 0)
        {
            return (0, 0, 0);
        }

        if (vds < overdrive)
        {
            double current = k * (overdrive * vds - 0.5 * vds * vds) * (1 + lambda * vds);
            double gm = k * vds * (1 + lambda * vds);
            double gds = k * ((overdrive - vds) * (1 + lambda * vds)
                              + (overdrive * vds - 0.5 * vds * vds) * lambda);
            return (current, gm, gds);
        }
        else
        {
            double current = 0.5 * k * overdrive * overdrive * (1 + lambda * vds);
            double gm = k * overdrive * (1 + lambda * vds);
            double gds = 0.5 * k * overdrive * overdrive * lambda;
            return (current, gm, gds);
        }
    }

    private static void UpdateNe555States(Context context, double[] x, bool[] states)
    {
        var elements = context.Circuit.Elements;
        for (int i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            if (element.Type != ElementType.Ne555)
            {
                continue;
            }

            double gnd = NodeVoltage(x, context, element.NodeA);
            double trigger = NodeVoltage(x, context, element.NodeB);
            double reset = NodeVoltage(x, context, element.NodeD);
            double control = NodeVoltage(x, context, element.NodeE);
            double threshold = NodeVoltage(x, context, element.NodeF);

            double lowerThreshold = gnd + 0.5 * (control - gnd);
            double upperThreshold = control;
            bool resetActive = reset - gnd < 0.7;
            bool overThreshold = threshold - gnd > upperThreshold - gnd;
            bool underTrigger = trigger - gnd < lowerThreshold - gnd;

            if (resetActive || overThreshold)
            {
                states[i] = false;
            }
            else if (underTrigger)
            {
                states[i] = true;
            }
        }
    }

    private static TransientSolution SolveTransient(
        Context context,
        SimulationSettings settings,
        CancellationToken cancellationToken)
    {
        if (!double.IsFinite(settings.StepSize) || settings.StepSize <= 0)
        {
            throw new CircuitValidationException("瞬态分析的步长必须大于 0。");
        }
        if (!double.IsFinite(settings.StopTime) || settings.StopTime < 0)
        {
            throw new CircuitValidationException("瞬态分析的终止时间不能为负数。");
        }
        if (settings.Method != IntegrationMethod.BackwardEuler &&
            settings.Method != IntegrationMethod.Trapezoidal)
        {
            throw new CircuitValidationException($"不支持的积分方法：{settings.Method}。");
        }

        double stepSize = settings.StepSize;
        double stopTime = settings.StopTime;
        double ratio = stopTime == 0 ? 0 : stopTime / stepSize;
        double nearest = Math.Round(ratio);
        if (Math.Abs(ratio - nearest) <= 1e-9 * Math.Max(1.0, ratio))
        {
            // 例如 "10u" 解析为 9.999999999999999E-06 时，避免因浮点舍入多出一步极小的尾步。
            ratio = nearest;
        }

        double stepCountDouble = Math.Ceiling(ratio);
        if (stepCountDouble > MaxTimeSteps)
        {
            throw new CircuitValidationException(
                $"时间点数量过多（{stepCountDouble:0} 个），请增大步长或缩短终止时间。");
        }
        int stepCount = (int)stepCountDouble;
        if (stepCount > 1)
        {
            double lastStep = stopTime - (stepCount - 1) * stepSize;
            if (lastStep < stepSize * 1e-6)
            {
                // 剩余时间小于步长的百万分之一，直接并入前一步，避免 2L/dt 过大造成病态矩阵。
                stepCount--;
            }
        }

        var elements = context.Circuit.Elements;
        var ne555States = new bool[elements.Count];
        bool useInitialConditions = !settings.ComputeDcOperatingPoint;
        OperatingPoint initialPoint;
        double[] initialX;

        if (useInitialConditions)
        {
            EnsureConnectivity(context, capacitorsConductive: true, inductorsConductive: false, modeDescription: "初始条件求解");
            var initialSolved = SolveSystemWithNewton(
                context,
                SystemKind.InitialConditions,
                settings,
                null,
                0,
                null,
                ne555States,
                "初始条件");
            initialX = initialSolved.Solution;
            initialPoint = BuildOperatingPoint(
                context, initialSolved.System, initialX, SystemKind.InitialConditions, null, settings.Method, 0);
        }
        else
        {
            EnsureConnectivity(context, capacitorsConductive: false, inductorsConductive: true, modeDescription: "直流工作点");
            var initialSolved = SolveSystemWithNewton(
                context,
                SystemKind.DcOperatingPoint,
                settings,
                null,
                0,
                null,
                ne555States,
                "直流工作点");
            initialX = initialSolved.Solution;
            initialPoint = BuildOperatingPoint(
                context, initialSolved.System, initialX, SystemKind.DcOperatingPoint, null, settings.Method, 0);
        }

        double[] previousX = initialX;
        double[] initialNodeVoltages = initialX[..context.NodeCount];
        double[] initialElementCurrents = elements.Select(e => initialPoint.ElementCurrents[e.Name]).ToArray();

        var capacitorVoltages = new double[elements.Count];
        var capacitorCurrents = new double[elements.Count];
        var inductorCurrents = new double[elements.Count];
        var inductorVoltages = new double[elements.Count];

        for (int i = 0; i < elements.Count; i++)
        {
            var element = elements[i];
            double voltageDifference =
                NodeVoltage(initialX, context, element.NodeA) - NodeVoltage(initialX, context, element.NodeB);

            if (element.Type == ElementType.Capacitor)
            {
                capacitorVoltages[i] = voltageDifference;
                capacitorCurrents[i] = initialPoint.ElementCurrents[element.Name];
            }
            else if (element.Type == ElementType.Inductor)
            {
                inductorVoltages[i] = voltageDifference;
                inductorCurrents[i] = initialPoint.ElementCurrents[element.Name];
            }
        }

        var state = new TransientState
        {
            CapacitorVoltages = capacitorVoltages,
            CapacitorCurrents = capacitorCurrents,
            InductorCurrents = inductorCurrents,
            InductorVoltages = inductorVoltages,
        };

        int pointCount = stepCount + 1;
        var timePoints = new double[pointCount];
        var nodeSeries = new Dictionary<string, double[]>(context.NodeCount);
        foreach (var name in context.NodeNames)
        {
            nodeSeries[name] = new double[pointCount];
        }
        var currentSeries = new Dictionary<string, double[]>(elements.Count);
        foreach (var element in elements)
        {
            currentSeries[element.Name] = new double[pointCount];
        }

        void Store(int index, double time, OperatingPoint operatingPoint)
        {
            timePoints[index] = time;
            foreach (var name in context.NodeNames)
            {
                nodeSeries[name][index] = operatingPoint.NodeVoltages[name];
            }
            foreach (var element in elements)
            {
                currentSeries[element.Name][index] = operatingPoint.ElementCurrents[element.Name];
            }
        }

        Store(0, 0, initialPoint);

        double t = 0;
        for (int step = 1; step <= stepCount; step++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            double target = step == stepCount ? stopTime : Math.Min(stopTime, step * stepSize);
            double dt = target - t;
            if (dt <= 0)
            {
                throw new CircuitSimulationException("时间步进失败：步长相对于终止时间过小，或时间推进出现精度问题。");
            }

            if (elements.Any(element => element.Type == ElementType.Ne555))
            {
                UpdateNe555States(context, previousX, ne555States);
            }

            var stepSolved = SolveSystemWithNewton(
                context,
                SystemKind.TransientStep,
                settings,
                state,
                dt,
                previousX,
                ne555States,
                "瞬态分析");
            double[] x = stepSolved.Solution;
            var operatingPoint = BuildOperatingPoint(
                context, stepSolved.System, x, SystemKind.TransientStep, state, settings.Method, dt);

            for (int i = 0; i < elements.Count; i++)
            {
                var element = elements[i];
                double voltageDifference =
                    NodeVoltage(x, context, element.NodeA) - NodeVoltage(x, context, element.NodeB);

                if (element.Type == ElementType.Capacitor)
                {
                    state.CapacitorVoltages[i] = voltageDifference;
                    state.CapacitorCurrents[i] = operatingPoint.ElementCurrents[element.Name];
                }
                else if (element.Type == ElementType.Inductor)
                {
                    state.InductorVoltages[i] = voltageDifference;
                    state.InductorCurrents[i] = operatingPoint.ElementCurrents[element.Name];
                }
            }

            previousX = x;
            t = target;
            Store(step, t, operatingPoint);
        }

        return new TransientSolution
        {
            OperatingPoint = initialPoint,
            TimePoints = timePoints,
            NodeVoltages = nodeSeries,
            ElementCurrents = currentSeries,
            UsedInitialConditions = useInitialConditions,
        };
    }

    private static double NodeVoltage(double[] x, Context context, string node) =>
        context.IsGround(node) ? 0 : x[context.NodeIndex[node]];

    private static void StampConductance(double[,] a, int n1, int n2, double g)
    {
        if (n1 >= 0)
        {
            a[n1, n1] += g;
        }
        if (n2 >= 0)
        {
            a[n2, n2] += g;
        }
        if (n1 >= 0 && n2 >= 0)
        {
            a[n1, n2] -= g;
            a[n2, n1] -= g;
        }
    }

    private static void StampCurrentSource(double[] b, int n1, int n2, double current)
    {
        // 电流从 n1 流向 n2：从 n1 抽出、注入 n2。
        if (n1 >= 0)
        {
            b[n1] -= current;
        }
        if (n2 >= 0)
        {
            b[n2] += current;
        }
    }

    /// <summary>
    /// 为一条支路增加未知电流 i（从 n1 流向 n2），约束行：
    /// v(n1) - v(n2) + diagonal * i = rhs。
    /// </summary>
    private static void StampBranch(
        double[,] a,
        double[] b,
        int n1,
        int n2,
        int branchColumn,
        double diagonal,
        double rhs)
    {
        if (n1 >= 0)
        {
            a[n1, branchColumn] += 1;
            a[branchColumn, n1] += 1;
        }
        if (n2 >= 0)
        {
            a[n2, branchColumn] -= 1;
            a[branchColumn, n2] -= 1;
        }
        a[branchColumn, branchColumn] += diagonal;
        b[branchColumn] += rhs;
    }
}
