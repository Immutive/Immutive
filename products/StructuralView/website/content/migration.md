# Save a selection and reopen it after an upgrade

Suppose a user wants to see point A’s X coordinate every time they open the app. Save that choice once and read the current value from each new input.

## Save and restore the selection {#restore}

Continue the [exercise for point A](../selection/#read) in `website/sample/Exercises.cs`. Here `schema` is the full definition and `selected` picks A’s X coordinate. Keep the model and matching rules unchanged for this first run.

{{code:restore}}

`SaveSelection()` produces JSON that identifies the key and field. The app stores this JSON. After `RestoreSelection`, the same selection reads **10** from `before` and **15** from `after`. Both results refer to the same path in the [two inputs](../concepts/#inputs).

## Check what changed before restoring {#changes}

See [exporting a definition](../selection/#contracts) for the information to compare.

Imagine an upgrade that switches coordinates from pixels to millimetres. The field name `X` and key `"A"` can still match. A successful restore alone cannot tell you that the unit changed.

Before calling `RestoreSelection`, compare the previous `StructureDefinitionSnapshot` against the rebuilt definition. Check field IDs, calculation IDs and key policies. Verify units and replay known values as well. A calculation can change while its ID stays the same.

- A restore error can indicate a retired field or incompatible selector. Inspect [`StructureSelectionRestoreException.Errors`](../api/structureselectionrestoreexception/), keep the old data and ask the user to select a replacement.
- If a read returns `Missing` after a successful restore, this input may lack point A. [Check the requested key](../selection/#missing) before changing the saved selection.

## Keep a rollback path {#rollback}

1. Save copies of the old package list, user selections, schema definitions, business rule versions and example inputs with their expected results.
2. Choose the target version in the header. Read its [package list](../guide/#packages) and the [release notes](https://github.com/Immutive/Immutive/releases). Align versions across projects, then rebuild the model and every consumer together.
3. Run the old and new code on the same inputs. Compare keys, value states, changes and visibility. Include a reordered list and an input where point A is missing.
4. Save migrated choices under a new name only after review. While old clients remain, keep a copy they can still read.

<!-- next -->
**Trying the development build.** Compare against your installed release before adopting new diagnostics or generated code. A direct call requiring a complete schema immediately after `Select` can trigger `SVGEN006`. Use the original schema to select again. Date and time keys can have a more precise text representation. Use the typed key when matching rows.
<!-- /next -->

<!-- editing -->
When migrating editing code, start `BeginEdit` and `Validate` from the full schema. Use typed `Paths` to match validation issues to rows. Display strings in `Targets` can vary.

When updating a preview that used per-view converters, register the [typed conversion](../editing/#units) on the schema used to create the session. Check that saving a different field leaves 1,501 ms intact, and that 0.0005 seconds cannot be saved. Reapply [grid filters](../editing/#grid) in storage units only after checking current permissions. Saved selections do not include view order, drafts or undo history.
<!-- /editing -->

## What does the app save? {#storage}

| Data | Library operation | Application responsibility |
|---|---|---|
| Selected fields and item ID | `SaveSelection` or `ExportSelection` | Store the JSON or preserve the order and depth of selector parts |
| Schema definition | `ExportStructure` | Choose durable type and rule IDs, compare the previous definition with the rebuilt schema |
| Input values and revision history | `Read` and `Compare` consume snapshots | Keep the actual data, permissions and provenance |
| Rendered content | `RenderJson` or `RenderXml` | Treat as output for a reader. It cannot restore a selection |

A selection containing `Where` uses executable code. `SaveSelection` rejects it. Store the predicate parameters and rebuild the rule from trusted application code.

## Understand compatibility {#compatibility}

Starting with v1.0, [SemVer](https://semver.org/) applies to the supported public surface. This covers public source and binary compatibility, generated entry points after a rebuild, documented comparison semantics and reading supported older selections under the same contract. Avoid depending on generated helper names, exception text, unspecified iteration order or JSON whitespace. Newer selections may be unreadable by older clients.

The guarantee also covers the documented rules for validating, constructing and saving a model. Check your application's storage, authorization and conflict handling separately.

<!-- ui -->
Use the documented customization points for the host theme. Internal HTML structure, exact colors, pixels and the layout of native templates can change.
<!-- /ui -->

[Version-specific compatibility notes]({{github}}/docs/compatibility.md) · [Migration checks]({{github}}/tests/SelectionContracts/UpdateAudit.cs) · [Pre-v1 archive](https://github.com/Immutive/Immutive/blob/main/docs/retirement.md)
