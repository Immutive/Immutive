# Schema and data

A **schema** defines fields and how to match items. Here, IDs let you follow points A and B as they move. [Can't add attributes to an existing model?](#sources)

## Mark the root and key with attributes {#model}

In this excerpt from the [runnable example](../guide/#run), a `Point` holds coordinates. An `Item` pairs that `Position` with its `Id`. `Data` holds the list of items.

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

A **snapshot** holds the data at one instant. Start with A at (10, 1) and B at (20, 2).

{{code:basicBefore}}

Keep `before` and add 5 to each X in a new `Data` instance. The same schema can [compare both lists](../comparison/#compare).

{{code:basicAfter}}

## Keep the whole input stable {#snapshots}

- **Freeze every reachable value**, including list order and keys. Capture mutable data before and after an edit. Passing the same reference twice can skip reads and hide a change.
- **Share unchanged items.** In the example above, both points change. [Try changing A alone](../?file=inputs&keepB=1#demo) to reuse `before.Items[1]` for B. A shared child has a distinct location on each branch. Recursive types are fine. Cycles anywhere in the data are unsupported.
- Keep external values fixed. Getters, predicates and comparers must give consistent results and handle concurrent calls when shared.

## Choose a schema with or without attributes {#sources}

| Model | How to define it | What to check |
|---|---|---|
| Your own annotated root | [Source generator](../api/generator/) | The compiler checks field names and key types. Unsupported shapes produce diagnostics. No automatic fallback to reflection. |
| Public instance fields and readable properties without index parameters | Reflection with [`StructureSchema.From<T>`](../api/structureschema/#member-from) | No attributes required. Reads existing ones. Needs metadata and dynamic code. Check trimming and Native AOT. |
| Explicit or conditional fields | [`Define<T>`](../api/structureschema/#member-define) and [getters](../core/#start) | Supply stable IDs, labels and keys. You decide what to expose. |

**For a third-party type**, start with `From` and add a calculation with `Extend` before selecting fields. The [plain Point record](#model) has only X and Y.

{{code:coreExternal}}

[Run the example](../core/#start). `total.Value` is **11**. Only `extended` has a third field. All three approaches produce a [`StructureSchema<T>`](../api/structureschema-1/). Use its own fields, even if another definition has the same ID.

With a [builder](../api/structurebuilder-1/), choose `Scalar` for a leaf, `Group` for a child schema and `Repeat` or `RepeatValues` for objects or values in a list. For a list at the root, use [`Sequence` or `SequenceValues`](../api/structureschema/#member-sequence).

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
