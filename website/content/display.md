# Display and export

A comparison records which values changed. Use `ForDisplay` to decide how those values appear in a table, tree or report. You can format the same comparison several ways.

## Format the coordinates as three digits {#export}

Return to [the full comparison](../comparison/#compare) so that `diff` includes both A and B. Set the integer format to `"D3"` and call `RenderMarkdown` to get the report as a string.

{{code:basicDisplay}}

The two modified rows in `markdown` show the X coordinates with leading zeros.

| Path | Before | After |
|---|---:|---:|
| Items / A / Position / X | `010` | `015` |
| Items / B / Position / X | `020` | `025` |

The values in `diff` are still integers. To see the difference, add the snippet after the comparison in [the starter program](../guide/#run) and print `markdown` with `Console.WriteLine(markdown)`. Change `"D3"` to `"D4"` and run again. The new X coordinate of A appears as `0015`.

Use `RenderHtml`, `RenderJson` or `RenderXml` for other formats. To reopen the user's selection later, [save the selection separately](../migration/).

## Choose what to show {#visibility}

[Selecting only A](../comparison/#select) leaves B out of the comparison. If one screen needs a shorter list and another needs the full result, compare both points and hide fields when you create each view.

**Hiding is a display option.** A result can still contain hidden values and raw keys. Check permissions on the server and send only the data the user may access.

To hide only A's X coordinate in the full comparison, obtain its [logical path](../selection/#identity). The narrow read finds the location. `diff` is still the original comparison of **both** points.

{{code:coreHide}}

In [the Core example](../core/#start), `compact.ChangeCount` remains **2**, `HiddenChangeCount` is **1** and the only fully visible change is B's X from 20 to 25. `compact.Changes` also contains the hidden change. Inspect [`Visibility`](../api/structurechangevisibility/) on each entry. A group with a hidden child can be `PartiallyVisible`. `UnrepresentedChangeCount` counts visible changes with no display node representing them directly.

Use `WithType` for a declared type, `WithMember` for all occurrences of a member, `WithElement` for a collection's elements or `WithPath` for one location. Set `Hidden` or `Order` on the [item style](../api/structureitemstyle/). More specific rules take precedence. Setting the same target again replaces its settings. To include unchanged rows in a comparison, set `DifferencesOnly = false`.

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

**Hide retry limit** starts with the original two-field `diff`. Set `language` to a `CultureInfo` for the desired UI language.

{{code:style}}

{{code:compact}}

`WithMember` hides every occurrence of `Retry.MaxAttempts` in this view. Use `WithPath` to target one location. To show both fields again, replace the last block with this line.

{{code:display}}

In the view with the retry limit hidden, set the timeout back to **1000**. The visible list is empty, but `ChangeCount` and [`HiddenChangeCount`](../api/structuredisplaycomparison/#member-hiddenchangecount) are both 1. The app can show “1 change hidden.”

## Connect a table to the tree {#mapping}

For each `StructureDisplayChange` named `item` in `view.Changes`, the app reads the underlying values. In this example, the modified fields are integers.

{{code:change}}

Use `change.Path` and the route key to select the same field in both views. Display nodes provide formatted text. `GetCounterpart` finds the corresponding node on the other side when one exists.

For a tree that includes unchanged branches, start from `diff.After`. If the comparison was restricted, read the full schema. A change can be partly visible when a new group contains a hidden child. Use the comparison’s count even when the number of visible rows differs.

A [display node](../api/structuredisplaynode/) can use a friendly heading such as a product name. `StructureDisplayKey.FromMember` uses a direct child for that heading. Use `Identity` for the original key, `SourceIndex` for the original position or `DisplayIndex` for the position after hiding and sorting. These can all differ. Hiding the child leaves its text in the heading.

Follow `GetSourcePath()` back to the logical location. `DirectChange` identifies a change on this node. `RelatedChange` can point to the addition of an ancestor. Use `EnumeratePairs()` to align different layouts and handle a missing side. [See the collection example]({{github}}/tests/DisplayContracts/CollectionDisplay.cs).

## Switch the report language {#language}

The [sample project]({{base}}sample.zip) registers labels with `[assembly: StructureDisplayResource(typeof(Labels))]`. Switch the UI culture, call `ForDisplay` again and export the new view.

{{code:output}}

| Resource key | Labels.resx | Labels.ja.resx |
|---|---|---|
| `Policy_TimeoutMs` | Timeout | タイムアウト |
| `Retry_MaxAttempts` | Max attempts | 最大試行回数 |

The path, values and change count stay the same. Use `GetMissingTranslations` on the full schema to check labels. Supply additional resource keys for text the app chooses at runtime.

Use [`StructureLabels`](../api/structurelabels/) for report headings and notes. A directly supplied label wins. For other labels, `ResourceResolver` receives keys such as `RenderLabels.Added` and the UI culture. Returning null uses Japanese for ja and its variants, English otherwise. Include the `{0}` placeholder in count formats. A missing required placeholder throws `FormatException`.

[API reference](../api/structuredisplaycomparison/) · [Tests for visibility and change counts]({{github}}/tests/DisplayContracts/DisplayChanges.cs)
