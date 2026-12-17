# Run a complete workflow

[日本語](workflows.ja.md) · [All guides](README.md)

Start in the browser with [line selection](https://immutive.github.io/StructuralView/playground/?case=17) or [report formats](https://immutive.github.io/StructuralView/playground/?case=35). The [interactive examples](use-cases.md) each isolate one decision. Use the console examples below to combine operations, load resources, inspect existing types with reflection and write to streams.

Open [subscription pricing](https://immutive.github.io/StructuralView/playground/?workflow=pricing) or choose **Try** in the table on the site. The Playground shows the C# source and the result recorded for each input from 1 to 99 during the site build. This lets you explore reflection, resources and ZIP output without installing the SDK. To run or modify the program, use the command below. A copied command includes the page culture (`en-US` or `ja-JP`).

## Run the example

From the repository root on the development branch, run the following command with the SDK in [global.json](../global.json) and .NET 10 installed. You can also use `-f net11.0`. The examples use the checked-out code, including features added after v0.3.0.

```sh
dotnet run --project examples/Workflows -c Release -f net10.0 -- pricing 7
```

```text
subscriptions · 40.00 EUR + 7 × 5 EUR = 75 EUR + 8 / 7 EUR tax
```

The fixed service costs 40 EUR and each extra unit costs 5 EUR. The two taxes are 20% of the corresponding line. Change 7 to 8. The total before tax becomes 80 EUR. Only the second tax changes.

## Choose a task

Replace `pricing` with a name in the table. Each [program](../examples/Workflows/Program.cs) accepts an integer from 1 to 99. Open its file for the models, declarations, sample data and checks.

| Name and source | What to try | What to look for |
|---|---|---|
| [explore](../examples/Workflows/Explore.cs) | Request 7 kg from the warehouse. | Check the unrounded quantity, incoming stock and the 0.3 kg needed from the reserve. |
| [import](../examples/Workflows/Import.cs) | Set the US price to 75. | Follow the same product by code, regional offers by code and region, and promotions by slot. |
| [rules](../examples/Workflows/Rules.cs) | Pick player number 7. | A name correction affects the roster. Only a change of player counts as a substitution. |
| [pricing](../examples/Workflows/Pricing.cs) | Vary the number of extras. | The base service and the list of extras share a definition but use distinct tax fields. |
| [inventory](../examples/Workflows/Inventory.cs) | Place 99 units in rack A. | Only one of the five arriving units fits. Check a recount, parts, seals and delivery flags too. |
| [audit](../examples/Workflows/Audit.cs) | Move from coordinates to bin codes. | The audit checks the approved mapping, quantities, box position and equality rule for labels. |
| [catalog](../examples/Workflows/Catalog.cs) | Change the price of a replacement product. | Resolve the old position against the old snapshot. Check the replacement code before saving again. |
| [metadata](../examples/Workflows/Metadata.cs) | Review a public price card. | Inspect inherited attributes, select the three approved fields and compare generated and reflection-based results. |
| [preview](../examples/Workflows/Preview.cs) | Set the available seats to 7. | Check which headings and sections are visible on screen and in print. |
| [localization](../examples/Workflows/Localization.cs) | Recount stock for the north bin. | Compare the Japanese floor report and the English audit report. Only the audit shows cost and error details. |
| [translation](../examples/Workflows/Translation.cs) | Set shipping to 7. | Check the [French resources](../tests/DisplayContracts/EstimateLabels.fr.resx) for missing labels before fallback. Preview the corrections. |
| [restock](../examples/Workflows/Restock.cs) | Try 5 then 6 units of tea. | Check when a full case can ship and include the six coffees in the daily total. |
| [changes](../examples/Workflows/Changes.cs) | Change the number of cases at West. | Compare the driver’s change list with the office notes. East always receives four cases. |
| [export](../examples/Workflows/Export.cs) | Pack seven units of tea. | Follow the import position and visible packing position. Reopen an in-memory ZIP to check all four formats. |

## Decisions that affect the result

- **Choose what a key identifies.** A set of delivery combinations and a flag for each service can use the same enum. `Set` selects a combination as one value. `Flags` selects individual bits. [Try shipping options](https://immutive.github.io/StructuralView/playground/?case=46)
- **Build the path before choosing a grid.** In the warehouse example, `bins.In(local.GroupOf(dock))` uses the grid declared on the rack. Calling `In` a second time on an already selected grid throws. [Nested shapes](generated-shapes.md)
- **Check the lambda parameter.** In `pricing`, `Extend` on a group receives the root plan, so it reads `plan.Base`. An extension on the repeat receives one service. [Typed extensions](extensions.md)
- **Keep display and storage separate.** Apply decimal places to prices individually to avoid formatting ticket numbers as amounts. A hidden value used for another label can still appear there. Review the final output. [Report formats](rendering.md) · [Save a selection](restart.md)

## Check the examples

```sh
dotnet run --project examples/Workflows -c Release -f net10.0 -- --check
```

The command tries every input, checks the results and repeats the initial value. The site build also runs the examples on .NET 11. [Inspect references by public member](../eng/ApiUsage/README.md) to distinguish direct calls in examples from tests, attributes and generated code. Static references alone cannot tell you which branches ran or whether the API was easy to use.
