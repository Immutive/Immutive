# Immutive.StructuralView.WinForms

[日本語](README.ja.md)

Edit a model and its nested rows in the same Windows Forms form.

On Windows with .NET 10 or later, pass a generated edit session to `StructureEditor.Create(session)`. Update the control on the UI thread and dispose it when finished. The host authorizes and saves the immutable candidate.

Use `StructureGrid.Create(session, repeat)` for a table. Click a nested table cell or press Enter to edit its rows in place. Each table has its own selection and shares the draft. Both the parent and child must allow clipboard operations. After finishing cell input, press Esc or choose Close to return to the parent.

[Quality report for 1.3.0](https://immutive.github.io/Immutive/reports/#Immutive.StructuralView.WinForms-1.3.0)
