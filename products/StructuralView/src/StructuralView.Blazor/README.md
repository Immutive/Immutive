# Immutive.StructuralView.Blazor

[日本語](README.ja.md)

Edit a model in Blazor and keep the draft if the app rejects a save.

Reference `Immutive.StructuralView.Editing` in the model project and enable `[GenerateStructureSchema]` and `[GenerateStructureEdits]`. Reference `Immutive.StructuralView.Blazor` in the UI. Pass a generated session to `StructureEditor` or supply `Schema`, `Value` and `OnCommit`. Return the accepted immutable snapshot on success or `null` to reject the save.

## Standard inputs

Set `new FieldStyle(Hint: "/ 64") { InputMode = "numeric" }` on a capacity field to show the limit and request a numeric keyboard. Conversion, error navigation and accessible descriptions use the standard control. Set `Supplement` to add text derived from the current converted draft value, such as a product name for a SKU. The callback runs for standard controls that allow editing and copying and have no conversion failure. Return `null` to omit the text. Use `Template` when you need a different control.

## Child tables

Set `Tabs = false` on `EditorLayout<T>` to open a repeated child inside its parent row. Press Enter on the cell button or tap it. Tab moves through the child controls and Escape closes the table. Each child table has its own pages and clipboard range. A row key belongs to its parent, so the same key in a second table addresses a different row. Access policies apply at both levels. Tabs remain the default.

An unkeyed list displays zero-based storage indices. After a move the caption changes while the binding follows the same draft row. In `ShowRow`, use the supplied draft-local row identity only within this session.

If you press Save and `OnCommit` returns `null`, the editor reopens the child tables you can still access in the same draft. It clears the set of open tables after a successful save or a session change.

Review and error links follow the field in its parent row after a move or filter change. Read-only fields can receive focus. Disabled fields remain visible in review without a navigation action. Hidden fields and removed rows have no cell link.

[Quality report for 1.3.0](https://immutive.github.io/Immutive/reports/#Immutive.StructuralView.Blazor-1.3.0)
