using CircuitSim.Core;
using Xunit;

namespace CircuitSim.Core.Tests;

public class SolverTests
{
    private static void AssertClose(double expected, double actual, double tolerance = 1e-8)
    {
        double difference = Math.Abs(expected - actual);
        Assert.True(
            difference <= tolerance,
            $"期望值 {expected:G12}，实际值 {actual:G12}，差值 {difference:G4}，容差 {tolerance:G4}。");
    }

    private static OperatingPoint RunDc(CircuitNetlist circuit)
    {
        var result = CircuitSolver.Simulate(circuit, new SimulationSettings { Analysis = AnalysisKind.DcOperatingPoint });
        Assert.NotNull(result.OperatingPoint);
        return result.OperatingPoint!;
    }

    private static TransientSolution RunTransient(
        CircuitNetlist circuit,
        double step,
        double stop,
        IntegrationMethod method = IntegrationMethod.Trapezoidal,
        bool computeDc = false)
    {
        var settings = new SimulationSettings
        {
            Analysis = AnalysisKind.Transient,
            StepSize = step,
            StopTime = stop,
            Method = method,
            ComputeDcOperatingPoint = computeDc,
        };
        var result = CircuitSolver.Simulate(circuit, settings);
        Assert.NotNull(result.Transient);
        return result.Transient!;
    }

    [Fact]
    public void VoltageDivider_ProducesHalfSourceVoltage()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", 10);
        circuit.AddResistor("R1", "in", "out", 1000);
        circuit.AddResistor("R2", "out", "0", 1000);

        var op = RunDc(circuit);

        AssertClose(10, op.NodeVoltages["in"]);
        AssertClose(5, op.NodeVoltages["out"]);
        AssertClose(-0.005, op.ElementCurrents["V1"]);
        AssertClose(0.005, op.ElementCurrents["R1"]);
        AssertClose(0.005, op.ElementCurrents["R2"]);
    }

    [Fact]
    public void CurrentSourceDrivingResistor_ProducesExpectedVoltage()
    {
        var circuit = new CircuitNetlist();
        circuit.AddCurrentSource("I1", "0", "out", 0.001);
        circuit.AddResistor("R1", "out", "0", 1000);

        var op = RunDc(circuit);

        AssertClose(1, op.NodeVoltages["out"]);
        AssertClose(0.001, op.ElementCurrents["I1"]);
        AssertClose(0.001, op.ElementCurrents["R1"]);
    }

    [Fact]
    public void VoltageSourceAndCurrentSource_AreSolvedTogether()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "a", "0", 10);
        circuit.AddResistor("R1", "a", "b", 1000);
        circuit.AddCurrentSource("I1", "0", "b", 0.002);
        circuit.AddResistor("R2", "b", "0", 1000);

        var op = RunDc(circuit);

        AssertClose(6, op.NodeVoltages["b"]);
        AssertClose(0.004, op.ElementCurrents["R1"]);
        AssertClose(0.006, op.ElementCurrents["R2"]);
        AssertClose(0.002, op.ElementCurrents["I1"]);
    }

    [Fact]
    public void Inductor_IsShortInDcOperatingPoint()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", 10);
        circuit.AddResistor("R1", "in", "out", 1000);
        circuit.AddInductor("L1", "out", "0", 1.0);

        var op = RunDc(circuit);

        AssertClose(0, op.NodeVoltages["out"]);
        AssertClose(0.01, op.ElementCurrents["L1"]);
        AssertClose(0.01, op.ElementCurrents["R1"]);
        AssertClose(-0.01, op.ElementCurrents["V1"]);
    }

    [Fact]
    public void Capacitor_IsOpenInDcOperatingPoint()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", 10);
        circuit.AddResistor("R1", "in", "0", 1000);
        circuit.AddCapacitor("C1", "in", "0", 1e-6);

        var op = RunDc(circuit);

        AssertClose(10, op.NodeVoltages["in"]);
        AssertClose(0, op.ElementCurrents["C1"]);
        AssertClose(-0.01, op.ElementCurrents["V1"]);
    }

    [Fact]
    public void Switch_ClosedAndOpen_ChangeNodeVoltage()
    {
        var closed = new CircuitNetlist();
        closed.AddVoltageSource("V1", "in", "0", 10);
        closed.AddResistor("R1", "in", "out", 1000);
        closed.AddSwitch("S1", "out", "0", closed: true);
        var closedOp = RunDc(closed);
        AssertClose(0, closedOp.NodeVoltages["out"], 1e-4);

        var open = new CircuitNetlist();
        open.AddVoltageSource("V1", "in", "0", 10);
        open.AddResistor("R1", "in", "out", 1000);
        open.AddSwitch("S1", "out", "0", closed: false);
        var openOp = RunDc(open);
        AssertClose(10, openOp.NodeVoltages["out"], 1e-3);
    }

    [Fact]
    public void RcCharging_WithInitialConditions_MatchesAnalyticalSolution()
    {
        const double source = 5;
        const double r = 1000;
        const double c = 1e-6;
        double tau = r * c;
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", source);
        circuit.AddResistor("R1", "in", "out", r);
        circuit.AddCapacitor("C1", "out", "0", c, 0);

        var transient = RunTransient(circuit, 1e-5, 5e-3);

        Assert.True(transient.UsedInitialConditions);
        AssertClose(0, transient.NodeVoltages["out"][0], 1e-9);
        AssertClose(source * (1 - Math.Exp(-0.001 / tau)), transient.NodeVoltages["out"][100], 0.02);
        AssertClose(source, transient.NodeVoltages["out"][^1], 0.05);
    }

    [Fact]
    public void RcDischarge_FromInitialCapacitorVoltage_MatchesAnalyticalSolution()
    {
        const double r = 1000;
        const double c = 1e-6;
        const double initialVoltage = 2;
        double tau = r * c;
        var circuit = new CircuitNetlist();
        circuit.AddCapacitor("C1", "out", "0", c, initialVoltage);
        circuit.AddResistor("R1", "out", "0", r);

        var transient = RunTransient(circuit, 1e-5, 5e-3);

        AssertClose(initialVoltage, transient.NodeVoltages["out"][0], 1e-9);
        AssertClose(initialVoltage * Math.Exp(-0.001 / tau), transient.NodeVoltages["out"][100], 0.01);
        AssertClose(0, transient.NodeVoltages["out"][^1], 0.02);
    }

    [Fact]
    public void RlCurrentRise_WithInitialConditions_MatchesAnalyticalSolution()
    {
        const double source = 5;
        const double r = 1000;
        const double l = 1.0;
        double tau = l / r;
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", source);
        circuit.AddResistor("R1", "in", "out", r);
        circuit.AddInductor("L1", "out", "0", l, 0);

        var transient = RunTransient(circuit, 1e-5, 5e-3);

        AssertClose(0, transient.ElementCurrents["L1"][0], 1e-9);
        AssertClose(source / r * (1 - Math.Exp(-0.001 / tau)), transient.ElementCurrents["L1"][100], 5e-5);
        AssertClose(source / r, transient.ElementCurrents["L1"][^1], 5e-5);
    }

    [Fact]
    public void Transient_WithDcOperatingPoint_StartsWithSteadyState()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", 5);
        circuit.AddResistor("R1", "in", "out", 1000);
        circuit.AddCapacitor("C1", "out", "0", 1e-6);

        var transient = RunTransient(circuit, 1e-5, 1e-3, computeDc: true);

        Assert.False(transient.UsedInitialConditions);
        AssertClose(5, transient.NodeVoltages["out"][0], 1e-9);
        AssertClose(5, transient.NodeVoltages["out"][^1], 1e-9);
        AssertClose(0, transient.ElementCurrents["C1"][^1], 1e-9);
    }

    [Fact]
    public void RcCharging_BackwardEuler_IsStableAndAccurate()
    {
        const double source = 5;
        const double r = 1000;
        const double c = 1e-6;
        double tau = r * c;
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", source);
        circuit.AddResistor("R1", "in", "out", r);
        circuit.AddCapacitor("C1", "out", "0", c, 0);

        var transient = RunTransient(circuit, 1e-5, 5e-3, IntegrationMethod.BackwardEuler);

        AssertClose(source * (1 - Math.Exp(-0.001 / tau)), transient.NodeVoltages["out"][100], 0.02);
        AssertClose(source, transient.NodeVoltages["out"][^1], 0.05);
    }

    [Fact]
    public void Transient_StopTimeNotMultipleOfStep_EndsExactlyAtStopTime()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", 1);
        circuit.AddResistor("R1", "in", "0", 1000);

        var transient = RunTransient(circuit, 3e-4, 1e-3);

        Assert.Equal(5, transient.TimePoints.Length);
        AssertClose(0, transient.TimePoints[0], 1e-15);
        AssertClose(1e-3, transient.TimePoints[^1], 1e-12);
    }

    [Fact]
    public void RlTransient_WithParsedEngineeringStep_DoesNotCreateTinyFinalStep()
    {
        const double source = 5;
        const double r = 1000;
        const double l = 1.0;
        double step = 10 * 1e-6; // 与界面把 "10u" 解析后得到的双精度值一致
        double stop = 5e-3;
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", source);
        circuit.AddResistor("R1", "in", "out", r);
        circuit.AddInductor("L1", "out", "0", l, 0);

        var transient = RunTransient(circuit, step, stop);

        AssertClose(stop, transient.TimePoints[^1], 1e-12);
        AssertClose(source / r, transient.ElementCurrents["L1"][^1], 5e-5);
        double minimumStep = double.MaxValue;
        for (int i = 1; i < transient.TimePoints.Length; i++)
        {
            minimumStep = Math.Min(minimumStep, transient.TimePoints[i] - transient.TimePoints[i - 1]);
        }
        Assert.True(
            minimumStep > step * 0.9,
            $"出现了异常小的时间步：{minimumStep:G6}（设定步长 {step:G6}）。");
    }
}
