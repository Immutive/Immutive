using System.Globalization;
using System.Runtime.CompilerServices;
using Immutive.StructuralView;

internal static class BulkViews
{
    internal static void Check()
    {
        Shared();
        Recursive();
        Visit();
        foreach (var source in new[] { Estimate.StructureSchema, StructureSchema.From<Estimate>("estimate") })
        {
            Repeat(source, all: true);
            Repeat(source, all: false);
            Failures(source);
        }
        Console.WriteLine("型と共有定義への計算モデルの追加、再帰、書式、契約、変換と失敗の共有を確認しました。");
    }

    private sealed record Label(string Region, int Fee);

    private static void Shared()
    {
        static StructureSchema<Address> Define() =>
            StructureSchema.Define<Address>("address", b => b.Scalar("Zone", x => x.Zone));
        var shared = Define();
        var other = Define();
        StructureGroup<Order, Address> shipping = null!, billing = null!, registered = null!;
        var orders = StructureSchema.Define<Order>("orders", b =>
        {
            shipping = b.Group("Shipping", o => o.Shipping, shared);
            billing = b.Group("Billing", o => o.Billing, shared);
            registered = b.Group("Registered", o => o.Registered, other);
        });
        var contract = new StructureFieldContract("JPY", "fee-v1", "exact", "delivery");
        var missing = new StructureResourceKey(typeof(Label), "DeliveryFee");
        StructureField<Label, string> region = null!;
        StructureField<Label, int> fee = null!;
        var view = StructureSchema.Define<Label>("delivery", b =>
        {
            region = b.Scalar("Region", x => x.Region);
            fee = b.WithDisplayDefaults(new(), missing)
                .Scalar("Fee", x => x.Fee, _ => "送料", format: (v, _) => $"{v}円", contract: contract);
        }).WithComparer(region, StringComparer.OrdinalIgnoreCase, "ignore-case")
          .WithFormat(fee, (v, _) => v > 100 ? $"送料{v}" : null);
        int calls = 0;
        Label Map(Address a)
        {
            Interlocked.Increment(ref calls);
            return new(a.Zone == 1 ? "Kyoto" : "KYOTO", a.Zone * 100);
        }
        var labels = StructureSchema.From<Label>("labels",
            r => r.For<string>().Equality(StringComparer.OrdinalIgnoreCase, "fold"));
        var locations = orders.ExtendShared(shared, labels, Map, out _);
        var unlabelled = labels.WithComparer(labels.GetField(x => x.Region), StringComparer.Ordinal);
        var anonymous = orders.ExtendShared(shared, unlabelled, Map, out _);
        Require(locations.GetDescendants().Count(f => f.Contract?.ComparisonId == "fold") == 2);
        Require(locations.ExportStructure(t => t.Name).Compare(anonymous.ExportStructure(t => t.Name)) is
            [{ SchemaId: "labels", FieldId: "Region", Before.ComparisonId: "fold", After.ComparisonId: null }]);
        var quote = orders.ExtendShared(shared, view, Map, out var fees);
        var all = orders.ExtendAll(view, (Address a) => Map(a), out _);
        var amount = fees.Get(fee);
        var selected = quote.Select(shipping.Get(amount), shipping.Get(fees.Get(region)), billing.Get(amount));
        var address = new Address(1);
        var input = new Order(address, address, address);
        Require(orders.GetDescendants().All(f => f.MemberId != "Fee"));
        var items = quote.GetDescendants().Where(f => f.MemberId == "Fee").ToArray();
        Require(items.Length == 2 && items.All(f => f.Contract == contract && f.SchemaId == view.Id &&
            f.GetDisplayName(CultureInfo.InvariantCulture) == "送料"));
        Require(all.GetDescendants().Count(f => f.Contract == contract) == 3);
        // 追加した全配置で翻訳を検査し、同じ不足は 1 件だけ返す。計算は実行しない。
        // Check translations at every placement. Report each missing translation once without running calculations.
        var language = CultureInfo.InvariantCulture;
        Require(orders.GetMissingTranslations(language).Count == 0);
        Require(view.GetMissingTranslations(language).SequenceEqual([missing]));
        Require(quote.GetMissingTranslations(language).SequenceEqual([missing]));
        Require(all.GetMissingTranslations(language).SequenceEqual([missing]) && calls == 0);
        var original = quote.ExportStructure(t => t.Name);
        Require(original.Compare(StructureDefinitionSnapshot.FromJson(original.ToJson())).Count == 0);
        var revised = orders.ExtendShared(shared, view.WithContract(fee, new("JPY", "fee-v2")), Map, out _);
        Require(original.Compare(revised.ExportStructure(t => t.Name)).Single() is { FieldId: "Fee", SchemaId: "delivery" });
        Reject<ArgumentException>(() => quote.Select(registered.Get(amount)));
        Reject<ArgumentException>(() => all.Select(shipping.Get(amount)));
        Reject<ArgumentException>(() => orders.ExtendShared(Define(), view, Map, out _));
        Reject<ArgumentException>(() => quote.ExtendShared(other, view, Map, out _));
        Reject<ArgumentException>(() => quote.ExtendAll<Address>("another", b => b.Scalar("Fee", a => a.Zone)));
        Reject<ArgumentException>(() => quote.WithContract(quote.GetField<int>("Shipping", "Fee"), new("USD")));
        Reject<ArgumentException>(() => orders.ExtendAll(orders, (Address _) => input, out _));
        Reject<ArgumentException>(() => orders.ExtendAll(Part.StructureSchema, (Address _) => new Part(1, 1, []), out _));
        Reject<ArgumentException>(() => orders.ExtendAll(Estimate.StructureSchema, (Address _) => new Estimate([], []), out _));
        Reject<InvalidOperationException>(() => selected.ExtendShared(other, view, Map, out _));
        Reject<InvalidOperationException>(() => orders.ExtendShared(shared, view.Select(fee), Map, out _));
        Require(quote.Select(shipping.Get(amount)).Read(input with { Shipping = null! }).Values.Single()
            .Status == StructureValueStatus.NullAncestor);
        Require(calls == 0);

        // 入力の参照が同じでも、配送先と請求先がそれぞれの結果を持つ。
        // Shipping and billing get separate results even when they share an input instance.
        var before = selected.Read(input);
        var after = selected.Read(input with { Shipping = new(2) });
        var comparison = selected.CompareTrees(before, after);
        Parallel.For(0, 16, i =>
        {
            Require(comparison.Changes.Single() is { Before.Value: 100, After.Value: 200 });
            Require(comparison.Before.ForDisplay(new()).Values.Count(v => v.Text == "100円") == 2);
            Require(comparison.After.ForDisplay(new()).Values.Count(v => v.Text == "送料200") == 1);
        });
        Require(calls == 4);
        Require(selected.CompareTrees(after, before).Changes.Single().After!.Value is 100 && calls == 4);
        Require(all.RestoreSelection(selected.SaveSelection()).Read(input).Values.Count() == 3 && calls == 6);
        Require(all.Read(input).Values.Count(v => v.Value is 100) == 3 && calls == 9);

        // 二つ目の計算モデルを加えても、別のモデルの変換は不要な限り実行しない。
        // Adding a second pricing model keeps each conversion lazy.
        var both = quote.ExtendShared(shared, Prices.StructureSchema,
            a => new Prices(a.Zone, a.Zone), out var prices);
        var total = prices.Get(Prices.StructureFields.Total);
        Require(both.Select(shipping.Get(total)).Read(input).Values.Single().Value is 1m && calls == 9);
        Require(both.Select(shipping.Get(total), shipping.Get(amount)).Read(input).Values.Count() == 2 && calls == 10);
    }

    private static void Recursive()
    {
        var parts = StructureSchema.Define<Part>("part", b =>
        {
            b.Scalar("Id", p => p.Id);
            b.Scalar("Quantity", p => p.Quantity);
            b.RepeatSelf("Children", p => p.Children, p => p.Id);
        });
        var before = new Part(1, 1, [new(2, 2, [new(3, 3, []), new(4, 6, [])])]);
        var after = new Part(1, 1, [new(2, 2, [new(4, 6, []), new(3, 5, [])])]);
        string? saved = null;
        foreach (var source in new[] { parts, Part.StructureSchema, StructureSchema.From<Part>("part") })
        {
            var children = source.GetRepeat<Part>("Children");
            var leaf = children.ByKey(2).Repeat(children.Element.GetRepeat<Part>("Children")).ByKey(3);
            var calls = 0;
            Prices Calculate(Part p)
            {
                Interlocked.Increment(ref calls);
                return new(p.Quantity * 100, p.Quantity * 110);
            }
            var view = Prices.StructureSchema.WithContract(Prices.StructureFields.Total, new("JPY", "tax-v1"));
            var all = source.ExtendAll(view, (Part p) => Calculate(p), out var fields);
            var shared = source.ExtendShared(source, view, Calculate, out var pair);
            var selected = all.Select(leaf.Get(fields.Get(Prices.StructureFields.Subtotal)),
                leaf.Get(fields.Get(Prices.StructureFields.Total)));
            saved ??= selected.SaveSelection();
            var comparison = shared.RestoreSelection(saved).Compare(before, after);
            Require(calls == 0);
            Parallel.For(0, 16, i =>
            {
                Require(comparison.Changes.Count() == 2);
                var total = comparison.Changes.Single(c => c.Path[^1].MemberId == "Total");
                Require(total.Path[^2].Key is 3 && total is { Before.Value: 330m, After.Value: 550m });
                Require(comparison.After.TryGetNode(total.Path, out var node) && node.Value is 550m);
            });
            Require(calls == 2);
            Require(shared.Select(pair.Get(Prices.StructureFields.Total)).Read(before).Values.Single().Value is 110m);
            Require(all.Read(before).Values.Count(v => v.Value is decimal) == 8 && calls == 7);
            Require(shared.GetDescendants(maxDepth: 6).Count(f => f.Contract?.CalculationId == "tax-v1") >= 3);
            var snapshot = shared.ExportStructure(t => t.Name);
            Require(snapshot.Compare(StructureDefinitionSnapshot.FromJson(snapshot.ToJson())).Count == 0);
            var root = source.ExtendRoot(b => b.Scalar("RootOnly", p => p.Id));
            Require(root.Read(before).Values.Count(v => v.Path[^1].MemberId == "RootOnly") == 1);
            var derived = source.Extend(b => b.Scalar("Extra", p => p.Id));
            Require(derived.Read(before).Values.Count(v => v.Path[^1].MemberId == "Extra") ==
                (ReferenceEquals(parts, source) || ReferenceEquals(source, Part.StructureSchema) ? 4 : 1));
        }
    }

    private static void Repeat(StructureSchema<Estimate> source, bool all)
    {
        var calls = 0;
        var view = StructureSchema.From<Prices>("prices");
        var parts = source.GetRepeat<Charge>("Parts");
        var quote = source.ExtendShared(parts.Element, view, c =>
        {
            Interlocked.Increment(ref calls);
            return new Prices(c.Quantity * c.UnitPrice, c.Quantity * c.UnitPrice * 1.1m);
        }, out var prices);
        var targets = all ? parts.All() : parts.ByKey(79);
        var selected = quote.Select(targets.Get(prices.Get(view.GetField<decimal>("Subtotal"))),
            targets.Get(prices.Get(view.GetField<decimal>("Total"))));
        var inputs = Enumerable.Range(1, 150).Select(id => new Charge(id, 3, 10m)).ToArray();
        var before = new Estimate(inputs, []);
        var after = new Estimate([.. inputs.Reverse().Select(c => c.Id == 79 ? c with { Quantity = 5 } : c)], []);
        Require(quote.Select(parts.ByKey(79).Get(parts.Element.GetField<int>("Quantity"))).Read(before)
            .Values.Single().Value is 3);
        var comparison = selected.Compare(before, after);
        Require(calls == 0);
        Parallel.For(0, 16, i =>
        {
            var changes = comparison.Changes.ToArray();
            Require(changes.Count(c => c.Kind == StructureChangeKind.Reordered) == (all ? 1 : 0));
            Require(changes.Count(c => c.Kind == StructureChangeKind.Modified && c.Path[^2].Key is 79) == 2);
            var tree = i % 2 == 0 ? comparison.Before : comparison.After;
            var total = tree.Values.Single(v => v.Path[^2].Key is 79 && v.Path[^1].MemberId == "Total");
            Require(total.Value is decimal && tree.TryGetNode(total.Path, out var node) && Equals(total.Value, node.Value));
        });
        Require(calls == 2 * (all ? inputs.Length : 1));
    }

    private struct Totals : IStructureValueVisitor, IStructureChangeVisitor
    {
        internal decimal Amount;
        public bool Structural(StructureChange change) => throw new Exception(change.Kind.ToString());
        public bool Value<T>(in StructureVisitPath path, T value)
        {
            if (value is decimal amount) Amount += amount;
            return true;
        }
        public bool Modified<T>(in StructureVisitPath path, T before, T after)
        {
            if (before is decimal first && after is decimal last) Amount += last - first;
            return true;
        }
    }

    private static void Visit()
    {
        int calls = 0;
        var schema = Estimate.StructureSchema.ExtendAll(Prices.StructureSchema, (Charge item) =>
        {
            calls++;
            return new Prices(item.Quantity * item.UnitPrice, item.Quantity * item.UnitPrice * 1.1m);
        }, out _);
        var before = new Estimate([new(1, 1, 10m), new(2, 1, 20m)], []);
        var after = new Estimate([new(1, 2, 10m), new(2, 1, 20m)], []);
        var values = new Totals();
        Require(schema.VisitValues(before, ref values) && values.Amount == 93m && calls == 2);
        var changes = new Totals();
        Require(schema.VisitChanges(before, after, ref changes) && changes.Amount == 21m && calls == 6);
    }

    private static void Failures(StructureSchema<Estimate> source)
    {
        var failure = new InvalidOperationException("単価を取得できません。");
        int calls = 0;
        var quote = source.ExtendAll(Prices.StructureSchema, (Charge _) =>
        {
            Interlocked.Increment(ref calls);
            throw failure;
        }, out var fields);
        var part = source.GetRepeat<Charge>("Parts").All();
        var selected = quote.Select(part.Get(fields.Get(Prices.StructureFields.Subtotal)),
            part.Get(fields.Get(Prices.StructureFields.Total)));
        var input = new Estimate([new(1, 1, 100m)], []);
        var tree = selected.Read(input);
        Parallel.For(0, 16, i =>
        {
            var error = Reject<InvalidOperationException>(() =>
                _ = tree.Root.Children.Single().Children.Single().Children[i % 2].Value);
            Require(ReferenceEquals(error, failure));
        });
        Require(calls == 1);

        int roots = 0;
        var item = source.GetRepeat<Charge>("Parts").Element;
        var root = item.ExtendShared(item, Prices.StructureSchema, _ =>
        {
            Interlocked.Increment(ref roots);
            return null!;
        }, out var extras);
        var invalid = root.Select(extras.Get(Prices.StructureFields.Subtotal), extras.Get(Prices.StructureFields.Total))
            .Read(input.Parts[0]);
        var first = Reject<InvalidOperationException>(() => _ = invalid.Root.Children[0]);
        var next = Reject<InvalidOperationException>(() => _ = invalid.Root.Children[1]);
        Require(ReferenceEquals(first, next) && roots == 1);
    }

    private static T Reject<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T error) { return error; }
        throw new Exception(typeof(T).Name);
    }

    private static void Require(bool result, [CallerArgumentExpression(nameof(result))] string? test = null)
    {
        if (!result) throw new Exception(test);
    }
}
