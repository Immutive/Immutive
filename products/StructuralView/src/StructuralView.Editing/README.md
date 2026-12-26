# Immutive.StructuralView.Editing

[日本語](README.ja.md)

Edit a draft without changing the original model. A successful save gives you a new immutable snapshot.

Reference `Immutive.StructuralView.Editing` in the model project. It includes Core, the generator and Validation. Add `[GenerateStructureEdits]` alongside `[GenerateStructureSchema]`. Call `Model.StructureSchema.BeginEdit(original)`, subscribe to `Changed` and edit the generated `Fields`. Serialize writes to each session.

Generated editors apply declared validation rules by default. You can add `ValidateWith` callbacks or disable draft validation with `BeginEdit(original, validation: false)`. Check `HasInvalidInput` and `Problems` before committing. Custom attributes run on the built candidate.

Select a keyed row with `edit.Fields.Items.ByKey("A")` or a scalar in a list with `edit.Fields.Values.ByIndex(1)`. Indices start at zero and follow the current storage order of the draft.

Use `Batch` to change a parent and several rows together. An exception restores the previous draft. If external conditions change, call `Refresh()`. Even if the batch rolls back, run any configured async check again with `ValidateAsync()` before saving.

With `[GenerateInvariantFactory]`, the generated editor rebuilds through `Create`. Disabling draft validation or confirming warnings cannot bypass the factory. Inspect the `InvariantException` returned by `TryBuild` if construction fails.
