using System.Globalization;
using Immutive.StructuralView;
using Price = Immutive.StructuralView.StructureReportValue<decimal>;

internal static class SupplierPrice
{
    private enum Status { Received, Note, Pending, Invalid }
    private readonly record struct Rate(Status State, decimal Amount, string Code);
    private sealed record Quote(Rate Purchase, Rate Sale);

    private static Price Convert(Rate value) => value.State switch
    {
        Status.Received => new Price.Value(value.Amount),
        Status.Note => new Price.Text(value.Code),
        Status.Pending => new Price.Unavailable(value.Code),
        Status.Invalid => new Price.Error(value.Code),
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    internal static void Check()
    {
        var input = new Quote(new(Status.Received, 100.001m, ""), new(Status.Received, 100.001m, ""));
        var revised = new Quote(new(Status.Received, 100.002m, ""), new(Status.Received, 100.002m, ""));
        var cents = EqualityComparer<Price>.Create((a, b) => (a, b) switch
        {
            (Price.Value x, Price.Value y) => Cent(x.Data) == Cent(y.Data),
            _ => Equals(a, b)
        }, value => value is Price.Value amount ? Cent(amount.Data).GetHashCode() : value.GetHashCode());
        static decimal Cent(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

        // 両価格とも通常はセント単位。仕入価格を監査する定義のみ完全一致に変更する。
        // Both prices normally compare to the cent. The audit compares the purchase price at full precision.
        StructureField<Quote, Price> purchase = null!;
        var summary = StructureSchema.Define<Quote>("quote", b =>
        {
            StructureField<Quote, Price> Register(string id, Func<Quote, Rate> read) =>
                b.Scalar(id, x => Convert(read(x)), comparer: cents, contract: new("USD", comparisonId: "cent/v1"));
            purchase = Register(nameof(Quote.Purchase), x => x.Purchase);
            Register(nameof(Quote.Sale), x => x.Sale);
        });
        var audit = summary.WithComparer(purchase, EqualityComparer<Price>.Default, "exact/v1");
        if (summary.Compare(input, revised).HasChanges ||
            audit.Compare(input, revised).Changes.Single().Path[0].MemberId != nameof(Quote.Purchase))
            throw new InvalidOperationException("仕入価格だけを完全一致で比較できません。");

        foreach (var sign in new[] { 1, -1 })
        {
            var half = input with { Sale = new(Status.Received, sign * 100.005m, "") };
            var rounded = half with { Sale = new(Status.Received, sign * 100.01m, "") };
            if (summary.Compare(half, rounded).HasChanges)
                throw new InvalidOperationException("端数が半分の金額をゼロから遠い側に丸めていません。");
        }

        var selected = audit.Select(purchase);
        var pending = input with { Purchase = new(Status.Pending, 0m, "PENDING") };
        var failed = input with { Purchase = new(Status.Invalid, 0m, "IMPORT") };
        var text = input with { Purchase = new(Status.Note, 0m, "100.00") };
        if (summary.Compare(input, text).Changes.Single().Kind != StructureChangeKind.Modified)
            throw new InvalidOperationException("通常画面で数値と代替文字を区別できません。");
        if (!purchase.Info.IsNumeric || purchase.Info.BasicType != typeof(decimal)
            || selected.Read(pending).Values.Single().Value is not Price.Unavailable { Code: "PENDING" }
            || selected.Read(failed).Values.Single().Value is not Price.Error { Code: "IMPORT" })
            throw new InvalidOperationException("仕入価格の状態を取得できません。");

        var style = new StructureStyle { Culture = CultureInfo.InvariantCulture }
            .WithTypeFormat<Price>((value, culture) => value is Price.Value price
                ? Cent(price.Data).ToString("F2", culture) : value.ToString());
        var display = selected.Compare(input, text).ForDisplay(style);
        if (display.Before.Values.Single().Text != "100.00" || display.After.Values.Single().Text != "100.00"
            || display.Changes.Single().Change.Kind != StructureChangeKind.Modified)
            throw new InvalidOperationException("数値と代替文字を区別できません。");
    }
}
