# Upgrade without losing a saved selection

A saved view points to the timeout of route `pay`. After an upgrade it still opens, but the new service expresses timeouts in seconds. A successful lookup alone cannot tell you that the unit changed.

## Keep a rollback path {#rollback}

1. Save copies of the old package list, user selections, schema definitions, business rule versions and example inputs with their expected results.
2. Choose the target version in the header. Read its [package list](../guide/#packages) and the [release notes](https://github.com/Immutive/StructuralView/releases). Align versions across projects, then rebuild the model and every consumer together.
3. Run the old and new code on the same inputs. Compare keys, value states, changes and visibility. Include a moved route and one that disappeared.
4. Save migrated choices under a new name only after review. While old clients remain, keep a copy they can still read.

<!-- next -->
**Trying the development build.** Compare against your installed release before adopting new diagnostics or generated code. A direct call requiring a complete schema immediately after `Select` can trigger `SVGEN006`. Use the original schema to select again. Date and time keys can have a more precise text representation. Use the typed key when matching rows.
<!-- /next -->

<!-- editing -->
When migrating editing code, start `BeginEdit` and `Validate` from the full schema. Use typed `Paths` to match validation issues to rows. Display strings in `Targets` can vary.
<!-- /editing -->

## What does the app save? {#storage}

| Data | Library operation | Application responsibility |
|---|---|---|
| Selected fields and route key | `SaveSelection` or `ExportSelection` | Store the JSON or preserve the order and depth of selector parts |
| Schema definition | `ExportStructure` | Choose durable type and rule IDs, compare the previous definition with the rebuilt schema |
| Input values and revision history | `Read` and `Compare` consume snapshots | Keep the actual data, permissions and provenance |
| Rendered content | `RenderJson` or `RenderXml` | Treat as output for a reader. It cannot restore a selection |

A selection containing `Where` uses executable code. `SaveSelection` rejects it. Store the predicate parameters and rebuild the rule from trusted application code.

## Reopen a view {#restore}

In the [single-route exercise](../selection/), `schema` is the full definition and `selected` is the timeout selection. This example fixes the definition and rules. The restored selection reads **1000** at the same path.

{{code:restore}}

If the definition can change, compare the previous `StructureDefinitionSnapshot` against the rebuilt definition **before** calling `RestoreSelection`. Check field IDs, units, calculation IDs and key policies. Changing a calculation without updating its ID can evade this check. Replay known values as well.

- A restore error can indicate a retired field or incompatible selector. Inspect [`StructureSelectionRestoreException.Errors`](../api/structureselectionrestoreexception/), keep the old data and ask the user to select a replacement.
- A successful restore followed by `Missing` can mean the route is absent from this input. [Check the requested key](../selection/) before changing a saved mapping.

## Understand compatibility {#compatibility}

Starting with v1.0, [SemVer](https://semver.org/) applies to the supported public surface. This covers public source and binary compatibility, generated entry points after a rebuild, documented comparison semantics and reading supported older selections under the same contract. Avoid depending on generated helper names, exception text, unspecified iteration order or JSON whitespace. Newer selections may be unreadable by older clients.

[Version-specific compatibility notes]({{github}}/docs/compatibility.md) · [Migration checks]({{github}}/tests/SelectionContracts/UpdateAudit.cs) · [Pre-v1 tags](https://github.com/Immutive/StructuralView/tags)
