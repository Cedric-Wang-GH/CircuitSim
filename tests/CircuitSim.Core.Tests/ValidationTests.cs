using CircuitSim.Core;
using Xunit;

namespace CircuitSim.Core.Tests;

public class ValidationTests
{
    [Fact]
    public void FloatingNode_ThrowsTopologyExceptionWithNodeName()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "a", "0", 1);
        circuit.AddResistor("R1", "x", "y", 1000);

        var exception = Assert.Throws<CircuitTopologyException>(
            () => CircuitSolver.Simulate(circuit, new SimulationSettings()));

        Assert.Contains("x", exception.Message);
        Assert.Contains("y", exception.Message);
    }

    [Fact]
    public void DuplicateElementNames_ThrowValidationException()
    {
        var circuit = new CircuitNetlist();
        circuit.AddResistor("R1", "a", "0", 1000);
        circuit.AddResistor("R1", "a", "0", 2000);

        Assert.Throws<CircuitValidationException>(
            () => CircuitSolver.Simulate(circuit, new SimulationSettings()));
    }

    [Fact]
    public void NegativeResistance_ThrowsValidationException()
    {
        var circuit = new CircuitNetlist();
        circuit.AddResistor("R1", "a", "0", -1000);

        Assert.Throws<CircuitValidationException>(
            () => CircuitSolver.Simulate(circuit, new SimulationSettings()));
    }

    [Fact]
    public void ElementConnectedToItself_ThrowsValidationException()
    {
        var circuit = new CircuitNetlist();
        circuit.AddResistor("R1", "a", "a", 1000);

        Assert.Throws<CircuitValidationException>(
            () => CircuitSolver.Simulate(circuit, new SimulationSettings()));
    }

    [Fact]
    public void ParallelVoltageSources_ThrowSimulationException()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "a", "0", 5);
        circuit.AddVoltageSource("V2", "a", "0", 10);

        Assert.Throws<CircuitSimulationException>(
            () => CircuitSolver.Simulate(circuit, new SimulationSettings()));
    }

    [Fact]
    public void InvalidTransientSettings_ThrowValidationException()
    {
        var circuit = new CircuitNetlist();
        circuit.AddVoltageSource("V1", "a", "0", 1);
        circuit.AddResistor("R1", "a", "0", 1000);

        Assert.Throws<CircuitValidationException>(
            () => CircuitSolver.Simulate(
                circuit,
                new SimulationSettings { Analysis = AnalysisKind.Transient, StepSize = 0, StopTime = 1 }));

        Assert.Throws<CircuitValidationException>(
            () => CircuitSolver.Simulate(
                circuit,
                new SimulationSettings { Analysis = AnalysisKind.Transient, StepSize = 1e-3, StopTime = -1 }));
    }

    [Fact]
    public void EmptyCircuit_ThrowsValidationException()
    {
        Assert.Throws<CircuitValidationException>(
            () => CircuitSolver.Simulate(new CircuitNetlist(), new SimulationSettings()));
    }
}
