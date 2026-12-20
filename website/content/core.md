# Core

Use `Immutive.StructuralView` on its own to read a .NET model, compare immutable snapshots and export the result. Define once how to identify each item and what counts as a change. A console job, an API and a report can then agree on the same differences.

## Compare two points {#start}

[Reference Core](../guide/#packages) and import `Immutive.StructuralView` and `System.Linq`. This entire example uses C# tuples and two getters. It needs no model attributes.

{{code:coreStart}}

Only `x` changed. `change.Kind` is `Modified`, `change.Before.Value` is **10** and `change.After.Value` is **15**. `change.Path.LastSegment.MemberId` is `"x"`. Here `Single()` checks a known result. In an app, iterate `diff.Changes` to handle zero or many changes.

[Download the examples]({{base}}sample.zip) and run this command from the extracted directory. The first line is `x: 10 -> 15`. The remaining lines come from the individual examples in `website/sample/CoreTour.cs`. Each example runs in its own method and checks its results.

```sh
dotnet run --project website/sample -- --core
```

Prefer a generated model? [Run the complete point list example](../guide/#run) or [change its inputs in the browser](../#demo).

## Find a feature {#features}

| What you need | Where to start | What you get |
|---|---|---|
| Describe existing data | [Generator, reflection or manual definitions](../concepts/#sources) | A reusable [schema](../api/structureschema-1/) for scalars, groups and collections |
| Add a calculation for one use | [Extend a definition](../concepts/#compute) | A new schema with a selectable, comparable field |
| Read one item or a whole branch | [Typed paths](../selection/#read) or a [runtime field picker](../selection/#lists) | A tree of values, with [status for each request](../selection/#states) |
| Track items after a reorder | [Keys, indices, maps and coordinates](../selection/#keys) | A stable identity or a slot, depending on the collection |
| Detect a difference or explain it | [Matching and equality](../comparison/#equality) | A yes/no answer, old and new values, structural events and paths |
| Build screens and reports | [Visibility](../display/#visibility), [language](../display/#language) and [layout](../display/#tables) | A tree or table, Markdown, HTML, JSON or XML |
| Reopen a saved choice | [Save selectors](../selection/#restore) and [compare definitions](../selection/#contracts) | The user's choice applied to fresh data, with incompatible settings flagged |
| Process large inputs | [Reuse evaluations or visit once](../performance/) | Shared results for multiple consumers or a one-pass aggregate |

## Choose the right operation {#choose}

A **schema** describes a logical tree. A **view** can use a subset or an extension of that schema. The output can change independently of both. For example, if X and Y both change, which count should a review show?

| Goal | Operation | Result |
|---|---|---|
| Monitor X alone | [`Select`](../api/structureschema-1/#member-select) X before `Compare` | One change. Y is outside the question. |
| Count everything but show only X | Compare both, then [`ForDisplay`](../api/structurecomparison/#member-fordisplay) with Y hidden | Two changes, one hidden. |
| Print the same result in a different table | Pass a layout to [`RenderMarkdown`](../api/structuredisplaycomparison/#member-rendermarkdown) | Same counts and formatted values, different rows or columns. |

For a fixed one-off check, `before.X != after.X` may be enough. [Compare the manual loop](../adoption/#manual) when items can disappear, keys can move and several consumers need the same answer.

## Check the input and package boundaries {#limits}

Keep the **entire input immutable and acyclic**. Capture revisions before comparing. Getters can run on demand, and identical references can skip work. [Check the snapshot rules](../concepts/#snapshots) before using mutable data sources.

Core provides results and formatting. Your app controls authorization, storage and business rules. Hiding values still leaves the raw result available to the caller.

<!-- validation -->
Add [Validation](../validation/) to check a model against rules.
<!-- /validation -->

<!-- editing -->
Add [Editing](../editing/) for a draft with change tracking, undo and commit.
<!-- /editing -->

<!-- ui -->
Choose a [UI package](../ui/) only if you want its controls.
<!-- /ui -->

[Compare packages and dependencies](../overview/) · [Core API](../api/structureschema/)
