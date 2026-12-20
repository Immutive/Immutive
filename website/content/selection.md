# Follow an item by key

The [guide](../guide/#model) uses `Item.Id` to identify an item. In the [service settings example](../examples/#service), `Route.Id` serves the same purpose. The app can find the payment route by its key `pay` even if its position or URL path (`/pay`) changes.

## Read one value {#read}

This exercise in the [sample project]({{base}}sample.zip) uses the same records as the Playground. Open `Exercises.cs` to try it with just one route.

{{code:lookup}}

`current.Status` is `Present` and `current.Value` is the integer **1000**. The selected field describes the path through the routes, one route key, the policy and its timeout. Use `Read` for a single snapshot. The same `selected` schema can compare two snapshots.

## Match the right element at each level {#keys}

| Intent | Selection | Consequence |
|---|---|---|
| Follow a route | [`Routes.ByKey("pay")`](../api/generator/#ByKey) | The ID must be unique within that collection |
| Select all route timeouts | `Routes.All().Policy.TimeoutMs` | Zero or more values from a single selection |
| Read the second slot | `ByIndex(1)` | Requires a collection matched by position. Invalid for keyed routes |
| Match a condition | `Where` | In a comparison, a match on either side brings both sides into scope |

Use the key type declared by the model. Two equal keys cannot identify two different rows. For nested collections, choose a selector at **every repetition**, working from the outside in. For example, with a keyed services collection above routes, select the service by ID before selecting its route. This also lets you reuse the route ID in a different service.

[Reverse the proposal](../playground/?reversed=1&tab=tree) in the two-route example. The app changes the input order.

{{code:reverse}}

The `pay` selection still yields **two field changes**. A comparison of the entire service also reports the order change. An item that moved has kept its identity.

## Distinguish missing data from a null value {#missing}

Return to the single-route exercise. Ask for `health` first and `pay` second.

{{code:missing}}

The first result has `SelectionIndex` 0 and status `Missing`. The second has index 1, status `Present` and value 1000. For a nullable leaf, `Present` can also carry a null value. If a parent is null and prevents traversal, the status is `NullAncestor`.

A missing key's `Path` may end at the collection. Retain the requested keys and use `SelectionIndex` to identify which request produced the result. Matching by result position can fail when another selection returns multiple values.

## Check what the selection left out {#scope}

[Change only /status](../playground/?pair=other). The selected `pay` fields yield **zero** changes, yet the whole service has **one**. For a complete review, keep the original schema and compare both inputs directly.

{{code:all}}

Build each new selection from that full schema. For fields picked at runtime, enumerate `GetFields`, resolve the pair of schema ID and field ID with `TryGetField`, and use `GetSelection` with one element selector per repetition. [Preserve a selection across upgrades](../migration/) or [hide a field after comparing](../display/).

[API reference](../api/structureschema-1/) · [Executable cases for maps and coordinates]({{github}}/tests/StructuralView.ViewKeys/MapAndCoordinate.cs)
