# Immutive.StructuralView.Blazor

[日本語](README.ja.md)

Reference Immutive.StructuralView.Editing in the model project and opt into GenerateStructureSchema and GenerateStructureEdits. Reference Immutive.StructuralView.Blazor in the UI. Pass a generated session to StructureEditor or use Schema, Value and OnCommit. Return the accepted immutable snapshot, or null to preserve the draft.

## Child tables

Set `Tabs = false` on `EditorLayout<T>` to open a repeated child inside its parent row. Press Enter on the cell button or tap it. Tab moves through the child controls and Escape closes the table. Each child table has its own pages and clipboard range. A row key belongs to its parent, so the same key in a second table addresses a different row. Access policies apply at both levels. Tabs remain the default.

An unkeyed list displays zero-based storage indices. After a move the caption changes while the binding follows the same draft row. In `ShowRow`, use the supplied draft-local row identity only within this session.
