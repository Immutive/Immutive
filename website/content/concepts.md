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

Build a [column picker](../selection/#lists) with `GetFields()` and `GetFields(parent)`. Every repeat has a definition for the element, even when the list is empty. For recursive types, [limit the traversal depth](#rules).

## Prepare two snapshots {#inputs}

A **snapshot** captures the data at one point in time. Keep the original list, `before`, and create a new one, `after`, where only the `X` coordinates of A and B change.

{{code:basicBefore}}

Now create a list with 5 added to each X coordinate.

{{code:basicAfter}}

Both snapshots have type `Data`, so the same schema can read them.

## Keep the whole input stable {#snapshots}

Both lists can share an unchanged item. [See the inputs with B unchanged](../?file=inputs&keepB=1#demo). The second item in the new list is the original point B, `before.Items[1]`.

Keep **all reachable values** immutable, including collection order and keys. If a UI mutates a list in place, capture a separate snapshot before and after the edit. Passing the same reference twice can skip reads and lose the evidence of a change.

Recursive **types** are possible. Input instances must be acyclic, including branches outside the current selection. A shared child referenced from two branches has two logical locations. Freeze any external data used by getters, predicates or comparison functions as well. Make those functions deterministic and safe for concurrent callers when sharing a schema.

## Choose how to build the schema {#sources}

All three paths produce a [`StructureSchema<T>`](../api/structureschema-1/). Use the resulting schema's own field handles. A matching string ID alone cannot make a field from an independently built schema valid.

| Situation | Start here | Trade-off |
|---|---|---|
| You can annotate the root | [Source generator](../api/generator/) and `Data.StructureFields` | The compiler checks generated names and key types. Unsupported shapes produce diagnostics. There is no automatic fallback to reflection. |
| You inspect public members at runtime | [`StructureSchema.From<Data>("data")`](../api/structureschema/#member-from) | Reads attributes and supports [typed overrides](../selection/#keys) on existing types. Requires metadata and dynamic code. Check trimming and Native AOT before choosing this path. |
| You decide which getters exist | [`Define<T>`](../api/structureschema/#member-define) with a [builder](../api/structurebuilder-1/) | Specify stable IDs, labels and keys yourself. You can choose fields conditionally when building the schema. [Try two explicit getters](../core/#start). |

Use `Scalar` for a leaf, `Group` with a child schema, and `Repeat` for a sequence of objects. For lists of ordinary values use `RepeatValues`. For a list at the very root, [`Sequence` or `SequenceValues`](../api/structureschema/#member-sequence) avoids a wrapper model.

## Decide what one change means {#rules}

Expanding `Position` gives a change for each coordinate. Treating it as one scalar produces one change to the point when both coordinates move. You then lose the ability to select `X` separately.

- **Attributes.** `StructureSchemaScalar` and `StructureSchemaStructure` choose the shape. `StructureSchemaIgnore` skips a member. Use `property:` on positional record parameters to target the public property.
- **Reflection.** In `From<T>(id, configure)`, [`For<T>()`](../api/structurerules/#member-for) sets defaults by declared type. Use `Member` for a direct property or field, then `Elements<TElement>()` to target its elements. `AsScalar`, `AsStructure` and `Equality` let you control expansion and comparison independently. Member rules take precedence over type defaults. Conflicting choices at the same location can fail during definition.
- **Derived schemas.** `Without` removes a field. `Transform` changes rules on a particular group or repetition. [Match keys and compare values separately](../comparison/#equality). Complete these changes before `Select`.

For recursive models, use `RepeatSelf` for children of the same type, or [declarations](../api/structuredeclaration-1/) and `GroupReference` or `RepeatReference` for mutual references. Inspect one level at a time with `GetFields(parent)`. To list two levels use `GetDescendants(parent, maxDepth: 2)`. Unbounded traversal through recursion throws `InvalidOperationException`. [See the recursive tests]({{github}}/tests/ExtensionScopes/Program.cs).

## Add a field for one view {#compute}

A view can add a calculation while keeping the original schema available to other consumers. For example, a dashboard needs a remaining quota. The input stores only the limit and usage.

{{code:compute}}

The original schema still has two fields. `Extend` adds a third to `dashboard`. Usage rises from 60 to 85 and the selected balance falls from **40 to 15**. See `Exercises.cs` in the [download]({{base}}sample.zip).

For the [point list](#inputs), add a derived value to each `Item` and request it for A. [Run the Core examples](../core/#start) to see **11 → 16**.

{{code:coreMetrics}}

`sum` describes the added field. `ByKey("A").Get(sum)` binds it to A. `"metrics"` identifies the extension and `"x-plus-y/v1"` records the formula version for a [definition check](../selection/#contracts).

| Where the calculation belongs | Operation |
|---|---|
| Root only | `ExtendRoot`, including when the type also occurs recursively |
| One group or collection | [`Extend`](../api/structureschema-1/#member-extend) with the corresponding group or repeat. A repeat supplies each element. A group outside a repeat supplies the root input. |
| Every occurrence of a declared type | `ExtendAll`, including recursive placements within the original definition |
| Every use of the same child definition | `ExtendShared` with the actual shared instance. Reusing its ID alone is insufficient. |

When several results depend on the same conversion, extend with a separate [calculation model]({{github}}/tests/TypedPricing/Program.cs) and get its fields via [`StructureViewFields`](../api/structureviewfields-2/). To adapt the entire input instead, [`MapSource`](../api/structureschema-1/#member-mapsource) converts each new input to the type the schema expects. Keep external prices or configuration fixed during evaluation.
