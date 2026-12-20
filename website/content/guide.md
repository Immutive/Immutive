# Define a schema

A **schema** describes the fields in your data and where to find them. Add attributes to your C# types and StructuralView generates a schema at build time.

## Mark the root and key with attributes {#model}

Represent two points, A and B, as a list of IDs and coordinates. This small schema uses all three building blocks, **scalars, groups and repetitions**.

{{code:basicModel}}

- `[GenerateStructureSchema("data")]` makes `Data` the root. The string `"data"` identifies the schema.
- `[property: StructureSchemaKey]` makes `Item.Id` the key. You can follow the same item by ID even if the list changes order. Keep each ID unique within its list. Detecting a duplicate or null key raises an `ArgumentException`.

| Kind | Fields in this example | Meaning |
|---|---|---|
| Scalar | `Id`, `X`, `Y` | Each holds a single value. |
| Group | `Position` | Combines `X` and `Y` into one point. |
| Repetition | `Items` | Holds zero or more items with the same structure. |

[Open the schema tree](../#demo). Each element in `Items` contains an `Id` and a `Position`. Follow `Position` to find `X` and `Y`.

The [source generator](../api/generator/) bundled with Core creates two properties from these declarations. `Data.StructureSchema` describes the whole tree. `Data.StructureFields` gives you typed paths to individual fields.

## Prepare two inputs {#inputs}

`before` and `after` are separate instances of the same type. Keep the original list and create a new one where only the `X` coordinates change. Both points keep the same `Y`.

{{code:basicInputs}}

Use [immutable, acyclic inputs](../concepts/#snapshots). You can share unchanged items between the two lists.

## Compare the whole list {#compare}

Pass both inputs to the generated schema. StructuralView walks the list and matches items by ID.

{{code:basicBoth}}

Inspect `diff.Changes` on the resulting [`StructureComparison`](../api/structurecomparison/) to find each changed field and its values on either side.

| ID | Position.X before | Position.X after |
|---|---:|---:|
| A | 10 | 15 |
| B | 20 | 25 |

## Select only the X coordinate of A {#select}

Replace the comparison above with this code. Use `ByKey("A")` to identify the item and `Select` to pick its `Position.X`.

{{code:basicA}}

With the same schema and inputs, the result now contains **one change, A from 10 to 15**. [Try A only](../?scope=a&file=compare#demo). Then select B only and check Keep B unchanged. There are zero changes in the selection and one in the full list.

## Run the sample locally {#run}

Unzip the [sample projects]({{base}}sample.zip) and run this command from the extracted folder. Use the .NET 10 SDK, or the .NET 11 SDK with the .NET 10 runtime.

```sh
dotnet run --project website/quickstart
```

The Core-only example prints the two changes from the table. In `website/quickstart/Program.cs`, change the X coordinate of B in the second list from 25 back to 20 and run again. Only the change to A remains.

<details><summary>Show and copy the complete Program.cs</summary>
{{code:starter}}
</details>

### Run the full example {#app}

The same approach works with deeper hierarchies. The [service configuration example](../examples/#service) shares the comparison across multiple views and a multilingual report.

<!-- next -->
This download includes development sources. It tests the revision shown on this site. Installing the latest package from NuGet can give you a different API.
<!-- /next -->

<!-- stable -->
The sample pins its NuGet dependencies to the selected release. Use the same versions when adding the packages to your own projects.
<!-- /stable -->

{{install}}

Expect JSON with two changes followed by a Markdown table. Open `website/sample/Program.cs` for the checks. In `Exercises.cs`, set a breakpoint after `selected.Read(service)` to inspect a single value. Change the timeout in that exercise to 1500. The check expecting 1000 should fail. Revert the edit to restore the passing check.

## Choose packages for your app {#packages}

The sample targets `net10.0` and requires C# 14 or later. Start with `Immutive.StructuralView` for the comparison. The Core package includes the generator. In a multi-project solution, build the model project with the generator and rebuild its consumers against the same release. Import `Immutive.StructuralView` and the model namespace.

<!-- next -->
**For comparison only**, the minimal example above also runs with [Core {{testedCore}} on NuGet](https://www.nuget.org/packages/Immutive.StructuralView/{{testedCore}}). The development package list below includes features still under consideration for a stable release.

**To try this development build**, adapt the `ProjectReference` paths in the extracted `website/quickstart/Sample.props` to the location of your model project. Keep `OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"` on the generator reference.
<!-- /next -->

{{packages}}

<!-- validation -->
For imported models, reference [Validation](../api/structurevalidation/) in the model project. Use DataAnnotations for a single field and `[StructureRule]` on a static bool method for related fields. Include every validated public member in the schema and preserve member metadata when trimming.
<!-- /validation -->

<!-- editing -->
In the full example, a [draft](../editing/) holds and validates edits while the original data stays intact. For comparisons alone, you can omit `[GenerateStructureEdits]` and the UI packages.
<!-- /editing -->

## If the generated properties are missing {#troubleshoot}

Check the **target framework** as well as the installed SDK. A .NET 8 project cannot directly reference a `net10.0` library. Look for generator diagnostics on the model assembly. With positional records, use `property:` for the key attribute. A `field:` attribute can land on a private backing field.

Next, [follow an item by key](../selection/) or [decide whether this fits your app](../adoption/).
