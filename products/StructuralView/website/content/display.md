# Display and export

Use `ForDisplay` to [hide fields](#visibility), [switch languages](#language) or [export a table](#tables) from one comparison. The original changes remain available.

## Format the coordinates as three digits {#export}

Add this after the [full comparison](../guide/#run). `RenderMarkdown` returns a string.

{{code:basicDisplay}}

| Field | Integers in `diff` | Text in `markdown` |
|---|---|---|
| A / Position / X | 10 → 15 | `010` → `015` |
| B / Position / X | 20 → 25 | `020` → `025` |

Print `markdown` with `Console.WriteLine(markdown)`. Change `"D3"` to `"D4"` and run again. A’s new X appears as `0015`. For other formats use `RenderHtml`, `RenderJson` or `RenderXml`.

## Exclude a change or hide it? {#visibility}

Both X coordinates changed. To show **only A (10 → 15)**, decide whether B belongs in the total.

| Operation | Count | Hidden | B (20 → 25) |
|---|---:|---:|---|
| [`Select` A’s X before comparing](../comparison/#select) | 1 | 0 | Outside the comparison |
| Compare both, then `ForDisplay` | 2 | 1 | Still in `compact.Changes` |

[Run the second case](../core/#start). The narrow read finds the [path](../selection/#identity) to B’s X coordinate. Use the full `diff` for the display.

{{code:coreHide}}

`compact.ChangeCount` is **2** and `HiddenChangeCount` is **1**. **Check permissions before sending data**. Hidden values and raw keys can remain accessible.

Inspect [`Visibility`](../api/structurechangevisibility/) for each change. A group with a hidden child can be `PartiallyVisible`. `UnrepresentedChangeCount` counts visible changes without a direct display node.

To apply [`Hidden` or `Order`](../api/structureitemstyle/), use `WithPath` for one location, `WithElement` for collection elements, `WithMember` for every occurrence of a member and `WithType` for a declared type. Specific rules win. Setting a target again replaces its settings. Set `DifferencesOnly = false` to include unchanged rows.

## Format numbers without changing equality {#formats}

[`StructureStyle`](../api/structurestyle/) uses `Culture` for numbers and dates and `UICulture` for names and captions. Choose a format that works for the number type. `D3` fits these integers. Use `N2` for decimals with grouping and two decimal places.

A path formatter takes priority over an element or member formatter, then a type formatter, the schema's `WithFormat` and finally `NumberFormat`. You can use `WithTypeFormat<T>` for one side or pass two styles to `ForDisplay`. `UseDefaultPlacement = false` skips default placement while preserving default labels and formats. `UseDefaults = false` also skips these defaults.

If two different amounts round to the same text, [`HasDisplayCollision`](../api/structuredisplaynode/#member-hasdisplaycollision) marks the collision. Use the original `change.Before` and `change.After` to explain the difference. To change whether the amounts count as equal, [change the comparison rule](../comparison/#equality).

## Export a tree and a wide table {#tables}

Use the full `diff` and import `System.Globalization` and `System.IO`. This example replaces the first formatting block. [Run it locally](../core/#start) to see one row per point in the Markdown table.

{{code:coreTables}}

| Items | Position / X |
|---|---|
| A | 010 → 015 (Modified) |
| B | 020 → 025 (Modified) |

`view.After` includes the displayed after-side values **015** and **025**. The HTML uses separate before and after cells. Rendering the same display with another [layout](../api/structurelayout/) reuses the formatted text.

| Output goal | Choose |
|---|---|
| Show hierarchy | `Tree` on a single input. For the full snapshot, call `Read` on the complete schema. |
| List changes | `Flat` with `Path` for a path per row or `Long` for a field per row within each collection |
| Compare items across columns | `Wide`. Set `InlineValues = false` to split each field into before, after and status. |
| Split sections by parent | `Grouped` and a grouping `Depth` |

`ComparisonOrder` defaults to `After`. Choose `Before` to preserve original display order. `ChangedSubtreeDepth` defaults to 0, showing the changed branch at its root. Use 1 for direct children or null to expand it fully.

`RenderHtml` returns a string. `WriteHtml` takes a `TextWriter` which you close. Discard partial output if writing fails. JSON and XML contain formatted report blocks, including text cells. Persist [typed selections](../selection/#restore) separately. [Check all report formats]({{github}}/tests/RenderContracts/StructuredReports.cs).

## Optional exercise with service settings {#service}

In the [payment service](../examples/#service), a request has a timeout and a limit on the number of attempts. The [proposed settings](../examples/#compare) change both. Try these views of the same inputs.

| View | Changes counted | Hidden | Limit on attempts |
|---|---:|---:|---|
| [Both fields](../playground/) | 2 | 0 | Changed from 2 to 3 |
| [Timeout only](../playground/?scope=time) | 1 | 0 | Outside the comparison |
| [Hide retry limit](../playground/?compact=1) | 2 | 1 | Compared and hidden |

**Timeout only** uses a narrower comparison.

{{code:time}}

To display both fields, use the [original two-field comparison](../examples/#compare) `diff`. Set `language` to a `CultureInfo` for the desired UI language.

{{code:style}}

{{code:display}}

[Restore the timeout to 1000 with attempts hidden](../playground/?compact=1&ms=1000). The visible list is empty, but `ChangeCount` and [`HiddenChangeCount`](../api/structuredisplaycomparison/#member-hiddenchangecount) are both 1. The app can show “1 change hidden.”

## Connect a table to the tree {#mapping}

For each `StructureDisplayChange` named `item` in `view.Changes`, the app reads the underlying values. In this example, the modified fields are integers.

{{code:change}}

Use `change.Path` and the route key to select the same field in both views. Display nodes provide formatted text. `GetCounterpart` finds the corresponding node on the other side when one exists.

For a tree that includes unchanged branches, start from `diff.After`. If the comparison was restricted, read the full schema. A change can be partly visible when a new group contains a hidden child. Use the comparison’s count even when the number of visible rows differs.

A [display node](../api/structuredisplaynode/) can use a friendly heading such as a product name. `StructureDisplayKey.FromMember` uses a direct child for that heading. Use `Identity` for the original key, `SourceIndex` for the original position or `DisplayIndex` for the position after hiding and sorting. These can all differ. Hiding the child leaves its text in the heading.

Follow `GetSourcePath()` back to the logical location. `DirectChange` identifies a change on this node. `RelatedChange` can point to the addition of an ancestor. Use `EnumeratePairs()` to align different layouts and handle a missing side. [See the collection example]({{github}}/tests/DisplayContracts/CollectionDisplay.cs).

## Switch languages and verify hidden changes {#language}

**Keep the same `diff`.** Set `language` to `CultureInfo.GetCultureInfo("ja")` or `CultureInfo.GetCultureInfo("en")` and call `ForDisplay` again. The [sample]({{base}}sample.zip) registers labels with `[assembly: StructureDisplayResource(typeof(Labels))]`.

Use the [two-field comparison](../examples/#compare) and hide the retry limit for this report.

{{code:style}}

{{code:compact}}

{{code:output}}

| Resource key | Labels.resx | Labels.ja.resx |
|---|---|---|
| `Policy_TimeoutMs` | Timeout | タイムアウト |
| `Retry_MaxAttempts` | Max attempts | 最大試行回数 |

[Open the report with attempts hidden](../playground/?compact=1&tab=report) and switch languages. In either language, `view.ChangeCount` is **2** including **1** in `view.HiddenChangeCount`. Match `view.Changes` by `item.Change.Path` to verify both changes, including the hidden limit **2 → 3**. Only the labels change.

Use `GetMissingTranslations` on the full schema. Add resource keys for text chosen at runtime.

[`StructureLabels`](../api/structurelabels/) controls report headings and notes. Explicit labels win. Otherwise `ResourceResolver` receives keys like `RenderLabels.Added` and the UI culture. Returning null uses Japanese for ja and its variants, English otherwise. Include the required `{0}` in count formats to avoid `FormatException`.

[Display API](../api/structuredisplaycomparison/) · [Visibility and count tests]({{github}}/tests/DisplayContracts/DisplayChanges.cs)
