# Compare service settings

A payment can take longer than one second. The team asks for a two-second timeout. Before accepting the proposal, [check what else changed](#compare).

## Identify each route {#service}

The sample service, `checkout`, accepts payments at `/pay` and reports its health at `/status`. Each URL path belongs to a **route**. Each route has a `Policy` with a timeout in milliseconds and a limit on the number of attempts.

{{code:model}}

In this [schema](../playground/?file=model), `Route.Id` serves the same purpose as `Item.Id` in [the points example](../concepts/#model). The payment route has ID `pay` and path `/pay`. Use the ID to find it even if the path or position changes.

## Prepare the two versions {#review}

The current settings are revision **r42** (`before`). The proposed settings are **A** (`after`). Both [share the unchanged route](../concepts/#snapshots) for `/status`.

{{code:inputs}}

## Check the payment settings {#compare}

Use `ByKey("pay")` to find the [payment route](#service) in both versions. [Select two fields](../comparison/#select) on its policy and compare them.

{{code:both}}

[Inspect the two entries in `diff.Changes`](../playground/?tab=raw). The timeout increases from 1,000 to 2,000 ms as requested. **The maximum number of attempts also increases from 2 to 3.** [Revision B](#history) corrects the limit.

### Try changing the settings {#try}

[Open the service settings](../playground/). Each link below starts an independent check.

- [Reverse the routes](../playground/?reversed=1&tab=tree). The [key](../selection/) still identifies `pay` in its new position. Both changes belong to it.
- [Compare just the timeout](../playground/?scope=time), then [compare both fields and hide the retry limit](../playground/?compact=1). In the second view, set the timeout back to 1000. [One hidden change remains](../display/#visibility).
- [Change only the health check](../playground/?pair=other). Switch from **Both fields** to **All routes**. The count goes from zero to one.
- [Compare r42 to itself](../playground/?pair=same). The count stays at zero for both scopes.

## Check the correction {#history}

Revision **B** keeps the longer timeout and restores the original limit of two attempts. It is still a proposal. Production remains at r42.

<!-- editing -->
To make the correction yourself, [edit proposal A](../playground/?tab=edit). Enter 0 to see the validation error, then enter 2. Choose **Reject save**, then **Save as B**. The [editing guide](../editing/#save) explains when the application receives the draft.
<!-- /editing -->

| Compare | What changed? |
|---|---|
| [A and B](../playground/?pair=a-b) | Only the limit, from 3 attempts to 2 |
| [r42 and B](../playground/?pair=live-b) | Only the timeout, from 1,000 to 2,000 ms |

[Check the route order in both trees](../playground/?pair=live-b&tab=tree), then [export the comparison as Markdown](../playground/?pair=live-b&tab=report). Switch languages and verify that the path and count in **API data** stay the same. The application tracks versions and controls access to them.

## Run the checks locally {#exercises}

[Download the project]({{base}}sample.zip) and [run the service sample](../guide/#app). Its `website/sample/Exercises.cs` also checks the operations from the earlier chapters.

- [Read a value by key](../selection/#read). The returned [`StructureValue`](../api/structurevalue/) holds the original X coordinate of A, 10.
- [Check for a missing key](../selection/#missing). The list contains points A and B, so the lookup for C returns `Missing`.
- [Add a calculated field](../concepts/#compute) to compare the remaining request quota.
- [Save and reopen a selection](../migration/#restore) to recover the same path and value.
<!-- editing -->- [Validate imported settings](../editing/#validate) before opening a draft.<!-- /editing -->

### Test other data structures {#other}

The repository includes checks for [a rectangular array and a recursive type]({{github}}/tests/StructuralView.GeneratorTests/GeneratedShapes.cs) and for [matching dictionary keys]({{github}}/tests/StructuralView.ViewKeys/MapAndCoordinate.cs). Use the repository revision shown in the footer and its [SDK]({{github}}/global.json). Run these commands from the repository root.

```sh
dotnet run --project tests/StructuralView.GeneratorTests -c Release -f net10.0
dotnet run --project tests/StructuralView.ViewKeys -c Release -f net10.0
```

[Look up generated selectors](../api/generator/) · [Browse the API](../api/)
