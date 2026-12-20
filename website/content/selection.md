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

## Apply the same rule to other lists {#lists}

For nested lists, choose an element at each level, starting with the outer list. To select a field at runtime, use `GetFields` to list available fields, `TryGetField` to resolve a schema ID and field ID, and `GetSelection` with one selector per list. A `Where` filter can also select elements by condition. During comparison a match on either side includes both sides.

[Reverse the routes in a service configuration](../playground/?reversed=1&tab=tree) to see the same rule with a different model. Route `pay` moves to the second position and keeps both field changes.

[Selection API](../api/structureschema-1/) · [Map and coordinate examples]({{github}}/tests/StructuralView.ViewKeys/MapAndCoordinate.cs)
