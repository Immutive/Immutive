# Quick start

[日本語](quick-start.ja.md) · [All guides](README.md)

Compare two quotes and see the unit price drop from 100 to 50. Use **release v0.3.0** and the .NET 10 or 11 SDK.

## Add the package

Create a `packages` folder inside an empty working directory. Download [Immutive.StructuralView.0.3.0.nupkg](https://github.com/Immutive/StructuralView/releases/download/v0.3.0/Immutive.StructuralView.0.3.0.nupkg) into `packages` and leave it unopened. Run these commands from the working directory.

```sh
dotnet new console --name FirstView --no-restore
dotnet package add Immutive.StructuralView --project FirstView --version 0.3.0 --source ./packages
```

## Select and compare one price

Replace `FirstView/Program.cs` with the following code and run it from the same working directory.

```csharp
using Immutive.StructuralView;

var price = Quote.StructureFields.UnitPrice;
var view = Quote.StructureSchema.Select(price);
var result = view.Compare(new Quote(100), new Quote(50));
var change = result.Changes.Single();
Console.WriteLine($"{change.Before?.Value} → {change.After?.Value}");

[GenerateStructureSchema("quote")]
public sealed record Quote(int UnitPrice);
```

```sh
dotnet run --project FirstView -c Release --no-restore
```

```text
100 → 50
```

The generator uses the attribute on `Quote` to create typed fields. `Select` picks the price and `Compare` compares the two snapshots. This example has exactly one change, so `Single()` retrieves it.

What if the prices match? Replace the last two statements with `Console.WriteLine(result.Changes.Count());` and set both prices to the same value. The count is zero.

## Next steps

- [Follow a line by ID and print a report with the release](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/package-usage.md) · [All release guides](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/README.md)
- [Try a reordered list in the development Playground](https://immutive.github.io/StructuralView/playground/?case=48&value=50) · [Development instructions](package-usage.md)
