# Immutive.StructuralView.Editing

[日本語](README.ja.md)

Reference Immutive.StructuralView.Editing in the model project. It brings in Core, the generator and Validation. Add [GenerateStructureEdits] alongside [GenerateStructureSchema]. Call Model.StructureSchema.BeginEdit(original), subscribe to Changed, and use the generated Fields. Each edit session has one serialized writer. Saving acknowledges a new immutable snapshot. Generated editors validate by default alongside ValidateWith callbacks. Use BeginEdit(original, validation: false) to opt out. Check HasInvalidInput and Problems before committing. Custom attributes run on the built candidate.

Select a keyed row with `edit.Fields.Items.ByKey("A")` or a scalar in a list with `edit.Fields.Values.ByIndex(1)`. Indices start at zero and follow the current storage order of the draft.

With `[GenerateInvariantFactory]`, the generated editor rebuilds through `Create`. Disabling draft validation or confirming warnings cannot bypass the factory. Inspect the `InvariantException` returned by `TryBuild` if construction fails.
