# Which package do I need?

StructuralView lets you **define the shape and identity of fields once** for immutable .NET models. After rows move, you can still find a value by ID, compare it and show it in a table in another language.

## Start from a task {#choose}

- **Read, compare or export** → [Core](../core/). Generate a schema, compute fields, make typed selections, inspect changes and produce trees, tables and multilingual reports.
<!-- invariants -->
- **Prevent invalid instances** → [Invariants](../invariants/). Generate checked factories and [translate failures](../invariants/#messages) in the model project without defining a schema.
<!-- /invariants -->
<!-- validation -->
- **Check imported data** → [Validation](../validation/). Apply rules to individual fields or across fields and locate the affected values. No editing session is required.
<!-- /validation -->
<!-- editing -->
- **Correct data while keeping the original** → [Editing](../editing/). Retain even unparsed input in a draft, validate, undo and confirm a save. You can use your own UI or a command line.
<!-- /editing -->
<!-- ui -->
- **Build an editor** → [Compare UI options and screens](../ui/). Pick one package for your framework.
<!-- /ui -->

## Package dependencies {#dependencies}

Each arrow points from a package to a **direct dependency**. Select a name to see code and results.

{{diagram}}

When you reference a package directly, NuGet restores its dependencies and follows their dependencies in turn. These indirect references are **transitive**. The diagram shows the packages in this build. The list below also includes external dependencies.

{{packages}}

<!-- editing -->
Editing depends directly on **both** Core and Validation. Validation in turn brings in Invariants. One reference to Editing is enough.
<!-- /editing -->
<!-- blazor -->
For Blazor, Editing is a direct dependency. Validation, Core and Invariants are transitive. The desktop packages are independent of Blazor.
<!-- /blazor -->

## Where to add references {#projects}

**Run the generator in the project that declares the model.** Rebuild that project and its consumers with the same product version.

| Project | Required reference |
|---|---|
| Model library | Core for the schema. Its NuGet package includes the generator for `StructureSchema` and `StructureFields` |
<!-- invariants -->
| Checked construction | Invariants where you declare `[GenerateInvariantFactory]`. Core is optional |
<!-- /invariants -->
<!-- validation -->
| Cross-field rules | Validation where the model declares `[StructureRule]` and where you check data |
<!-- /validation -->
<!-- editing -->
| Drafts | Editing where you declare `[GenerateStructureEdits]` and where you call `BeginEdit` |
<!-- /editing -->
<!-- ui -->
| Screens | The chosen UI package in the presentation project only |
<!-- /ui -->

<!-- blazor -->
For example, add Editing to a model library with rules and drafts, and Blazor to the web project. The library stays independent of the web framework.
<!-- /blazor -->

In one project, choose the smallest reference that covers your use case. If you cannot use the generator, consider [explicit definitions or reflection](../concepts/#sources).

<!-- next -->
**Trying development code?** This graph corresponds to the displayed commit. See [Install and run](../guide/#packages) for published Core support, development project references and generator setup.
<!-- /next -->
<!-- stable -->
Use the commands in [Install and run](../guide/#packages) to add packages at this version.
<!-- /stable -->

[Compare with hand-written code](../adoption/#manual) · [Performance and memory](../performance/) · [Examples by task](../examples/)
