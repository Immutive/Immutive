# Examples by task

Try a task in the Playground, [follow the C# example](#service) or [run a smaller exercise locally](#exercises).

## Review a proposed change {#review}

The team wants to give payments more time to finish. Does the proposal change anything besides the timeout?

| Try in the playground | What to look for |
|---|---|
| [Find the unexpected change](../playground/) | The timeout doubles and the maximum number of attempts increases. See [the comparison in C#](#compare). |
| [Reverse the routes](../playground/?reversed=1&tab=tree) | `pay` moves. Both changes still belong to it. Follow the [route key](../selection/). |
| [Compare one field](../playground/?scope=time) | One change in scope. The retry setting is outside the comparison. |
| [Compare both and hide one](../playground/?compact=1) | Two changes, one hidden. Change the timeout to 1000. [Explain why one change remains](../display/). |
| [Change only another route](../playground/?pair=other) | Switch from **Both fields** to **All routes**. The count goes from zero to one. |
| [Compare a snapshot to itself](../playground/?pair=same) | Zero changes in the selection and the whole service. |

## Model the service settings in C# {#service}

The fictional `checkout` service has two routes. One accepts payments at `/pay`. The other reports whether the service is running at `/status`. In the [schema](../playground/?file=model), `Route.Id` plays the same role as `Item.Id` in [the guide](../guide/#model). The payment route’s key is `pay` and its URL path is `/pay`.

{{code:model}}

The request is to increase only the payment timeout from one second to two. Compare the production settings r42 (`before`) with proposal A (`after`). Both snapshots [share the unchanged route](../concepts/#snapshots) for `/status`.

{{code:inputs}}

## Check what changed {#compare}

Use `ByKey("pay")` to find the payment route in [both snapshots](#service). Select its timeout and maximum number of attempts.

{{code:both}}

`diff.Changes` contains [two changes](../playground/?tab=raw). The timeout increases from 1,000 to 2,000 ms as requested. **The maximum number of attempts also increases from 2 to 3.** [Revision B](#history) restores the original limit and keeps the longer timeout.

## Reconstruct a review {#history}

<!-- editing -->
[Correct the retry limit](../playground/?tab=edit). Enter 0, then 2. Reject the first save and retry. Follow the [editing guide](../editing/) to check exactly when the application receives a new snapshot.
<!-- /editing -->

Compare [proposal A to revision B](../playground/?pair=a-b) to see the correction alone. Compare [production r42 to B](../playground/?pair=live-b) to see the remaining timeout change. B is still a proposal.

Open the [production and B trees](../playground/?pair=live-b&tab=tree) to see route order. [Export the same comparison](../playground/?pair=live-b&tab=report) as Markdown. Switch languages and check the path and count in **API data**. The application records the revisions and decides whether a reviewer can access them.

## Try smaller examples locally {#exercises}

[Download the runnable project]({{base}}sample.zip) and [run it](../guide/#app). `website/sample/Exercises.cs` contains these checks.

- [Read a single timeout](../selection/#read). Inspect [`StructureValue`](../api/structurevalue/) for the integer 1000.
- [Request an absent route](../selection/#missing). Identify the missing request even when no leaf exists.
- [Add a computed field to an external type](../concepts/#compute). Compare the remaining quota without changing the model.
- [Save and reopen a selection](../migration/#restore). Recover the same path and value.
<!-- editing -->- [Check an imported snapshot](../editing/#validate). Find the range violation before starting a draft.<!-- /editing -->

## Explore other model shapes {#other}

The repository also contains focused executable checks. Follow [a rectangular array by coordinate and a recursive type to a finite leaf]({{github}}/tests/StructuralView.GeneratorTests/GeneratedShapes.cs), or [verify how a dictionary matches keys]({{github}}/tests/StructuralView.ViewKeys/MapAndCoordinate.cs). These require the repository at the displayed build and its [SDK]({{github}}/global.json). Run from its root.

```sh
dotnet run --project tests/StructuralView.GeneratorTests -c Release -f net10.0
dotnet run --project tests/StructuralView.ViewKeys -c Release -f net10.0
```

[Look up generated selectors](../api/generator/) · [Browse the API](../api/)
