[日本語](README.ja.md)

# Immutive.Optimize

Edit one row of an immutable list and reuse an integer total without writing a cache or an update formula. This local beta recognizes a limited set of LINQ calls in C# 14 on .NET 10.

```csharp
using System.Collections.Immutable;

public readonly record struct Line(int Units, int Shelf);

public static class Orders
{
    static long Total(ImmutableList<Line> lines) => lines.Sum(x => (long)x.Units);

    public static void Main()
    {
        var lines = ImmutableList.CreateRange(Enumerable.Repeat(new Line(2, 1), 100_000));
        Console.WriteLine(Total(lines));                     // 200000
        var next = lines.SetItem(0, lines[0] with { Units = 5 });
        Console.WriteLine(Total(next));                      // 200003
    }
}
```

The first call reads all rows. If the original snapshot is still available, the next call subtracts 2 and adds 5. Moving an item to another shelf leaves the contribution unchanged. The compiler derives the projection from the lambda. Changing it to `x.Shelf` changes what is tracked. The example also runs without the package.

## Try it

Use SDK 10.0.405. In the source tree, start in `products/Optimize`. The interactive example compares each result with a full traversal. Enter a row and quantity, or press Enter to exit.

```sh
dotnet pack src/Immutive.Optimize -c Release -o artifacts/feed
dotnet run --project examples/Orders -c Release -- --edit
```

In an existing net10.0 project, replace the path below with the local feed. This version has no public release. Reference it directly in the project compiling the calls. Use a fresh package cache when replacing a local build of the same version.

```sh
dotnet add package Immutive.Optimize --version 0.2.0-beta.2 --source /path/to/feed
dotnet build -c Release
```

## Which calls qualify?

- Use a concrete `ImmutableList<T>` from System.Collections.Immutable 10.0.0.0. The optional Immutive.ValueCollections assembly 1.1.1.0 also enables `ValueList<T>` and `ValueArray<T>`. No other Immutive package is required.
- Read an int or long directly, or use a single lambda returning a value-type row's integer field or source auto-property. Widening int to long is allowed. Supported operations are Sum, Min, Max and Average (int input only). Count, Any and All accept a built-in integer comparison against a constant, such as `rows.Any(r => r.Units < 0)`. Use normal extension syntax.
- SetItem, Insert, Add and RemoveAt provide one edit. A second edit before the query can lose the link and cause a scan. There is no persistent history. An edit still costs O(log n) for a tree or O(n) for an array. Reading the aggregate takes O(1) for an identical snapshot, O(log n) on a verified tree edit or O(1) on an array edit, and up to O(n) on fallback.
- A sum keeps bounds on every intermediate total. When a prefix might overflow, checked addition runs in the original order. Even a final total in range can throw. A count stores one number. Any and All track the first decisive row. Losing that row or an extremum can require another search. Empty inputs retain LINQ behavior.
- Reference-type rows, captured state, custom getters, method calls, decimal and floating-point arithmetic, unknown overloads and expression trees keep the original behavior. No result objects are shared. The generator does not infer arbitrary purity from attributes or intercept calls inside third-party DLLs.

## Inspect row lookups in StructuralView

StructuralView can reuse row positions automatically. Use matching development builds of Core and Editing with C# 14. This works without Optimize or the Immutive.Immutability `[Immutable]` attribute. StructuralView 1.1.0 uses ordinary lookups.

```csharp
using System.Collections.Immutable;
using Immutive.StructuralView;

public sealed record Item([property: StructureSchemaKey] int Id, int Units);

[GenerateStructureSchema("cart"), GenerateStructureEdits]
public sealed record Cart(ImmutableArray<Item> Items);

public static class CartExample
{
    public static int Read()
    {
        var cart = new Cart([.. Enumerable.Range(1, 100).Select(i => new Item(i, 3))]);
        var edit = Cart.StructureSchema.BeginEdit(cart);
        edit.Fields.Items.ByKey(7).Units.Set(5);
        return edit.Fields.Items.ByKey(7).Units.Value; // 5
    }
}
```

For an `ImmutableArray<T>` directly on a nonrecursive root model, the generator checks the row type and key. Keep the original snapshot immutable. Declare the row in the same assembly as the model. Use a positional `sealed record class` with no base record or `partial` modifier. Mark the positional `int` key with `[property: StructureSchemaKey]` and keep its compiler-generated getter. Other lists use `EditScope.Rows`.

For 16–8,192 original rows, the first lookup scans the keys. If they increase or decrease by a constant step, later lookups compute the position from the first key and the step without a position array. Otherwise, the next lookup can build a `short[]` with up to 32 KiB of position data. For irregular keys, a range (maximum − minimum + 1) over 16,384 or over eight times the row count falls back to ordinary lookups. Runtimes with Hot Reload support always use ordinary lookups.

Each draft reuses positions for one table at a time, only with the same backing array and key selector. Setup takes O(n), then locating an original row takes O(1). Added rows still require a scan. Removals, pending input and validation are checked as usual. Occasional lookups or frequent switches between tables may cost more.

With this beta installed, `explain` adds selection reasons as `// Optimize` comments in `*.Editing.g.cs`. An `IndexedRows` binding indicates eligibility. LINQ counters exclude row lookups. Set `-p:ImmutiveOptimize=off` to disable this sharing of row positions across the project. Removing Optimize restores StructuralView defaults. File exclusions still work without Optimize and apply to the file declaring the root schema. [Earlier application measurements](https://github.com/Immutive/Immutive/issues/482)

## Inspect or disable

```sh
dotnet build -c Release -p:ImmutiveOptimize=explain -p:EmitCompilerGeneratedFiles=true
dotnet build -c Release -p:ImmutiveOptimize=off
dotnet remove package Immutive.Optimize
```

In explain mode open `Immutive.Optimize.g.cs` under `obj/Release/net10.0/generated` for locations, projections and reasons for skipping candidates. No warning is required. Compare `Immutive.Optimize.Optimization.Current` before and after an operation on the same thread. Scans counts fresh evaluations, Hits identical inputs, Updates verified edits and Bypasses policy decisions to use LINQ. Bypasses includes delegated calls that throw. Other counts record successes. Unrecognized calls are not counted. Default auto mode does not collect counts. To exclude one file use this in .editorconfig.

```ini
[Orders.cs]
immutive_optimize = off
```

## Limits and verification

A thread keeps one weak result key per query and one pair of weak edit keys per row type in the consumer assembly. Switching threads, branching or a collection by the GC may require a scan. Lists smaller than 128 go to LINQ. Four consecutive scans suspend caching for the next eight eligible calls. This heuristic does not time or execute a user's calculation twice. A cold or rarely reused query can cost more. It assumes trusted assemblies with the supported identities, immutable snapshots and an unchanged program during execution. Rebuild after changing dependencies. The runtime skips reuse when .NET reports Hot Reload support. Restart after changing a projection. Conflicting interceptors require excluding the affected file.

Run `python3 eng/ci.py` in the product directory to pack, test the actual NuGet and exercise addition, disabling and removal in a fresh project. The target is the .NET 10 CLI. Interception is disabled for trimming, Native AOT and Blazor WebAssembly builds. Other SDKs, IDE performance and general-purpose automatic optimization of external code are outside this beta. Types under CompilerServices support generated code only.

[Product scope and measurements](https://github.com/Immutive/Immutive/issues/463) · [Application checks](https://github.com/Immutive/Immutive/issues/464)
