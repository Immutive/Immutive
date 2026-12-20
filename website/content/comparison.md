# Compare

Use [`Read`](../selection/#read) for the values in one snapshot. Use `Compare` to match items across two snapshots. [Choose a quick check, a count or the details](#reuse).

## Compare the whole list {#compare}

The [generated schema](../concepts/#model) matches points by `Item.Id`. Start with [both lists](../concepts/#inputs).

{{code:basicBoth}}

[Two changes](../?file=compare#demo) to `Position.X` appear in `diff.Changes`. Each `Path` identifies the item and field.

| Operation | A.X | B.X |
|---|---|---|
| `Read(before)` | 10 | 20 |
| `Read(after)` | 15 | 25 |
| `Compare(before, after)` | 10 → 15 | 20 → 25 |

Already have a [`StructureComparison`](../api/structurecomparison/)? Its `diff.Before` and `diff.After` trees give you the values used in the comparison. [Filters can affect which items they contain](#matching).

## Compare only the X coordinate of A {#select}

Replace the full comparison with this code. `ByKey("A")` identifies the item. `Select` limits the comparison to its X coordinate.

{{code:basicA}}

- [A only](../?scope=a&file=compare#demo) gives **1 change** (10 → 15). B is outside the comparison.
- [B only with B unchanged](../?scope=b&keepB=1&file=compare#demo) gives **0 changes**. The full list still has 1 change to A.

To count both changes and show only A, compare the full lists and [hide the change to B’s X with `ForDisplay`](../display/#visibility). It cannot recover excluded changes.

## Check, count or inspect changes {#reuse}

For the two modified points, choose by what you need next.

| Goal | Operation | When it stops |
|---|---|---|
| Any change? | [`diff.HasChanges`](../api/structurecomparison/#member-haschanges) → `true` | First difference, or the end if equal. Some keys may already have been read. |
| Count once | [`schema.VisitChanges`](../performance/#evaluation) → counter **2** | Return `true` for every event. Returning `false` stops early. The method returns completion status. |
| Open details later | [`diff.Changes`](../api/structurecomparison/#member-changes) → A and B | Enumerate on demand. The comparison reuses changes already read. |

For a summary with drill-down, **keep the same `diff`** after `HasChanges`. Each new `Read` or `Compare` starts a separate evaluation. Keep both inputs fixed until the last [display](../display/#language).

To share a baseline, give [`CompareTrees`](../api/structureschema-1/#member-comparetrees) two standalone reads from the **same schema instance**. Repeating `Select` or `RestoreSelection` creates another instance. Its tree and a previous comparison’s `After` both cause `ArgumentException` here. [See how a filter changes the comparison trees](#matching).

[Align different input types and units]({{github}}/tests/ChangeReuse/CommonOrder.cs) · [Tests for reuse and failures]({{github}}/tests/ChangeReuse/TreeReuse.cs)

## Understand each kind of change {#changes}

Check [`change.Kind`](../api/structurechange/#member-kind) before using either node. A whole branch can be one change, even if a [report expands its children](../display/#tables).

| Kind | Example | Inspect |
|---|---|---|
| `Added` | Add C | `After` and, in an ordered list, `AfterIndex`. `Before` is null. |
| `Removed` | Remove B | `Before` and, in an ordered list, `BeforeIndex`. `After` is null. |
| `Modified` | Increase A.X | Both nodes. Check the node kind before reading a scalar. A group boundary or collection policy can change too. |
| `Reordered` | Reverse A and B | `BeforeOrder` is A, B and `AfterOrder` is B, A. Both nodes are null. `Path` identifies the list. |

Reordering compares the relative order of keys retained on both sides. Inserting C at the front alone leaves A and B in their old relative order. Ordinary maps and sets ignore enumeration order. An `OrderedDictionary` also compares retained-key order. For collection-level changes, [`PolicyChanges`](../api/structurecollectionpolicychange/) distinguishes a change of collection kind, key equality, value equality or ordering. [Collection tests]({{github}}/tests/ChangeReuse/CollectionSemantics.cs)

## Match rows and filter across revisions {#matching}

Choose a [key or a slot](../selection/#keys) first. If an existing schema uses positions, [`WithKey`](../api/structureschema-1/#member-withkey) can add a key to a top-level, non-recursive object list before composition or selection. Get the repeat again from the new schema. For nested lists, declare the key when defining the list.

Now keep points where **X is below 15**. A moves from 10 to 15. Should the comparison report a removal?

{{code:coreThreshold}}

`original.Values` contains 10 and `revised.Values` is empty. A still exists. A comparison includes both sides when **either side** meets the condition, so `diff.Changes` has one `Modified` from 10 to 15. `diff.After` contains 15. [Run this check](../core/#start).

Use `Where` for typed predicates and `WhereDisplayValue` for searching formatted text. Changing language or rounding can affect the latter. Both contain functions. `SaveSelection` throws `NotSupportedException` for these requests. Store the search terms separately.

## Separate row matching from value equality {#equality}

Change the spelling of A's ID to `a`. Leave all coordinates and B unchanged. The [generated schema](../concepts/#model) treats the new spelling as a different key. Try ignoring case when matching rows, then also when comparing their ID text.

{{code:coreMatch}}

| Schema | Same row? | Result |
|---|---|---|
| `Data.StructureSchema` | No | Remove A and add a |
| `relaxed` | Yes | One `Modified` for `Id` |
| `folded` | Yes | `HasChanges` is false |

`KeyMember` picks a direct key in a reflection schema. Use `KeyBy` for a calculated key. [`WithComparer`](../api/structureschema-1/#member-withcomparer) controls a field after matching. Equal keys must have equal hashes. With case-insensitive matching, A and a in **one input list** are duplicates. Use stable policy IDs when [saving settings](../selection/#contracts).

For a custom value with a [status](../selection/#states), [`WithVariant`](../api/structureschema-1/#member-withvariant) can extract an ordinary amount while retaining the original object. `WithVariantComparer` and `WithVariantFormat` accept separate rules for ordinary values and other states. A missing price displayed as zero can still differ from a known zero. [Example with a custom price type]({{github}}/tests/TypedPricing/StatefulPrices.cs)
