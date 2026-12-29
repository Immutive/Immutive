public static partial class Workflow
{
    [DeriveAsync]
    public static Verdict Save(Editor editor, Store store, CancellationToken token)
    {
        if (!editor.TryBegin(token, out var intent, out var stop)) return stop;
        try
        {
            Snapshot snapshot;
            using (var reader = store.OpenRead(token))
            {
                snapshot = reader.Read(token);
            }
            if (!editor.Plan(intent, snapshot, token, out var change, out stop)) return stop;
            using (var writer = store.OpenWrite(token))
            {
                if (!editor.TryDispatch(change, token, out stop)) return stop;
                var receipt = writer.Commit(change, token);
                return editor.Complete(change, receipt);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !editor.Dispatched)
        {
            return editor.Cancelled();
        }
        finally { editor.End(); }
    }
}
