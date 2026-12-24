# Read a point by ID

Point A is at (10, 1) and B is at (20, 2). [Track A by key](#keys) to get **10** for X even when B comes first.

## Read one value {#read}

Use the [generated fields](../concepts/#model) and [first input](../concepts/#inputs). Follow `Items` to A, then `Position.X`.

{{code:lookup}}

**`current.Value` is 10** and `current.Status` is `Present`. `Select` creates a reusable definition. `Read` applies it to one input. LINQ’s `Single()` expects exactly one result. [Run Exercises.cs](../guide/#app).

## Track a key or a position after sorting {#keys}

Reverse A, B to B, A without moving either point in space. Choose the matching rule when defining the list.

| Follow | Selection | Before → after |
|---|---|---|
| The same point | [`ByKey("A")`](../api/generator/#ByKey) | A → A, X stays **10** |
| The first slot | `ByIndex(0)` | A → B, X goes **10 → 20** |

For the [keyed list](#read), `StructureSchemaKey` marks `Id`. Keys must be unique and non-null within the list. An integer key still identifies an item by key.

{{code:reversePoints}}

`moved.Value` is **10**. Comparing the full keyed lists gives one [`Reordered`](../comparison/#changes).

`ByIndex` requires a positional list. It counts from zero before filtering. [Run the example](../core/#start) to see the first slot’s ID change from **A → B** (`Modified`).

<details><summary>Override the key with a positional reflection schema</summary>
{{code:corePosition}}
</details>

## Read every X coordinate {#scope}

Replace `ByKey("A")` with `All()` to visit every item. A single selection can now return zero or more results.

{{code:allPoints}}

Here `coordinates` holds two results, **10** and **20**. Both have `SelectionIndex` 0 because both came from the first and only selection.

## Request an ID that is missing {#missing}

Ask for C first, then A. The input contains only A and B.

{{code:missing}}

| ID | `SelectionIndex` | `Status` | Result |
|---|---|---|---|
| C | 0 | `Missing` | `Path` stops at `Items` |
| A | 1 | `Present` | X is 10 |

Keep IDs in request order. Use `SelectionIndex` to identify the request because `All()` can return several values.

## Distinguish null, missing values and failures {#states}

Check [`StructureValue.Status`](../api/structurevalue/#member-status) before interpreting `Value`.

| What happened | Result | What to do |
|---|---|---|
| The requested key is absent | `Missing` | Check the requested ID. |
| A parent was null | `NullAncestor` | Inspect the parent. |
| The field itself is null | `Present` | Handle the null value. |
| A job service reported an error | `Present` | Inspect the error stored in the field. |
| A getter threw | Exception when evaluated | Fix the input or rule and start a new evaluation. Reusing the result can repeat the failure. |

A job service goes from `Error("OFFLINE")` to a valid zero. [Run this check](../core/#start). `old.Status` is **Present** and `recovered` is **true**.

<details><summary>Check the job service’s reported state in C#</summary>
{{code:coreState}}
</details>

[`StructureReportValue<T>`](../api/structurereportvalue-1/) distinguishes `Value`, `Text`, `Unavailable` and `Error`. `Text("0")` and `Value(0)` look alike but compare differently.

Follow `Root.Children` for [groups and scalars](../api/structurenode/) or use `EnumerateScalars()` for leaves. Only scalars have a `Value`. An empty list is a group with no children. A null list is a null scalar.

## Build a picker and navigate nested lists {#lists}

For a picker, enumerate the full schema before loading any input. This example simulates choosing `X` in a model with only one such field. For a real menu, show `GetDisplayName(uiCulture)` and retain the IDs.

{{code:corePicker}}

A still gives **10**. If an old ID cannot be resolved, offer a fresh choice and preserve the previous setting. `GetSelection` takes a scalar and one [selector](../api/structureelementselector/) per repeated ancestor, outermost first. Reverse `GetAncestors(column)` and keep only ancestors of kind `Repeated` to obtain that order. Convert user input to the declared `KeyType` first. A wrong key type can raise `ArgumentException` before you read any data. Pass all requests in one `Select` call. To choose again, start from the full schema.

| Collection | What to select |
|---|---|
| Nested lists | Use a key for the outer object and `ByIndex(1)` for the second slot of its positional child list. [Nested example]({{github}}/tests/StructuralView.ViewKeys/OrderFlow.cs) |
| Dictionary or set | In a dictionary, `Key("A")` returns the key, `ByKey("A")` targets its value. For a set, the value itself identifies the element. |
| Rectangular array | `Cells.ByCoordinate(0, 1)` selects one cell. `Shape` supplies the bounds and lengths. [Map and coordinate examples]({{github}}/tests/StructuralView.ViewKeys/MapAndCoordinate.cs) |
| Flags | Use [`StructureFlags`](../api/structureflags/) to treat enabled bits as set elements. Use an enum scalar to compare the combination as one value. |

## Distinguish the field, request and result {#identity}

| Identity | Example | Use |
|---|---|---|
| `MemberId` | `X` within `Position` | Address a member under one parent. `StructureSchemaMemberId` lets its ID survive a C# rename. |
| `SchemaId` and `Id` | The X field at this placement | Find it with [`TryGetField`](../api/structureschema-1/#member-trygetfield). To track a planned move, assign a fixed `WithFieldId` before saving. |
| `SelectionIndex` | 1 for A in the [missing key example](#missing) | Link back to the request. Null for an unselected read. |
| [`StructurePath`](../api/structurepath/) | `Items`, key A, `Position`, `X` | Locate a result with `TryGetNode`. For dictionary keys and values sharing a path, also check `IsMapKey`. |

Use `path.Equals(other)` to compare logical locations. The text `[7]` might mean a key or an index. Use `StartsWith` before `RelativeTo` to navigate from an ancestor and `Concat` to reassemble the path. A lookup can return `true` even for a scalar holding null. An absent item or a location outside the tree returns `false`.

<!-- next -->
`choice.Reference` combines the two field IDs in a [`StructureFieldReference`](../api/structurefieldreference/). Pass it to `TryGetField` and keep row selectors separately.
<!-- /next -->

## Save a choice and read fresh values {#restore}

Continue with the [picker](#lists). Compare a direct lookup with restoring the request from [selection parts](../api/structureselectionparts/).

{{code:corePath}}

Both find **15**. Use `ExportSelection` when storing settings in columns. Preserve field order, nested selector order, matching policy, and each key's codec, version and payload. For one JSON document use [`SaveSelection` and `RestoreSelection`](../migration/#restore). Neither format stores values or executable functions. [Filters](../comparison/#matching) require rebuilding from application settings.

## Check units before reopening {#contracts}

Continue the [tuple example](../core/#start). The same `x` now uses millimetres. A saved request can still resolve, so compare the old and new **definitions** first.

{{code:coreAudit}}

`mismatch.Kind` is `Modified`. The [contract](../api/structurefieldcontract/) changed from `px` to `mm`. This metadata does no unit conversion. Use distinct, durable IDs for every stored type and version your calculations and comparers. Changing a function while keeping its ID can pass this check. [Replay known inputs and handle restore errors](../migration/#changes).
