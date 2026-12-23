# Immutive.StructuralView.WinForms

[日本語](README.ja.md)

For .NET 10 or later on Windows. Use `StructureEditor.Create(session)` with a generated edit session. Update on the UI thread and dispose the control when finished. The host authorizes and saves the immutable candidate.

Use `StructureGrid.Create(session, repeat)` for a table. Click a nested table cell or press Enter to edit its rows in place. Each table has its own selection and shares the draft. Both the parent and child must allow clipboard operations. After finishing cell input, press Esc or choose Close to return to the parent.
