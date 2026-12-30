using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("IndexedCrash")]
[assembly: InternalsVisibleTo("IndexedCost")]
[assembly: InternalsVisibleTo("IndexedScale")]
[assembly: InternalsVisibleTo("GroupCrash")]
[assembly: InternalsVisibleTo("GroupCost")]
[assembly: InternalsVisibleTo("GroupEdges")]
[assembly: InternalsVisibleTo("Isolation")]

namespace Immutive.StateMachines;

public sealed partial class OperationJournal<TState, TInput, TEffect>
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    private IndexedStore<TState, TInput, TEffect>? indexed;
    private readonly IndexedPair? group;

    internal OperationJournal(IndexedPair group, IndexedStore<TState, TInput, TEffect> store)
        : this(store.Resource, store.Current.State)
    {
        this.group = group;
        gate = group.Gate;
        indexed = store;
    }

    /// <summary>Create a new indexed journal and its separately protected freshness record.
    /// Both paths must be new, on a local filesystem supporting SQLite atomic multi-file
    /// transactions. This experimental adapter requires Linux with libsqlite3.so.0.</summary>
    public static OperationJournal<TState, TInput, TEffect> CreateIndexed(
        string path, string witnessPath, string resourceId, TState initial) =>
        AttachIndexed(IndexedStore<TState, TInput, TEffect>.Create(path, witnessPath, resourceId, initial));

    /// <summary>Check the current head against the protected witness and open without replaying
    /// history. Never restore the witness from the same backup as the journal. Old receipts
    /// are checked on demand. Use stable, exclusive paths and keep SQLite recovery files intact.</summary>
    public static OperationJournal<TState, TInput, TEffect> OpenIndexed(
        string path, string witnessPath, string resourceId, TState initial) =>
        AttachIndexed(IndexedStore<TState, TInput, TEffect>.Open(path, witnessPath, resourceId, initial));

    private static OperationJournal<TState, TInput, TEffect> AttachIndexed(IndexedStore<TState, TInput, TEffect> store) =>
        new(store.Resource, store.Current.State)
        {
            current = store.Current,
            indexed = store,
            close = store.Dispose
        };

    internal IndexedStore<TState, TInput, TEffect> Storage => indexed!;
}

// Instrumentation for the spike's separate test processes. No callbacks are installed by default.
internal static class IndexedFaults
{
    internal static Action<string>? OnPhase { get; set; }
}
