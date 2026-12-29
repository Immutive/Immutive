using System.Text.Json;
using static Guard;

// For each old bin, remember one realizable row per possible NEW result.
// The common refinement includes the left endpoint of every interval of both rules.
// No expression from the old executable is loaded or evaluated as code.
internal sealed class Alternatives
{
    private readonly (int[]? No, int[]? Yes)[] options;
    private readonly string[] names;
    private readonly Rule old;
    private readonly Detail detail;

    public Alternatives(Rule old, Rule fresh, Detail detail)
    {
        this.old = old;
        this.detail = detail;
        options = new (int[]?,int[]?)[detail == Detail.Total ? 2 : old.Signatures.Length];
        var dimensions = old.Axes.Concat(fresh.Axes).GroupBy(a => a.Name, StringComparer.Ordinal).ToArray();
        names = dimensions.Select(g => g.Key).ToArray();
        // Try zero first to avoid unnecessary extreme values in demonstrations.
        var cuts = dimensions.Select(g => g.SelectMany(a => a.Starts).Append(0)
            .Distinct().OrderBy(x => Math.Abs((long)x)).ToArray()).ToArray();
        int size = 1;
        foreach (var axis in cuts)
        {
            if (axis.Length > 65_536 / size) throw new InvalidDataException("Combined domain too large");
            size *= axis.Length;
        }
        int[] values = new int[cuts.Length];
        int Value(string name) => values[Array.IndexOf(names, name)];
        void Visit(int field)
        {
            if (field == cuts.Length)
            {
                int bin = old.Bin(detail, old.Evaluate(Value));
                if (fresh.Hit(fresh.Evaluate(Value)) != 0) options[bin].Yes ??= (int[])values.Clone();
                else options[bin].No ??= (int[])values.Clone();
                return;
            }
            foreach (int v in cuts[field]) { values[field] = v; Visit(field + 1); }
        }
        Visit(0);
    }

    public (int min, int max) Bounds(int[] counts, int length)
    {
        if (counts == null || counts.Length != options.Length) throw new InvalidDataException("Wrong histogram size");
        int total = 0, min = 0, max = 0;
        for (int bin = 0; bin < counts.Length; bin++)
        {
            int count = counts[bin];
            if (count < 0 || count > length - total) throw new InvalidDataException("Bad count");
            if (count == 0) continue;
            total += count;
            var (no, yes) = options[bin];
            if (no == null && yes == null) throw new InvalidDataException("Impossible observation");
            if (no == null) min += count;
            if (yes != null) max += count;
        }
        if (total != length) throw new InvalidDataException("Missing rows");
        return (min, max);
    }

    internal bool Split(int bin) => options[bin] is (not null, not null);

    public Invoice[] Witness(Record packet, bool high)
    {
        Require(packet.Length <= 64, "Only small examples are materialized");
        var rows = new List<Invoice>();
        int cursor = 0;
        foreach (var counts in packet.Groups)
        {
            var order = packet.Slots == null ? null : Positions.Decode(counts, counts.Sum(), packet.Slots, ref cursor);
            foreach (int bin in order ?? counts.SelectMany((count, i) => Enumerable.Repeat(i, count)))
            {
                var (no, yes) = options[bin];
                var values = (high ? yes ?? no : no ?? yes)!;
                int Field(string name)
                {
                    int i = Array.IndexOf(names, name);
                    return i < 0 ? 0 : values[i];
                }
                var row = new Invoice(Field("Yen"), Field("Days"), Field("Flag") == 1);
                Require(old.Bin(detail, old.Code(row)) == bin, "Witness adapter mismatch");
                rows.Add(row);
            }
        }
        return rows.ToArray();
    }
}

internal sealed record Expect(Scope Source, int Length, Rule Published);
internal sealed record Result(int Min, int Max, int Reads, int Pages, int Value);

internal sealed class Plan
{
    private readonly Record packet;
    private readonly Query<Invoice> query;
    private readonly Alternatives choices;
    private readonly (int min, int max)[] pages;
    private readonly (int start, int? dominant)[]? index;

    public int Min { get; }
    public int Max { get; }

    // The expected context and approved V1 rule come from outside the packet.
    // Equality here is a compatibility check, not an authenticity guarantee.
    public Plan(Record packet, Expect current, Query<Invoice> query)
    {
        if (packet.Format != Record.Current || packet.Source != current.Source ||
            !current.Source.Complete || current.Source.Dependencies != "closed-bcl/1" ||
            packet.Length != current.Length || packet.Length < 0 || !Enum.IsDefined(packet.Kind) ||
            packet.PageSize < 1 || packet.Kind is (Detail.Total or Detail.Joint) && packet.PageSize != Math.Max(1, packet.Length) ||
            (packet.Kind == Detail.Indexed) != (packet.Slots != null) || packet.Kind == Detail.Indexed && packet.PageSize > 256 ||
            packet.Groups == null || packet.Groups.Length != (packet.Length == 0 ? 0 : 1 + (packet.Length - 1) / packet.PageSize) ||
            current.Published.Shape != query.Rule.Shape || !JsonSerializer.SerializeToUtf8Bytes(current.Published)
                .AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(packet.Rule)))
            throw new InvalidDataException("Unverified input, revision, field semantics, comparison, dependency or rule");
        // Records only freeze the array references. Snapshot nested buffers before
        // validation so later writes by the caller cannot redirect a read.
        packet = packet with {
            Groups = packet.Groups.Select(x => x?.ToArray() ?? throw new InvalidDataException("Missing group")).ToArray(),
            Slots = packet.Slots?.ToArray()
        };
        (this.packet, this.query) = (packet, query);
        choices = new(current.Published, query.Rule, packet.Kind);
        pages = new (int, int)[packet.Groups.Length];
        int cursor = 0;
        if (packet.Slots != null) index = new (int, int?)[pages.Length];
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i] = choices.Bounds(packet.Groups[i], packet.Size(i));
            if (index != null)
                index[i] = (cursor, Positions.Validate(packet.Groups[i], packet.Size(i), packet.Slots!, ref cursor));
            Min += pages[i].min;
            Max += pages[i].max;
        }
        if (packet.Slots != null && cursor != packet.Slots.Length) throw new InvalidDataException("Trailing offsets");
    }
    public Invoice[] Example(bool maximum) => choices.Witness(packet, maximum);
    private bool Decided(int min, int max) =>
        query.Threshold is int k ? min >= k || max < k : min == max;

    public bool DecidedOffline => Decided(Min, Max);
    public Result Finish(Func<int,int,int> readCount, bool widest = true)
    {
        int min = Min, max = Max, reads = 0, blocks = 0;
        if (!Decided(min, max))
        {
            var order = widest && query.Threshold != null
                ? ReadOrder.WidestFirst(pages)
                : Enumerable.Range(0, pages.Length).Where(i => pages[i].min != pages[i].max);
            foreach (int i in order)
            {
                var (lo, hi) = pages[i];
                int length = packet.Size(i);
                blocks++;
                if (index != null && index[i].dominant is int dominant)
                {
                    // Every candidate can contribute either zero or one, independently.
                    foreach (int row in Candidates(i, dominant))
                    {
                        int hit = readCount(row, 1);
                        if ((uint)hit > 1) throw new InvalidDataException("Impossible row");
                        reads++;
                        min += hit;
                        max -= 1 - hit;
                        if (Decided(min, max)) break;
                    }
                }
                else
                {
                    int actual = readCount(packet.First(i), length);
                    reads += length;
                    if (actual < lo || actual > hi) throw new InvalidDataException("Changed source");
                    min += actual - lo;
                    max -= hi - actual;
                }
                if (Decided(min, max)) break;
            }
        }
        Require(Decided(min, max));
        return new(Min, Max, reads, blocks, query.Threshold is int k ? min >= k ? 1 : 0 : min);
    }

    private IEnumerable<int> Candidates(int page, int dominant)
    {
        int start = index![page].start, first = packet.First(page);
        int[] counts = packet.Groups[page];
        if (choices.Split(dominant))
        {
            int[] bins = Positions.Decode(counts, packet.Size(page), packet.Slots!, ref start)!;
            for (int j = 0; j < bins.Length; j++)
                if (choices.Split(bins[j])) yield return first + j;
            yield break;
        }
        // A sparse page does not require expanding the dominant bucket.
        for (int bin = 0; bin < counts.Length; bin++)
        {
            if (bin == dominant) continue;
            if (choices.Split(bin))
                for (int j = 0; j < counts[bin]; j++)
                    yield return first + packet.Slots![start + j];
            start += counts[bin];
        }
    }
}
