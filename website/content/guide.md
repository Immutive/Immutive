# Compare your first two snapshots

A request says “extend the timeout on `/pay`.” The proposed configuration also raises the retry limit. Find both changes in C#, then check what a reviewer would see.

## Compare two fields {#compare}

[Open the comparison](../playground/) or follow along in `Review.cs` in the [sample project]({{base}}sample.zip). The app supplies [two immutable `Service` values](../concepts/#snapshots) for the same service, `checkout`. Here `before` is production revision r42 and `after` is proposal A.

{{code:both}}

`ByKey("pay")` follows the route by ID. `Select` limits this comparison to two fields on that route. `Compare` returns a [`StructureComparison`](../api/structurecomparison/). Each entry in `diff.Changes` identifies a change and carries the values on either side.

| Field | r42 | Proposal A |
|---|---:|---:|
| `TimeoutMs` | 1,000 | 2,000 |
| `Retry.MaxAttempts` | 2 | 3 |

[Compare just the timeout](../playground/?scope=time). The second change disappears from this result. To decide whether the request is safe to accept, [review the entire service](../playground/?scope=all), including `/status`.

## Run the sample locally {#run}

Unzip the [complete project]({{base}}sample.zip). From the extracted folder, run the sample with a .NET 10 SDK, or a .NET 11 SDK with the .NET 10 runtime. The project targets `net10.0`. Its checks run in memory with fictional data.

<!-- next -->
This download includes development sources. It tests the revision shown on this site. Installing the latest package from NuGet can give you a different API.
<!-- /next -->

<!-- stable -->
The sample pins its NuGet dependencies to the selected release. Use the same versions when adding the packages to your own projects.
<!-- /stable -->

{{install}}

Expect JSON with two changes followed by a Markdown table. Open `website/sample/Program.cs` for the checks. In `Exercises.cs`, set a breakpoint after `selected.Read(service)` to inspect a single value. Change the timeout in that exercise to 1500. The check expecting 1000 should fail. Revert the edit to restore the passing check.

## Declare the model {#model}

In `Model.cs`, the application defines the records, identifies the root with `GenerateStructureSchema` and marks a stable route ID with `StructureSchemaKey`.

{{code:model}}

Build the model with C# 14 or newer. The [source generator](../api/generator/) adds the static extension properties `Service.StructureSchema` and `Service.StructureFields`. You write the selection and comparison. The application decides which revisions to load and how to render the tree.

## Choose packages for your app {#packages}

Start with `Immutive.StructuralView` for the comparison. The Core package includes the generator. In a multi-project solution, build the model project with the generator and rebuild its consumers against the same release. Import `Immutive.StructuralView` and the model namespace.

<!-- next -->
To try this build in your own application, adapt the `ProjectReference` paths in the extracted `website/sample/Sample.props` to the location of your model project. Keep `OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"` on the generator reference.
<!-- /next -->

{{packages}}

<!-- validation -->
For imported models, reference [Validation](../api/structurevalidation/) in the model project. Use DataAnnotations for a single field and `[StructureRule]` on a static bool method for related fields. Include every validated public member in the schema and preserve member metadata when trimming.
<!-- /validation -->

<!-- editing -->
The sample also exercises [draft validation and saving](../editing/). If you only want to compare snapshots, omit `[GenerateStructureEdits]` and the editing code. No UI package is required for the comparison.
<!-- /editing -->

## If the generated properties are missing {#troubleshoot}

Check the **target framework** as well as the installed SDK. A .NET 8 project cannot directly reference a `net10.0` library. Look for generator diagnostics on the model assembly. With positional records, use `property:` for the key attribute. A `field:` attribute can land on a private backing field.

Next, [move the route without losing its identity](../selection/) or [decide whether this fits your app](../adoption/).
