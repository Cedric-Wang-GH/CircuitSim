using CircuitSim.App.Models;

namespace CircuitSim.App.Services;

/// <summary>基于文档快照的撤销栈（不提供重做）。</summary>
public sealed class DocumentHistory
{
    private readonly Stack<SchematicDocument> _snapshots = new();

    public int Count => _snapshots.Count;

    public void Record(SchematicDocument document) => _snapshots.Push(document.Clone());

    public void RecordSnapshot(SchematicDocument snapshot) => _snapshots.Push(snapshot.Clone());

    public bool TryUndo(out SchematicDocument document)
    {
        if (_snapshots.Count == 0)
        {
            document = null!;
            return false;
        }
        document = _snapshots.Pop();
        return true;
    }

    public void Clear() => _snapshots.Clear();
}
