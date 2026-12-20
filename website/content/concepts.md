# Schema and data

A **schema** describes the fields in your data and how to identify each item in a collection. When points A and B move, their IDs let you follow the same points even as their coordinates change.

## Mark the root and key with attributes {#model}

`Data` holds a list of points. Each `Item` has an `Id` and a `Position` containing the coordinates.

{{code:basicModel}}

- `[GenerateStructureSchema("data")]` marks `Data` as the root. The string `"data"` identifies the schema.
- `[property: StructureSchemaKey]` makes `Item.Id` the key for matching items. Keep IDs unique within each list. Detecting a duplicate or null key raises an `ArgumentException`.

## Read the schema tree {#definition}

The [source generator](../api/generator/) bundled with Core creates two properties at build time. `Data.StructureSchema` describes the whole tree. `Data.StructureFields` gives you typed paths to individual fields.

| Kind | Example | Meaning |
|---|---|---|
| Scalar | `Id`, `X`, `Y` | Each holds a single value. |
| Group | `Position` | Combines `X` and `Y` into one point. |
| Repetition | `Items` | Holds zero or more items with the same structure. |

In the [tutorial’s schema tree](../#demo), follow `Items` to `Position`, then to `X` and `Y`. The tree defines these fields before you supply any data. You choose rows and columns when you produce a table.

## Prepare two snapshots {#inputs}

A **snapshot** captures the data at one point in time. Keep the original list, `before`, and create a new one, `after`, where only the `X` coordinates of A and B change.

{{code:basicBefore}}

Now create a list with 5 added to each X coordinate.

{{code:basicAfter}}

Both snapshots have type `Data`, so the same schema can read them.

## Keep the whole input stable {#snapshots}

In [the tutorial’s Inputs step](../?file=inputs#demo), check **Keep B unchanged**. Replace the definition of `after` with this one to share the unchanged point B, the second item in `before`.

{{code:basicKeep}}

Keep **all reachable values** immutable, including collection order and keys. If a UI mutates a list in place, capture a separate snapshot before and after the edit. Passing the same reference twice can skip reads and lose the evidence of a change.

Recursive **types** are possible. Input instances must be acyclic, including branches outside the current selection. A shared child referenced from two branches has two logical locations. Freeze any external data used by getters, predicates or comparison functions as well. Make those functions deterministic and safe for concurrent callers when sharing a schema.

## Choose how to build the schema {#sources}

- **You own the model.** Use the [generator](../api/generator/) for typed field selection and compile-time diagnostics.
- **You receive an external type.** Use `StructureSchema.Define<T>` to register getters and IDs explicitly. A computed field can live in one view.
- **You need to inspect public members at runtime.** `StructureSchema.From<T>` uses reflection. Verify metadata retention and dynamic code requirements on the published application, especially with trimming or Native AOT.

## Optional exercise with a computed field {#compute}

This independent exercise uses an unannotated pair of integers for a request quota. The dashboard needs the number of remaining requests. Its data source stores only the limit and usage.

{{code:compute}}

The original schema still has two fields. `Extend` adds a third to `dashboard`. Usage rises from 60 to 85 and the selected balance falls from **40 to 15**. The code and checks are in `Exercises.cs` in the [sample project]({{base}}sample.zip).
