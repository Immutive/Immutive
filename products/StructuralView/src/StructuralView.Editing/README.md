# Immutive.StructuralView.Editing

[日本語](README.ja.md)

Edit a draft without changing the original model. A successful save gives you a new immutable snapshot.

Reference `Immutive.StructuralView.Editing` in the model project. It includes Core, the generator and Validation. Add `[GenerateStructureEdits]` alongside `[GenerateStructureSchema]`. Call `Model.StructureSchema.BeginEdit(original)`, subscribe to `Changed` and edit the generated `Fields`. Serialize writes to each session.

Generated editors apply declared validation rules by default. You can add `ValidateWith` callbacks or disable draft validation with `BeginEdit(original, validation: false)`. Check `HasInvalidInput` and `Problems` before committing. Custom attributes run on the built candidate.

In `ValidateWith`, read `field.TryGetInputValue(out var value)`. If conversion failed, defer only rules that need that input. `Value` still holds the last successful value. An accepted null, zero or a number outside the domain range is a successful conversion. Before discarding a draft, check `HasPendingChanges` for typed changes or unconverted text, and check `IsSaving` and `ExternalUpdate` separately.

For one overrun affecting a limit and several rows, use `EditTargets.Rows(tablePath, keys, "Slots", related: limitPath)`. For one path, use `EditTargets.At(path)`. In `ValidateWith`, recompute the contributing keys and return `targets.Problems(fields, code, message)`. Count the violation once before mapping it to cells. Use a message safe for every view. Rebuild the model project with the matching generator when upgrading. An unresolved field results in one restricted diagnostic without the message.

Select a keyed row with `edit.Fields.Items.ByKey("A")` or a scalar in a list with `edit.Fields.Values.ByIndex(1)`. Indices start at zero and follow the current storage order of the draft.

Use `Batch` to change a parent and several rows together. An exception restores the previous draft. If external conditions change, call `Refresh()`. Even if the batch rolls back, run any configured async check again with `ValidateAsync()` before saving.

With `[GenerateInvariantFactory]`, the generated editor rebuilds through `Create`. Disabling draft validation or confirming warnings cannot bypass the factory. Inspect the `InvariantException` returned by `TryBuild` if construction fails.

[Quality report for 1.1.0](https://immutive.github.io/Immutive/reports/#Immutive.StructuralView.Editing-1.1.0)

## Optional reuse of row positions in development builds

Editing works on its own. The optional integration is available only in development builds. With a direct reference to the local `Immutive.Optimize` 0.2.0-beta.2 package in the model project (.NET 10, C# 14), keep calling `edit.Fields.Items.ByKey(7)`.

The generator can choose `EditScope.IndexedRows` for an `ImmutableArray<T>` directly on the root model. Declare the model and row in the same project and mark both with `[Immutable]` from Immutive.Immutability. Use a positional `sealed record class` for the row, without `partial` or a base record. Mark the positional `int` key with `[property: StructureSchemaKey]` and keep its compiler-generated getter. Other lists use `EditScope.Rows`.

Repeated lookups in one draft may reuse original positions for one table at a time. Pending edits, additions and removals are checked separately. The current build considers 16–8,192 rows and skips sparse keys or a runtime with hot reload support. Building an index takes memory and may slow down occasional lookups or frequent switches between tables.

Run `dotnet build -p:ImmutiveOptimize=explain -p:EmitCompilerGeneratedFiles=true` in the model project. In `*.Editing.g.cs` under `obj`, look for `// Optimize` comments and check for `IndexedRows` (eligible for reuse) or `Rows` (ordinary binding). To exclude a model, set `immutive_optimize = off` in the `.editorconfig` section matching the file that declares the root model and rebuild.
