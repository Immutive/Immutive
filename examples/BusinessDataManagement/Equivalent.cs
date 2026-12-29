using System.Collections.Immutable;
using System.Runtime.InteropServices;
using Immutive.StructuralView.Editing;
using Immutive.ValueCollections;

namespace BusinessDataManagement;

internal static partial class OrderIndexes
{
    // Same typed input fields, exceptions, changed rows, key checks and transfer of the fresh result.
    private static Draft Reconstruct(EditScope<Draft> s)
    {
        var customer = s.Field(0, "Customer", s.Original.Customer).Value;
        var lines = s.Rows<int, Line, DraftStructureEditing.Fields1>(1, "Lines", s.Original.Lines,
            static l => l.Id, static scope => new(scope), static row =>
            {
                var old = row.Original;
                return row.HasChanges ? new(old.Id, row.Field(1, "Product", old.Product).Value,
                    row.Field(2, "Quantity", old.Quantity).Value) : old;
            }, (0, "Id"));
        return new(customer, lines.HasChanges ? ImmutableCollectionsMarshal.AsImmutableArray(lines.Build()) : s.Original.Lines);
    }

    // This comparison is scoped to the projection overload, supplied both comparison policies.
    private static ValueLookup<K, V> Group<T, K, V>(IEnumerable<T> source, Func<T, K> keySelector,
        Func<T, V> elementSelector, IEqualityComparer<K> keys, IEqualityComparer<V> elements)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(keySelector);
        ArgumentNullException.ThrowIfNull(elementSelector);
        var groups = new Dictionary<GroupKey<K>, List<V>>(new GroupKeyComparer<K>(keys));
        foreach (var row in source)
        {
            var key = new GroupKey<K>(keySelector(row));
            var value = elementSelector(row);
            ref var list = ref CollectionsMarshal.GetValueRefOrAddDefault(groups, key, out _);
            (list ??= new()).Add(value);
        }
        var frozen = ImmutableDictionary.CreateBuilder<GroupKey<K>, ValueArray<V>>(groups.Comparer);
        foreach (var pair in groups) frozen.Add(pair.Key, new(pair.Value, elements));
        return new(frozen.ToImmutable(), keys, elements);
    }

    internal static void Equivalent(bool handFirst)
    {
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        Console.WriteLine("operation,method,round,ns,bytes");
        foreach (int n in new[] { 10, Book.Limit })
        foreach (int changes in new[] { 1, 8, 0 })
        {
            var input = new Draft("Sales", [.. Enumerable.Range(1, n).Select(i => new Line(i, i, 1))]);
            var schema = Draft.StructureSchema;
            var hand = new EditSession<Draft, DraftStructureEditing.Fields0>(schema, schema, input,
                static s => new(s), Reconstruct);
            hand.EnableValidation();
            var product = schema.BeginEdit(input);
            foreach (var session in new[] { hand, product })
                session.Batch(f => { for (int id = 1; id <= changes; id++) f.Lines.ByKey(id).Quantity.Set(2); });
            Draft Read(EditSession<Draft, DraftStructureEditing.Fields0> session) =>
                session.TryBuild(out var draft, out var error) ? draft : throw error!;
            void Verify(Draft d)
            {
                Checks.Require(d.Customer == "Sales" && d.Lines.Length == n && (changes == 0) == ReferenceEquals(d, input), "Root");
                for (int i = 0; i < n; i++)
                    Checks.Require(d.Lines[i] == new Line(i + 1, i + 1, i < changes ? 2 : 1)
                        && ReferenceEquals(d.Lines[i], input.Lines[i]) == (i >= changes) && input.Lines[i].Quantity == 1, "Sharing");
            }
            ComparePair($"edit-{n}-{changes}", 1024, () => Read(hand), () => Read(product), Verify, handFirst);
            foreach (var session in new[] { hand, product })
            {
                var field = session.Fields.Lines.ByKey(1).Quantity;
                field.SetInput("?", _ => (false, 0));
                Checks.Require(!session.TryBuild(out var bad, out var error) && bad == null && error is FormatException, "Invalid input");
                field.Set(changes == 0 ? 1 : 2);
                Verify(Read(session));
            }
        }

        var book = SavedOrders();
        var rows = book.Orders.Values.SelectMany(o => o.Lines.Select(l => new Entry(o.Id, l.Id, l.Product, l.Quantity))).ToArray();
        var expected = rows.ToLookup(x => x.Sku);
        var keys = EqualityComparer<int>.Default;
        var elements = EqualityComparer<Entry>.Default;
        Func<Entry, int> key = x => x.Sku;
        Func<Entry, Entry> element = x => x;
        void Check(ValueLookup<int, Entry> result)
        {
            Checks.Require(ReferenceEquals(result.KeyComparer, keys) && ReferenceEquals(result.ElementComparer, elements)
                && result.Count == 900 && result[-1].Count == 0, "Index");
            foreach (var group in expected)
                Checks.Require(group.SequenceEqual(result[group.Key]) && group.Sum(e => e.Quantity) == book.Reserved[group.Key], "Lines");
        }
        ComparePair("group", 8, () => Group(rows, key, element, keys, elements),
            () => rows.ToValueLookup(key, element, keys, elements), Check, handFirst);
        // Each round starts with the same builder and appends exactly one line to an existing group.
        var line = rows[0];
        for (int round = -5; round < 24; round++)
        {
            var builder = new ValueLookupBuilder<int, Entry>();
            foreach (var r in rows) builder.Add(r.Sku, r);
            var old = builder.Build();
            ValueLookup<int, Entry> next = null!;
            Comparison.Measure("append,product", round, () => { builder.Add(line.Sku, line); next = builder.Build(); });
            Check(old);
            Checks.Require(next[line.Sku].SequenceEqual(old[line.Sku].Append(line)) &&
                ReferenceEquals(next, builder.Build()) && ReferenceEquals(next[rows[1].Sku], old[rows[1].Sku]), "Append");
        }
    }

    private static void ComparePair<T>(string op, int n, Func<T> hand, Func<T> product, Action<T> verify, bool handFirst)
    {
        for (int round = -8; round < 24; round++)
        for (int i = 0; i < 2; i++)
        {
            bool manual = (((round + i) & 1) == 0) == handFirst;
            var run = manual ? hand : product;
            int count = round == -8 ? 1 : n;
            T result = default!;
            Comparison.Measure($"{op},{(manual ? "hand" : "product")}", round == -8 ? 24 : round, () =>
            {
                for (int j = 0; j < count; j++) result = run();
            });
            verify(result);
        }
    }
}
