using Immutive.StateMachines;
using Runner = Immutive.StateMachines.BoundOperation<int, int, int>;

// A different device, current version, journal and witness for each target.
// The shared receiver supports concurrent calls. The limit is a caller policy.
static class Consumer
{
    internal static Operation<int, int, int> Add { get; } = new(
        new(0, (value, delta) => Decision<int, int>.Accept(value + delta, delta), value => value >= 0),
        "add/v1", new(TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), false), Guarantee.AtMostOnce);

    internal static async Task Dispatch(Runner[] targets, Action<int, Execution<int>?> observe,
        CancellationToken token = default, Action<int>? starting = null)
    {
        using var slots = new SemaphoreSlim(8);
        async Task<(int Index, Execution<int>? Result)> Execute(int i)
        {
            await slots.WaitAsync(token);
            try
            {
                // ExecuteAsync includes synchronous journal writes, so run them off the reader.
                return (i, await Task.Run(async () =>
                {
                    starting?.Invoke(i);
                    return await targets[i].ExecuteAsync("A", 0, 1, token);
                }));
            }
            finally { slots.Release(); }
        }

        async Task<(int Index, Execution<int>? Result)> Attempt(int i)
        {
            try { return await Execute(i); }
            catch (LostReply) { return (i, null); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return (i, null); }
        }

        var pending = Enumerable.Range(0, targets.Length).Select(Attempt).ToArray();
        try
        {
            await foreach (var finished in Task.WhenEach(pending))
            {
                var item = await finished;
                observe(item.Index, item.Result);
            }
        }
        finally
        {
            // Never release journal ownership while another call still uses its store.
            await Task.WhenAll(pending);
        }
    }
}

sealed class LostReply : Exception;
