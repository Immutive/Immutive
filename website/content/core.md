# Core

[Immutive.StructuralView](../guide/#packages) alone can read immutable .NET models, compare revisions and export reports. Define how to match items once so a batch job and a screen agree even when rows move.

## Compare two points {#start}

Import `Immutive.StructuralView` and `System.Linq`. Two getters describe the tuple. No attributes are required.

{{code:coreStart}}

**One change** · `x` **10 → 15** · `Modified`. Both points have Y = 1.

`Single()` checks this known result. In your app, loop over `diff.Changes` and inspect each `change.Kind`, `change.Path`, `change.Before` and `change.After`.

[Download the examples]({{base}}sample.zip) and run this command in the extracted folder.

```sh
dotnet run --project website/sample -- --core
```

The first line is `x: 10 -> 15`. Each method in `website/sample/CoreTour.cs` checks its own result.

For a single fixed field, `before.X != after.X` may suffice. [Compare a hand-written loop](../adoption/#manual) or [try the generated list example](../?file=compare#demo).

## Find a feature {#features}

| Goal | Start here |
|---|---|
| Use an existing model | [Generate, reflect or define getters](../concepts/#sources) |
| Add a calculated field | [Extend a schema](../concepts/#compute) |
| Read a field or branch | [Typed selection](../selection/#read), [runtime picker](../selection/#lists) or [missing values](../selection/#states) |
| Follow an item after sorting | [Key or position](../selection/#keys) |
| Detect, count or inspect changes | [Choose a comparison API](../comparison/#reuse) and [define equality](../comparison/#equality) |
| Export Markdown, HTML, JSON or XML | [Layouts](../display/#tables) and [languages](../display/#language) |
| Restore a user's choices | [Save selections](../selection/#restore) and [detect incompatible definitions](../selection/#contracts) |
| Process large inputs | [Reuse results or visit once](../performance/) |

## What changes when you create a view? {#choose}

In the [point list](../guide/#run), A and B both move along X. A **schema** defines the logical tree. A **view** adapts that definition for a task. Neither reads data until you request values or compare inputs.

| Stage | Choice | Result |
|---|---|---|
| Shared schema | Compare the full tree | 2 changes |
| View for monitoring A | [`Select`](../api/structureschema-1/#member-select) A’s X before comparing | 1 change, B excluded |
| Display for reviewing A | Compare both, then [hide the change to B’s X with `ForDisplay`](../display/#visibility) | 2 changes, 1 hidden |
| Report | Pass a layout to [`RenderMarkdown`](../api/structuredisplaycomparison/#member-rendermarkdown) | New rows or columns, same counts and text |

## Check the input and package boundaries {#limits}

Keep the [entire input immutable and acyclic](../concepts/#snapshots). Getters can run late and identical references can skip reads. Your app controls access, storage and business rules. Hidden values can remain in the result.

<!-- validation -->
- [Validation](../validation/) checks a model against rules.
<!-- /validation -->
<!-- editing -->
- [Editing](../editing/) tracks a draft, undo and commit.
<!-- /editing -->
<!-- ui -->
- [UI packages](../ui/) provide ready-made controls.
<!-- /ui -->

[Package dependencies](../overview/) · [Core API](../api/structureschema/)
