# Read a point by ID

What is the X coordinate of point A? In the [first input](../concepts/#inputs), A is at (10, 1) and B is at (20, 2). We want **10**, even if the list starts with B.

## Read one value {#read}

Use the [point model](../concepts/#model) and the variable `before` from the previous chapter. You can also [run the sample](../guide/#app) and step through `website/sample/Exercises.cs`.

{{code:lookup}}

1. `Data.StructureFields` gives you the fields generated from the model. Follow `Items` to the element with ID `"A"`, then to `Position.X`.
2. `schema.Select(xA)` creates a schema for that one field. You can reuse `schema` to make other selections.
3. `selected.Read(before)` reads that input. LINQ’s `Single()` expects exactly one result in `Values`.

Inspect `current`. Its `Status` is `Present`, and its `Value` is the integer **10**.

## Reverse the list {#keys}

Create a new snapshot with B first and A second. The original `before` still starts with A.

{{code:reversePoints}}

`moved.Value` is still **10**. [`ByKey("A")`](../api/generator/#ByKey) follows the `Id` marked with `StructureSchemaKey`. Each item needs a unique, non-null ID within this list. `ByIndex(1)` works only for lists that match elements by position.

What if the question is “Who occupies the first slot?” Use the same model and override its key attribute in a separate reflection schema.

{{code:corePosition}}

`occupant` is **Modified, A → B**. `ByIndex(0)` follows the zero-based position in the original enumeration, before filtering. The full keyed comparison reports one [reorder](../comparison/#changes). You must choose the matching rule when defining the sequence. You cannot switch a keyed list to positional matching by passing an integer key. [Compare the two rules locally](../core/#start).

## Read every X coordinate {#scope}

Replace `ByKey("A")` with `All()` to visit every item. A single selection can now return zero or more results.

{{code:allPoints}}

Here `coordinates` holds two results, **10** and **20**. Both have `SelectionIndex` 0 because both came from the first and only selection.

## Request an ID that is missing {#missing}

Ask for C first, then A. The input contains only A and B.

{{code:missing}}

| Requested ID | `SelectionIndex` | `Status` | What you learned |
|---|---|---|---|
| C | 0 | `Missing` | No item has ID C |
| A | 1 | `Present` | X is 10 |

For C, `Path` stops at `Items`. Keep the requested IDs in order and use each result’s `SelectionIndex` to find the original request. The result’s position alone can be misleading when a request uses `All()`.

Here `X` is an `int`. In a model with a nullable field, check `Status` before interpreting a null value. `Present` means the read reached the field, even when its value is null. `NullAncestor` means a parent was null and the read stopped early.

## Tell a failed read from a reported error {#states}

[`StructureValue.Status`](../api/structurevalue/#member-status) tells you whether the read reached the field. A sensor can report an error in a field that was reached successfully.

{{code:coreState}}

`old.Status` is **Present** and `recovered` is **true**. The sensor went from `Error("OFFLINE")` to a valid zero. [Run the Core examples](../core/#start) to check this case.

| What happened | How to detect it |
|---|---|
| Item absent or blocked by a null parent | `Missing` or `NullAncestor`. Check this before interpreting `Value`. |
| Field reached | `Present`. Inspect the actual value, including a possible null. |
| Reading, substitute text, pending result or reported error | Match [`StructureReportValue<T>`](../api/structurereportvalue-1/) against `Value`, `Text`, `Unavailable` or `Error`. `Text("0")` and `Value(0)` look alike but compare differently. |
| Getter threw an exception | Evaluation fails when the value is demanded. Correct the input or rule and start a new evaluation. Reading the same result can repeat the failure. |

To navigate the hierarchy of a `StructureTree`, follow `Root.Children`. Enumerate [nodes](../api/structurenode/) for groups and scalars or `EnumerateScalars()` for leaves. Read `Value` only on a scalar. An empty list is a group with no children. A null list gives a null scalar at the list itself.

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
