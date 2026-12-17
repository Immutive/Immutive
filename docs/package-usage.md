# Compare the price of line 7 with just the package

[日本語](package-usage.ja.md) · [All guides](README.md)

[Try it without installing anything](https://immutive.github.io/StructuralView/playground/?case=48&value=50). Set the new price to 75. The ID lookup follows line 7 to its new position and returns 75. The first position now holds line 8 at 20.

For the **v0.3.0 release**, download the package from [GitHub Releases](https://github.com/Immutive/StructuralView/releases/tag/v0.3.0) and follow the [v0.3.0 instructions](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/package-usage.md).

The steps below use **development version `0.4.0-alpha.1`**. Use the .NET 10 or 11 SDK and `Immutive.StructuralView.0.4.0-alpha.1.nupkg`. The package includes the library and the C# 14 source generator. If you need a copy, [build it from this checkout](overview.md#build-the-package-from-source).

## Create a console app

Create an empty working directory with a `packages` folder inside it. Put the unopened nupkg in that folder. Run every command from the working directory. The `--source` option restricts this restore to your local folder.

```sh
dotnet new console --name OrderGuide --no-restore
dotnet package add Immutive.StructuralView --project OrderGuide --version 0.4.0-alpha.1 --no-restore
dotnet restore OrderGuide --source ./packages --no-http-cache
```

## Select a line by ID

Replace `OrderGuide/Program.cs` with the complete program below. In the revised order, line 7 moves to second place. Line 8 also changes price. Only line 7 is selected, so you should see one price change.

```csharp
using System.Globalization;
using Immutive.StructuralView;

Console.OutputEncoding = new System.Text.UTF8Encoding(false);
var schema = Order.StructureSchema;
// Follow a unique ID because the line can move.
// 明細の位置が変わるので、一意な ID で追跡する。
var selected = schema.Select(Order.StructureFields.Lines.ByKey(7).UnitPrice);
if (args.Length == 2)
{
    // Check the saved definition before restoring a selection on the current schema.
    // 保存時の定義と照合してから、現在のスキーマで選択を復元する。
    var previous = StructureDefinitionSnapshot.FromJson(File.ReadAllText(args[0]));
    if (previous.Compare(schema.ExportStructure(type => type.Name)).Count != 0)
        throw new InvalidDataException("定義が変わりました。選択内容を確認してください。");
    selected = schema.RestoreSelection(File.ReadAllText(args[1]));
}

var before = new Order([new(7, 100m), new(8, 25m)]);
var after = new Order([new(8, 40m), new(7, 50m)]);
var result = selected.Compare(before, after);
var value = result.After.Values.Single();
if (value.Status != StructureValueStatus.Present || value.Value is not 50m ||
    schema.RestoreSelection(selected.SaveSelection()).Read(before).Values.Single().Value is not 100m)
    throw new InvalidOperationException("復元した明細の単価を確認してください。");
var change = result.Changes.Single();
if (change.Kind != StructureChangeKind.Modified || change.Path[1].Key is not 7 ||
    change.Before?.Value is not 100m || change.After?.Value is not 50m)
    throw new InvalidOperationException("明細 7 の単価を確認してください。");

var ja = CultureInfo.GetCultureInfo("ja-JP");
var screen = result.ForDisplay(new() { UICulture = ja, Culture = ja, PathSeparator = "・" });
Console.Write(screen.RenderMarkdown());
File.WriteAllText("order.html", screen.RenderHtml());

[GenerateStructureSchema("orders")]
public sealed record Order([property: StructureDisplayName("明細")] Line[] Lines);

public sealed record Line(
    [property: StructureSchemaKey] int Id,
    [property: StructureSchemaMemberId("price"), StructureDisplayName("単価")] decimal UnitPrice);
```

```sh
dotnet run --project OrderGuide -c Release --no-restore
```

In the [diagram](order-view.svg), you can finish `Select` before you have either order. Call `Compare` once and pass its result to `ForDisplay`. Both `RenderMarkdown` and `RenderHtml` reuse the formatted labels and amounts. Keep the entire input unchanged for as long as you use the result.

Keep the string returned by `selected.SaveSelection()`. Call `schema.RestoreSelection(saved)` on a compatible definition. You can still read the price from `After.Values` if nothing changed. An absent line has status `Missing`. If you declare a nullable price with `decimal?`, a line with an unset price has status `Present` and a null value. [Complete example with missing and unchanged lines](../eng/first-use/Reference.cs)

## Check the output

The program requests Japanese labels. The last column shows 変更なし (unchanged) for the collection and line groups because neither was added or removed. The child field 明細・7・単価 (Lines / 7 / Unit price) shows the only change, from 100 to 50.

```markdown
| 項目 | 変更前 | 変更後 | 差分 |
| --- | --- | --- | --- |
| 明細 | *グループ* | *グループ* | 変更なし |
| 明細・7 | *グループ* | *グループ* | 変更なし |
| 明細・7・単価 | 100 | 50 | 変更 |
```

Each run overwrites `order.html` in the working directory with this HTML fragment.

```html
<table><thead><tr><th scope="col">項目</th><th scope="col">変更前</th><th scope="col">変更後</th><th scope="col">差分</th></tr></thead><tbody>
<tr><th scope="row">明細</th><td><em>グループ</em></td><td><em>グループ</em></td><td>変更なし</td></tr>
<tr><th scope="row">明細・7</th><td><em>グループ</em></td><td><em>グループ</em></td><td>変更なし</td></tr>
<tr><th scope="row">明細・7・単価</th><td>100</td><td>50</td><td>変更</td></tr>
</tbody></table>
```

## Restore the selection after a restart

For this optional step, download the raw JSON for the [definition](../tests/SelectionContracts/Fixtures/order-definition.json) and [selection](../tests/SelectionContracts/Fixtures/order-selection.json) into your working directory. Keep both filenames.

```sh
dotnet run --project OrderGuide -c Release --no-restore -- order-definition.json order-selection.json
```

The property is called `UnitPrice` in C# and uses `price` as its persistent ID. After checking the saved definition, the program restores the selection and writes the same Markdown and HTML. In a real application, use stable type identifiers and review changes to matching and calculation rules. [When a definition changes](restart.md) · [Which saved selections can be restored?](upgrade-0.2.md)

## Troubleshoot the example

| Symptom | What to check |
|---|---|
| Restore cannot find the package | Check the working directory, the `packages` folder and the exact nupkg version. This command searches only the specified source. |
| `Order.StructureSchema` is unavailable | Check `dotnet --version`, the package reference on the model project and `[GenerateStructureSchema]`. Import the model namespace if it differs from the caller's. [Generator diagnostics](../src/StructuralView.Generator/README.md) |
| The definition changed or restoration failed | Keep the original JSON. Compare saved IDs and policies with the current definition. [Identify the selections that failed](keys.md) |

To switch the field names between English and Japanese, replace static `StructureDisplayName` labels with [localized labels](display-defaults.md). For a working example that prints English output, see [the two-project guide](../skills/structuralview/SKILL.md).

## Verification

The [two-project guide](../skills/structuralview/SKILL.md) puts the model and the caller in separate assemblies. It runs independently of the program above.

| Package | SDK | This example | Two projects |
|---|---|---|---|
| 0.4.0-alpha.1 | 10.0.405 | One change. Identical Markdown and HTML after restoring the selection. | Line 7 changed from 100 to 50. Checked display reuse and missing data. |
| 0.4.0-alpha.1 | 11.0.101 | One change. Identical Markdown and HTML after restoring the selection. | Line 7 changed from 100 to 50. Checked display reuse and missing data. |

Each example includes its model definitions, namespace imports and generated property access. The verification script restores from a local folder. It checks the two online guide URLs in the packaged README and verifies that all other links point to files at the package commit. These checks work offline.

To reproduce the checks from a checkout, run `python3 eng/verify_usage.py path/to/Immutive.StructuralView.0.4.0-alpha.1.nupkg` at the repository root. The [script](../eng/verify_usage.py) isolates the working directory and package cache for each SDK and guide.
