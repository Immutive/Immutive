# StructuralView guides

**Define once. View anywhere.**

[日本語](README.ja.md) · [Website](https://immutive.github.io/StructuralView/) · [Online guides](https://immutive.github.io/StructuralView/docs/)

- [Quick start · v0.4.0](quick-start.md)
- [Try an order](https://immutive.github.io/StructuralView/playground/)
- [Look up an API](public-types.md)

These guides and the Playground cover **v0.4.0**. [Install the package](overview.md#install-the-published-version) · [Upgrade from v0.3.0](compatibility.md#upgrade-from-v030) · [Previous guides](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/README.md)

## How far do I need to go?

1. **First result.** [Read a quote with three short C# examples](first-schema.md) or [compare two prices](quick-start.md).
2. **Tutorial.** [Pick fields in a tree](concepts.md) and [follow an ID](keys.md).
3. **In practice.** [Review a report](display.md), [calculate prices](bulk-pricing.md) or [trace a change](workflows.md).
4. **Advanced.** [Save a selection](restart.md), [extend a schema](extensions.md) or [upgrade](compatibility.md).
5. **Reference.** [API](public-types.md) · [Performance](../benchmarks/README.md) · [Verification](verification.md)

## Find a task

| I want to… | Start here |
|---|---|
| Evaluate StructuralView | [Explore a schema](concepts.md) · [Fit, costs and rollout](adoption.md) |
| Compare two orders | [Order tutorial](package-usage.md) · [Code and results](overview.md) |
| Follow a line that moves | [Key or position?](keys.md) · [Arrays](sequences.md) |
| Choose which changes to show | [Select fields](selection.md) · [Filter a list](filters.md) · [Hide a field](display.md) |
| Define a model | [Choose a schema](views.md) · [Nested data](generated-shapes.md) · [Type rules](type-rules.md) |
| Add a calculation | [One branch](extensions.md) · [Shared definitions](bulk-pricing.md) · [Reuse a price](../examples/ViewComposition/PricedLine.cs) |
| Build a report | [Layouts and formats](rendering.md) · [Translations](display-defaults.md) · [Key labels](collection-display.md) |
| Restore saved settings | [After restart](restart.md) · [Database columns](selection-parts.md) · [Stable IDs](stable-ids.md) |
| Find working code | [Interactive examples](use-cases.md) · [Complete workflows](workflows.md) |

## Four choices to make first

1. [Capture an immutable, acyclic input](../tests/ChangeReuse/ImmutableInputs.cs). Share unchanged branches.
2. [Define the tree](design.md). Choose rows and columns when rendering a table.
3. [Select a field](order-view.svg). Use an ID to follow a line or an index to follow a position.
4. Use `Read` for [one tree](tree.md) or `Compare` for [two snapshots](selection.md).

## Troubleshooting

- **No generated fields?** Check the [model project](../skills/structuralview/SKILL.md), C# 14 and [generator diagnostics](../src/StructuralView.Generator/README.md).
- **A change is missing?** Check for [mutated input](design.md), a [missing value](../examples/OrderReview/Adjustments.cs) or a [price error](price-recovery.md).
- **A saved selection fails?** Keep the original and [check the failed request](../examples/OrderReview/SavedScreens.cs).
- **Upgrading?** [From v0.2.0 or v0.3.0](compatibility.md) · [From v0.1.0](upgrade-0.2.md)

## Run the repository examples

<details>
<summary>Source files and commands for .NET 10 and 11</summary>

Run from the directory containing [global.json](../global.json) with both SDKs installed. The first command overwrites matching files in `artifacts/example`. You can also target `net11.0`.

- [OrderReview](../examples/OrderReview/Program.cs) · [Inputs](../tests/OrderExample/Order.cs) · [Layouts](../examples/OrderReview/OrderLayouts.cs) · [Tables](../examples/OrderReview/tables.md)
- [OrderTree](../examples/OrderTree/Program.cs) · [Expected tree](../examples/OrderTree/order.txt)
- [ViewComposition](../examples/ViewComposition/Program.cs)

```sh
dotnet run --project examples/OrderReview -c Release -f net10.0 -- artifacts/example
dotnet run --project examples/OrderTree -c Release -f net10.0
dotnet run --project examples/ViewComposition -c Release -f net10.0
```

</details>

## Evidence and limitations

[Checks and Native AOT](verification.md) · [Package](distribution.md) · [Combinations](combination-tests.md) · [Display order](quality.md) · [Limits](assurance.md) · [Benchmarks](../benchmarks/README.md)
