# Compare

`Compare` matches two snapshots and reports which fields changed. The schema determines which fields to compare.

## Compare the whole list {#compare}

Use [the original inputs](../concepts/#inputs). In `after`, the X coordinates are 15 for A and 25 for B. The generated `Data.StructureSchema` uses `Item.Id` to match A with A and B with B.

{{code:basicBoth}}

The returned [`StructureComparison`](../api/structurecomparison/) contains the two trees, `diff.Before` and `diff.After`, and the sequence of changes, `diff.Changes`. Use `diff.HasChanges` when you only need to know whether anything changed.

The [full comparison](../?file=compare#demo) reports two changes to `Position.X`. Each change has a `Path` identifying the item and field. Its `Before` and `After` nodes hold the old and new values.

| ID | Position.X before | Position.X after |
|---|---:|---:|
| A | 10 | 15 |
| B | 20 | 25 |

## Compare only the X coordinate of A {#select}

Replace the comparison above with this code. `ByKey("A")` identifies the item, and `Select` creates a schema restricted to its `Position.X`.

{{code:basicA}}

Try [A only](../?scope=a&file=compare#demo). The result contains **one change, A from 10 to 15**. B also changed, but it falls outside this comparison.

Now select **B only** and check **Keep B unchanged**. The selection has zero changes while the full list still has one, the change to A. To see all changes, compare with the original schema.

## Reuse results deliberately {#reuse}

A call to `Read` or `Compare` starts a new evaluation. Some values are read only when you open a detail. Keep both snapshots alive and unchanged for as long as you use the result. For a second view of the same changes, keep the comparison and [change just the presentation](../display/).

If several comparisons share a baseline, use `CompareTrees` on trees read by the **same schema instance**. Building an equivalent selection again gives you a different instance. Release references to old results when closing a review. A retained tree may keep more data alive than the visible rows suggest.
