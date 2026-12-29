using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Globalization;

enum Input : byte { Delivery, Query }
enum Reply : byte { Apply, Skip, Retry, Confirm }
readonly record struct State(Policy Policy, byte Revision, byte Memory);
readonly record struct Step(Reply Reply, State Next);

static partial class Rules
{
    public const byte Revision = 1;
    private static void Check(Policy p, State s, Input input)
    {
        if ((uint)p >= Sizes.Length || p != s.Policy || s.Revision != Revision ||
            s.Memory >= Sizes[(int)p] || input > Input.Query)
            throw new ArgumentOutOfRangeException(nameof(s));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Step Lookup(Policy p, State s, Input input)
    {
        Check(p, s, input);
        return Tables[(int)p][s.Memory * 2 + (int)input];
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Step Manual(Policy p, State s, Input input)
    {
        Check(p, s, input);
        if (p == Policy.Replace)
            return new(input == Input.Delivery ? Reply.Apply : Reply.Retry, s);
        if (input == Input.Delivery)
            return new(s.Memory == 0 ? Reply.Apply : Reply.Skip, new(p, Revision, 1));
        return new(s.Memory == 1 && p != Policy.PrintRetry ? Reply.Confirm : Reply.Retry, s);
    }
}

static class Probe
{
    delegate Step Decide(Policy p, State s, Input input);
    static readonly Decide[] Ways = [Rules.Manual, Rules.Lookup, Rules.Generated, Rules.Grouped];
    readonly record struct Item(Policy Policy, Input A, Input B, Input C);

    static void Verify()
    {
        int valid = 0, invalid = 0;
        void Bad(Policy rule, State state, Input input)
        {
            foreach (var way in Ways)
            {
                try { way(rule, state, input); }
                catch (ArgumentOutOfRangeException) { continue; }
                throw new Exception("Invalid input was accepted");
            }
            invalid++;
        }
        foreach (var p in Enum.GetValues<Policy>())
        {
            int states = p == Policy.Replace ? 1 : 2;
            for (byte m = 0; m < states; m++)
            foreach (var input in Enum.GetValues<Input>())
            {
                var current = new State(p, 1, m);
                Step expected = Rules.Manual(p, current, input);
                foreach (var way in Ways)
                    if (way(p, current, input) != expected)
                        throw new Exception($"Different output: {p}, {m}, {input}");
                valid++;
            }
            Bad(p, new(p, 0, 0), Input.Delivery);
            Bad(p, new(p, 1, (byte)states), Input.Query);
            Bad(p, new(p, 1, 0), (Input)2);
            Bad(p, new(p == Policy.Print ? Policy.Import : Policy.Print, 1, 0), Input.Delivery);
        }
        Bad((Policy)255, new((Policy)255, 1, 0), Input.Query);
        Console.WriteLine($"all steps={valid}, invalid cases={invalid}, methods={Ways.Length}, differences=0");
    }

    // Each item starts a fresh request. All replies and final memory contribute to the checksum.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static long Execute(Decide decide, Item[] load, int loops)
    {
        long sum = 0;
        for (int i = 0; i < loops; ++i)
        foreach (var item in load)
        {
            var p = item.Policy;
            var a = decide(p, new State(p, Rules.Revision, 0), item.A);
            var b = decide(p, a.Next, item.B);
            var c = decide(p, b.Next, item.C);
            sum += (byte)a.Reply + 4 * (byte)b.Reply + 16 * (byte)c.Reply + 64 * c.Next.Memory;
        }
        return sum;
    }

    static void Bench(int seed)
    {
        const int loops = 100;
        var rng = new Random(395);
        Input Any() => (Input)rng.Next(2);
        var loads = new[] {
            Enumerable.Repeat(new Item(Policy.Print, Input.Delivery, Input.Query, Input.Delivery), 1024).ToArray(),
            Enumerable.Range(0, 1024).Select(_ => new Item((Policy)rng.Next(5), Any(), Any(), Any())).ToArray()
        };
        int[][] orders = [[0,1,3,2],[1,2,0,3],[2,3,1,0],[3,0,2,1]];
        foreach (int kind in new[] { seed % 2, 1 - seed % 2 })
        {
            var load = loads[kind];
            long expected = Execute(Ways[0], load, loops);
            for (int batch = -3; batch < 12; batch++)
            foreach (int id in orders[(batch + 4 + seed) % orders.Length])
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                long actual = Execute(Ways[id], load, loops);
                long elapsed = Stopwatch.GetTimestamp() - start;
                bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                if (actual != expected) throw new Exception("Checksum mismatch");
                double ns = elapsed * 1e9 / Stopwatch.Frequency / (loops * load.Length);
                if (batch >= 0) Console.WriteLine($"{kind},{batch},{id},{ns:F4},{bytes}");
            }
        }
    }

    static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            if (args.Length == 0) Verify();
            else Bench(int.Parse(args[0]));
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.Message);
            return 3;
        }
    }
}
