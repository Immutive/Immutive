# StructuralView website

[日本語](README.ja.md) · [Build, versioning and recovery](operations.md) · [Browser research](research.ja.md) · [API maintenance](reference/README.md)

## What the reader should be able to do

Start with a list of points. The schema and its tree introduce scalar fields (`Id`, `X` and `Y`), a group (`Position`) and a repetition (`Items`) together. Keep using the same points for selection, reading and comparison.

The main navigation has three destinations. **Tutorial** opens `#demo` on the home page. **Guide** starts with [Schema and data](content/concepts.md). **API** lets readers look up a type or member directly.

Order the guide by concept and feature. Start with schema and data, selection and reading, [comparison](content/comparison.md), then display and export. Include validation and editing when the package is available. Finish with [installation and local execution](content/guide.md), adoption and migration. Let the template provide the previous and next chapter links. Link to the advanced service review at `/examples/` and its interactive version at `/playground/` only where they illustrate a specific task.

- **Start and evaluate.** Use the same schema on multiple views (V01), distinguish generated selectors from application code (V07), compare a small hand-written implementation and examine the limits of measured performance (V08).
- **Follow an item.** Find the X coordinate of A after reversing the list and request the absent point C (V03). Distinguish a comparison limited to one field from a view that hides a change (V04).
- **Correct a proposal.** Where Editing is included, test invalid input, undo, rejection and retry without changing production (V02). The app owns persistence, authorization, audit records, workflow and deployment.
- **Reuse a result.** Compare the translated labels and exported Markdown to the same changes (V05, V06). Treat hidden values as potentially accessible to the client.
- **Integrate.** Let an experienced reader go directly to a member through search. Cover alternative model shapes through small executable examples or focused repository tests.

## Pair each step with its result

The home page is the tutorial. Give each step a short explanation and pair the C# on the left with its result on the right. Stack the two on narrow screens. Link from the relevant guide chapters to each step.

| Step | C# | What the reader sees |
|---|---|---|
| 1. Schema | `basicModel` | The generated tree of fields and kinds, before any values are supplied |
| 2. Inputs | `basicBefore` and either `basicAfter` or `basicKeep` | The actual before and after lists, including unchanged coordinates |
| 3. Compare | `basicBoth`, `basicA` or `basicB` | The changes in the selected scope and the count for the whole list |

Offer **Keep B unchanged** in Inputs and Compare. Show the scope controls only in Compare. Switching scope changes the comparison code and its result together. The plain C# loop counts changed X coordinates across the entire list. It cannot reproduce the restricted comparisons, so show it in [Evaluate the fit](content/adoption.md). In the Playground, readers can inspect the code, comparison scope and result view independently.

## Design choices

The split view showed both code and results on the first screen in desktop and mobile prototypes. Setup-first and result-first layouts each needed another interaction. The [decision record](README.ja.md) compares these early prototypes and evaluates Docusaurus, VitePress, Starlight, DocFX and the legacy generator.

Build one self-contained tree per product version. The Python generator combines Markdown, Jinja templates, a Roslyn API inventory, and the results of a real .NET build. A canonical source pair serves the current branch. The archive retains old static outputs. Keep the legacy site and its regression tests isolated until the separate cutover decision.

The site build runs the [C# sample](sample/Basic.cs) for all six combinations of three scopes and two choices for B. JavaScript immediately displays the matching recorded result. The home page loads no WebAssembly. This works because the choices are finite. Each new option adds cases to generate and check.

The Playground accepts custom settings and, when Editing is included, handles draft edits. It loads .NET WebAssembly on entry and runs the same [application code](sample/Review.cs) as the console project. JavaScript handles controls, navigation and rendering. Download the project to change the C# freely. The browser host retains the IL2075 warning for an unused reflected display-name provider. Recheck trimming if moving away from resources.

## Adding a feature

Keep `basicModel`, `basicBefore` and `basicAfter` in the schema chapter, and `basicBoth` and `basicA` in the comparison chapter. [sample_build.py](sample_build.py) assembles the first four into the Core-only `website/quickstart/Program.cs` and runs it. The installation chapter offers the complete source and the commands to run it. Spell out the return type when teaching a result. Show input transformations once, in Inputs.

1. Identify the reader's question and a counterexample. Prefer extending a relevant walkthrough. Put executable C# in [sample](sample/), mark excerpts with `// <snippet name>` and `// </snippet>`, and assert the expected values in Program.cs.
2. Write paired English and Japanese [guides](content/) using the same heading IDs and `{{code:name}}` tokens. Use `{{install}}` and `{{packages}}` for version-specific setup. Guard optional sections with package markers such as `<!-- editing -->` and `<!-- /editing -->`. Keep generated API translations current.
3. After [setup](operations.md), run `python eng/dev.py check quick` and `python eng/dev.py check website`. Check all six home page results against C#, including the case where B stays unchanged and B alone is selected. Verify keyboard navigation, mobile layout and boundaries between packages. Test corrections and recovery when changing version handling.
4. Separate development behavior from the release decision in [#16](https://github.com/Immutive/StructuralView/issues/16). Editing and device acceptance are tracked in [#171](https://github.com/Immutive/StructuralView/issues/171) and [#191](https://github.com/Immutive/StructuralView/issues/191).

## First-use evaluation

For [#168](https://github.com/Immutive/StructuralView/issues/168), note the version, locale, viewport, starting URL, first route and time. After 30 seconds ask what the library does and what code the developer would write. Check whether the reader can explain why a selection has zero changes when the full list has one. In the Playground, observe how they find hidden changes, distinguish a saved proposal from live configuration and diagnose a failed save. Ask which packages their app needs. Record unaided answers separately from those after hints. Keep first-time reader observations separate from AI review and automated checks.
