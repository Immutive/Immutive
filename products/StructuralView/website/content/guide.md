# Install and run

The point comparison needs **Core only**. The sample targets `net10.0` and uses C# 14 or later. An app targeting .NET 8 cannot reference the library directly.

## Run the sample locally {#run}

Use the .NET 10 SDK, or the .NET 11 SDK with the .NET 10 runtime. Extract the [sample ZIP]({{base}}sample.zip) and run this command from its root.

```sh
dotnet run --project website/quickstart
```

**Two lines** show how the X coordinates changed.

```text
A: 10 -> 15
B: 20 -> 25
```

In `website/quickstart/Program.cs`, change the second X coordinate of B from 25 back to 20. Run the program again. Only A remains in the output.

<details><summary>Show and copy the complete Program.cs</summary>
{{code:starter}}
</details>

## Add references to your app {#packages}

<!-- next -->
| What to try | What to reference |
|---|---|
| Just the comparison above | Also tested with [Core {{testedCore}} from NuGet](https://www.nuget.org/packages/Immutive.StructuralView/{{testedCore}}) |
| Features in this development build | Source projects at the same commit, as in the download |

For development builds, adapt the `ProjectReference` paths from the extracted `website/quickstart/Sample.props` to your model project. Keep `OutputItemType="Analyzer"` and `ReferenceOutputAssembly="false"` on the generator reference.
<!-- /next -->
<!-- stable -->
The sample pins its NuGet dependencies to this release. Use the same versions in your projects.
<!-- /stable -->

[Choose a reference for each project](../overview/#projects). For schemas, the Core NuGet package includes the generator. Run it in the model project. Import `Immutive.StructuralView` and the model namespace in the consumer and rebuild.

<!-- invariants -->
For [checked construction](../invariants/#run) alone, use `Immutive.Invariants` and its generator. The sample project is `website/invariants/Factories.csproj`.
<!-- /invariants -->

{{references}}

## If the generated properties are missing {#troubleshoot}

- **.NET 8 apps** keep their target when you install a new SDK. Check whether the project's `TargetFramework` can reference `net10.0`.
- **Model projects** report generator diagnostics at build time. Use `property:` for the key on a positional record. With `field:` the attribute can land on a private backing field.

## Run the optional exercises {#app}

[Choose one exercise](../examples/#quick) or run the full set of checks from the extracted folder.

{{install}}

The program prints the two [service configuration](../examples/#service) changes as JSON and a Markdown table. The checks start in `website/sample/Program.cs`.

<details><summary>Inspect the original value in a debugger</summary>
<p>Set a breakpoint just after <code>selected.Read(before)</code> in <code>website/sample/Exercises.cs</code>. Check that <code>current.Value</code> is 10, the original X coordinate of A.</p>
</details>
