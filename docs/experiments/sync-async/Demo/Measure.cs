using System.Diagnostics;
using System.Globalization;

internal static class Measure
{
    static async ValueTask Batch(int process, int round, Mode mode, Variant variant, int count)
    {
        var editor = new Editor();
        var store = new Store { Pause = mode == Mode.Paused };
        int thread = Environment.CurrentManagedThreadId;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++)
        {
            editor.Edit(29 + (i & 1));
            Verdict result;
            if (mode == Mode.Sync)
                result = Routes.Sync(variant, editor, store, default);
            else
            {
                var pending = Routes.Async(variant, editor, store, default);
                if (mode == Mode.Paused)
                {
                    if (pending.IsCompleted || !store.Waiting) throw new Exception("did not suspend");
                    store.Resume();
                }
                if (!pending.IsCompletedSuccessfully) throw new Exception("completion was not inline");
                result = await pending;
            }
            if (result != Verdict.Saved) throw new Exception("operation rejected");
        }
        long ticks = Stopwatch.GetTimestamp() - start;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (thread != Environment.CurrentManagedThreadId || store.Sends != count || store.Rents != count ||
            store.Returns != count || store.InUse || store.Saved != 30 || editor.Confirmed != 30 ||
            editor.Active || editor.Pending.Id.Value != count)
            throw new Exception("invalid batch");
        if (round < 0) return;
        double ns = 1e9 / Stopwatch.Frequency;
        Console.WriteLine($"{process},{round},{mode.ToString().ToLowerInvariant()},{variant.ToString().ToLowerInvariant()},{count},{ticks * ns:F0},{allocated},{store.HeldTicks * ns:F0}");
    }

    public static async Task Run(int process)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var random = new Random(332 + process);
        var modes = Enum.GetValues<Mode>();
        var variants = Enum.GetValues<Variant>();
        foreach (var mode in modes)
            foreach (var variant in variants)
                await Batch(process, -1, mode, variant, 20_000);
        for (int round = 0; round < 9; round++)
        {
            random.Shuffle(modes);
            foreach (var mode in modes)
            {
                random.Shuffle(variants);
                foreach (var variant in variants)
                    await Batch(process, round, mode, variant, mode == Mode.Paused ? 60_000 : 160_000);
            }
        }
    }
}
