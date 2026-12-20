# Invariants · Check values before creating a model

A delivery window can start and end at the same time. **The end must never precede the start.** Use `Immutive.Invariants` in the model project to enforce this rule at construction. The package works on .NET 10 without a StructuralView schema.

## Define the model and the rule {#model}

{{code:invariantModel}}

Declare the model in one place. The generator adds a private constructor and two public factories. Keep the state in get-only auto-properties. A public constructor, `set` or `init` would allow callers to bypass the rule.

The static method receives values in the order specified by [`Invariant`](../api/invariants-invariantattribute/). Keep it free of side effects. Both properties are reported together if the check fails.

## Choose a factory {#create}

{{code:invariantCreate}}

Use [`Create`](../api/generator/#Create) when a violation is exceptional. It throws [`InvariantException`](../api/invariants-invariantexception/) on failure. For user input, [`TryCreate`](../api/generator/#TryCreate) gives you the result and the [violations](../api/invariants-violation/) in one call.

- **10, 20** creates a window. **20, 20** also succeeds. On success `TryCreate` supplies a non-null model and an empty list.
- **30, 20** returns `false`. The model is `null`. The list contains one violation with code `Order` and members `Start` and `End`. Show that message next to both controls.

## Run the example {#run}

Unzip the [sample]({{base}}sample.zip) and run it from the extracted folder.

```sh
dotnet run --project website/invariants
```

<!-- next -->
This example uses the development source. See `website/invariants/Factories.csproj` for the library and analyzer references. The released Core package alone does not supply these factories.
<!-- /next -->
<!-- stable -->
Add [`Immutive.Invariants`](../guide/#packages) to the project declaring the model. The package includes its generator and analyzer.
<!-- /stable -->

The [build diagnostics](../api/generator/#INV001) flag unsupported model shapes, invalid rules and direct calls to the private constructor from model code. Reflection, unsafe code and suppressed diagnostics are outside this safeguard.

<!-- validation -->
Use [Validation](../validation/) to locate issues in a model that already exists. Its `schema.Validate(model)` operates on the complete schema. The factory generator adds no public `Validate` method.
<!-- /validation -->
