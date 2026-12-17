# Add a pricing model to order lines

[日本語](extensions.md) · [All guides](README.en.md)

Add a subtotal and a tax-inclusive total to a quote while keeping the original order and line models. These are the definitions from the [runnable project](../tests/TypedPricing/Program.cs). Paste the two code blocks in order into `Program.cs` in [a console app with the package installed](package-usage.en.md). See [TypedViews.cs](../tests/TypedPricing/TypedViews.cs) for selecting a value inside another group.

```csharp
using Immutive.StructuralView;

var lines = Order.StructureFields.Lines;
var calls = 0;
var quote = Order.StructureSchema.Extend(lines.Source, Pricing.StructureSchema,
    line => { calls++; return new Pricing(line); }, out var pricing);
var line7 = lines.ByKey(7);
var subtotal = pricing.Get(Pricing.StructureFields.Subtotal);
var total = pricing.Get(Pricing.StructureFields.Total);
var selected = quote.Select(line7.Quantity, line7.Get(subtotal), line7.Get(total));
var before = new Order([new(7, 2, 100m), new(8, 1, 20m)]);
var after = new Order([new(8, 1, 20m), new(7, 3, 100m)]);
_ = quote.Select(line7.Quantity).Read(before).Values.Single().Value;
if (calls != 0) throw new Exception("Unexpected calculation");
var changes = quote.RestoreSelection(selected.SaveSelection()).Compare(before, after).Changes.ToArray();
foreach (var change in changes) Console.WriteLine($"{change.Before!.Value} → {change.After!.Value}");
if (changes.Length != 3 || calls != 2) throw new Exception($"Count {changes.Length}, calls {calls}");
```

Add the model declarations at the end of the same file.

```csharp
[GenerateStructureSchema("orders")]
public sealed record Order(Line[] Lines);
public sealed record Line([property: StructureSchemaKey] int Id, int Quantity, decimal UnitPrice);
[GenerateStructureSchema("pricing")]
public sealed class Pricing(Line line)
{
    public decimal Subtotal => line.Quantity * line.UnitPrice;
    public decimal Total => Subtotal * 1.1m;
}
```

The quantity changes from 2 to 3, the subtotal from 200 to 300, and the total from 220 to 330. The selection follows line 7 by key when the array is reordered. Reading only the quantity skips the conversion. When you compare the subtotal and total, both fields share one pricing object per element on each side.

`calls` measures the number of conversions. The comparison converts the line once before and once after the revision, for a total of two calls. Accessing `Subtotal` again inside `Total` still performs the multiplication again. To reuse expensive work, share the result within the pricing model, as in [the example with a single price lookup](views.en.md#share-a-price-lookup).

## What each Get selects

- `pricing.Get(Pricing.StructureFields.Total)` identifies the tax-inclusive total in this particular extension.
- `line7.Get(total)` selects the line whose total you want to read, here the line with ID 7.

The saved selection omits the conversion function. After restarting the app, extend the order with the same pricing model and conversion, then call `quote.RestoreSelection`. See [restarting and migrating](restart.en.md).

## Choose where to add fields and which input to use

| Goal | Operation | Input to the calculation |
|---|---|---|
| Add charges to a standalone line | `Extend(view, map, out var fields)` | The root |
| Extend only the order's shipping group outside a repeat | `Extend(group, view, map, out var fields)` | The order. A null shipping group skips the conversion. |
| Add a subtotal and total to each line | `Extend(repeat, view, map, out var fields)` | Each line |
| Add a shipping fee to every address | `ExtendAll<Address>("shipping", b => …)` | Each address |
| Extend only the shipping and billing addresses that share one definition | `ExtendShared(address, "shipping", b => …)` | Each matching address |
| Add a subtotal and total to both parts and labor | `ExtendAll(view, (Charge c) => Calculate(c), out var fields)` | Each part or labor entry |
| Add both amounts only where parts and labor share a definition | `ExtendShared(shared, view, Calculate, out var fields)` | Parts and labor entries using that definition |
| Extend only the parent of a recursive part and keep the definition reusable | `ExtendRoot(b => …)` | The parent part |

Use a reusable object schema for the pricing model. You can generate it, build it by hand or use reflection. Complete the extension before calling `Select`. Duplicate member or extension IDs at the destination are rejected. In a bulk extension, [IDs removed by `Without` remain reserved](../tests/ExtensionScopes/Boundaries.cs). Keep typed fields tied to their own conversion, even if another conversion uses the same pricing model.

`fields.Get` accepts scalar fields directly on the pricing model or inside a child group. Paths through a repeat in the pricing model are unsupported, including those using `All()`.

The [example extending only grandchild parts](../tests/ExtensionScopes/Program.cs) uses `children.All().Repeat(nested)` to include all parents. `Extend` rejects a nested destination if you narrow an outer list by key or index. Choose specific elements, such as line 7, after completing the schema.

`ExtendAll` and `ExtendShared` accept individual scalars or [a pricing model made up of scalars](bulk-pricing.en.md). If the pricing model contains groups or repeats, use `Extend` at each destination. `ExtendAll` uses the original declared type. `ExtendShared` uses the actual definition instance. Separately built definitions remain distinct even when their IDs and contents match. These operations cover recursive references, but do not spread to other definitions composed under independent IDs. Give each extension its own ID. The units and comparison rules for a declaration apply to every placement.

The [addresses and parts example](../tests/ExtensionScopes/Program.cs) contrasts three placements of the same type, two sharing a definition and one chosen individually. It also selects elements using fields returned by a bulk extension. Finish constructing the schema before reading input. Use `Select` as the final step to choose locations.

```sh
dotnet run --project tests/TypedPricing -c Release -f net10.0
dotnet run --project tests/ExtensionScopes -c Release -f net10.0
```
