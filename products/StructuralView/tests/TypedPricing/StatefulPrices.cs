using System.Globalization;
using Immutive.StructuralView;
using Report = Immutive.StructuralView.StructureReportValue<decimal>;

internal static class StatefulPrices
{
    private enum Status { Amount, Text, Pending, Error }
    private sealed record Rate(Status State, decimal? Amount = null, string? Code = null);
    private sealed record Quote(Rate? Price);
    private sealed record Envelope(Quote Quote);

    internal static void Check()
    {
        var reflection = StructureSchema.From<Quote>("rates", r => r.For<Rate>().AsScalar());
        Check(reflection, reflection.GetField(x => x.Price));

        StructureField<Quote, Rate?> price = null!;
        var manual = StructureSchema.Define<Quote>("rates", b =>
            price = b.Scalar(nameof(Quote.Price), x => x.Price));
        Check(manual, price);

        var product = PriceList.StructureFields.Items.Source.Element;
        var reportPrice = PriceList.StructureFields.Items.Price;
        var formatted = product.WithVariantFormat<Report, decimal>(reportPrice,
            (x, culture) => x.ToString("F1", culture), (_, _) => "未着");
        var item = new Product(7, new Report.Unavailable("PENDING"));
        if (formatted.Select(reportPrice).Read(item).ForDisplay(new StructureStyle()).Values.Single().Text != "未着")
            throw new InvalidOperationException("生成した帳票型の書式を変更できません。");
        UseCase.Verified(21);
    }

    private static void Check(StructureSchema<Quote> source, StructureField<Quote, Rate?> price)
    {
        var scale = EqualityComparer<decimal?>.Create((x, y) => Cent(x) == Cent(y), x => Cent(x).GetHashCode());
        static decimal? Cent(decimal? value) => value is { } n ? Math.Round(n, 2, MidpointRounding.AwayFromZero) : null;
        static (bool IsValue, decimal? Value) Extract(Rate? price)
        {
            ArgumentNullException.ThrowIfNull(price);
            return (price.State == Status.Amount, price.Amount);
        }

        var withType = source.WithVariant(price, Extract);
        var style = new StructureStyle { Culture = CultureInfo.InvariantCulture };
        var display = withType.WithVariantFormat<Rate?, decimal?>(price,
            (amount, culture) => amount?.ToString("F2", culture) ?? "金額なし",
            (other, _) => other?.Code ?? "値なし");
        var rounded = display.WithVariantComparer(price, scale, EqualityComparer<Rate?>.Default, "cent/v1");
        var before = new Quote(new(Status.Amount, 100.001m));
        var after = new Quote(new(Status.Amount, 100.002m));
        var text = new Quote(new(Status.Text, Code: "100.00"));
        var error = new Quote(new(Status.Error, Code: "PENDING"));
        var pending = new Quote(new(Status.Pending, Code: "PENDING"));

        if (!source.Compare(before, after).HasChanges || !withType.Compare(before, after).HasChanges ||
            !display.Compare(before, after).HasChanges || rounded.Compare(before, after).HasChanges ||
            !rounded.Compare(error, pending).HasChanges || !rounded.Compare(before, text).HasChanges)
            throw new InvalidOperationException("基本型の設定、比較規則、状態の区別を独立させます。");

        var metadata = rounded.GetFields().Single();
        if (price.Info.IsNumeric || metadata.ValueType != typeof(Rate) || metadata.BasicType != typeof(decimal?) ||
            !metadata.IsNumeric || metadata.Contract?.ComparisonId != "cent/v1")
            throw new InvalidOperationException("格納型、基本型、比較 ID のいずれかが異なります。");
        var selected = rounded.RestoreSelection(rounded.Select(price).SaveSelection());
        if (!ReferenceEquals(before.Price, selected.Read(before).Values.Single().Value) ||
            selected.Compare(before, after).HasChanges)
            throw new InvalidOperationException("選択の復元後も元の格納値と比較規則を保持します。");
        var sameText = selected.Compare(before, text).ForDisplay(style);
        if (sameText.Before.Values.Single().Text != "100.00" || sameText.After.Values.Single().Text != "100.00" ||
            sameText.Changes.Single().Change.Kind != StructureChangeKind.Modified)
            throw new InvalidOperationException("表示が一致しても数値と代替文字を区別します。");

        var missing = new Quote(Price: null);
        var empty = new Quote(new(Status.Amount));
        if (!selected.Compare(missing, empty).HasChanges ||
            !selected.Read(missing).ForDisplay(style).Values.Single().Text.StartsWith("値なし", StringComparison.Ordinal) ||
            selected.Read(empty).ForDisplay(style).Values.Single().Text != "金額なし")
            throw new InvalidOperationException("格納値の null と通常値の null を区別します。");

        StructureGroup<Envelope, Quote> child = null!;
        var parent = StructureSchema.Define<Envelope>("parent", b =>
            child = b.Group(nameof(Envelope.Quote), x => x.Quote, rounded));
        var placement = parent.Select(child.Get(price));
        if (placement.Compare(new(before), new(after)).HasChanges ||
            placement.Read(new(before)).ForDisplay(style).Values.Single().Text != "100.00" ||
            parent.GetFields(parent.GetFields().Single()).Single().BasicType != typeof(decimal?))
            throw new InvalidOperationException("グループで抽出規則を再利用できません。");

        Throws(() => source.WithVariantComparer(price, scale, EqualityComparer<Rate?>.Default));
        Throws(() => withType.WithVariant(price, Extract));
        Throws(() => withType.WithVariantComparer(price, StringComparer.Ordinal, EqualityComparer<Rate?>.Default));
    }

    private static void Throws(Action action)
    {
        try { action(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("未設定、重複、型不一致を拒否してください。");
    }
}
