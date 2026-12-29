public static partial class Workflow
{
    [DeriveAsync]
    public static Verdict Save(Editor editor, Store store, CancellationToken token)
    {
        var step = editor.Begin(token);
        if (!step.TrySend(out var command)) return step.Verdict;
        try
        {
            using var lease = store.Rent();
            var reply = lease.Send(command, token);
            return editor.Complete(command, reply);
        }
        finally
        {
            editor.Interrupted(command);
        }
    }
}
