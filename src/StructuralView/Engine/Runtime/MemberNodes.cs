using System.Runtime.ExceptionServices;

namespace Immutive.StructuralView.Engine;

// Object members already have a shared layout. A row can use the same column
// slots as Read and Compare without a pair of per-row closures and page tables.
internal sealed class MemberNodes : DeferredItems<StructureNode>
{
    private readonly MemberLayout layout;
    private readonly int row;
    private ITypedColumn[]? columns;
    private Func<int, StructureNode>? read;
    private object?[]? slots;
    private int remaining;
    private static readonly object Evaluating = new();

    private MemberNodes(MemberLayout layout, int row = 0) : base(layout.Members.Length)
    {
        this.layout = layout;
        remaining = layout.Members.Length;
        this.row = row;
    }

    internal static DeferredItems<StructureNode> CreateRow(MemberLayout layout, ITypedColumn[] columns, int row)
        => columns.Length <= 64 ? new MemberNodes(layout,row) { columns = columns.Length == 0 ? null : columns }
            : WideRow(layout,columns,row);

    private static DeferredInspectionList<StructureNode> WideRow(MemberLayout layout, ITypedColumn[] columns, int row)
        => Wide(layout, i => columns[i].Node(row));

    internal static DeferredItems<StructureNode> Create(MemberLayout layout, Func<int, StructureNode> read)
    {
        int count = layout.Members.Length;
        if (count <= 64) return new MemberNodes(layout) { read = count == 0 ? null : read };
        return Wide(layout,read);
    }

    private static DeferredInspectionList<StructureNode> Wide(MemberLayout layout, Func<int,StructureNode> read)
        => new(layout.Members.Length, i => Validate(layout,i,read(i)));

    private static StructureNode Validate(MemberLayout layout, int index, StructureNode node)
        => layout.Members[index].Equals(node.Segment)
            ? node : throw new ArgumentException("Invalid deferred member identity.");

    public override StructureNode this[int index]
    {
        get
        {
            if (Volatile.Read(ref slots) is { } items && Volatile.Read(ref items[index]) is StructureNode node)
                return node;
            return Resolve(index);
        }
    }

    private StructureNode Resolve(int index)
    {
        // As for a single page, nested reads may enter a different slot.
        // The list is private storage behind ResultArray, never exposed to callers.
        lock (this)
        {
            if ((uint)index >= (uint)Count) throw new IndexOutOfRangeException();
            if (slots is null) Volatile.Write(ref slots, new object?[Count]);
            ref object? slot = ref slots[index];
            if (slot is StructureNode node) return node;
            if (slot is ExceptionDispatchInfo error) error.Throw();
            if (slot is not null) throw new InvalidOperationException("Reentrant deferred slot evaluation.");
            slot = Evaluating;
            try
            {
                var child = columns is null ? read!(index) : columns[index].Node(row);
                var result = Validate(layout,index,child);
                Volatile.Write(ref slot,result);
                return result;
            }
            catch (Exception ex)
            {
                slot = ExceptionDispatchInfo.Capture(ex);
                throw;
            }
            finally
            {
                // A completed row must not keep the entire source alive.
                if (--remaining == 0)
                {
                    columns = null;
                    read = null;
                }
            }
        }
    }
}
