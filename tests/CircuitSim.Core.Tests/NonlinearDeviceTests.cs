using CircuitSim.Core;
using Xunit;

namespace CircuitSim.Core.Tests;

public class NonlinearDeviceTests
{
    private static OperatingPoint RunDc(CircuitNetlist circuit)
    {
        var result = CircuitSolver.Simulate(
            circuit,
            new SimulationSettings { Analysis = AnalysisKind.DcOperatingPoint });
        Assert.NotNull(result.OperatingPoint);
        return result.OperatingPoint!;
    }

    private static void AssertClose(double expected, double actual, double tolerance)
    {
        double difference = Math.Abs(expected - actual);
        Assert.True(
            difference <= tolerance,
            $"期望值 {expected:G12}，实际值 {actual:G12}，差值 {difference:G4}，容差 {tolerance:G4}。");
    }

    [Fact]
    public void Diode_WithSeriesResistor_HasForwardDropAndKcl()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "in", "0", 5);
        circuit.AddResistor("R1", "in", "anode", 1000);
        var diode = circuit.AddDiode("D1", "anode", "0");
        diode.SaturationCurrent = 2.52e-9;
        diode.IdealityFactor = 1.752;

        var op = RunDc(circuit);

        double anode = op.NodeVoltages["anode"];
        Assert.InRange(anode, 0.5, 0.85);
        double current = op.ElementCurrents["D1"];
        Assert.True(current > 0, $"二极管电流应为正，实际为 {current}。");
        AssertClose((5 - anode) / 1000, current, 1e-6);
    }

    [Fact]
    public void Led_HasLargerForwardVoltageThanSiliconDiode()
    {
        var ledCircuit = new CircuitNetlist();
        ledCircuit.AddVoltageSource("V1", "in", "0", 5);
        ledCircuit.AddResistor("R1", "in", "anode", 1000);
        var led = ledCircuit.AddLed("LED1", "anode", "0");
        led.SaturationCurrent = 1e-20;
        led.IdealityFactor = 2.0;

        var op = RunDc(ledCircuit);

        Assert.InRange(op.NodeVoltages["anode"], 1.6, 2.8);
        AssertClose((5 - op.NodeVoltages["anode"]) / 1000, op.ElementCurrents["LED1"], 1e-6);
    }

    [Fact]
    public void Npn_CommonEmitter_IsInForwardActiveRegion()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "vcc", "0", 5);
        circuit.AddResistor("RC", "vcc", "c", 1000);
        circuit.AddResistor("RB", "vcc", "b", 470000);
        var transistor = circuit.AddBjt("Q1", ElementType.Npn, "c", "b", "0");
        transistor.SaturationCurrent = 1.434e-14;
        transistor.BetaForward = 200;
        transistor.BetaReverse = 2;

        var op = RunDc(circuit);

        double vb = op.NodeVoltages["b"];
        double vc = op.NodeVoltages["c"];
        Assert.InRange(vb, 0.5, 0.85);
        Assert.InRange(vc, 1.5, 4.8);
        double collectorCurrent = op.ElementCurrents["Q1"];
        double baseCurrent = (5 - vb) / 470000;
        Assert.True(collectorCurrent > 0, $"NPN 集电极电流应为正，实际为 {collectorCurrent}。");
        Assert.True(baseCurrent > 0);
        double gain = collectorCurrent / baseCurrent;
        Assert.InRange(gain, 50, 400);
    }

    [Fact]
    public void Pnp_CommonEmitter_IsInForwardActiveRegion()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "vcc", "0", 5);
        circuit.AddResistor("RE", "vcc", "e", 1000);
        circuit.AddResistor("RB", "b", "0", 470000);
        circuit.AddResistor("RC", "c", "0", 1000);
        var transistor = circuit.AddBjt("Q1", ElementType.Pnp, "c", "b", "e");
        transistor.SaturationCurrent = 1.434e-14;
        transistor.BetaForward = 150;
        transistor.BetaReverse = 2;

        var op = RunDc(circuit);

        double vb = op.NodeVoltages["b"];
        double ve = op.NodeVoltages["e"];
        double vc = op.NodeVoltages["c"];
        Assert.InRange(ve - vb, 0.5, 0.85);
        Assert.True(vb > vc, $"PNP 应处于放大区：Vb={vb}，Vc={vc}。");
        Assert.True(op.ElementCurrents["Q1"] < 0, "PNP 集电极参考电流应为负。");
    }

    [Fact]
    public void Nmos_IsCutOffBelowThreshold_AndConductsAboveThreshold()
    {
        var offCircuit = new CircuitNetlist();
        offCircuit.AddVoltageSource("VDD", "vdd", "0", 5);
        offCircuit.AddResistor("R1", "vdd", "d", 1000);
        offCircuit.AddVoltageSource("VG", "g", "0", 1);
        var off = offCircuit.AddMosfet("M1", ElementType.Nmos, "d", "g", "0");
        off.ThresholdVoltage = 2;
        off.Transconductance = 0.05;
        off.ChannelLengthModulation = 0.02;

        var offOp = RunDc(offCircuit);
        Assert.InRange(offOp.NodeVoltages["d"], 4.9, 5.01);

        var onCircuit = new CircuitNetlist();
        onCircuit.AddVoltageSource("VDD", "vdd", "0", 5);
        onCircuit.AddResistor("R1", "vdd", "d", 1000);
        onCircuit.AddVoltageSource("VG", "g", "0", 5);
        var on = onCircuit.AddMosfet("M1", ElementType.Nmos, "d", "g", "0");
        on.ThresholdVoltage = 2;
        on.Transconductance = 0.05;
        on.ChannelLengthModulation = 0.02;

        var onOp = RunDc(onCircuit);
        Assert.True(onOp.NodeVoltages["d"] < 1, $"NMOS 导通后漏极电压应下降，实际为 {onOp.NodeVoltages["d"]}。");
        Assert.True(onOp.ElementCurrents["M1"] > 0.001);
    }

    [Fact]
    public void Pmos_ConductsWhenGateIsBelowSource()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("VDD", "vdd", "0", 5);
        circuit.AddVoltageSource("VG", "g", "0", 0);
        circuit.AddResistor("R1", "d", "0", 1000);
        var transistor = circuit.AddMosfet("M1", ElementType.Pmos, "d", "g", "vdd");
        transistor.ThresholdVoltage = 2;
        transistor.Transconductance = 0.02;
        transistor.ChannelLengthModulation = 0.02;

        var op = RunDc(circuit);

        Assert.True(op.NodeVoltages["d"] > 4, $"PMOS 导通后漏极应接近电源电压，实际为 {op.NodeVoltages["d"]}。");
        Assert.True(op.ElementCurrents["M1"] < 0, "PMOS 漏极参考电流应为负。");
    }

    [Fact]
    public void Ne555_Astable_OscillatesOutputBetweenRails()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("VCC", "vcc", "0", 5);
        circuit.AddResistor("R1", "vcc", "disch", 1000);
        circuit.AddResistor("R2", "disch", "cap", 10000);
        circuit.AddCapacitor("C1", "cap", "0", 10e-9);
        circuit.AddResistor("RLOAD", "out", "0", 10000);
        circuit.AddNe555(
            "U1",
            ground: "0",
            trigger: "cap",
            output: "out",
            reset: "vcc",
            control: "ctrl",
            threshold: "cap",
            discharge: "disch",
            supply: "vcc");

        var result = CircuitSolver.Simulate(
            circuit,
            new SimulationSettings
            {
                Analysis = AnalysisKind.Transient,
                StepSize = 1e-6,
                StopTime = 600e-6,
                Method = IntegrationMethod.BackwardEuler,
                ComputeDcOperatingPoint = false,
            });

        var transient = result.Transient;
        Assert.NotNull(transient);
        double[] output = transient!.NodeVoltages["out"];
        double[] capacitor = transient.NodeVoltages["cap"];
        Assert.True(output.Max() > 4, $"555 输出高电平过低：{output.Max()}。");
        Assert.True(output.Min() < 0.5, $"555 输出低电平过高：{output.Min()}。");
        Assert.True(capacitor.Max() > 3.0, $"电容最高电压过低：{capacitor.Max()}。");
        Assert.True(capacitor.Min() < 2.0, $"电容最低电压过高：{capacitor.Min()}。");

        int transitions = 0;
        for (int i = 1; i < output.Length; i++)
        {
            bool beforeHigh = output[i - 1] > 2.5;
            bool afterHigh = output[i] > 2.5;
            if (beforeHigh != afterHigh)
            {
                transitions++;
            }
        }
        Assert.True(transitions >= 2, $"555 输出未产生振荡，跳变次数：{transitions}。");
    }
}
