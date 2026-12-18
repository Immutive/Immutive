# Quick start

[日本語](quick-start.ja.md) · [All guides](README.md)

Compare two quotes and see the unit price drop from 100 to 50. Use **release v0.4.0** and the .NET 10 or 11 SDK.

## Add the package

In an empty directory, create a console app and install [StructuralView from NuGet.org](https://www.nuget.org/packages/Immutive.StructuralView/0.4.0). The package includes the source generator.

```sh
dotnet new console --name FirstView --no-restore
dotnet package add Immutive.StructuralView --project FirstView --version 0.4.0 --source https://api.nuget.org/v3/index.json
```

To use a local copy, save [Immutive.StructuralView.0.4.0.nupkg](https://github.com/Immutive/StructuralView/releases/download/v0.4.0/Immutive.StructuralView.0.4.0.nupkg) in `./packages` and replace the URL after `--source` with `./packages`.

## Select and compare one price

Add `[GenerateStructureSchema("quote")]` to the record. The generator provides `Quote.StructureFields` to name a field and `Quote.StructureSchema` to read or compare quotes. Replace `FirstView/Program.cs` with this complete file.

```csharp
using Immutive.StructuralView;

var price = Quote.StructureFields.UnitPrice;
var schema = Quote.StructureSchema.Select(price);
var before = new Quote(100, 2);
var after = before with { UnitPrice = 50 };
var result = schema.Compare(before, after);
var change = result.Changes.Single();
Console.WriteLine($"{change.Before?.Value} → {change.After?.Value}");

[GenerateStructureSchema("quote")]
public sealed record Quote(int UnitPrice, int Quantity);
```

```sh
dotnet run --project FirstView -c Release --no-restore
```

```text
100 → 50
```

`Select` picks just the unit price. `Compare` finds one change, so `Single()` retrieves it. For a single quote, [read the price, choose fields at runtime or add a subtotal](first-schema.md).

What if the prices match? Replace the last two statements with `Console.WriteLine(result.Changes.Count());` and set both prices to the same value. The count is zero.

## Next steps

- [Follow a line by ID and print a report](package-usage.md) · [Upgrade from v0.3.0](compatibility.md#upgrade-from-v030)
- [Try a reordered list in the Playground](https://immutive.github.io/StructuralView/playground/?case=48&value=50)
