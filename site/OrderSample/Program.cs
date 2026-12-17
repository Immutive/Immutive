using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Immutive.StructuralView;
using OrderExample;

if (args is not [var output])
    throw new ArgumentException("Pass the path of the JSON file to write.");

var before = OrderCase.Before();
var after = OrderCase.After();
var result = Compare(before, after);
if (!result.Before.Values.Select(v => v.Value).SequenceEqual([1200m, 100m, 100m]) ||
    !result.After.Values.Select(v => v.Value).SequenceEqual([1500.5m, 50m, 100m]) ||
    result.Changes.Count() != 2)
    throw new InvalidOperationException("The published example expects two changes across three selected fields.");

// The same key can move. A quantity change can also affect just the subtotal.
// 並び替えてもキーで追跡します。数量の変更で小計だけが変わる場合も確かめます。
Compare(before, after with { Lines = after.Lines.Reverse().ToArray() });
Compare(before, before with { Lines = [new(7, 100m, 2), before.Lines[1]] });
Compare(before, before);

using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("SampleSource")!);
var source = reader.ReadToEnd().ReplaceLineEndings("\n").Split('\n');
var sample = new
{
    typed = Snippet("typed"),
    plain = Snippet("plain"),
    en = Render(result, "en-US", " / "),
    ja = Render(result, "ja-JP", "・"),
    tour = new { en = Concepts.Tour.Build("en-US"), ja = Concepts.Tour.Build("ja-JP") }
};
File.WriteAllBytes(output, JsonSerializer.SerializeToUtf8Bytes(sample));

// Publish the actual compiled examples, including their original line breaks.
// コンパイルしたコードから両方の例を取り出し、改行を保って掲載します。
string Snippet(string name)
{
    int start = Array.IndexOf(source, $"    #region {name}");
    int end = Array.IndexOf(source, "    #endregion", start + 1);
    if (start < 0 || end <= start + 1) throw new InvalidOperationException($"Missing sample {name}.");
    return string.Join('\n', source[(start + 1)..end].Select(line => line.Length == 0 ? "" : line[4..]));
}

static StructureComparison Compare(Order before, Order after)
{
    // Both orders contain exactly one line with ID 7.
    // 変更前と変更後の注文に、ID が 7 の明細が 1 件ずつあります。
    #region typed
    var schema = Order.StructureSchema;
    var fields = Order.StructureFields;
    var line = fields.Lines.ByKey(7);

    var selected = schema.Select(
        fields.Shipping.Cost,
        line.UnitPrice,
        line.Subtotal);

    var comparison = selected.Compare(before, after);
    #endregion

    #region plain
    var oldLine = before.Lines.Single(x => x.Id == 7);
    var newLine = after.Lines.Single(x => x.Id == 7);

    (string Field, decimal Before, decimal After)[] rows =
    [
        ("Cost", before.Shipping.Cost, after.Shipping.Cost),
        ("UnitPrice", oldLine.UnitPrice, newLine.UnitPrice),
        ("Subtotal", oldLine.Subtotal, newLine.Subtotal)
    ];
    var changes = rows.Where(x => x.Before != x.After);
    #endregion

    static string Field(StructurePath path) => path switch
    {
        [{ MemberId: "Shipping" }, { MemberId: "Cost" }] => "Cost",
        [{ MemberId: "Lines" }, { Key: 7 }, { MemberId: "UnitPrice" or "Subtotal" }] => path[^1].MemberId!,
        _ => throw new InvalidOperationException($"Unexpected field {path}.")
    };

    var left = comparison.Before.Values.Select(v => (Field(v.Path), (decimal)v.Value!));
    var right = comparison.After.Values.Select(v => (Field(v.Path), (decimal)v.Value!));
    var modified = comparison.Changes.Select(c => c is
        { Kind: StructureChangeKind.Modified, Before.Value: decimal a, After.Value: decimal b }
            ? (Field(c.Path), a, b) : throw new InvalidOperationException($"Unexpected change {c.Kind}."));

    if (!left.SequenceEqual(rows.Select(x => (x.Field, x.Before))) ||
        !right.SequenceEqual(rows.Select(x => (x.Field, x.After))) ||
        !modified.OrderBy(x => x.Item1, StringComparer.Ordinal)
            .SequenceEqual(changes.OrderBy(x => x.Field, StringComparer.Ordinal)))
        throw new InvalidOperationException("The C# samples disagree on the selected values or their changes.");

    return comparison;
}

static object Render(StructureComparison comparison, string language, string separator)
{
    var culture = CultureInfo.GetCultureInfo(language);
    // Include line 7's unchanged subtotal so readers can compare it with the unit price.
    // 単価との違いが分かるように、変化のない明細 7 の小計も表示します。
    var flat = new StructureStyle
    {
        UICulture = culture, Culture = culture, PathSeparator = separator,
        Layout = new StructureLayout.Flat(), DifferencesOnly = false
    };
    return new
    {
        table = comparison.RenderHtml(flat),
        tree = comparison.RenderHtml(flat with { Layout = new StructureLayout.Tree() }),
        markdown = comparison.RenderMarkdown(flat)
    };
}
