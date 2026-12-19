namespace CircuitSim.Core;

/// <summary>带部分主元的高斯消元（LU 分解）求解稠密线性方程组。</summary>
public static class DenseLinearSolver
{
    public static double[] Solve(double[,] matrix, double[] rightHandSide)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        ArgumentNullException.ThrowIfNull(rightHandSide);

        int n = rightHandSide.Length;
        if (matrix.GetLength(0) != n || matrix.GetLength(1) != n)
        {
            throw new ArgumentException("矩阵维数与右端向量不一致。", nameof(matrix));
        }
        if (n == 0)
        {
            return Array.Empty<double>();
        }

        var a = (double[,])matrix.Clone();
        var b = (double[])rightHandSide.Clone();

        // 按列的尺度判断主元是否为零。若用全矩阵最大元素做容差，
        // 当某个元件（例如极小步长下的电感）产生巨大元素时，会误判其他列为奇异。
        var columnScale = new double[n];
        for (int j = 0; j < n; j++)
        {
            double maximum = 0;
            for (int i = 0; i < n; i++)
            {
                maximum = Math.Max(maximum, Math.Abs(a[i, j]));
            }
            columnScale[j] = maximum;
        }

        for (int k = 0; k < n; k++)
        {
            int pivotRow = k;
            double pivotMagnitude = Math.Abs(a[k, k]);
            for (int i = k + 1; i < n; i++)
            {
                double magnitude = Math.Abs(a[i, k]);
                if (magnitude > pivotMagnitude)
                {
                    pivotMagnitude = magnitude;
                    pivotRow = i;
                }
            }

            double tolerance = 1e-14 * columnScale[k];
            if (pivotMagnitude <= tolerance)
            {
                throw new SingularMatrixException(k);
            }

            if (pivotRow != k)
            {
                for (int j = 0; j < n; j++)
                {
                    (a[k, j], a[pivotRow, j]) = (a[pivotRow, j], a[k, j]);
                }
                (b[k], b[pivotRow]) = (b[pivotRow], b[k]);
            }

            double pivot = a[k, k];
            for (int i = k + 1; i < n; i++)
            {
                double factor = a[i, k] / pivot;
                if (factor == 0)
                {
                    continue;
                }

                a[i, k] = 0;
                for (int j = k + 1; j < n; j++)
                {
                    a[i, j] -= factor * a[k, j];
                }
                b[i] -= factor * b[k];
            }
        }

        var x = new double[n];
        for (int i = n - 1; i >= 0; i--)
        {
            double sum = b[i];
            for (int j = i + 1; j < n; j++)
            {
                sum -= a[i, j] * x[j];
            }
            x[i] = sum / a[i, i];
        }

        for (int i = 0; i < n; i++)
        {
            if (!double.IsFinite(x[i]))
            {
                throw new CircuitSimulationException("求解结果中出现非有限数值，电路可能数值病态。");
            }
        }

        return x;
    }
}
