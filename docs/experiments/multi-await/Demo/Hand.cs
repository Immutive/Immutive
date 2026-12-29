// Handwritten controls use the same rules, timing of transitions and port as the other lanes.
internal static class Hand
{
    public static Verdict Save(Editor editor, Store store, CancellationToken token)
    {
        if (!editor.TryBegin(token, out var request, out var error)) return error;
        try
        {
            Snapshot stock;
            using (var read = store.OpenRead(token))
            {
                stock = read.Read(token);
            }
            if (!editor.Plan(request, stock, token, out var write, out error)) return error;
            using (var session = store.OpenWrite(token))
            {
                if (!editor.TryDispatch(write, token, out error)) return error;
                var result = session.Commit(write, token);
                return editor.Complete(write, result);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !editor.Dispatched)
        {
            return editor.Cancelled();
        }
        finally { editor.End(); }
    }

    public static async ValueTask<Verdict> SaveAsync(Editor editor, Store store, CancellationToken token)
    {
        if (!editor.TryBegin(token, out var request, out var error)) return error;
        try
        {
            Snapshot stock;
            await using (var read = await store.OpenReadAsync(token))
            {
                stock = await read.ReadAsync(token);
            }
            if (!editor.Plan(request, stock, token, out var write, out error)) return error;
            await using (var session = await store.OpenWriteAsync(token))
            {
                if (!editor.TryDispatch(write, token, out error)) return error;
                var result = await session.CommitAsync(write, token);
                return editor.Complete(write, result);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !editor.Dispatched)
        {
            return editor.Cancelled();
        }
        finally { editor.End(); }
    }
}
