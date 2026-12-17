using System.Collections.Immutable;
using Immutive.StructuralView;

internal static class TypeRules
{
    private readonly record struct Money(decimal Amount);
    private sealed record Quote(
        [property: StructureSchemaMemberId("purchase")] Money Purchase,
        Money Sale,
        [property: StructureSchemaIgnore] string Reference,
        string Comment);

    private static decimal Cent(Money price) => Math.Round(price.Amount, 2, MidpointRounding.AwayFromZero);

    internal static void Check()
    {
        var cents = EqualityComparer<Money>.Create((a, b) => Cent(a) == Cent(b), m => Cent(m).GetHashCode());
        var audit = StructureSchema.From<Quote>("quote", rules =>
        {
            rules.For<Money>().AsScalar().Equality(cents, "cent/v1");
            var quote = rules.For<Quote>();
            quote.Member(x => x.Purchase).Equality(EqualityComparer<Money>.Default, "exact/v1");
            quote.Member(x => x.Reference).Include();
            quote.Member(x => x.Comment).Ignore();
        });
        var before = new Quote(new(100.001m), new(100.001m), "Q7", "下書き");
        var after = new Quote(new(100.002m), new(100.002m), "Q7", "確定");
        var purchase = audit.GetField(x => x.Purchase);
        var sale = audit.GetField(x => x.Sale);
        var reference = audit.GetField(x => x.Reference);
        var auditChange = audit.Compare(before, after).Changes.Single();
        if (auditChange.Path[0].MemberId != "purchase" || auditChange.After?.Value is not Money { Amount: 100.002m })
            throw new InvalidOperationException("仕入価格に限って端数まで比較します。");
        if (purchase.Info.Contract?.ComparisonId != "exact/v1" || sale.Info.Contract?.ComparisonId != "cent/v1" ||
            reference.Info.Contract is not null)
            throw new InvalidOperationException("型とメンバーの比較 ID を区別できません。");
        var selected = audit.Select(purchase, sale, reference);
        if (audit.RestoreSelection(selected.SaveSelection()).Read(before).Values.Last().Value is not "Q7" ||
            selected.Compare(before, after).Changes.Count() != 1)
            throw new InvalidOperationException("設定した比較対象と比較方法を復元できません。");

        var details = StructureSchema.From<Quote>("detail");
        if (details.GetFields().Count(x => x.Kind == StructureFieldKind.Group) != 2 ||
            details.GetFields().Any(x => x.MemberId == nameof(Quote.Reference)))
            throw new InvalidOperationException("別の定義に規則が漏れました。");
        var extended = audit.Extend(b => b.Scalar("Tax", x => x.Sale.Amount * 0.1m));
        if (extended.Select(purchase, sale, reference).Compare(before, after).Changes.Count() != 1 ||
            extended.GetField(x => x.Purchase).Info.Contract != purchase.Info.Contract ||
            extended.GetField(x => x.Sale).Info.Contract != sale.Info.Contract)
            throw new InvalidOperationException("拡張時に比較規則が失われました。");
        var strict = audit.WithComparer(sale, EqualityComparer<Money>.Default, "exact/v1");
        if (strict.Compare(before, after).Changes.Count() != 2 || audit.Compare(before, after).Changes.Count() != 1)
            throw new InvalidOperationException("比較器の上書きが派生元に漏れました。");

        CheckAttributes();
        CheckElements();
        Throws<ArgumentException>(() => StructureSchema.From<Quote>("path", r =>
            r.For<Quote>().Member(x => x.Purchase.Amount).Ignore()));
        Throws<InvalidOperationException>(() => StructureSchema.From<Quote>("conflict", r =>
            r.For<Money>().AsStructure().AsScalar()));
        Throws<InvalidOperationException>(() => StructureSchema.From<Quote>("group", r =>
            r.For<Money>().AsStructure().Equality(cents)));
        Throws<ArgumentException>(() => audit.GetField(x => x.Comment));
        UseCase.Verified(2);
        UseCase.Verified(7);
    }

    [StructureSchemaScalar]
    private sealed record Rate(int Code, decimal Amount);
    private sealed record Schedule(Rate Rate,
        [property: StructureSchemaStructure] Rate Detail,
        [property: StructureSchemaScalar] Money Total);
    private sealed record Conflict([property: StructureSchemaStructure, StructureSchemaScalar] Rate Rate);
    private sealed record Invalid([property: StructureSchemaStructure] int Id);
    private sealed record Envelope(Schedule First, Schedule Second);

    private static void CheckAttributes()
    {
        var source = new Schedule(new(7, 300m), new(8, 200m), new(500m));
        var standard = StructureSchema.From<Schedule>("standard");
        var detail = standard.GetGroup<Rate>(nameof(Schedule.Detail));
        var amount = detail.Definition.GetField(x => x.Amount);
        if (standard.Select(detail.Get(amount)).Read(source).Values.Single().Value is not 200m ||
            standard.GetField(x => x.Rate).Info.ValueType != typeof(Rate) ||
            standard.GetField(x => x.Total).Info.ValueType != typeof(Money))
            throw new InvalidOperationException("メンバーへの属性指定を優先します。");

        var expanded = StructureSchema.From<Schedule>("expanded", rules =>
        {
            rules.For<Rate>().AsStructure();
            rules.For<Schedule>().Member(x => x.Detail).AsScalar();
            rules.For<Schedule>().Member(x => x.Total).AsStructure();
        });
        var both = StructureSchema.Define<Envelope>("both", b =>
        {
            b.Group(nameof(Envelope.First), x => x.First, standard);
            b.Group(nameof(Envelope.Second), x => x.Second, expanded);
        });
        var input = new Envelope(source, source);
        if (both.Read(input).Values.Count(x => x.Value is Rate) != 2 ||
            expanded.GetField(x => x.Detail).Info.ValueType != typeof(Rate))
            throw new InvalidOperationException("異なる規則で作った同型のグループを合成できません。");

        Throws<InvalidOperationException>(() => StructureSchema.From<Conflict>("conflict"));
        Throws<NotSupportedException>(() => StructureSchema.From<Invalid>("invalid"));
    }

    private sealed record Book(ImmutableArray<Rate> Current, ImmutableArray<Rate> Previous);

    private static void CheckElements()
    {
        var book = StructureSchema.From<Book>("book", rules =>
        {
            rules.For<Rate>().AsScalar().Equality(EqualityComparer<Rate>.Default, "rate/v1").KeyMember(x => x.Code);
            var lists = rules.For<Book>();
            lists.Member(x => x.Current).Elements<Rate>().AsStructure().KeyBy(x => x.Code + 100);
            lists.Member(x => x.Previous).Elements<Rate>().AsScalar().Positional()
                .Equality(EqualityComparer<Rate>.Create((a, b) => a?.Code == b?.Code, x => x.Code), "code/v1");
        });
        var before = new Book([new(7, 100m), new(8, 120m)], [new(7, 100m)]);
        var after = new Book([new(8, 120m), new(7, 105m)], [new(7, 200m)]);
        var current = book.GetRepeat<Rate>(nameof(Book.Current));
        var value = current.Element.GetField(x => x.Amount);
        var previous = book.GetRepeat<Rate>(nameof(Book.Previous));
        if (book.GetDescendants().Where(f => f.Contract is not null).Single() is not
                { Id: "auto:m:Previous/e", Contract.ComparisonId: "code/v1" } ||
            previous.Element.GetField<Rate>().Info.Contract?.ComparisonId != "code/v1" ||
            previous.Element.Compare(before.Previous[0], after.Previous[0]).HasChanges)
            throw new InvalidOperationException("要素定義を単独で使っても比較規則を保持します。");
        var selected = book.Select(current.ByKey(107).Get(value));
        var changes = book.Compare(before, after).Changes.ToArray();
        if (changes.Length != 2 || changes.Count(c => c.Kind == StructureChangeKind.Reordered) != 1 ||
            selected.Compare(before, after).Changes.Single().After?.Value is not 105m)
            throw new InvalidOperationException("要素の照合と値の比較が混ざりました。");

        var transformed = book.Transform(current, element => element.Without(element.GetField(x => x.Code)));
        if (transformed.RestoreSelection(selected.SaveSelection()).Read(after).Values.Single().Value is not 105m)
            throw new InvalidOperationException("変換時に指定した計算キーを失いました。");

        var keyed = StructureSchema.From<Book>("book", r => r.For<Rate>().KeyMember(x => x.Code));
        if (keyed.GetFields().Any(f => f.Repetition != StructureRepeatKind.KeyedSequence) ||
            keyed.Compare(before, after).Changes.Count(x => x.Kind == StructureChangeKind.Modified) != 2)
            throw new InvalidOperationException("単一値の要素にも型ごとのキー指定を適用します。");
        Throws<InvalidOperationException>(() => StructureSchema.From<Book>("atomic", r =>
            r.For<Book>().Member(x => x.Current).AsScalar().Elements<Rate>().Positional()));
        Throws<InvalidOperationException>(() => StructureSchema.From<Book>("mismatch", r =>
            r.For<Book>().Member(x => x.Current).Elements<object>().Positional()));
    }

    private static void Throws<TException>(Action action) where TException : Exception
    {
        try { action(); }
        catch (TException) { return; }
        throw new InvalidOperationException(typeof(TException).Name);
    }
}
