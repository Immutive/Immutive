namespace Immutive.StructuralView.Engine;

// Share the same mutable struct visitor through typed callbacks.
internal sealed class ValueAdapter<TSink>(TSink sink) : IValueVisitor where TSink : struct, IValueVisitor
{
    internal TSink Sink = sink;
    bool IValueVisitor.Enter(in VisitPath path, GroupKind kind) => Sink.Enter(path, kind);
    bool IValueVisitor.Leave(in VisitPath path, GroupKind kind) => Sink.Leave(path, kind);
    bool IValueVisitor.Value<T>(in VisitPath path, T value) => Sink.Value(path, value);
}

internal sealed class ChangeAdapter<TSink>(TSink sink) : IChangeVisitor where TSink : struct, IChangeVisitor
{
    internal TSink Sink = sink;
    bool IChangeVisitor.Structural(Change change) => Sink.Structural(change);
    bool IChangeVisitor.Modified<T>(in VisitPath path,T before,T after) => Sink.Modified(path,before,after);
}
