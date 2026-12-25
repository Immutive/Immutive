using System.Runtime.CompilerServices;
using Samples;
using Selective;
using static GenericProbe.Checks;

namespace GenericProbe;

internal sealed record Scenario(string Name, int Count, int Parents, int Children, int Loads = 1,
    bool PerFile = false, bool Records = false, int Bytes = 0)
{
    internal static readonly Scenario[] Cases =
    [
        new("unique", 10000, 10000, 10000),
        new("dup50", 10000, 5000, 5000),
        new("dup90", 10000, 1000, 1000),
        new("dup99", 10000, 100, 100),
        new("children", 10000, 10000, 100),
        new("shared", 2500, 2500, 2500, 4),
        new("isolated", 2500, 2500, 2500, 4, PerFile: true),
        new("recordUnique", 10000, 10000, 10000, Records: true),
        new("record99", 10000, 100, 100, Records: true),
        new("recordChildren", 10000, 10000, 100, Records: true),
        new("blobUnique", 400, 400, 0, Bytes: 16384),
        new("blob90", 400, 40, 0, Bytes: 16384)
    ];

    internal Mode[] Modes => Bytes != 0 ? Blobs.Modes.ToArray() :
        Enum.GetValues<Mode>().Where(m => m is not (Mode.Adaptive or Mode.Bcl)
            && (Parents == Count && Children < Parents || m is not (Mode.ChildSet or Mode.ChildGeneric))
            && (!Records || m is not (Mode.StrictPre or Mode.StrictPost))).ToArray();
}

internal sealed class Batch(int loads)
{
    internal readonly object[][] Output = new object[loads][];
    internal object? Scope;
}

internal sealed class Workload
{
    private readonly Format format;
    private readonly Scenario test;
    private readonly Row[] rows = [];
    private readonly byte[][] blobs = [];
    private readonly byte[] wire;
    internal int WireLength => wire.Length;

    internal Workload(Format format, Scenario test)
    {
        this.format = format;
        this.test = test;
        var rng = new Random(68);
        var order = Enumerable.Range(0, test.Count).Select(i => i % test.Parents).ToArray();
        rng.Shuffle(order);
        if (test.Bytes > 0)
        {
            var pool = new byte[test.Parents][];
            for (int i = 0; i < pool.Length; i++)
            {
                rng.NextBytes(pool[i] = new byte[test.Bytes]);
                BitConverter.TryWriteBytes(pool[i], i);
            }
            blobs = order.Select(id => pool[id]).ToArray();
            wire = Wire.Pack(format, new Files { Buffers = blobs });
        }
        else
        {
            rows = order.Select(p =>
            {
                int c = p % test.Children;
                return new Row($"Item {p:D5}", $"C{c:D5}", 100 + c, 2, BitConverter.DoubleToInt64Bits(c / 100d));
            }).ToArray();
            wire = Wire.Encode(format, rows);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    internal Batch Read(Mode mode)
    {
        var run = new Batch(test.Loads);
        for (int i = 0; i < run.Output.Length; i++)
        {
            run.Scope ??= test.Bytes > 0 ? new Blobs(mode) :
                test.Records ? new Records(mode) : new Projection(mode);
            run.Output[i] = run.Scope switch
            {
                Blobs b => b.Map(Wire.Unpack<Files>(format, wire).Buffers),
                Records r => r.Map(Wire.Decode(format, wire)),
                Projection p => p.Read(format, wire),
                _ => throw new InvalidOperationException()
            };
            if (test.PerFile) run.Scope = null;
        }
        return run;
    }

    internal (int Parents, int Children) VerifyAll(Mode mode, Batch batch)
    {
        var roots = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var children = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach (var file in batch.Output)
        {
            Require(file.Length == test.Count);
            if (file is Item[] items) Verify(rows, items, mode);
            for (int i = 0; i < file.Length; i++)
            {
                roots.Add(file[i]);
                switch (file[i])
                {
                    case Item item: children.Add(item.Cost); break;
                    case Listing listing:
                        var rate = listing.Rate;
                        Require((listing.Label, rate.Code, rate.Units, rate.Scale, rate.Bits) == rows[i].Fields);
                        children.Add(rate);
                        break;
                    case Asset asset: Blobs.Verify(asset, blobs[i]); break;
                    default: throw new InvalidOperationException();
                }
            }
        }
        int copies = test.PerFile ? test.Loads : 1;
        int n = test.Count * test.Loads;
        if (mode == Mode.Adaptive) Require(roots.Count >= test.Parents && roots.Count <= n);
        else Require(roots.Count == (mode == Mode.None ? n : test.Parents * copies));
        Require(children.Count == (test.Bytes > 0 ? 0 : mode == Mode.None ? n : test.Children * copies));
        return (roots.Count, children.Count);
    }
}
