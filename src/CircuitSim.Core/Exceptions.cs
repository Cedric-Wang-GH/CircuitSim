namespace CircuitSim.Core;

public class CircuitSimulationException : Exception
{
    public CircuitSimulationException(string message) : base(message) { }

    public CircuitSimulationException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>网表内容不合法（名称为空、数值非法等）。</summary>
public sealed class CircuitValidationException : CircuitSimulationException
{
    public CircuitValidationException(string message) : base(message) { }
}

/// <summary>电路拓扑无法确定直流工作点（例如节点悬空）。</summary>
public sealed class CircuitTopologyException : CircuitSimulationException
{
    public CircuitTopologyException(string message) : base(message) { }
}

/// <summary>线性方程组奇异。PivotIndex 为出现零主元的未知量下标（从 0 开始）。</summary>
public sealed class SingularMatrixException : CircuitSimulationException
{
    public int PivotIndex { get; }

    public SingularMatrixException(int pivotIndex)
        : this(pivotIndex, $"矩阵在第 {pivotIndex + 1} 个未知量处出现零主元，电路方程奇异。")
    {
    }

    public SingularMatrixException(int pivotIndex, string message) : base(message)
    {
        PivotIndex = pivotIndex;
    }
}
