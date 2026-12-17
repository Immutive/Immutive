# StructuralView

[日本語](README.md) · [All guides](docs/README.en.md) · [Runnable example](examples/OrderReview/Program.cs) · [Project status](https://github.com/Immutive/StructuralView/issues/16)

StructuralView lets you select, read and compare fields in .NET objects. Track an order line by ID as it moves, detect a price change, then render the same comparison as Japanese Markdown and English HTML.

**Use immutable, acyclic snapshots.** Create a new order for a revision. It can share unchanged objects and collections with the previous order. Keep keys stable and use deterministic, side-effect-free accessors and comparisons. [Why this matters](docs/design.en.md) · [An immutable update](tests/ChangeReuse/ImmutableInputs.cs)

## Add StructuralView to a project

This page follows **v0.3 development**. Choose the instructions for your version.

| What you have | Where to start |
|---|---|
| Published release v0.2.0 | Download the nupkg from [GitHub Releases](https://github.com/Immutive/StructuralView/releases/tag/v0.2.0). Use the [v0.2.0 installation steps below](#install-the-published-version). |
| A development nupkg | [Build a console app on .NET 10 or 11](docs/package-usage.en.md). Includes the model, the full program and its output. |
| This checkout | [Run the repository example](#run-the-example) or build your own local package with the following command. |

From the repository root, use the SDK specified by [global.json](global.json). The package includes the runtime and the C# 14 source generator.

```sh
dotnet pack src/StructuralView -c Release -o artifacts/packages
```

**Rebuild the model and its consumers together when upgrading from v0.2.0.** Both assembly names changed. [Migration checklist](docs/compatibility.en.md) · [Upgrading from v0.1.0](docs/upgrade-0.2.en.md)

## What changed in the order?

The [model and two orders](tests/OrderExample/Order.cs) let us check the shipping fee, unit price and subtotal for line 7. The quantity doubles when the price halves, so the subtotal stays the same. Line 8 falls outside the selection.

| Field | Before | After | Result |
|---|---:|---:|---|
| Shipping fee | 1,200.00 | 1,500.50 | Changed |
| Line 7 unit price | 100 | 50 | Changed |
| Line 7 subtotal | 100 × 1 | 50 × 2 | Both 100 |

### Choose the fields to compare

![Select the unit price on line 7. Read returns a tree containing 50. Compare reports a change from 100 to 50.](docs/order-view.en.svg)

A schema is a **logical tree** of scalar fields, groups and repetitions. You can select fields even when the collection is empty. Choose rows and columns when rendering a table. [Schemas and value trees](docs/views.en.md)

The [complete example](examples/OrderReview/Program.cs) uses `[GenerateStructureSchema("orders")]` on `Order` and `[StructureSchemaKey]` on each line's `Id`. The generator uses C# 14 static extension properties. You can leave `Order` as a regular record. [Import its namespace](skills/structuralview/SKILL.en.md) when using the model from another project.

```csharp
var before = OrderCase.Before();
var after = OrderCase.After();

var schema = Order.StructureSchema;
var fields = Order.StructureFields;
// 明細が移動しても ID 7 の単価と小計を追跡する。
// Follow line 7 by ID even if it moves to a different position.
var line = fields.Lines.ByKey(7);
var selected = schema.Select(fields.Shipping.Cost, line.UnitPrice, line.Subtotal);

// 単独の読み取りと比較を両方試す。比較済みなら comparison.After から同じ値を読める。
// These are two independent examples. After a comparison, use comparison.After to read the new values.
StructureTree tree = selected.Read(after);
var comparison = selected.Compare(before, after);
```

Use `Order.StructureFields` to select fields with compile-time type checking. Replace `ByKey(7)` with `All()` for every line. In a collection matched by position, `ByIndex(0)` selects the first element. [Choosing a selection](docs/selection.en.md)

### Read one order

Follow the shipping and line branches from `tree.Root`. The values in `tree.Values` follow selection order, giving the shipping fee 1,500.50, unit price 50 and subtotal 100.

### Compare two orders

`comparison.Changes` contains two changes, the price and shipping fee. Use `comparison.Before` and `comparison.After` for the values on either side. For two trees already read with the same schema, call its `CompareTrees` method. [Find a price that fell below a filter threshold](docs/selection.en.md)

## Display one comparison in two languages

```csharp
var ja = CultureInfo.GetCultureInfo("ja-JP");
var en = CultureInfo.GetCultureInfo("en-US");
var japanese = new StructureStyle { UICulture = ja, Culture = ja, PathSeparator = "・" };
var english = new StructureStyle { UICulture = en, Culture = en };
var markdown = comparison.RenderMarkdown(japanese);
var html = comparison.RenderHtml(english);
```

The example writes [English HTML](examples/OrderReview/order.html) and the following Japanese Markdown. The final column marks unchanged groups with 変更なし. Their individual children can still change. The unit price (単価) and shipping fee (送料) are marked 変更.

| 項目 | 変更前 | 変更後 | 差分 |
| --- | --- | --- | --- |
| 明細 | *グループ* | *グループ* | 変更なし |
| 明細・7 | *グループ* | *グループ* | 変更なし |
| 明細・7・単価 | 100 | 50 | 変更 |
| 配送 | *グループ* | *グループ* | 変更なし |
| 配送・送料 | 1,200.00 | 1,500.50 | 変更 |

[Eight tree and table layouts](examples/OrderReview/tables.md) · [Control the layout](docs/rendering.en.md)

### Choose the language and number format independently

On the model, `Display` identifies label resources and `DisplayFormat` specifies two decimal places for the fee. Set `UICulture` for labels and `Culture` for numbers.

| UI language | Number format | Field | Before | After |
|---|---|---|---:|---:|
| ja-JP | ja-JP | 配送・送料 | 1,200.00 | 1,500.50 |
| en-US | en-US | Delivery / Shipping fee | 1,200.00 | 1,500.50 |
| ja-JP | de-DE | 配送・送料 | 1.200,00 | 1.500,50 |

## Examples by task

Browse [all guides](docs/README.en.md), including [dictionaries and sets](docs/keys.en.md), [typed calculations](docs/bulk-pricing.en.md), [saving and restoring screens](docs/restart.en.md) and [changing the display](docs/display.en.md). [Public types](docs/public-types.en.md) · [Use cases and regression tests](docs/use-cases.en.md)

## Versions and compatibility

Public APIs and behavior may change during v0. Pin your version and review the [upgrade notes](docs/compatibility.en.md). Confirm that keys and matching policies still mean the same thing before restoring a saved selection. Recreate `ByKey` and `All` selections saved in format 1. [Restoration rules](docs/keys.en.md)

### Install the published version

For v0.2.0, put `Immutive.StructuralView.0.2.0.nupkg` in a local `packages` folder. In your .NET 10 project, run the following command. The [original release guide](https://github.com/Immutive/StructuralView/blob/v0.2.0/README.md) is in Japanese.

```sh
dotnet package add Immutive.StructuralView --version 0.2.0 --source ./packages
```

## Run the example

Install the .NET 10 and 11 SDKs. Run this command from the repository root.

```sh
dotnet run --project examples/OrderReview -c Release -f net10.0 -- artifacts/example
```

The example writes `order.md`, `order.html`, `tables.md` and `tables.html` to `artifacts/example`, replacing existing files with those names. [Verification](docs/verification.en.md) · [Benchmarks](benchmarks/README.en.md)

## License

[MIT License](LICENSE) · Copyright (c) 2026 Immutive
