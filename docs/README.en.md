# StructuralView guides

[日本語](README.md) · [Project home](../README.en.md)

Start with [one complete console program](package-usage.en.md). Track line 7 after a reorder and detect its price change from 100 to 50. The package includes the library and the C# 14 source generator.

**These guides cover v0.3 development.** [Install the published v0.2.0 release](../README.en.md#install-the-published-version) · [Upgrade from v0.2.0](compatibility.en.md) · [Upgrade from v0.1.0](upgrade-0.2.en.md)

## Four choices to make first

1. **What inputs can I share?** Pass immutable, acyclic snapshots, including all children and collections. Create a new value for a revision. [Share unchanged branches](../tests/ChangeReuse/ImmutableInputs.cs)
2. **What do I want to select?** A schema is a logical tree of scalar fields, groups and repetitions. You can select a line's price before you have an order. [Selection diagram](order-view.en.svg) · [Design and rationale](design.en.md)
3. **How do I identify the same item?** Use a unique key for lines that can move. Use an index when the position carries meaning. [Matching keys](keys.en.md) · [Amounts in arrays](sequences.en.md)
4. **What result do I need?** Use `Read` for one input and `Compare` for a pair. A comparison already gives you the trees on both sides. [Select fields and retrieve values](selection.en.md) · [Render a custom tree](tree.en.md)

## Find a task

| Goal | Guides and code |
|---|---|
| Define a model | [Generated, manual and reflection-based schemas](views.en.md) · [Separate model and application projects](../skills/structuralview/SKILL.en.md) · [Generator diagnostics](../src/StructuralView.Generator/README.en.md) |
| Adapt an existing model | [Rules by type, shared definition or location](type-rules.en.md) · [Nested collections, rectangular arrays, tuples and recursion](generated-shapes.en.md) |
| Add calculations | [Typed extensions](extensions.en.md) · [Apply calculations to parts and labor](bulk-pricing.en.md) · [Reuse a unit price](../examples/ViewComposition/PricedLine.cs) |
| Filter lines | [Type-safe filters scoped to one collection](filters.en.md) · [Filter by display text](display.en.md) |
| Interpret a result | [Missing elements and null amounts](../examples/OrderReview/Adjustments.cs) · [Find prices that recovered from import errors](price-recovery.en.md) |
| Present one comparison in several ways | [Labels and number formats](display-defaults.en.md) · [Dictionary keys and values](collection-display.en.md) · [Table order and expansion](rendering.en.md) |
| Save a selection for the next session | [Restore after a restart](restart.en.md) · [Keep an ID when the parent changes](stable-ids.en.md) · [Store selections in database columns](selection-parts.en.md) |
| Look up an API | [Public type index](public-types.en.md) · [Use cases and executable checks](use-cases.en.md) |

## Run the repository examples

Install the .NET 10 and 11 SDKs and run the commands at the repository root, next to [global.json](../global.json). If you have only the nupkg, follow the [console app guide](package-usage.en.md).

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

- **Missing generated members.** Check the model project's package reference, C# 14, the model namespace and [diagnostic IDs](../src/StructuralView.Generator/README.en.md).
- **Unexpectedly empty comparison.** Check whether you mutated the same object in place. Verify the selected fields and matching keys. [How reads and comparisons work](design.en.md)
- **A selection fails to restore.** Keep the original settings. Compare member IDs, hierarchy and matching policies. [Locate invalid selections](keys.en.md) · [Rebuild the configuration](../examples/OrderReview/SavedScreens.cs)
- **Translations from another project are missing under Native AOT.** Use a generated or manual definition and [check the resource assembly](verification.en.md#include-translations-from-another-project).

## Evidence and limitations

[Verification steps](verification.en.md) · [Check the package against source](distribution.en.md) · [Combinations](combination-tests.en.md) · [Ordering and display checks](quality.en.md) · [Further checks and limits](assurance.en.md) · [Benchmarks](../benchmarks/README.en.md)
