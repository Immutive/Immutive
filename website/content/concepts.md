# One schema, several views

A route has the same identity in a tree, a comparison table and a change request. Decide once what identifies the route. Each screen can then choose the fields and layout it needs.

## Separate the definition from the data {#definition}

The [service model](../guide/) defines a logical tree. The structure is known before the first configuration file is loaded. A service has a **repeated** field `Routes`. Each route has a **group** called `Policy`, with a **scalar** timeout and another group, `Retry`. A group can contain further repetitions. Rows and columns are choices you make at output time.

| Start with | Operation | Result |
|---|---|---|
| A model type | `Service.StructureSchema` | Rules for traversing values and matching routes |
| A full schema | `Select` | A schema restricted to the requested fields |
| One snapshot | `Read` | A `StructureTree` with the values |
| Two snapshots | `Compare` | A `StructureComparison` with both trees and their changes |
| A comparison | `ForDisplay` | Localized, formatted content with links back to the changes |

Production, staging and the revision number belong to the app in this example. To compare staging to production, load a snapshot of `checkout` from each environment and reuse the same schema. Verify that the two systems give `pay` the same meaning first.

## Keep the whole input stable {#snapshots}

Here the app constructs proposal A with a new `/pay` route. It shares the unchanged `/status` route with r42.

{{code:inputs}}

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
