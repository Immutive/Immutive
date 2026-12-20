# One schema, several views

Decide once how to identify an item. A tree and a comparison table can then follow the same item even when they show different fields in different orders.

## Separate the definition from the data {#definition}

The [model in the guide](../guide/#model) defines a logical tree rooted at `Data`. You choose rows and columns when you display or export the data.

- **Scalar** fields such as `Id`, `X` and `Y` each hold a single value.
- A **group** holds related fields. Each item’s `Position` groups the coordinates `X` and `Y` in a `Point`.
- A **repetition** holds zero or more elements. In `Items`, each element has its own `Id` and `Position`.

| Start with | Operation | Result |
|---|---|---|
| A model type | `Data.StructureSchema` | Rules for traversing values and matching items |
| A full schema | `Select` | A schema restricted to the requested fields |
| One snapshot | `Read` | A `StructureTree` with the values |
| Two snapshots | `Compare` | A `StructureComparison` with both trees and their changes |
| A comparison | `ForDisplay` | Localized, formatted content with links back to the changes |

The [service settings example](../examples/#service) adds nested **groups**. Each element of `Routes` contains a `Policy` group with a scalar `TimeoutMs` and another group, `Retry`. A group can also contain a collection.

## Keep the whole input stable {#snapshots}

Start with [the guide’s two lists](../guide/#inputs). To keep B unchanged, build a new list with A from `after` and B from `before`. In these inputs, A is first and B is second.

{{code:basicKeep}}

A C# `with` expression makes a shallow copy. Keep **all reachable values** immutable, including collection order and keys. If a UI mutates a list in place, capture a separate snapshot before and after the edit. Passing the same reference twice can skip reads and lose the evidence of a change.

Recursive **types** are possible. Input instances must be acyclic, including branches outside the current selection. A shared child referenced from two branches has two logical locations. Freeze any external data used by getters, predicates or comparison functions as well. Make those functions deterministic and safe for concurrent callers when sharing a schema.

## Choose how to build the schema {#sources}

- **You own the model.** Use the [generator](../guide/) for typed field selection and compile-time diagnostics.
- **You receive an external type.** Use `StructureSchema.Define<T>` to register getters and IDs explicitly. A computed field can live in one view.
- **You need to inspect public members at runtime.** `StructureSchema.From<T>` uses reflection. Verify metadata retention and dynamic code requirements on the published application, especially with trimming or Native AOT.

## Add a computed field to one view {#compute}

This independent exercise uses an unannotated pair of integers for a request quota. The dashboard needs the number of remaining requests. Its data source stores only the limit and usage.

{{code:compute}}

The original schema still has two fields. `Extend` adds a third to `dashboard`. Usage rises from 60 to 85 and the selected balance falls from **40 to 15**. The code and checks are in `Exercises.cs` in the [sample project]({{base}}sample.zip).

## Reuse results deliberately {#reuse}

A call to `Read` or `Compare` starts a new evaluation. Some values are read only when you open a detail. Keep both snapshots alive and unchanged for as long as you use the result. For a second view of the same changes, keep the comparison and [change just the presentation](../display/).

If several comparisons share a baseline, use `CompareTrees` on trees read by the **same schema instance**. Building an equivalent selection again gives you a different instance. Release references to old results when closing a review. A retained tree may keep more data alive than the visible rows suggest.

[Explore the API](../api/) · [Check performance and constraints](../adoption/)
