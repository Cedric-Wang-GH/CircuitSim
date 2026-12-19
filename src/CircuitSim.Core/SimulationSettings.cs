namespace CircuitSim.Core;

public enum AnalysisKind
{
    DcOperatingPoint,
    Transient,
}

public enum IntegrationMethod
{
    BackwardEuler,
    Trapezoidal,
}

/// <summary>一次仿真运行的设置。</summary>
public sealed class SimulationSettings
{
    public AnalysisKind Analysis { get; set; } = AnalysisKind.DcOperatingPoint;

    /// <summary>瞬态步长（秒）。</summary>
    public double StepSize { get; set; } = 1e-4;

    /// <summary>瞬态终止时间（秒）。</summary>
    public double StopTime { get; set; } = 1e-2;

    public IntegrationMethod Method { get; set; } = IntegrationMethod.Trapezoidal;

    /// <summary>
    /// 为 true 时先计算直流工作点，并以它作为瞬态初始状态；
    /// 为 false 时使用电容/电感的 InitialValue 作为初始状态。
    /// </summary>
    public bool ComputeDcOperatingPoint { get; set; } = true;
}
