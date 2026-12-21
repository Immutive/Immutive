# Invariants · Check values before creating a model

A delivery window can start and end at the same time. **The end must never precede the start.** Use `Immutive.Invariants` in the model project to enforce this rule at construction. The package works on .NET 10 without a StructuralView schema.

## Define the model and the rule {#model}

{{code:invariantModel}}

Declare a top-level, non-generic `sealed partial class` or a non-positional `sealed partial record` in one place. The generator adds a private constructor and two public factories.

- Apply `partial` to the type only. Use public get-only auto-properties without initializers. [INV001](../api/generator/#INV001) rejects custom getters and partial properties because they could return a different value from the one the factory checked.
- Use `bool`, `char`, signed and unsigned 8-, 16-, 32- and 64-bit integers, `float`, `double`, `decimal`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset`, `TimeSpan`, `Guid`, enums or their nullable forms. For text, choose `string` or `string?`. Custom structs, nested models and collections are unsupported.
- For DataAnnotations, use inclusive `Range(int, int)` on an `int` or `int?` property. A null `int?` passes the range check. Use a static rule to require a value. [INV002](../api/generator/#INV002) rejects other validation attributes.

The static method receives values in the order specified by [`Invariant`](../api/invariants-invariantattribute/). Keep it free of side effects and safe to call even when an input falls outside its range. Both properties are reported together if the check fails.

## Choose a factory {#create}

{{code:invariantCreate}}

Use [`Create`](../api/generator/#Create) when a violation is exceptional. It throws [`InvariantException`](../api/invariants-invariantexception/) on failure. For user input, [`TryCreate`](../api/generator/#TryCreate) gives you the result and the [violations](../api/invariants-violation/) in one call.

- **10, 20** creates a window. **20, 20** also succeeds. On success `TryCreate` supplies a non-null model and an empty list.
- **30, 20** returns `false`. The model is `null`. The list contains one violation with code `Order` and members `Start` and `End`. Show that message next to both controls.

To change just the start time, pass the existing end time back to the factory with `DeliveryWindow.TryCreate(30, window.End, out var updated, out var errors)`. If the new start is later than the end, `updated` is null and the original `window` stays unchanged.

A null value for a `string` produces a `RequiredAttribute` violation. Only the invariants that need that value are deferred. For `string?`, the rule receives null.

## Require a shipping date only for express delivery {#dispatch}

Standard delivery lets you pick a date later. Use `DateOnly?` for both the property and the rule parameter so the rule receives null when the date is missing.

{{code:dispatchModel}}

{{code:dispatchCreate}}

The first two calls succeed. For express delivery without a date, `accepted` is false and the `CanShip` violation identifies both the method and the date. The factory stores dates and times as supplied, preserving `DateTime.Kind` and `DateTimeOffset.Offset`.

Rules receive unnamed enum values and flag combinations unchanged. This example rejects unknown services with `_ => false`.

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
