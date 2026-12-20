# StructuralView website

[日本語](README.ja.md) · [Build, versioning and recovery](operations.md) · [Browser research](research.ja.md) · [API maintenance](reference/README.md)

## What the reader should be able to do

Start with an attribute-defined schema and the work it supports. Use a list of points to introduce scalar fields (Id, X and Y), a group (Position) and a repetition (Items) together in the initial schema and tree. Reserve the payment service, its two routes and the timeout change for the worked application. The guide shares its first three snippets (`basicModel`, `basicInputs`, `basicBoth`) with the Core-only `website/quickstart/Program.cs` built and executed by [sample_build.py](sample_build.py). Spell out the return type when teaching a result. Keep the selection code beside the result and let readers choose the code, comparison scope and result view independently. Show each input transformation once, in Inputs.

- **Start and evaluate.** Use the same schema on multiple views (V01), distinguish generated selectors from application code (V07), compare a small hand-written implementation and examine the limits of measured performance (V08).
- **Follow a route.** Match by ID across a reorder (V03). Keep a comparison limited to one field distinct from one that hides a change (V04). Check the entire service before reasoning about approval.
- **Correct a proposal.** Where Editing is included, test invalid input, undo, rejection and retry without changing production (V02). The app owns persistence, authorization, audit records, workflow and deployment.
- **Reuse a result.** Compare the translated labels and exported Markdown to the same changes (V05, V06). Treat hidden values as potentially accessible to the client.
- **Integrate.** Organize Examples by task. Let an experienced reader go directly to a member through search. Cover alternative model shapes through small executable examples or focused repository tests.

## Design choices

The split view showed both code and results on the first screen in desktop and mobile prototypes. Setup-first and result-first layouts each needed another interaction. The [decision record](README.ja.md) compares these flows and evaluates Docusaurus, VitePress, Starlight, DocFX and the legacy generator.

Build one self-contained tree per product version. The Python generator combines Markdown, Jinja templates, a Roslyn API inventory, and the results of a real .NET build. A canonical source pair serves the current branch. The archive retains old static outputs. Keep the legacy site and its regression tests isolated until the separate cutover decision.

The home page starts with a recorded C# result and loads .NET WebAssembly on interaction. The Playground loads it on entry. The two hosts share the same application code. JavaScript owns interaction, navigation and rendering. Precompiled expressions keep the compiler and arbitrary code execution out of the browser. For free editing, download the project. The host retains the IL2075 warning for an unused reflected display-name provider. Recheck trimming if moving away from resources.

## Adding a feature

1. Identify the reader's question and a counterexample. Prefer extending a relevant walkthrough. Put executable C# in [sample](sample/), mark excerpts with `// <snippet name>` and `// </snippet>`, and assert the expected values in Program.cs.
2. Write paired English and Japanese [guides](content/) using the same heading IDs and `{{code:name}}` tokens. Use `{{install}}` and `{{packages}}` for version-specific setup. Guard optional sections with package markers such as `<!-- editing -->` and `<!-- /editing -->`. Keep generated API translations current.
3. After [setup](operations.md), run `python eng/dev.py check quick` and `python eng/dev.py check website`. Check the rendered page, keyboard navigation, mobile layout and boundaries between packages. Test corrections and recovery when changing version handling.
4. Separate development behavior from the release decision in [#16](https://github.com/Immutive/StructuralView/issues/16). Editing and device acceptance are tracked in [#171](https://github.com/Immutive/StructuralView/issues/171) and [#191](https://github.com/Immutive/StructuralView/issues/191).

## First-use evaluation

For [#168](https://github.com/Immutive/StructuralView/issues/168), note the version, locale, viewport, starting URL, first route and time. After 30 seconds ask what the library does and what code the developer would write. Observe how the reader finds hidden changes, distinguishes a saved proposal from live configuration, diagnoses a failed save and selects the packages for their app. Record unaided answers separately from those after hints. Keep first-time reader observations separate from AI review and automated checks.
