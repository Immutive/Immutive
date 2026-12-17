# Choose how to read and compare existing types

[日本語](type-rules.md) · [All guides](README.en.md)

An audit checks purchase prices at full precision and compares sales prices to the nearest cent. Both prices remain `Money` values. Use the reflection-based `StructureSchema.From<T>(id, configure)` to supply rules without editing an external model.

## Defaults by declared type and overrides by member

This is a complete `Program.cs` for [a console app that references the package](package-usage.en.md). Select fields through C# members. The example for custom price states below is a separate program.

```csharp
using System;
using System.Collections.Generic;
using System.Linq;
using Immutive.StructuralView;

static decimal Cent(Money price) =>
    Math.Round(price.Amount, 2, MidpointRounding.AwayFromZero);

// 等価な価格が同じハッシュ値になるよう、両方でセント単位に丸めます。
// Round for both equality and hashing so equal prices have equal hashes.
var cents = EqualityComparer<Money>.Create(
    (a, b) => Cent(a) == Cent(b), price => Cent(price).GetHashCode());

var audit = StructureSchema.From<Quote>("quote", rules =>
{
    rules.For<Money>().AsScalar().Equality(cents);
    var quote = rules.For<Quote>();
    quote.Member(x => x.Purchase).Equality(EqualityComparer<Money>.Default);
    quote.Member(x => x.Reference).Include();
    quote.Member(x => x.Comment).Ignore();
});

var before = new Quote(new(100.001m), new(100.001m), "Q7", "下書き");
var after = new Quote(new(100.002m), new(100.002m), "Q7", "確定");
var purchase = audit.GetField(x => x.Purchase);
var sale = audit.GetField(x => x.Sale);
var change = audit.Compare(before, after).Changes.Single();
Console.WriteLine(change.Path[0].MemberId);  // purchase

var strict = audit.WithComparer(sale, EqualityComparer<Money>.Default, "exact/v1");
Console.WriteLine(strict.Select(purchase, sale).Compare(before, after).Changes.Count());  // 2
Console.WriteLine(audit.Compare(before, after).Changes.Count());                         // 1

readonly record struct Money(decimal Amount);
sealed record Quote(
    [property: StructureSchemaMemberId("purchase")] Money Purchase,
    Money Sale,
    [property: StructureSchemaIgnore] string Reference,
    string Comment);
```

The program prints `purchase`, `2` and `1` on successive lines. Both 100.001 and 100.002 round to 100.00. Only the purchase price is compared at full precision. The derived schema `strict` also compares the sale price at full precision and reports two changes. The original `audit` still reports one. The app sets the rounding rule in `Cent`.

`For<Money>()` applies wherever the declared type matches. `Member(x => x.Purchase)` selects a direct property or field. `GetField(x => x.Purchase)` uses the ID declared on the model, so the saved ID can differ from both the C# name and the display label. Expressions with intermediate members or conversions are rejected.

To decide whether to expand a value, the first applicable rule wins in this order.

1. `AsScalar()` or `AsStructure()` on `Member` or its `Elements`
2. `[StructureSchemaScalar]` or `[StructureSchemaStructure]` on the member
3. `AsScalar()` or `AsStructure()` on `For<T>()`
4. `[StructureSchemaScalar]` or `[StructureSchemaStructure]` on the type
5. The default shape for that type

Configure the list itself and its elements separately. Type attributes also apply to element types. A scalar has no children. When a value expands into a structure, the type's scalar comparer does not apply at that location. Conflicting settings at the same location and attempts to expand a built-in scalar such as `int` are rejected before the input is read.

- `Include()` overrides `[StructureSchemaIgnore]`. A field excluded by `Ignore()` cannot be selected. An excluded key still participates in matching.
- For source generation, specify shapes through attributes and use an object as the root. In handwritten schemas, choose `Scalar`, `Group` or `Repeat`.
- For generated, handwritten and reflection-based schemas, apply `WithComparer` and `WithFormat` to individual typed fields. Derive the schema before calling `Select`. The original schema and the `Info` exposed by its field handles remain unchanged.

## Match and read elements differently in two lists

The [runnable example](../tests/TypedPricing/TypeRules.cs) uses a single schema with two lists of `Rate`. The default for this type is `For<Rate>().KeyMember(x => x.Code)`.

| List | Member rule | Result |
|---|---|---|
| Current prices | `Member(x => x.Current).Elements<Rate>().AsStructure().KeyBy(x => x.Code + 100)` | Select product 7 by key 107. Detect reordering and the change in amount separately. |
| Previous prices | `Member(x => x.Previous).Elements<Rate>().AsScalar().Positional().Equality(...)` | Match by position, then compare only the product codes. Changes to the amount are ignored. |

Use `Elements<TElement>()` on a list with the matching element type. Dictionaries and sets have their own matching rules and do not accept this setting. `KeyMember` selects a direct member. `KeyBy` computes a key. Choose [unique, stable, non-null keys](keys.en.md). Keep the input, its elements, comparers and getter results immutable throughout evaluation and while using the results. Pass a new input for each revision.

## Preserve a custom price state through comparison and display

This second `Program.cs` uses a price that holds an amount, substitute text, a pending status or an error. `WithVariant` defines when the price has an ordinary value. Set comparison and display formatting separately.

```csharp
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Immutive.StructuralView;

var source = StructureSchema.From<Quote>("prices", r => r.For<Rate>().AsScalar());
var price = source.GetField(x => x.Price);
var prices = source
    .WithVariant(price, x => (x.Status == Status.Amount, x.Amount))
    .WithVariantComparer(price, EqualityComparer<decimal>.Default,
        EqualityComparer<Rate>.Default, "amount-or-status/v1")
    .WithVariantFormat<Rate, decimal>(price,
        (amount, culture) => amount.ToString("F2", culture),
        (other, _) => other.Code);

var info = prices.GetField(x => x.Price).Info;
Console.WriteLine(info.ValueType == typeof(Rate));     // True
Console.WriteLine(info.BasicType == typeof(decimal));  // True
Console.WriteLine(info.IsNumeric);                     // True

var before = new Quote(new(Status.Amount, 100m));
var after = new Quote(new(Status.Text, Code: "100.00"));
var comparison = prices.Select(price).Compare(before, after);
var display = comparison.ForDisplay(new StructureStyle { Culture = CultureInfo.InvariantCulture });
Console.WriteLine(display.Before.Values.Single().Text);  // 100.00
Console.WriteLine(display.After.Values.Single().Text);   // 100.00
Console.WriteLine(comparison.Changes.Single().Kind);     // Modified

enum Status { Amount, Text, Pending, Error }
sealed record Rate(Status Status, decimal Amount = 0m, string? Code = null);
sealed record Quote(Rate Price);
```

The amount 100 and substitute text "100.00" both display as `100.00`. The change from an amount to text is still `Modified`.

- `WithVariant` alone leaves equality and formatting unchanged. `Read`, selection and comparison retain the original `Rate`. A null stored value skips extraction. If the basic type permits nulls, return `(true, null)` to represent an ordinary null value.
- `WithVariantComparer` uses the basic type's comparer for two ordinary values and the original type's comparer for two other states. An ordinary value always differs from any other state. `WithVariantFormat` picks the appropriate formatter using the same distinction. The built-in [StructureReportValue](price-recovery.en.md) already has an extraction rule, so omit `WithVariant` for it.
- Saved selections omit functions. Rebuild the same rules before restoring a selection. The `policyId` argument to `Equality` identifies the comparer. To [audit changes to a definition](restart.en.md), supply a comparison ID on the field through `WithContract`, `WithComparer` or `WithVariantComparer`.
- `WithContract` replaces the entire contract for that field. To retain a comparison ID previously set by `WithComparer`, include it in the new contract. The [upgrade checks](restart.en.md#audit-rules-and-field-ids-during-upgrades) cover the IDs and the actual comparison results.

## Run the checks

Run the [type and member rule tests](../tests/TypedPricing/TypeRules.cs) and [custom state tests](../tests/TypedPricing/StatefulPrices.cs) together.

```sh
dotnet run --project tests/TypedPricing -c Release -f net10.0
dotnet run --project tests/TypedPricing -c Release -f net11.0
```
