using CircuitSim.Core;
using Xunit;

namespace CircuitSim.Core.Tests;

public class DenseLinearSolverTests
{
    [Fact]
    public void SolvesTwoByTwoSystem()
    {
        var a = new double[,] { { 2, 1 }, { 1, 3 } };
        var b = new double[] { 3, 5 };

        var x = DenseLinearSolver.Solve(a, b);

        Assert.Equal(0.8, x[0], 12);
        Assert.Equal(1.4, x[1], 12);
    }

    [Fact]
    public void SingularMatrix_ThrowsSingularMatrixException()
    {
        var a = new double[,] { { 1, 2 }, { 2, 4 } };
        var b = new double[] { 3, 6 };

        Assert.Throws<SingularMatrixException>(() => DenseLinearSolver.Solve(a, b));
    }
}
