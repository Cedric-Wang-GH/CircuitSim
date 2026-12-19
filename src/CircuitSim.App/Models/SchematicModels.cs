using System.Text.Json.Serialization;

namespace CircuitSim.App.Models;

public enum ComponentVisualType
{
    Resistor,
    Capacitor,
    Inductor,
    VoltageSource,
    CurrentSource,
    Switch,
    Ground,
    Diode,
    Led,
    Npn,
    Pnp,
    Nmos,
    Pmos,
    Ne555,
}

public enum ConnectionPointKind
{
    /// <summary>用户通过“连接点”工具手动放置的连接点。</summary>
    Manual,

    /// <summary>“断开”操作后生成的导线末端端口。</summary>
    Port,
}

/// <summary>原理图上的一个元件（位置、旋转和参数）。</summary>
public sealed class SchematicComponent
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Name { get; set; } = string.Empty;

    public ComponentVisualType Type { get; set; }

    /// <summary>器件型号（如 1N4148、2N2222、NE555）；旧版文件为空。</summary>
    public string Model { get; set; } = string.Empty;

    public double Value { get; set; }

    public double InitialValue { get; set; }

    public bool IsClosed { get; set; } = true;

    public double X { get; set; }

    public double Y { get; set; }

    /// <summary>顺时针旋转角度，取值 0、90、180、270。</summary>
    public int Rotation { get; set; }

    public SchematicComponent Clone() => new()
    {
        Id = Id,
        Name = Name,
        Type = Type,
        Model = Model,
        Value = Value,
        InitialValue = InitialValue,
        IsClosed = IsClosed,
        X = X,
        Y = Y,
        Rotation = Rotation,
    };
}

/// <summary>导线路径上的一个点。</summary>
public sealed class WirePoint
{
    public double X { get; set; }

    public double Y { get; set; }

    public WirePoint()
    {
    }

    public WirePoint(double x, double y)
    {
        X = x;
        Y = y;
    }

    public WirePoint Clone() => new(X, Y);
}

/// <summary>导线上的连接点实体（手动连接点或断开后的端口）。</summary>
public sealed class SchematicConnectionPoint
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public double X { get; set; }

    public double Y { get; set; }

    public ConnectionPointKind Kind { get; set; } = ConnectionPointKind.Manual;

    public SchematicConnectionPoint Clone() => new()
    {
        Id = Id,
        X = X,
        Y = Y,
        Kind = Kind,
    };
}

public enum ProbeKind
{
    Voltage,
    Current,
}

/// <summary>放在导线上的电压/电流探针。</summary>
public sealed class SchematicProbe
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public ProbeKind Kind { get; set; }

    public double X { get; set; }

    public double Y { get; set; }

    /// <summary>探针所在的导线；电压探针放在引脚上时可为空。</summary>
    public string? WireId { get; set; }

    /// <summary>电流探针的参考方向（单位向量，沿导线为 ±X 或 ±Y）。</summary>
    public double DirectionX { get; set; } = 1;

    public double DirectionY { get; set; }

    public SchematicProbe Clone() => new()
    {
        Id = Id,
        Kind = Kind,
        X = X,
        Y = Y,
        WireId = WireId,
        DirectionX = DirectionX,
        DirectionY = DirectionY,
    };
}

/// <summary>
/// 一根导线，由按顺序排列的路径点组成。
/// 路径点（包括拐角）在逻辑上都是连接点；没有圆点的拐角不能删除。
/// </summary>
public sealed class SchematicWire
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public List<WirePoint> Points { get; set; } = new();

    // 以下字段仅用于读取旧版文件（Version 1），保存时不会写出。
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ComponentA { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PinA { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ComponentB { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? PinB { get; set; }

    public SchematicWire Clone() => new()
    {
        Id = Id,
        Points = Points?.Select(point => point.Clone()).ToList() ?? new List<WirePoint>(),
        ComponentA = ComponentA,
        PinA = PinA,
        ComponentB = ComponentB,
        PinB = PinB,
    };
}

public sealed class SchematicDocument
{
    public int Version { get; set; } = 3;

    public List<SchematicComponent> Components { get; set; } = new();

    public List<SchematicWire> Wires { get; set; } = new();

    public List<SchematicConnectionPoint> ConnectionPoints { get; set; } = new();

    public List<SchematicProbe> Probes { get; set; } = new();

    public SchematicDocument Clone() => new()
    {
        Version = Version,
        Components = Components.Select(component => component.Clone()).ToList(),
        Wires = Wires.Select(wire => wire.Clone()).ToList(),
        ConnectionPoints = ConnectionPoints.Select(point => point.Clone()).ToList(),
        Probes = Probes.Select(probe => probe.Clone()).ToList(),
    };

    /// <summary>用另一份文档的内容覆盖当前对象，保持当前对象引用不变。</summary>
    public void CopyFrom(SchematicDocument source)
    {
        Version = source.Version;
        Components = source.Components.Select(component => component.Clone()).ToList();
        Wires = source.Wires.Select(wire => wire.Clone()).ToList();
        ConnectionPoints = source.ConnectionPoints.Select(point => point.Clone()).ToList();
        Probes = source.Probes.Select(probe => probe.Clone()).ToList();
    }
}
