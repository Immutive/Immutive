// Input: New unit price | 新しい単価
// Try: Use the generated model in another assembly to track line 7 after a reorder. Package installation is tested separately. | 別アセンブリで生成したモデルを使い、並べ替え後の明細 7 の単価を追跡します。パッケージの導入は別に検証します。
using OrderExample;

namespace Scenarios.Case39;

public static class Example
{
    public static string Run(int input)
    {
        // The site references Playground.Core. The NuGet check runs in eng/verify_usage.py.
        // サイトは Playground.Core を参照します。NuGet の検証は eng/verify_usage.py が行います。
        var model = typeof(Order).Assembly;
        var app = typeof(Example).Assembly;
        if (model == app) throw new InvalidOperationException("Expected a separate model assembly.");

        var before = new Order(new(1200m), [new(7, 100m, 1), new(8, 25m, 1)]);
        var after = before with { Lines = [before.Lines[1], before.Lines[0] with { UnitPrice = input }] };
        var price = Order.StructureFields.Lines.ByKey(7).UnitPrice;
        var change = Order.StructureSchema.Select(price).Compare(before, after).Changes.Single();
        return $"Model   {model.GetName().Name}\nApp   {app.GetName().Name}\n" +
               $"{change.Path}   {change.Before!.Value} → {change.After!.Value}";
    }
}
