# Use cases and regression tests

[日本語](use-cases.ja.md) · [All guides](README.md)

You can also browse by [public type](public-types.md). To reproduce the diagrams, set the price to 50 in case 48 for [matching lines](keys.md) and case 49 for [hiding a change](display.md).

## Run an example

On the site, click any number in the table to run its C# in the Playground. In [example 17](https://immutive.github.io/StructuralView/playground/?case=17), set the price to 25. Line 7 changes to 25 and the two missing lines stay missing. Read the [source](../site/Scenarios/Case17.cs) or run the same code at the repository root.

```sh
dotnet run --project site/RunExamples -c Release -f net10.0 -- 17 25
```

The first argument selects an example. The second sets the input between 1 and 99. Each example isolates one decision. The last column links to the broader regression checks, including reflection, diagnostics and package installation where applicable. [Try several operations together](workflows.md)

If you are new to StructuralView, start with the [package-only order example](package-usage.md). Use the table below to find models and executable checks for a specific behavior.

For example, [`CheckRequestedRows`](../tests/SelectionContracts/Program.cs) in case 17 requests unit prices for line IDs 10, 7 and 9 in that order. Of these three lines, the original order contains only line 7, so the results are missing, 100 and missing. Run this command from the repository root to execute the entire project, including case 17.

```sh
dotnet run --project tests/SelectionContracts -c Release -f net10.0
```

For .NET 11, specify `-f net11.0`. For the other C# examples, substitute the project containing the linked file. The Python script in case 39 follows the [separate model and application project instructions](../skills/structuralview/SKILL.md) using the package. See the [full verification steps](verification.md).

## Troubleshooting

- **Several missing prices have the same path.** In case 17, the paths for lines 10 and 9 both end at `Lines`. See how [`CheckOrigins`](../tests/SelectionContracts/SelectionScreen.cs) uses `SelectionIndex` to identify the request behind a result. It also works when one request such as `All()` yields multiple values.
- **A saved selection fails to load.** In case 25, [`FindProblems`](../tests/SelectionContracts/SelectionScreen.cs) cross-references restoration errors with [changes in the definition](restart.md) before reading any input. It reports problems with the first, third and fourth settings out of four, in the original order.

## Use cases

| No. | Task | What the example checks | Source |
|---|---|---|---|
| 01 | Generate a schema from a model | Compare generated and reflection-based schemas for rectangular arrays, flags and mutually recursive types. | [Program](../tests/StructuralView.GeneratorTests/Program.cs) |
| 02 | Use an existing model | Declare which members to include and how to treat elements without changing the model type. | [TypeRules](../tests/TypedPricing/TypeRules.cs) |
| 03 | Save only when something changed | `HasChanges` agrees with the presence of changes. | [CheckCaching](../tests/SelectionContracts/Program.cs) |
| 04 | Aggregate values and changes | Both `VisitValues` and `VisitChanges` support early termination. | [ArrayVisits](../tests/SelectionContracts/ArrayVisits.cs) |
| 05 | Audit differences | Compare two trees from `Read` on the same schema, reusing values and failures. Reject trees read with a different schema and trees taken from either side of a comparison. | [TreeReuse](../tests/ChangeReuse/TreeReuse.cs) |
| 06 | Choose the scope of comparison on the model | Use attributes to treat a member as a scalar or explore its structure. | [Program](../tests/StructuralView.GeneratorTests/Program.cs) |
| 07 | Tailor a comparison | Overriding a type default for one field leaves other fields unaffected. | [TypeRules](../tests/TypedPricing/TypeRules.cs) |
| 08 | List values from one input | Use `Values` on the result of `Read` to retrieve the selected values. | [CheckOrders](../tests/SelectionContracts/Program.cs) |
| 09 | Inspect children and order | Distinguish original positions from the order before and after sorting. | [TreeNavigation](../tests/ChangeReuse/TreeNavigation.cs) |
| 10 | Find a subtree by its location | Construct a relative path and use it to look up a subtree. | [TreeNavigation](../tests/ChangeReuse/TreeNavigation.cs) |
| 11 | Trace a translated label | Recover the comparison key and original location after changing the displayed identifier. | [CollectionDisplay](../tests/DisplayContracts/CollectionDisplay.cs) |
| 12 | Move a field to a different parent | Retrieve a field by its stable ID and reject duplicates. | [StableIds](../tests/SelectionContracts/StableIds.cs) |
| 13 | Share and specialize a schema | Distinguish the declared type, a shared schema and one particular placement of that schema. | [Program](../tests/ExtensionScopes/Program.cs) |
| 14 | Add a calculation model | Convert separately at different placements even for the same key. Computed fields at the same placement share a conversion. | [BulkPricing](../tests/ExtensionScopes/BulkPricing.cs) |
| 15 | Add calculations | Attach calculations to the root and to lines, skipping those outside the selection. | [Program](../tests/TypedPricing/Program.cs) |
| 16 | Select fields by inspecting a schema | Find and select fields after composing schemas, then compare the results with a typed selection. | [TypedViews](../tests/TypedPricing/TypedViews.cs) |
| 17 | Select a scalar | Use `Select` to request unit prices by key. Return values in request order, including missing entries. | [CheckRequestedRows](../tests/SelectionContracts/Program.cs) |
| 18 | Filter by value or format | Distinguish a filter on raw values from one on formatted strings. | [PriceRecovery](../tests/TypedPricing/PriceRecovery.cs) |
| 19 | Select elements along a path | Restore dictionary keys, dictionary values and rectangular array coordinates distinctly. | [MapAndCoordinate](../tests/StructuralView.ViewKeys/MapAndCoordinate.cs) |
| 20 | Distinguish missing values from null | Distinguish a null value, a null ancestor and a missing element. | [CheckStates](../tests/SelectionContracts/Program.cs) |
| 21 | Represent application-specific states | Preserve the original value while handling numbers, substitute text, unavailable data and errors. | [StatefulPrices](../tests/TypedPricing/StatefulPrices.cs) |
| 22 | Find recovered prices | Even when two labels look identical, select only products that went from an import error to a regular value. | [PriceRecovery](../tests/TypedPricing/PriceRecovery.cs) |
| 23 | Save and restore a selection | Preserve order and keys and detect mismatches. | [Program](../tests/SelectionContracts/Program.cs) |
| 24 | Store selections in database columns | Decompose nested element selectors and reconstruct them after checking order, matching rules and keys. | [SelectionParts](../tests/SelectionContracts/SelectionParts.cs) |
| 25 | Report restoration problems together | Associate problems with the original positions in the saved settings. | [SelectionScreen](../tests/SelectionContracts/SelectionScreen.cs) |
| 26 | Compare with a saved definition | Recognize a moved field as a change to the same ID instead of separate removal and addition events. | [StableIds](../tests/SelectionContracts/StableIds.cs) |
| 27 | Rebuild recursive schemas | Register the rules again, detect revisions and carry selections forward. | [Reopen](../tests/ExtensionScopes/Reopen.cs) |
| 28 | Set display defaults | Check model defaults against screen-specific settings. | [DisplayDefaults](../tests/DisplayContracts/DisplayDefaults.cs) |
| 29 | Style each side independently | Preserve the comparison when using different styles on each side. | [DisplayTree](../tests/DisplayContracts/DisplayTree.cs) |
| 30 | Look up a displayed item | Trace its display location to the original value, direct change and related changes. | [DisplayTree](../tests/DisplayContracts/DisplayTree.cs) |
| 31 | Pair displayed nodes and count hidden changes | Match the two sides even when one is hidden. | [DisplayTree](../tests/DisplayContracts/DisplayTree.cs) |
| 32 | Translate and format numbers | Present previously compared values in multiple languages and number formats. | [Program](../tests/DisplayContracts/Program.cs) |
| 33 | Inspect display rules and resources | Detect missing translations before reading the input. | [DisplayDefaults](../tests/DisplayContracts/DisplayDefaults.cs) |
| 34 | Reuse results across screens | Display the same result again without reading values a second time. | [DisplayTree](../tests/DisplayContracts/DisplayTree.cs) |
| 35 | Return strings or write to a writer | Compare Markdown, HTML, JSON and XML strings with the corresponding writer output. | [Program](../tests/RenderContracts/Program.cs) |
| 36 | Choose layouts by output medium | Reuse the displayed content while changing order or expansion depth. | [ComparisonLayout](../tests/RenderContracts/ComparisonLayout.cs) |
| 37 | Customize headings, notes and paths | Check headings and notes against the display language and changes. | [ComparisonLayout](../tests/RenderContracts/ComparisonLayout.cs) |
| 38 | Process arrays sequentially | Preserve the order of values and changes in a full traversal and when stopping early. | [ArrayVisits](../tests/SelectionContracts/ArrayVisits.cs) |
| 39 | Use a separate assembly | Build the model and consumer separately from the actual package, then run the application. | [verify_usage](../eng/verify_usage.py) |
| 40 | Share immutable inputs | Share one address between two locations and read the original values after a revision that reuses part of the data. | [ImmutableInputs](../tests/ChangeReuse/ImmutableInputs.cs) |
| 41 | Explore the logical tree | Distinguish definitions from actual elements in nested collections. Follow fields and ancestors before supplying input. | [CheckLogicalTree](../tests/SelectionContracts/Program.cs) |
| 42 | Match equivalent keys with different spellings | Verify direct comparison, comparison of existing trees, reversed sides and notifications at every stopping point. | [ComparisonOrder](../tests/SelectionContracts/ComparisonOrder.cs) |
| 43 | Display reordered lines | Determine priority order and visibility from the lines visible on each side. | [DisplayOrder](../tests/DisplayContracts/DisplayOrder.cs) |
| 44 | Inspect HTML structure | Check headings, cells and changed rows for different dictionary displays and table layouts. | [TableContent](../tests/RenderContracts/TableContent.cs) |
| 45 | Interpret empty cells in wide tables | Distinguish an omitted projection, a hidden field, a missing value, null and an empty string. | [TableContent](../tests/RenderContracts/TableContent.cs) |
| 46 | Select shipping options | Distinguish ordinary enums from sets of flags. Check sign bits, combinations, aliases, unnamed values and persistence. | [FlagSelections](../tests/StructuralView.ViewKeys/FlagSelections.cs) |
| 47 | Migrate a weighing screen | Switch from product IDs to line IDs. Track state changes with identical labels and follow the next weighing. | [OrderWeights](../tests/SelectionContracts/OrderWeights.cs) |
| 48 | Follow a line by ID or position | After reordering, ID 7 still identifies line 7. The first line is now 8. Check the IDs even when the prices match. | [GuideChoices](../tests/DisplayContracts/GuideChoices.cs) |
| 49 | Exclude or hide shipping | Selecting just the price gives one change. Hiding shipping after comparison leaves two changes, one hidden. | [GuideChoices](../tests/DisplayContracts/GuideChoices.cs) |

## Scope

Cases 01–39 follow the [original inventory](https://github.com/Immutive/StructuralView/issues/87). Cases 40–41 cover [design assumptions](design.md), 42–45 combine comparison, display and output, and 46–47 cover enums and settings migration. Cases 48–49 reproduce the guide diagrams.

- For rectangular arrays, flags and mutually recursive types, see the [models and selections compiled by the generator tests](../tests/StructuralView.GeneratorTests/GeneratedShapes.cs).
- When the types or units differ, the application supplies the conversion, as shown in the [common order schema](../tests/ChangeReuse/CommonOrder.cs). A field name alone cannot determine how to convert a value.
- The application registers calculations and predicates. Saved data includes selections and the information needed to check the definition. See [reopening a saved view](restart.md).
- Where generated, handwritten and reflection-based schemas support the same operation, the tests compare values, differences, saved data and restoration on the same inputs. The cases cover specific inputs and make no general performance guarantees. See [combination tests](combination-tests.md) and [benchmarks](../benchmarks/README.md).
