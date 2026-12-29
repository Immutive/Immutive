// Independent hand-written control flow. All variants share the same state transitions.
internal static class Hand
{
    public static Verdict Save(Editor editor, Store store, CancellationToken token)
    {
        var plan = editor.Begin(token);
        if (!plan.TrySend(out var request)) return plan.Verdict;
        try
        {
            using var owned = store.Rent();
            var result = owned.Send(request, token);
            return editor.Complete(request, result);
        }
        finally { editor.Interrupted(request); }
    }

    public static async ValueTask<Verdict> SaveAsync(Editor editor, Store store, CancellationToken token)
    {
        var plan = editor.Begin(token);
        if (!plan.TrySend(out var request)) return plan.Verdict;
        try
        {
            await using var owned = store.Rent();
            var result = await owned.SendAsync(request, token);
            return editor.Complete(request, result);
        }
        finally { editor.Interrupted(request); }
    }
}
