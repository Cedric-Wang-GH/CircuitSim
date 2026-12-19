using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using CircuitSim.App.Models;

namespace CircuitSim.App.Services;

/// <summary>原理图文档的 JSON 存取（含旧版 Ver.1 导线迁移）。</summary>
public static class SchematicFileService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static void Save(SchematicDocument document, string path)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Version = 3;
        foreach (var wire in document.Wires)
        {
            wire.ComponentA = null;
            wire.PinA = null;
            wire.ComponentB = null;
            wire.PinB = null;
        }
        string json = JsonSerializer.Serialize(document, Options);
        File.WriteAllText(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static SchematicDocument Load(string path)
    {
        string json = File.ReadAllText(path, Encoding.UTF8);
        var document = JsonSerializer.Deserialize<SchematicDocument>(json, Options)
                       ?? throw new InvalidDataException("文件内容不是有效的电路文件。");
        document.Components ??= new List<SchematicComponent>();
        document.Wires ??= new List<SchematicWire>();
        document.ConnectionPoints ??= new List<SchematicConnectionPoint>();
        document.Probes ??= new List<SchematicProbe>();
        MigrateLegacyWires(document);
        document.Version = 3;
        return document;
    }

    private static void MigrateLegacyWires(SchematicDocument document)
    {
        var componentsById = document.Components.ToDictionary(component => component.Id, StringComparer.Ordinal);
        foreach (var wire in document.Wires)
        {
            wire.Points ??= new List<WirePoint>();
            if (wire.Points.Count < 2 &&
                wire.ComponentA is not null &&
                wire.ComponentB is not null &&
                wire.PinA is not null &&
                wire.PinB is not null)
            {
                if (!componentsById.TryGetValue(wire.ComponentA, out var componentA) ||
                    !componentsById.TryGetValue(wire.ComponentB, out var componentB))
                {
                    throw new InvalidDataException("旧版导线引用了不存在的元件。");
                }
                int pinCountA = ComponentGeometry.PinCount(componentA.Type);
                int pinCountB = ComponentGeometry.PinCount(componentB.Type);
                if (wire.PinA.Value < 0 || wire.PinA.Value >= pinCountA ||
                    wire.PinB.Value < 0 || wire.PinB.Value >= pinCountB)
                {
                    throw new InvalidDataException("旧版导线引用了不存在的引脚。");
                }

                Point start = ComponentGeometry.GetPinWorld(componentA, wire.PinA.Value);
                Point end = ComponentGeometry.GetPinWorld(componentB, wire.PinB.Value);
                var points = ComponentGeometry.RouteWire(start, end);
                SchematicGeometry.SetPoints(wire, SchematicGeometry.Normalize(points));
            }

            wire.ComponentA = null;
            wire.PinA = null;
            wire.ComponentB = null;
            wire.PinB = null;
        }
    }
}
