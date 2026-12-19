namespace CircuitSim.Core;

/// <summary>某一时刻（或直流工作点）的全部解。</summary>
public sealed class OperatingPoint
{
    /// <summary>非参考节点的电压，按节点加入网表的顺序排列。</summary>
    public required IReadOnlyDictionary<string, double> NodeVoltages { get; init; }

    /// <summary>每个元件从 NodeA 流向 NodeB 的电流。</summary>
    public required IReadOnlyDictionary<string, double> ElementCurrents { get; init; }
}

public sealed class TransientSolution
{
    /// <summary>t = 0 时的初始工作点（直流工作点或初始条件解）。</summary>
    public required OperatingPoint OperatingPoint { get; init; }

    public required double[] TimePoints { get; init; }

    /// <summary>节点名 → 每个时间点的电压数组。</summary>
    public required IReadOnlyDictionary<string, double[]> NodeVoltages { get; init; }

    /// <summary>元件名 → 每个时间点的电流数组。</summary>
    public required IReadOnlyDictionary<string, double[]> ElementCurrents { get; init; }

    public required bool UsedInitialConditions { get; init; }
}

public sealed class SimulationResult
{
    public required SimulationSettings Settings { get; init; }

    /// <summary>直流工作点分析的结果。</summary>
    public OperatingPoint? OperatingPoint { get; init; }

    /// <summary>瞬态分析的结果。</summary>
    public TransientSolution? Transient { get; init; }
}
