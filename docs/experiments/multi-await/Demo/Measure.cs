using System.Diagnostics;
using System.Globalization;

internal static class Measure
{
    static async ValueTask Batch(int process, int round, Mode mode, Variant variant, int count)
    {
        // Ack can pause inside the transport while the workflow is still awaiting Commit.
        Point[] expected = mode switch
        {
            Mode.Sync or Mode.Inline => [],
            Mode.Read => [Point.Read],
            Mode.Both => [Point.Read, Point.Write],
            Mode.All => [Point.OpenRead, Point.Read, Point.CloseRead, Point.OpenWrite,
                         Point.Write, Point.Ack, Point.CloseWrite],
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };
        var pauses = Point.None;
        foreach (var point in expected) pauses |= point;
        var editor = new Editor();
        var store = new Store { Pauses = pauses };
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
                int index = 0;
                while (!pending.IsCompleted)
                {
                    if (index >= expected.Length || store.Waiting != expected[index])
                        throw new InvalidOperationException("Unexpected suspension");
                    index++;
                    store.Resume();
                }
                result = await pending;
                if (index != expected.Length || store.Waiting != Point.None)
                    throw new InvalidOperationException("Incomplete suspension sequence");
            }
            if (result != Verdict.Saved) throw new InvalidOperationException("Operation rejected");
        }
        long ticks = Stopwatch.GetTimestamp() - start;
        long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        if (thread != Environment.CurrentManagedThreadId || store.Reads != count || store.Writes != count ||
            store.Rents != count * 2 || store.Returns != count * 2 || store.InUse || editor.Active ||
            store.Saved != 30 || editor.Confirmed != 30 || store.Version != count + 1 || editor.Version != count + 1)
            throw new InvalidOperationException("Invalid batch");
        if (round < 0) return;
        double ns = 1e9 / Stopwatch.Frequency;
        Console.WriteLine($"{process},{round},{mode.ToString().ToLowerInvariant()},{variant.ToString().ToLowerInvariant()}," +
                          $"{count},{ticks * ns:F0},{allocated},{store.ReadTicks * ns:F0},{store.WriteTicks * ns:F0}");
    }

    public static async Task Run(int process)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var random = new Random(333 + process);
        var modes = Enum.GetValues<Mode>();
        var variants = Enum.GetValues<Variant>();
        foreach (var mode in modes)
            foreach (var variant in variants)
                await Batch(process, -1, mode, variant, 10_000);
        for (int round = 0; round < 9; round++)
        {
            random.Shuffle(modes);
            foreach (var mode in modes)
            {
                int count = mode switch
                {
                    Mode.Sync or Mode.Inline => 80_000,
                    Mode.Read or Mode.Both => 32_000,
                    Mode.All => 20_000,
                    _ => throw new ArgumentOutOfRangeException(nameof(mode))
                };
                random.Shuffle(variants);
                foreach (var variant in variants)
                    await Batch(process, round, mode, variant, count);
            }
        }
    }
}
