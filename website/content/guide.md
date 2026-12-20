# Install and run

The comparison from the tutorial needs only the Core package.

## Run the sample locally {#run}

Unzip the [sample projects]({{base}}sample.zip) and run this command from the extracted folder. Use the .NET 10 SDK, or the .NET 11 SDK with the .NET 10 runtime.

```sh
dotnet run --project website/quickstart
```

The program prints two lines, `A: 10 -> 15` and `B: 20 -> 25`. In `website/quickstart/Program.cs`, change the X coordinate of B in the second list from 25 back to 20 and run again. Only the change to A remains.

<details><summary>Show and copy the complete Program.cs</summary>
{{code:starter}}
</details>

## Run the optional exercises {#app}

Run the full set of sample checks from the same folder.

<!-- next -->
This download includes development sources. It tests the revision shown on this site. Installing the latest package from NuGet can give you a different API.
<!-- /next -->

<!-- stable -->
The sample pins its NuGet dependencies to the selected release. Use the same versions when adding the packages to your own projects.
<!-- /stable -->

{{install}}

The program prints the [advanced example’s](../examples/#service) two changes as JSON and a Markdown table. The checks start in `website/sample/Program.cs`.

To inspect a single point, set a breakpoint just after `selected.Read(before)` in `website/sample/Exercises.cs`. Check that `current.Value` is **10**, the original X coordinate of A.

## Choose packages for your app {#packages}

The sample targets `net10.0` and requires C# 14 or later. Start with `Immutive.StructuralView` for the comparison. The Core package includes the generator. In a multi-project solution, build the model project with the generator and rebuild its consumers against the same release. Import `Immutive.StructuralView` and the model namespace.

<!-- next -->
**For comparison only**, the minimal example above also runs with [Core {{testedCore}} on NuGet](https://www.nuget.org/packages/Immutive.StructuralView/{{testedCore}}). For validation, editing and UI features, reference the development projects listed below at the same commit.

**To try this development build**, adapt the `ProjectReference` paths in the extracted `website/quickstart/Sample.props` to the location of your model project. Keep `OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"` on the generator reference.
<!-- /next -->

Choose the smallest reference for your project from the [dependency diagram](../overview/#dependencies).

{{references}}

Use the [commands by task](../examples/#quick) to run individual examples.

<!-- validation -->
For imported models, reference [Validation](../validation/) in the model project. Use DataAnnotations for a single field and `[StructureRule]` on a static bool method for related fields. Include every validated public member in the schema and preserve member metadata when trimming.
<!-- /validation -->

<!-- editing -->
In the full example, a [draft](../editing/) holds and validates edits while the original data stays intact. For comparisons alone, you can omit `[GenerateStructureEdits]` and the UI packages.
<!-- /editing -->

## If the generated properties are missing {#troubleshoot}

Check the **target framework** as well as the installed SDK. A .NET 8 project cannot directly reference a `net10.0` library. Look for generator diagnostics on the model assembly. With positional records, use `property:` for the key attribute. A `field:` attribute can land on a private backing field.
