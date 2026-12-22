using Immutive.StructuralView;

[GenerateStructureSchema("invoice")]
internal sealed record Invoice(InvoiceLine[] Lines);

internal sealed class InvoiceLine(int id, double price, double quantity)
{
    internal int Reads;
    public int Id { get { Reads++; return id; } }
    public double Price { get { Reads++; return price; } }
    public double Quantity { get { Reads++; return quantity; } }
}

internal static class ArrayVisits
{
    private struct Trace(int stopAt, Exception? failure = null)
        : IStructureValueVisitor, IStructureChangeVisitor
    {
        internal readonly List<string> Events = [];
        internal int Count;

        private bool Add(string text)
        {
            Events.Add(text);
            if (++Count != stopAt) return true;
            if (failure is not null) throw failure;
            return false;
        }

        public bool Enter(in StructureVisitPath path, StructureGroupKind kind) => Add($"+{kind} {path.ToPath()}");
        public bool Leave(in StructureVisitPath path, StructureGroupKind kind) => Add($"-{kind} {path.ToPath()}");
        public bool Value<T>(in StructureVisitPath path, T value)
            => Add(FormattableString.Invariant($"{path.ToPath()} {typeof(T).Name} {(object?)value ?? "null"}"));
        public bool Modified<T>(in StructureVisitPath path, T before, T after)
            => Add(FormattableString.Invariant($"{path.ToPath()} {typeof(T).Name} {before}→{after}"));
        public bool Structural(StructureChange change) => Add($"{change.Kind} {change.Path}");

        internal void Expect(params string[] expected)
        {
            if (Count != expected.Length || !Events.SequenceEqual(expected))
                throw new InvalidOperationException($"通知が異なります。{Count} 件 [{string.Join(", ", Events)}]");
        }
    }

    internal static void Check()
    {
        CheckMemberCounts();
        var schema = Invoice.StructureSchema;
        var lines = Invoice.StructureFields.Lines;
        Invoice before = new([new(7, 100, 2), new(8, 200, 1)]);
        Invoice after = new([new(7, 101, 2), new(8, 200, 3)]);
        Values(schema, before, "+Object $", "+Sequence $.Lines",
            "+Object $.Lines[0]", "$.Lines[0].Id Int32 7", "$.Lines[0].Price Double 100", "$.Lines[0].Quantity Double 2", "-Object $.Lines[0]",
            "+Object $.Lines[1]", "$.Lines[1].Id Int32 8", "$.Lines[1].Price Double 200", "$.Lines[1].Quantity Double 1", "-Object $.Lines[1]",
            "-Sequence $.Lines", "-Object $");
        if (before.Lines.Any(x => x.Reads != 3)) throw new InvalidOperationException("値を複数回取得しました。");
        Values(schema, new([before.Lines[0], null!]), "+Object $", "+Sequence $.Lines",
            "+Object $.Lines[0]", "$.Lines[0].Id Int32 7", "$.Lines[0].Price Double 100", "$.Lines[0].Quantity Double 2", "-Object $.Lines[0]",
            "$.Lines[1] InvoiceLine null", "-Sequence $.Lines", "-Object $");

        const string price = "$.Lines[0].Price Double 100→101";
        const string quantity = "$.Lines[1].Quantity Double 1→3";
        Compare(schema, before, after, price, quantity);
        Compare(schema, new([new(7, double.NaN, 0)]), new([new(7, double.NaN, -0d)]));
        Compare(schema, before, new([new(7, 101, 2)]), price, "Removed $.Lines[1]");
        Compare(schema, new([new(7, 100, 2)]), after, price, "Added $.Lines[1]");
        Compare(schema, new([null!, new(8, 200, 1)]), after, "Modified $.Lines[0]", quantity);
        Compare(schema, new([before.Lines[0], null!, before.Lines[1]]),
            new([after.Lines[0], after.Lines[0], after.Lines[1]]),
            price, "Modified $.Lines[1]", "$.Lines[2].Quantity Double 1→3");
        var extra = schema.Extend(lines.Source, "subtotal", b => b.Scalar("Total", x => x.Price * x.Quantity));
        Compare(extra, before, after, price, "$.Lines[0].catalog:subtotal.Total Double 200→202", quantity, "$.Lines[1].catalog:subtotal.Total Double 200→600");
        var selected = schema.Select(lines.ByIndex(1).Quantity);
        Values(selected, before, "+Object $", "+Sequence $.Lines", "+Object $.Lines[1]",
            "$.Lines[1].Quantity Double 1", "-Object $.Lines[1]", "-Sequence $.Lines", "-Object $");
        Compare(selected, before, after, quantity);
        Compare(schema.Transform(lines, element => element.Without(lines.Price)), before, after, quantity);
        var byTens = EqualityComparer<double>.Create((x, y) => Math.Floor(x / 10) == Math.Floor(y / 10));
        Compare(schema.Transform(lines, element => element.WithComparer(lines.Price, byTens)), before, after, quantity);
        Compare(schema.WithKey(lines.Source, lines.Id), before, new([before.Lines[1], before.Lines[0]]), "Reordered $.Lines");

        var unopened = new InvoiceLine(7, 100, 2);
        var enter = new Trace(3);
        if (schema.VisitValues(new([unopened]), ref enter) || unopened.Reads != 0)
            throw new InvalidOperationException("要素に入った時点で停止した後に値を取得しました。");
        enter.Expect("+Object $", "+Sequence $.Lines", "+Object $.Lines[0]");

        var failure = new ArithmeticException();
        var failing = StructureSchema.Define<InvoiceLine>("invalid-price", b =>
        {
            b.Scalar("Id", x => x.Id);
            b.Scalar<double>("Price", _ => throw failure);
            b.Scalar("Quantity", x => x.Quantity);
        });
        var check = StructureSchema.Define<Invoice>("check", b => b.Repeat("Lines", x => x.Lines, failing));
        var partial = new Trace(int.MaxValue);
        try
        {
            check.VisitValues(new([unopened, unopened]), ref partial);
            throw new InvalidOperationException("取得時の例外が失われました。");
        }
        catch (ArithmeticException e) when (ReferenceEquals(e, failure)) { }
        partial.Expect("+Object $", "+Sequence $.Lines", "+Object $.Lines[0]", "$.Lines[0].Id Int32 7");
        if (unopened.Reads != 1) throw new InvalidOperationException("取得時の例外の後も評価が続きました。");

        // 最初の単価で停止または例外。数量も次の明細も取得しない。
        // Stopping or throwing at the first price must skip the quantity and the next line.
        foreach (var error in new Exception?[] { null, new ArithmeticException() })
        {
            foreach (var line in before.Lines.Concat(after.Lines)) line.Reads = 0;
            var first = new Trace(5, error);
            try
            {
                if (schema.VisitValues(before, ref first) || error is not null)
                    throw new InvalidOperationException("単価で停止できません。");
            }
            catch (Exception e) when (ReferenceEquals(e, error)) { }
            first.Expect("+Object $", "+Sequence $.Lines", "+Object $.Lines[0]", "$.Lines[0].Id Int32 7", "$.Lines[0].Price Double 100");
            if (before.Lines is not [{ Reads: 2 }, { Reads: 0 }]) throw new InvalidOperationException("停止後に明細を読みました。");
            before.Lines[0].Reads = 0;
            var change = new Trace(1, error);
            try
            {
                if (schema.VisitChanges(before, after, ref change) || error is not null)
                    throw new InvalidOperationException("単価の変更で停止できません。");
            }
            catch (Exception e) when (ReferenceEquals(e, error)) { }
            change.Expect(price);
            if (before.Lines is not [{ Reads: 2 }, { Reads: 0 }] || after.Lines is not [{ Reads: 2 }, { Reads: 0 }])
                throw new InvalidOperationException("差分の停止後に明細を読みました。");
        }
        UseCase.Verified(4);
        UseCase.Verified(38);
    }

    private sealed record Delivery(Package[] Packages);
    private sealed record Package(string? Code, double Fee, int Id, int? Quantity, bool Tracked);

    private sealed class Paths : IStructureValueVisitor, IStructureChangeVisitor
    {
        internal readonly List<string> Seen = [];
        public bool Value<T>(in StructureVisitPath path, T value) => Record(path);
        public bool Modified<T>(in StructureVisitPath path, T before, T after) => Record(path);
        public bool Structural(StructureChange change) => throw new InvalidOperationException(change.Path.ToString());
        private bool Record(in StructureVisitPath path)
        {
            Seen.Add(path.ToPath().ToString());
            return true;
        }
    }

    // 同じ要素型でも定義ごとに項目数が異なる。単一値の型と null の位置も変えて検査する。
    // Vary field counts for the same element type, scalar types and the positions of nulls.
    private static void CheckMemberCounts()
    {
        string[] ids = ["Code", "Fee", "Id", "Quantity", "Tracked"];
        Package original = new("S", 1.5, 7, null, false);
        Package revised = new(null, 1.75, 8, 3, true);
        Delivery before = new([original, original, original]);
        Delivery after = new([revised, original, revised]);
        for (int count = 1; count <= ids.Length; count++)
        {
            var package = StructureSchema.Define<Package>("package", b =>
            {
                if (count >= 5) b.Scalar("Tracked", x => x.Tracked);
                if (count >= 4) b.Scalar("Quantity", x => x.Quantity);
                if (count >= 3) b.Scalar("Id", x => x.Id);
                if (count >= 2) b.Scalar("Fee", x => x.Fee);
                b.Scalar("Code", x => x.Code);
            });
            var schema = StructureSchema.Define<Delivery>("delivery", b =>
                b.Repeat("Packages", x => x.Packages, package));
            IEnumerable<string> Expected(params int[] positions) =>
                positions.SelectMany(i => ids.Take(count).Select(id => $"$.Packages[{i}].{id}"));
            var values = new Paths();
            var changes = new Paths();
            if (!schema.VisitValues(after, values) || !values.Seen.SequenceEqual(Expected(0, 1, 2)) ||
                !schema.VisitChanges(before, after, changes) || !changes.Seen.SequenceEqual(Expected(0, 2)))
                throw new InvalidOperationException($"要素が {count} 項目のときに通知順が変わりました。");
        }
    }

    private static void Values(StructureSchema<Invoice> schema, Invoice input, params string[] expected)
    {
        var trace = new Trace(int.MaxValue);
        if (!schema.VisitValues(input, ref trace)) throw new InvalidOperationException("配列の途中で停止しました。");
        trace.Expect(expected);
    }

    private static void Compare(StructureSchema<Invoice> schema, Invoice before, Invoice after, params string[] expected)
    {
        var trace = new Trace(int.MaxValue);
        if (!schema.VisitChanges(before, after, ref trace)) throw new InvalidOperationException("変更の通知が中断されました。");
        trace.Expect(expected);
    }
}
