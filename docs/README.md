# StructuralView guides

**Define once. View anywhere.**

[日本語](README.ja.md) · [Overview and installation](overview.md) · [Website](https://immutive.github.io/StructuralView/) · [Online guides](https://immutive.github.io/StructuralView/docs/)

Define the structure of an order as a tree. Decide how to match its lines once, then reuse that rule whether you show the changes in a tree, a table or a report. Choose rows and columns when you render a table. [Design and rationale](design.md)

**Published release v0.3.0** · [Install](overview.md#install-the-published-version) · [v0.3.0 guides](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/README.md) · [Upgrade from v0.2.0](compatibility.md) · [Upgrade from v0.1.0](upgrade-0.2.md)

The guides below cover **development version `0.4.0-alpha.1`**. The package includes the library and the C# 14 source generator.

- **New to StructuralView?** [Try the Playground](https://immutive.github.io/StructuralView/playground/) to see line 7's price drop from 100 to 50. [Run the console example](package-usage.md) to see how to track that line by ID after a reorder.
- **Want to experiment?** [Run an interactive example](use-cases.md) or [try a complete workflow](workflows.md) such as migrating saved settings or preparing a shipment.
- **Adding it to an application?** [Choose a task](#find-a-task) or [look up a public type](public-types.md).
- **Checking a behavior or a performance claim?** [Find the test for your use case](use-cases.md) or [review the verification steps, benchmarks and limitations](#evidence-and-limitations).

## Four choices to make first

1. **What inputs can I share?** Pass immutable, acyclic snapshots, including all children and collections. Create a new value for a revision. [Share unchanged branches](../tests/ChangeReuse/ImmutableInputs.cs)
2. **What do I want to select?** A schema is a logical tree of scalar fields, groups and repetitions. You can select a line's price before you have an order. [Selection diagram](order-view.svg) · [Design and rationale](design.md)
3. **How do I identify the same item?** Use a unique key for lines that can move. Use an index when the position carries meaning. [Matching keys](keys.md) · [Amounts in arrays](sequences.md)
4. **What result do I need?** Use `Read` for one input and `Compare` for a pair. A comparison already gives you the trees on both sides. [Select fields and retrieve values](selection.md) · [Render a custom tree](tree.md)

## Find a task

| Goal | Guides and code |
|---|---|
| Define a model | [Generated, manual and reflection-based schemas](views.md) · [Separate model and application projects](../skills/structuralview/SKILL.md) · [Generator diagnostics](../src/StructuralView.Generator/README.md) |
| Adapt an existing model | [Rules by type, shared definition or location](type-rules.md) · [Nested collections, rectangular arrays, tuples and recursion](generated-shapes.md) |
| Add calculations | [Typed extensions](extensions.md) · [Apply calculations to parts and labor](bulk-pricing.md) · [Reuse a unit price](../examples/ViewComposition/PricedLine.cs) |
| Filter lines | [Type-safe filters scoped to one collection](filters.md) · [Filter by display text](display.md) |
| Interpret a result | [Missing elements and null amounts](../examples/OrderReview/Adjustments.cs) · [Find prices that recovered from import errors](price-recovery.md) |
| Present one comparison in several ways | [Labels and number formats](display-defaults.md) · [Dictionary keys and values](collection-display.md) · [Table order and expansion](rendering.md) |
| Save a selection for the next session | [Restore after a restart](restart.md) · [Keep an ID when the parent changes](stable-ids.md) · [Store selections in database columns](selection-parts.md) |
| Look up an API | [Public type index](public-types.md) · [Use cases and executable checks](use-cases.md) |

## Run the repository examples

Install the .NET 10 and 11 SDKs and run the commands at the repository root, next to [global.json](../global.json). If you have only the nupkg, follow the [console app guide](package-usage.md).

| Project | What to look for |
|---|---|
| [OrderReview](../examples/OrderReview/Program.cs) | In the [model and inputs](../tests/OrderExample/Order.cs), line 7 doubles in quantity and halves in price. Shipping and unit price change, while the subtotal stays the same. Compare the [eight layouts](../examples/OrderReview/OrderLayouts.cs) with their [rendered output](../examples/OrderReview/tables.md). |
| [OrderTree](../examples/OrderTree/Program.cs) | Use reflection to define the schema and a path relative to the line to find its price. The generated schema gives the same [expected tree](../examples/OrderTree/order.txt). |
| [ViewComposition](../examples/ViewComposition/Program.cs) | Match the same lines by position and by ID. Add tax and count the price lookups. |

```sh
dotnet run --project examples/OrderReview -c Release -f net10.0 -- artifacts/example
dotnet run --project examples/OrderTree -c Release -f net10.0
dotnet run --project examples/ViewComposition -c Release -f net10.0
```

The first command overwrites files with the same names in `artifacts/example`. Each example also supports `net11.0`. Sample comments appear in Japanese and English. Each program specifies its own display language for the output.

## Troubleshooting

- **Missing generated members.** Check the model project's package reference, C# 14, the model namespace and [diagnostic IDs](../src/StructuralView.Generator/README.md).
- **Unexpectedly empty comparison.** Check whether you mutated the same object in place. Verify the selected fields and matching keys. [How reads and comparisons work](design.md)
- **A selection fails to restore.** Keep the original settings. Compare member IDs, hierarchy and matching policies. [Locate invalid selections](keys.md) · [Rebuild the configuration](../examples/OrderReview/SavedScreens.cs)
- **Translations from another project are missing under Native AOT.** Use a generated or manual definition and [check the resource assembly](verification.md#include-translations-from-another-project).

## Evidence and limitations

[Verification steps](verification.md) · [Check the package against source](distribution.md) · [Combinations](combination-tests.md) · [Ordering and display checks](quality.md) · [Further checks and limits](assurance.md) · [Benchmarks](../benchmarks/README.md)
