# Which package do I need?

StructuralView lets you **define the shape and identity of fields once** for immutable .NET models. After rows move, you can still find a value by ID, compare it and show it in a table in another language.

## Start from a task {#choose}

- **Read, compare or export** → [Core](../core/). Generate a schema, compute fields, make typed selections, inspect changes and produce trees, tables and multilingual reports.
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

When you reference a package directly, NuGet restores its dependencies and follows their dependencies in turn. These indirect references are **transitive**. The diagram shows the StructuralView packages. The list below also includes external dependencies.

{{packages}}

<!-- editing -->
Editing depends directly on **both** Core and Validation. Adding Editing brings in all three.
<!-- /editing -->
<!-- blazor -->
For Blazor, Editing is a direct dependency. Validation and Core are transitive. The desktop packages are independent of Blazor.
<!-- /blazor -->

## Where to add references {#projects}

1. **Model**. Reference the package that supplies the attributes on your types. Core suffices for schema generation. Its NuGet package includes the C# source generator that produces `StructureSchema` and `StructureFields` at build time. You can also use [explicit definitions or reflection](../concepts/#sources).
<!-- validation -->
2. **Application**. Reference Validation where you check data. A model project that declares a `[StructureRule]` also needs Validation.
<!-- /validation -->
<!-- editing -->
3. **Editing**. Make Editing available to the model that declares `[GenerateStructureEdits]` and the code that calls `BeginEdit`. The application determines the session lifetime and when to save.
<!-- /editing -->
<!-- ui -->
4. **Presentation**. Add the UI package in the project that builds the screen. Adding a web interface keeps the model independent of the web framework.
<!-- /ui -->

In a single project, start with the smallest reference that includes your features. Keep product versions aligned and rebuild both model and consumer.

<!-- next -->
**Trying development code?** This graph corresponds to the displayed commit. See [Install and run](../guide/#packages) for published Core support, development project references and generator setup.
<!-- /next -->
<!-- stable -->
Use the commands in [Install and run](../guide/#packages) to add packages at this version.
<!-- /stable -->

[Compare with hand-written code](../adoption/#manual) · [Performance and memory](../performance/) · [Examples by task](../examples/)
