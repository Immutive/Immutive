using Node = Shared<Line>.Node;
using Branch = Shared<Line>.Branch;
using Page = Shared<Line>.Page;

internal interface IChanges
{
    void Compare(Line before, Line after);
}

internal static class Changes
{
    // No index, edit log, enumerable or closure. The stack follows the tree depth.
    internal static void Visit<T>(Shared<Line> old, Shared<Line> next, ref T visitor) where T : IChanges
    {
        if (old.Count != next.Count) throw new ArgumentException("Different lengths");
        Walk(old.Root, next.Root, ref visitor);
    }

    private static void Walk<T>(Node old, Node next, ref T visitor) where T : IChanges
    {
        if (ReferenceEquals(old, next)) return;
        if (old is Branch a)
        {
            var b = (Branch)next;
            Walk(a.Left, b.Left, ref visitor);
            Walk(a.Right, b.Right, ref visitor);
            return;
        }
        var x = (Page)old;
        var y = (Page)next;
        int edit = x.SingleEdit(y);
        if (edit >= 0) visitor.Compare(x[edit], y[edit]);
        else for (int i = 0; i < x.Count; i++) visitor.Compare(x[i], y[i]);
    }
}
