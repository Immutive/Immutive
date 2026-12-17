using System.Numerics;
using System.Reflection;
using Immutive.StructuralView;

namespace ScalarTypes;

internal readonly record struct Pair<T>(T Required, T? Optional) where T : struct;
internal enum State : byte { Open = 1 }

// 各値型で下限から上限への変更と、null から上限への変更を同時に検査する。
// Check each value type from minimum to maximum and from null to maximum in the same comparison.
[GenerateStructureSchema("limits")]
internal sealed class Limits(bool upper)
{
    private Pair<T> Range<T>(T low, T high) where T : struct => upper ? new(high, high) : new(low, null);

    public string? Text => upper ? "" : null;
    public Pair<bool> Logical => Range(false, true);
    public Pair<char> Character => Range('\0', '\uffff');
    public Pair<sbyte> Int8 => Range(sbyte.MinValue, sbyte.MaxValue);
    public Pair<byte> UInt8 => Range(byte.MinValue, byte.MaxValue);
    public Pair<short> Int16 => Range(short.MinValue, short.MaxValue);
    public Pair<ushort> UInt16 => Range(ushort.MinValue, ushort.MaxValue);
    public Pair<int> Int32 => Range(int.MinValue, int.MaxValue);
    public Pair<uint> UInt32 => Range(uint.MinValue, uint.MaxValue);
    public Pair<long> Int64 => Range(long.MinValue, long.MaxValue);
    public Pair<ulong> UInt64 => Range(ulong.MinValue, ulong.MaxValue);
    public Pair<nint> Signed => Range(nint.MinValue, nint.MaxValue);
    public Pair<nuint> Unsigned => Range(nuint.MinValue, nuint.MaxValue);
    public Pair<Int128> Wide => Range(Int128.MinValue, Int128.MaxValue);
    public Pair<UInt128> WideUnsigned => Range(UInt128.MinValue, UInt128.MaxValue);
    public Pair<Half> Float16 => Range(Half.NegativeInfinity, Half.PositiveInfinity);
    public Pair<float> Float32 => Range(float.NegativeInfinity, float.PositiveInfinity);
    public Pair<double> Float64 => Range(double.NegativeInfinity, double.PositiveInfinity);
    public Pair<decimal> Amount => Range(decimal.MinValue, decimal.MaxValue);
    public Pair<BigInteger> Large => Range(-BigInteger.Pow(2, 256), BigInteger.Pow(2, 256));
    public Pair<Complex> Coordinates => Range(new Complex(-1, -2), new Complex(1, 2));
    public Pair<DateTime> Timestamp => Range(DateTime.MinValue, DateTime.MaxValue);
    public Pair<DateTimeOffset> Instant => Range(DateTimeOffset.MinValue, DateTimeOffset.MaxValue);
    public Pair<DateOnly> Date => Range(DateOnly.MinValue, DateOnly.MaxValue);
    public Pair<TimeOnly> Time => Range(TimeOnly.MinValue, TimeOnly.MaxValue);
    public Pair<TimeSpan> Duration => Range(TimeSpan.MinValue, TimeSpan.MaxValue);
    public Pair<Guid> Identifier => Range(Guid.Empty, Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff"));
    public Pair<State> Status => Range(State.Open, (State)255);
}

internal static class ScalarLimits
{
    internal static void Check()
    {
        var manual = StructureSchema.Define<Limits>("limits", b =>
        {
            b.Scalar(nameof(Limits.Text), x => x.Text);
            Add(nameof(Limits.Logical), x => x.Logical);
            Add(nameof(Limits.Character), x => x.Character);
            Add(nameof(Limits.Int8), x => x.Int8);
            Add(nameof(Limits.UInt8), x => x.UInt8);
            Add(nameof(Limits.Int16), x => x.Int16);
            Add(nameof(Limits.UInt16), x => x.UInt16);
            Add(nameof(Limits.Int32), x => x.Int32);
            Add(nameof(Limits.UInt32), x => x.UInt32);
            Add(nameof(Limits.Int64), x => x.Int64);
            Add(nameof(Limits.UInt64), x => x.UInt64);
            Add(nameof(Limits.Signed), x => x.Signed);
            Add(nameof(Limits.Unsigned), x => x.Unsigned);
            Add(nameof(Limits.Wide), x => x.Wide);
            Add(nameof(Limits.WideUnsigned), x => x.WideUnsigned);
            Add(nameof(Limits.Float16), x => x.Float16);
            Add(nameof(Limits.Float32), x => x.Float32);
            Add(nameof(Limits.Float64), x => x.Float64);
            Add(nameof(Limits.Amount), x => x.Amount);
            Add(nameof(Limits.Large), x => x.Large);
            Add(nameof(Limits.Coordinates), x => x.Coordinates);
            Add(nameof(Limits.Timestamp), x => x.Timestamp);
            Add(nameof(Limits.Instant), x => x.Instant);
            Add(nameof(Limits.Date), x => x.Date);
            Add(nameof(Limits.Time), x => x.Time);
            Add(nameof(Limits.Duration), x => x.Duration);
            Add(nameof(Limits.Identifier), x => x.Identifier);
            Add(nameof(Limits.Status), x => x.Status);

            void Add<T>(string name, Func<Limits, Pair<T>> read) where T : struct
            {
                b.Group(name, read, StructureSchema.Define<Pair<T>>(name, pair =>
                {
                    pair.Scalar(nameof(Pair<T>.Required), x => x.Required);
                    pair.Scalar(nameof(Pair<T>.Optional), x => x.Optional);
                }));
            }
        });

        var low = new Limits(false);
        var high = new Limits(true);
        var expected = Expected(low, high);
        if (expected.Count != 55) throw new InvalidOperationException("境界値の数が変わりました。");
        foreach (var full in new[] { Limits.StructureSchema, manual, StructureSchema.From<Limits>("limits") })
        {
            var fields = full.GetDescendants().Where(f => f.Kind == StructureFieldKind.Scalar);
            var saved = full.Select(fields.Select(f => full.GetSelection(f)).ToArray()).SaveSelection();
            foreach (var schema in new[] { full, full.RestoreSelection(saved) })
            {
                if (schema.Compare(low, new(false)).HasChanges) throw new InvalidOperationException("同値に変更があります。");
                var left = schema.Read(low);
                var right = schema.Read(high);
                CheckValues(left, expected, before: true);
                CheckValues(right, expected, before: false);
                CheckChanges(schema.Compare(low, high), expected);
                CheckChanges(schema.CompareTrees(left, right), expected);
                var visitor = new Visitor();
                if (!schema.VisitValues(low, visitor) || !schema.VisitChanges(low, high, visitor)
                    || visitor.Values.Count != expected.Count || visitor.Changes.Count != expected.Count)
                    throw new InvalidOperationException("通知数が一致しません。");
                foreach (var (path, item) in expected)
                    if (!visitor.Values[path].Equals((item.Type, item.Low)) || visitor.Changes[path] != item)
                        throw new InvalidOperationException($"宣言型または通知内容が異なります。{path}");
            }
        }
    }

    private sealed record Change(Type Type, object? Low, object? High);

    // 元のモデルから期待する位置・型・値を得る。生成した定義を期待値には使わない。
    // Derive expected paths, types and values directly from the model to check the generated schema independently.
    private static Dictionary<StructurePath, Change> Expected(Limits low, Limits high)
    {
        var result = new Dictionary<StructurePath, Change>();
        foreach (var field in typeof(Limits).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var path = StructurePath.Root.AppendMember(field.Name);
            var first = field.GetValue(low);
            var last = field.GetValue(high);
            if (field.PropertyType == typeof(string))
                result.Add(path, new(typeof(string), first, last));
            else
                foreach (var child in field.PropertyType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                    result.Add(path.AppendMember(child.Name),
                        new(child.PropertyType, child.GetValue(first), child.GetValue(last)));
        }
        return result;
    }

    private static void CheckValues(StructureTree tree, Dictionary<StructurePath, Change> expected, bool before)
    {
        var values = tree.Values.ToDictionary(x => x.Path);
        if (values.Count != expected.Count) throw new InvalidOperationException("項目数が一致しません。");
        foreach (var (path, item) in expected)
        {
            var value = values[path];
            if (value.Status != StructureValueStatus.Present || value.ValueType != item.Type ||
                !Equals(value.Value, before ? item.Low : item.High))
                throw new InvalidOperationException($"型または値が異なります。{path}");
        }
    }

    private static void CheckChanges(StructureComparison comparison, Dictionary<StructurePath, Change> expected)
    {
        var changes = comparison.Changes.ToDictionary(x => x.Path);
        if (changes.Count != expected.Count) throw new InvalidOperationException("変更数が一致しません。");
        foreach (var (path, item) in expected)
        {
            var change = changes[path];
            if (change.Kind != StructureChangeKind.Modified || change.Before?.ValueType != item.Type ||
                change.After?.ValueType != item.Type || !Equals(change.Before.Value, item.Low) ||
                !Equals(change.After.Value, item.High))
                throw new InvalidOperationException($"変更の型または値が異なります。{path}");
        }
    }

    private sealed class Visitor : IStructureChangeVisitor, IStructureValueVisitor
    {
        public Dictionary<StructurePath, (Type Type, object? Value)> Values { get; } = [];
        public Dictionary<StructurePath, Change> Changes { get; } = [];

        public bool Value<T>(in StructureVisitPath path, T value)
        {
            Values.Add(path.ToPath(), (typeof(T), value));
            return true;
        }

        public bool Modified<T>(in StructureVisitPath path, T before, T after)
        {
            Changes.Add(path.ToPath(), new(typeof(T), before, after));
            return true;
        }

        public bool Structural(StructureChange change)
            => throw new InvalidOperationException($"構造が変化しました。{change.Path}");
    }
}
