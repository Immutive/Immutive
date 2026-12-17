# StructuralView

**Define once. View anywhere.**

[日本語](README.ja.md) · [Website](https://immutive.github.io/StructuralView/) · [Online guides](https://immutive.github.io/StructuralView/docs/) · [Project status](https://github.com/Immutive/StructuralView/issues/16)

StructuralView lets you select, read and compare fields in .NET objects. Define an order's structure once, track each line by ID as it moves and render the same comparison as Japanese Markdown and English HTML.

Switch between the tree and the table in the [Playground](https://immutive.github.io/StructuralView/playground/). On line 7, the unit price falls from 100 to 50 and the quantity doubles, so the subtotal stays at 100.

<details>
<summary>Watch the 12-second demo</summary>

![Edit the price, select quantity, view the tree in Japanese and switch to Markdown.](site/assets/media/playground.gif)

</details>

[Run the site locally](site/README.md) · [Run the example](examples/OrderReview/Program.cs) · [Browse the guides in this repository](docs/README.md)

**Use immutable, acyclic snapshots.** Create a new order for a revision. It can share unchanged objects and collections with the previous order. Keep keys stable and use deterministic, side-effect-free accessors and comparisons. [Why this matters](docs/design.md) · [An immutable update](tests/ChangeReuse/ImmutableInputs.cs)

## Add StructuralView to a project

Use the .NET 10 or 11 SDK for the **v0.3.0 release**. To start from an empty directory, follow the [v0.3.0 console example](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/package-usage.md) from model to output.

This branch targets **`0.4.0-alpha.1`**. To try the development version, [build the package from source](#build-the-package-from-source) and follow the [development example](docs/package-usage.md).

### Install the published version

Download `Immutive.StructuralView.0.3.0.nupkg` from [GitHub Releases for v0.3.0](https://github.com/Immutive/StructuralView/releases/tag/v0.3.0). Place the unopened file in a `packages` folder in your project directory. Run this command from the project directory.

```sh
dotnet package add Immutive.StructuralView --version 0.3.0 --source ./packages
```

The command uses only the local folder for this restore. If the project needs other feeds, add the folder alongside them in your `NuGet.Config` and omit `--source ./packages`.

**Rebuild the model and its consumers together when upgrading from v0.2.0.** Both assembly names changed. [Migration checklist](docs/compatibility.md) · [Upgrading from v0.1.0](docs/upgrade-0.2.md)

The library and the C# 14 source generator each embed debug symbols in their DLL. Enable Source Link in your debugger to view the source at the commit used for the build. [Verify the package](docs/distribution.md)

## What changed in the order?

The [model and two orders](tests/OrderExample/Order.cs) let us check the shipping fee, unit price and subtotal for line 7. The quantity doubles when the price halves, so the subtotal stays the same. Line 8 falls outside the selection.

| Field | Before | After | Result |
|---|---:|---:|---|
| Shipping fee | 1,200.00 | 1,500.50 | Changed |
| Line 7 unit price | 100 | 50 | Changed |
| Line 7 subtotal | 100 × 1 | 50 × 2 | Both 100 |

### Choose the fields to compare

![Select the unit price on line 7. Read returns a tree containing 50. Compare reports a change from 100 to 50.](docs/order-view.svg)

A schema is a **logical tree** of scalar fields, groups and repetitions. You can select fields even when the collection is empty. Choose rows and columns when rendering a table. [Schemas and value trees](docs/views.md)

The [complete example](examples/OrderReview/Program.cs) uses `[GenerateStructureSchema("orders")]` on `Order` and `[StructureSchemaKey]` on each line's `Id`. The generator uses C# 14 static extension properties. You can leave `Order` as a regular record. [Import its namespace](skills/structuralview/SKILL.md) when using the model from another project.

```csharp
var before = OrderCase.Before();
var after = OrderCase.After();

var schema = Order.StructureSchema;
var fields = Order.StructureFields;
// Follow line 7 by ID even if it moves to a different position.
// 明細が移動しても ID 7 の単価と小計を追跡する。
var line = fields.Lines.ByKey(7);
var selected = schema.Select(fields.Shipping.Cost, line.UnitPrice, line.Subtotal);

// These are two independent examples. After a comparison, use comparison.After to read the new values.
// 単独の読み取りと比較を両方試す。比較済みなら comparison.After から同じ値を読める。
StructureTree tree = selected.Read(after);
var comparison = selected.Compare(before, after);
```

Use `Order.StructureFields` to select fields with compile-time type checking. Replace `ByKey(7)` with `All()` for every line. In a collection matched by position, `ByIndex(0)` selects the first element. [Choosing a selection](docs/selection.md)

### Read one order

Follow the shipping and line branches from `tree.Root`. The values in `tree.Values` follow selection order, giving the shipping fee 1,500.50, unit price 50 and subtotal 100.

### Compare two orders

`comparison.Changes` contains two changes, the price and shipping fee. Use `comparison.Before` and `comparison.After` for the values on either side. For two trees already read with the same schema, call its `CompareTrees` method. [Find a price that fell below a filter threshold](docs/selection.md)

## Display one comparison in two languages

```csharp
var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
var japanese = new StructureStyle { UICulture = ja, Culture = ja, PathSeparator = "・" };
var english = new StructureStyle { UICulture = en, Culture = en };
var markdown = comparison.RenderMarkdown(japanese);
var html = comparison.RenderHtml(english);
```

The [English HTML](examples/OrderReview/order.html) shows two modified values. The groups are unchanged because the change belongs to each field within its group.

<table><thead><tr><th scope="col">Item</th><th scope="col">Before</th><th scope="col">After</th><th scope="col">Change</th></tr></thead><tbody>
<tr><th scope="row">Lines</th><td><em>Group</em></td><td><em>Group</em></td><td>Unchanged</td></tr>
<tr><th scope="row">Lines / 7</th><td><em>Group</em></td><td><em>Group</em></td><td>Unchanged</td></tr>
<tr><th scope="row">Lines / 7 / Unit price</th><td>100</td><td>50</td><td>Modified</td></tr>
<tr><th scope="row">Delivery</th><td><em>Group</em></td><td><em>Group</em></td><td>Unchanged</td></tr>
<tr><th scope="row">Delivery / Shipping fee</th><td>1,200.00</td><td>1,500.50</td><td>Modified</td></tr>
</tbody></table>

<details>
<summary>See the same comparison in Japanese Markdown</summary>

The last column marks the unit price (単価) and shipping fee (送料) as changed (変更).

| 項目 | 変更前 | 変更後 | 差分 |
| --- | --- | --- | --- |
| 明細 | *グループ* | *グループ* | 変更なし |
| 明細・7 | *グループ* | *グループ* | 変更なし |
| 明細・7・単価 | 100 | 50 | 変更 |
| 配送 | *グループ* | *グループ* | 変更なし |
| 配送・送料 | 1,200.00 | 1,500.50 | 変更 |

</details>

[Eight tree and table layouts (Japanese output)](examples/OrderReview/tables.md) · [Control the layout](docs/rendering.md)

### Choose the language and number format independently

On the model, `Display` identifies label resources and `DisplayFormat` specifies two decimal places for the fee. Set `UICulture` for labels and `Culture` for numbers.

| UI language | Number format | Field | Before | After |
|---|---|---|---:|---:|
| ja-JP | ja-JP | 配送・送料 | 1,200.00 | 1,500.50 |
| en-US | en-US | Delivery / Shipping fee | 1,200.00 | 1,500.50 |
| ja-JP | de-DE | 配送・送料 | 1.200,00 | 1.500,50 |

## Examples by task

Browse [all guides](docs/README.md), including [dictionaries and sets](docs/keys.md), [typed calculations](docs/bulk-pricing.md), [saving and restoring screens](docs/restart.md) and [changing the display](docs/display.md). [Public types](docs/public-types.md) · [Use cases and regression tests](docs/use-cases.md)

## Versions and compatibility

Public APIs and behavior may change during v0. Pin your version and review the [upgrade notes](docs/compatibility.md). Confirm that keys and matching policies still mean the same thing before restoring a saved selection. Recreate `ByKey` and `All` selections saved in format 1. [Restoration rules](docs/keys.md)

If you still use v0.2.0, see the [v0.2.0 package](https://github.com/Immutive/StructuralView/releases/tag/v0.2.0) and its [original installation guide in Japanese](https://github.com/Immutive/StructuralView/blob/v0.2.0/README.md).

## Build the package from source

From the repository root, use the SDK specified by [global.json](global.json). On this branch the following command writes `Immutive.StructuralView.0.4.0-alpha.1.nupkg` to `artifacts/packages`.

```sh
dotnet pack src/StructuralView -c Release -o artifacts/packages
```

## Run the example

Install the .NET 10 and 11 SDKs. Run this command from the repository root.

```sh
dotnet run --project examples/OrderReview -c Release -f net10.0 -- artifacts/example
```

The example writes `order.md`, `order.html`, `tables.md` and `tables.html` to `artifacts/example`, replacing existing files with those names. [Verification](docs/verification.md) · [Benchmarks](benchmarks/README.md)

## License

[MIT License](LICENSE) · Copyright (c) 2026 Immutive
