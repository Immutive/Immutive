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

## Identify a single field edit in development builds

When only the shipping fee changes, a displayed total that depends solely on item quantities can stay as it is. Mark the draft used for the previous calculation.

```csharp
var before = edit.CaptureCheckpoint();
var fee = edit.Fields.Fee;
fee.Set(6m);
bool onlyFee = edit.GetSingleChangedFieldId(before) == fee.Id;
```

Changing the fee from 5 to 6 makes `onlyFee` true. In a table the ID identifies a column across all rows. Expect `null` for zero or multiple edits, failed conversions, row operations, batches including rollbacks, history navigation, `Refresh()`, starting a save or a different draft. Fall back to the usual calculation in those cases.

Custom bindings must map each slot to a unique field ID within its scope, as generated editors do. The ID describes the draft edit. A factory can change other fields when building the model. A checkpoint keeps neither the model nor the edit history alive. It makes no guarantees about validation results or external data. Use normal validation for saves and call `Refresh()` when external conditions change.

## Reuse row positions in development builds

Keep calling `edit.Fields.Items.ByKey(7)`. With matching development builds of Core and Editing and C# 14, the generator selects `EditScope.IndexedRows` automatically for eligible tables. You need neither Immutive.Optimize nor the Immutive.Immutability `[Immutable]` attribute. StructuralView 1.1.0 uses ordinary lookups.

For an `ImmutableArray<T>` directly on a nonrecursive root model, the generator checks the row type and key. Keep the original snapshot immutable. Declare the row in the same assembly as the model. Use a positional `sealed record class` with no base record or `partial` modifier. Mark the positional `int` key with `[property: StructureSchemaKey]` and keep its compiler-generated getter. Other lists use `EditScope.Rows`.

For 16–8,192 original rows, the first lookup scans the keys. If they increase or decrease by a constant step, later lookups compute the position from the first key and the step without a position array. Otherwise, the next lookup can build a `short[]` with up to 32 KiB of position data. For irregular keys, a range (maximum − minimum + 1) over 16,384 or over eight times the row count falls back to ordinary lookups. Runtimes with Hot Reload support always use ordinary lookups.

Each draft reuses positions for one table at a time, only with the same backing array and key selector. Setup takes O(n), then locating an original row takes O(1). Added rows still require a scan. Removals, pending input and validation are checked as usual. Occasional lookups or frequent switches between tables may cost more.

Run `dotnet build -c Release --no-incremental -p:EmitCompilerGeneratedFiles=true` in the model project. Inspect the freshly generated `*.Editing.g.cs` under `obj`. Look for `scope.IndexedRows` for an eligible table or `scope.Rows` for ordinary lookups.

To exclude a model, set `immutive_optimize = off` in the `.editorconfig` section matching the file that declares the root schema and rebuild. This works without Optimize. The existing dictionary for repeated calls on a single table object remains available.

If the model project references the local Immutive.Optimize beta, run `dotnet build -p:ImmutiveOptimize=explain -p:EmitCompilerGeneratedFiles=true`. Check the `// Optimize` comments in `*.Editing.g.cs` under `obj` for the selection reason. Use `-p:ImmutiveOptimize=off` to disable this sharing of row positions across the project.
