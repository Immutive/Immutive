using System.Text.Json;

// Same protocol, compiled separately into each executable. This is a trusted
// local experiment. It does not authenticate observations or read object code.
internal enum Detail { Total, Joint, Pages, Indexed }
internal sealed record Axis(string Name, int[] Starts, int[] Bits)
{
    internal int At(int value)
    {
        int i = Array.BinarySearch(Starts, value);
        return Bits[i >= 0 ? i : ~i - 1];
    }
}

// Shape is structural; Scope carries facts the compiler cannot infer from int.
internal sealed record Scope(string Dataset, string Revision, string Units, string Comparison, string Dependencies)
{
    public static Scope Expected(string id) => new(id, "v17", "JPY:1-days:1-flag:review", "Int32-ordinal", "closed-bcl/1");
    public bool Complete => !new[] {Dataset, Revision, Units, Comparison, Dependencies}.Any(string.IsNullOrWhiteSpace);
}

internal sealed record Rule(string Name, string Shape, int Width, int[] Signatures, Axis[] Axes)
{
    public int Hit(int code) => code >> Width;
    public int Evaluate(Func<string,int> value)
    {
        int bits = 0;
        foreach (var axis in Axes) bits |= axis.At(value(axis.Name));
        return Signatures.Single(c => (c & ((1 << Width) - 1)) == bits);
    }

    public int Code(Invoice row) => Evaluate(name => name switch
    {
        nameof(row.Yen) => row.Yen, nameof(row.Days) => row.Days, nameof(row.Flag) => row.Flag ? 1 : 0,
        _ => throw new InvalidDataException(name)
    });

    public int Bin(Detail detail, int code)
    {
        int index = Array.BinarySearch(Signatures, code);
        return index < 0 ? throw new InvalidDataException("Unreachable signature") :
            detail == Detail.Total ? Hit(code) : index;
    }
}

// Constructed by #380's generator. Persist the actual cuts, not the getter name.
// Runtime metadata is used only for the public positional scalar schema.
internal sealed class Query<T>
{
    public Rule Rule { get; }
    public int? Threshold { get; }
    public Func<T,int> Code { get; }
    public Query(string name, int? threshold, string[] fields, string[] atoms, int[] signatures,
        Func<T,int> classify, Func<T,T,bool> same, Axis[] axes)
    {
        var props = typeof(T).GetProperties().Where(p => p.SetMethod != null)
            .OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name + "/" + p.PropertyType.FullName);
        Rule = new(name, typeof(T).FullName + "(" + string.Join(",", props) + ")", atoms.Length, signatures, axes);
        Threshold = threshold;
        Code = classify;
    }
}

internal sealed record Record(int Format, Scope Source, Rule Rule, Detail Kind, int Length,
    int PageSize, int[][] Groups,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    byte[]? Slots = null)
{
    public const int Current = 1;
    public int First(int block) => block * PageSize;
    public int Size(int block) => Math.Min(Length - First(block), PageSize);

    public static Record Capture(Scope source, Rule rule, Detail kind, int length, int pageSize, Func<int,int> code)
    {
        if (kind is Detail.Total or Detail.Joint) pageSize = Math.Max(length, 1);
        if (pageSize <= 0 || kind == Detail.Indexed && pageSize > 256) throw new ArgumentOutOfRangeException(nameof(pageSize));
        List<byte>? positions = kind == Detail.Indexed ? [] : null;
        Span<byte> binsOnPage = stackalloc byte[256];
        int bins = kind == Detail.Total ? 2 : rule.Signatures.Length;
        var tally = new int[length == 0 ? 0 : 1 + (length - 1) / pageSize][];
        var lookup = new int[2 << rule.Width];
        Array.Fill(lookup, -1);
        foreach (var signature in rule.Signatures) lookup[signature] = rule.Bin(kind, signature);
        for (int page = 0; page < tally.Length; page++)
        {
            int start = page * pageSize, count = Math.Min(pageSize, length - start);
            var group = tally[page] = new int[bins];
            if (positions == null)
            {
                for (int j = 0; j < count; j++) group[lookup[code(start+j)]]++;
            }
            else
            {
                for (int j = 0; j < count; j++)
                {
                    int bin = lookup[code(start+j)];
                    group[bin]++;
                    binsOnPage[j] = checked((byte)bin);
                }
                Positions.Append(positions, group, binsOnPage[..count]);
            }
        }
        return new(Current, source, rule, kind, length, pageSize, tally, positions?.ToArray());
    }
    public byte[] Bytes() => JsonSerializer.SerializeToUtf8Bytes(this);
    public static Record Load(byte[] raw) => JsonSerializer.Deserialize<Record>(raw) ?? throw new InvalidDataException();
}

internal sealed record Witness(string File, Invoice[] Rows);
internal static class Guard
{
    public static void Require(bool condition, string message = "Unexpected result")
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
