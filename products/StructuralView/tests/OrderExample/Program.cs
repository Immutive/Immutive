using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using OrderExample;

var before = OrderCase.Before();
var after = OrderCase.After();

var oldLine = before.Lines.Single(line => line.Id == 7);
var newLine = after.Lines.Single(line => line.Id == 7);
Require(oldLine is { UnitPrice: 100m, Quantity: 1, Subtotal: 100m }, "変更前の明細 7");
Require(newLine is { UnitPrice: 50m, Quantity: 2, Subtotal: 100m }, "変更後の明細 7");
Require(before.Lines.Single(line => line.Id == 8).UnitPrice == 25m &&
        after.Lines.Single(line => line.Id == 8).UnitPrice == 40m, "選択範囲外の明細 8");
Require(before.Shipping.Cost == 1200m && after.Shipping.Cost == 1500.5m, "丸める前の送料");

// 標準属性だけで表示の基準を作る。同じ属性を異なる言語で繰り返し使う。
var shipping = typeof(Order).GetProperty(nameof(Order.Shipping))!;
var cost = typeof(ShippingOptions).GetProperty(nameof(ShippingOptions.Cost))!;
var parent = shipping.GetCustomAttribute<DisplayAttribute>()!;
var child = cost.GetCustomAttribute<DisplayAttribute>()!;
var format = cost.GetCustomAttribute<DisplayFormatAttribute>()!.DataFormatString!;
const string english = "| UI language | Number format | Field | Before | After |";
const string japanese = "| 表示言語 | 数値書式 | 項目 | 変更前 | 変更後 |";
var rows = new List<string> { "|---|---|---|---:|---:|" };

var originalLanguage = CultureInfo.CurrentUICulture;
try
{
    foreach (var item in OrderCase.ShippingExamples)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(item.Language);
        var culture = CultureInfo.GetCultureInfo(item.Format);
        var path = parent.GetName() + item.Separator + child.GetName();
        var left = string.Format(culture, format, before.Shipping.Cost);
        var right = string.Format(culture, format, after.Shipping.Cost);
        Require((path, left, right) == (item.Path, item.Before, item.After),
            $"{item.Language}/{item.Format} での表示 {path} {left} → {right}");
        rows.Add($"| {item.Language} | {item.Format} | {path} | {left} | {right} |");
    }
}
finally
{
    CultureInfo.CurrentUICulture = originalLanguage;
}

var body = string.Join('\n', rows);
Console.WriteLine($"{english}\n{body}");
foreach (var path in args)
{
    var header = path.EndsWith(".ja.md", StringComparison.Ordinal) ? japanese : english;
    var readme = File.ReadAllText(path).ReplaceLineEndings("\n");
    var tables = readme.Split("\n\n", StringSplitOptions.TrimEntries)
        .Where(block => block.StartsWith(header + "\n", StringComparison.Ordinal));
    Require(tables.SequenceEqual([$"{header}\n{body}"]), $"{path} の送料表示");
}

static void Require(bool success, string description)
{
    if (!success)
        throw new InvalidOperationException($"期待値と一致しません。{description}");
}
