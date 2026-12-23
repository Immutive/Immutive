# StructuralView website

[日本語](README.ja.md) · [Build, versioning and recovery](operations.md) · [Browser research](research.ja.md) · [API maintenance](reference/README.md)

## What the reader should be able to do

Start with a list of points. The schema and its tree introduce scalar fields (`Id`, `X` and `Y`), a group (`Position`) and a repetition (`Items`) together. Keep using the same points for selection, reading and comparison.

The three entry points are **Tutorial** at `#demo`, **Guide** at [Choose packages](content/overview.md) and **API** for looking up a type or member. After the comparison, tutorial readers can continue with [Schema and data](content/concepts.md).

Build the diagram and chapters from the [distribution dependencies](../eng/package_set.py) and [reading order](package_guides.py). Route tasks to minimal dependencies and known packages to working code. Follow [Install and run](content/guide.md) with Core definitions, selection, reading, [comparison](content/comparison.md), display and output. Keep standalone validation, headless editing and each UI independently readable. Readers can then consult examples, performance, adoption and migration. Reserve the service scenario for `/examples/#service` and `/playground/`.

Group APIs by the decision readers make in [guidance.tsv](reference/guidance.tsv). Generate bidirectional links, `api/coverage/` and `api-coverage.json` for each version. Separate authored guidance, static references and executed lines. Review meaning separately. See [API generation](reference/README.md) when introducing a new signature or feature.

Extract UI snippets from the [Windows project](ui/Desktop/) and [Blazor host](../eng/BlazorModes/). On Windows use `dotnet run --project website/ui/Desktop -c Release -- --capture artifacts/screens` or the desktop-screens artifact from Verify. Run `python eng/verify_blazor.py --capture artifacts/screens` for the English and Japanese Blazor screens on the [browser test](../eng/verify_blazor.py) host. For visual changes, check the resulting controls, alt text and [images](assets/) together.

- **Start and evaluate.** Use the same schema on multiple views (V01), distinguish generated selectors from application code (V07), compare a small hand-written implementation and examine the limits of measured performance (V08).
- **Follow an item.** Find the X coordinate of A after reversing the list and request the absent point C (V03). Distinguish a comparison limited to one field from a view that hides a change (V04).
- **Correct a proposal.** Where Editing is included, test invalid input, undo, rejection and retry without changing production (V02). The app owns persistence, authorization, audit records, workflow and deployment.
- **Reuse a result.** Compare the translated labels and exported Markdown to the same changes (V05, V06). Treat hidden values as potentially accessible to the client.
- **Integrate.** Let an experienced reader go directly to a member through search. Cover alternative model shapes through small executable examples or focused repository tests.

## Pair each step with its result

The home page opens with the `basicBoth` comparison and its recorded C# output for the original inputs. Show the model and generator requirements next to it. A schema-only opening hides the outcome until a reader interacts. A separate introduction adds navigation to see the inputs. Keep the tutorial on the same page, with its own results for each selection. Give each step a short explanation and pair the C# on the left with its result on the right. Stack the two on narrow screens. Link from the relevant guide chapters to each step.

| Step | C# | What the reader sees |
|---|---|---|
| 1. Schema | `basicModel` | The generated tree of fields and kinds, before any values are supplied |
| 2. Inputs | `basicBefore` and either `basicAfter` or `basicKeep` | The actual before and after lists, including unchanged coordinates |
| 3. Compare | `basicBoth`, `basicA` or `basicB` | The changes in the selected scope and the count for the whole list |

Offer **Keep B unchanged** in Inputs and Compare. Show the scope controls only in Compare. Switching scope changes the comparison code and its result together. The plain C# loop counts changed X coordinates across the entire list. It cannot reproduce the restricted comparisons, so show it in [Evaluate the fit](content/adoption.md). In the Playground, readers can inspect the code, comparison scope and result view independently.

## Design choices

The split view showed both code and results on the first screen in desktop and mobile prototypes. Setup-first and result-first layouts each needed another interaction. The [decision record](README.ja.md) compares these early prototypes and evaluates Docusaurus, VitePress, Starlight, DocFX and the legacy generator.

Build one self-contained tree per product version. The Python generator combines Markdown, Jinja templates, a Roslyn API inventory, and the results of a real .NET build. A canonical source pair serves the current branch. The archive retains old static outputs. Keep the legacy site isolated for regression checks and rollback.

The site build runs the [C# sample](sample/Basic.cs) for all six combinations of three scopes and two choices for B. JavaScript immediately displays the matching recorded result. The home page loads no WebAssembly. This works because the choices are finite. Each new option adds cases to generate and check.

The Playground accepts custom settings and, when Editing is included, handles draft edits. It loads .NET WebAssembly on entry and runs the same [application code](sample/Review.cs) as the console project. JavaScript handles controls, navigation and rendering. Download the project to change the C# freely. The browser host uses resource keys. When using reflected labels, keep the public methods of the provider available during trimming and verify the actual published app.

## Adding a feature

Keep `basicModel`, `basicBefore` and `basicAfter` in the schema chapter, and `basicBoth` and `basicA` in the comparison chapter. [sample_build.py](sample_build.py) places the types first, then the inputs and comparison in an explicit `Main` in `website/quickstart/Program.cs`. The guide and the ZIP use this same tested file. Label excerpts and describe their inputs before showing them. The installation chapter offers the complete source and the commands to run it. Spell out the return type when teaching a result. Show input transformations once, in Inputs.

1. Identify the reader's question and a counterexample. Prefer extending a relevant walkthrough. Put executable C# in [sample](sample/), mark excerpts with `// <snippet name>` and `// </snippet>`, and assert the expected values in Program.cs.
2. Write paired English and Japanese [guides](content/) using the same heading IDs and `{{code:name}}` tokens. Use `{{install}}` and `{{diagram}}`, `{{packages}}`, `{{references}}` for version-specific setup. Guard optional sections with package markers such as `<!-- editing -->` and `<!-- /editing -->`. Keep generated API translations current.
3. After [setup](operations.md), run `python eng/dev.py check quick` and `python eng/dev.py check website`. Check all six home page results against C#, including the case where B stays unchanged and B alone is selected. Verify keyboard navigation, mobile layout and boundaries between packages. Test corrections and recovery when changing version handling.
4. Separate development behavior from the release decision in [#16](https://github.com/Immutive/StructuralView/issues/16). Editing and device acceptance are tracked in [#171](https://github.com/Immutive/StructuralView/issues/171) and [#191](https://github.com/Immutive/StructuralView/issues/191).

## Shared interface and standalone builds

The checkout contains the [shared design](https://github.com/Immutive/Immutive/tree/main/design) at the repository root. The product source ZIP includes it under `design/`. Run the same product commands in either layout. No portal build or external font request is needed.

Change navigation, color tokens, type, reading layouts and responsive rules in the shared sources. Keep this product’s mark, tagline, demo and API-specific rules in `website/`. Build the new version to apply changes. The build combines the shared and product assets before fingerprinting them. Archived versions keep their own CSS, scripts and fonts. Quality evidence stays intact when styling the site's copy of an Invariants report.

## Search, state and reader regressions

- Record each search task, package and expected destination in [search_queries.tsv](search_queries.tsv) before tuning. Use [search_index.py](search_index.py) to associate primary and related terms with existing sections and API names. Keep actions such as undo and discard distinct. [search_test.py](search_test.py) checks the lazy index request and matches the URL and fragment, allowing variable signature hashes. Require exact API queries to rank first and tasks to reach a relevant result in the first three. Check ranking and size in each language.
- [playground_test.py](playground_test.py) pauses startup, delays responses and injects failures. It runs the real C# code. Only show a labelled recording for matching inputs. Discard stale responses after changing options or navigating through history.
- [reader_test.py](reader_test.py) checks section anchors and evidence terms for each available package. Run `python website/reader_test.py --site artifacts/website` for the initial character and code line counts in the selected sections. Sections can overlap. These counts cannot measure comprehension or actual reading effort. Give independent reviewers only the questions from [#250](https://github.com/Immutive/StructuralView/issues/250), then check their actions and answers against the criteria.

## First-use evaluation

Use the [first-visit prompts and recording sheet](READERS.md) for [#168](https://github.com/Immutive/StructuralView/issues/168) and [#239 R5](https://github.com/Immutive/StructuralView/issues/239). Record real reader observations separately from AI walkthroughs and browser automation.
