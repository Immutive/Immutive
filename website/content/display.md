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

### Connect a table to the tree {#mapping}

For each `StructureDisplayChange` named `item` in `view.Changes`, the app reads the underlying values. In this example, the modified fields are integers.

{{code:change}}

Use `change.Path` and the route key to select the same field in both views. Display nodes provide formatted text. `GetCounterpart` finds the corresponding node on the other side when one exists.

For a tree that includes unchanged branches, start from `diff.After`. If the comparison was restricted, read the full schema. A change can be partly visible when a new group contains a hidden child. Use the comparison’s count even when the number of visible rows differs.

### Switch the report language {#language}

The [sample project]({{base}}sample.zip) registers labels with `[assembly: StructureDisplayResource(typeof(Labels))]`. Switch the UI culture, call `ForDisplay` again and export the new view.

{{code:output}}

| Resource key | Labels.resx | Labels.ja.resx |
|---|---|---|
| `Policy_TimeoutMs` | Timeout | タイムアウト |
| `Retry_MaxAttempts` | Max attempts | 最大試行回数 |

The path, values and change count stay the same. Use `GetMissingTranslations` on the full schema to check labels. Supply additional resource keys for text the app chooses at runtime.

[API reference](../api/structuredisplaycomparison/) · [Tests for visibility and change counts]({{github}}/tests/DisplayContracts/DisplayChanges.cs)
