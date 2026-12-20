# Show one change and keep both

The operations screen needs only the new timeout. The reviewer also needs to know that someone changed the number of attempts. These two screens can share a single comparison.

## Compare first or hide later? {#visibility}

Try three views of [the production settings (r42) and proposal A](../examples/#service). Each shows the same new timeout of **2,000 ms**.

| View | Changes in scope | Hidden | Meaning of the retry setting |
|---|---:|---:|---|
| [Both fields](../playground/) | 2 | 0 | Changed from 2 to 3 |
| [Timeout only](../playground/?scope=time) | 1 | 0 | Outside the comparison |
| [Hide attempts](../playground/?compact=1) | 2 | 1 | Compared and hidden |

The second view starts a narrower comparison.

{{code:time}}

The third view reuses the [two-field result](../examples/#compare) named `diff`. Pass the desired `CultureInfo` as `language` to configure `style`.

{{code:style}}

{{code:compact}}

This `WithMember` rule applies to **every** occurrence of `Retry.MaxAttempts` within the comparison. Use `WithPath` to target a single location. To show both fields again, use the original style on the same result.

{{code:display}}

In the compact view, change the proposed timeout back to **1000**. `ChangeCount` is now 1 and [`HiddenChangeCount`](../api/structuredisplaycomparison/#member-hiddenchangecount) is 1. The screen should say “1 change hidden” even though the visible change list is empty.

## Connect a table to the tree {#mapping}

The app takes each `StructureDisplayChange` from `view.Changes` and extracts the underlying values. In this example the modified leaves are integers.

{{code:change}}

Use `change.Path` and the route key to focus the same logical field in both widgets. Use the display nodes for formatted text. For a current-state tree with unchanged branches, start from `diff.After` or read the full schema if the comparison was restricted. A comparison's default display focuses on differences. Use `GetCounterpart` for the corresponding node on the other side and handle an absent counterpart.

A change can also be partially visible, for example when a new group contains a hidden child. Count changes from the comparison, independently of the number of rendered rows.

**Hiding is a display option.** Before sending a result to a client, check permissions on the server and limit the payload. Raw keys, values and hidden changes may still exist in the result.

## Reuse the comparison in another language {#language}

In [the project]({{base}}sample.zip), `[assembly: StructureDisplayResource(typeof(Labels))]` registers the application's labels. Switch the UI culture and format the same comparison again. The path, original values and count stay the same.

| Resource key | Labels.resx | Labels.ja.resx |
|---|---|---|
| `Policy_TimeoutMs` | Timeout | タイムアウト |
| `Retry_MaxAttempts` | Max attempts | 最大試行回数 |

Use `GetMissingTranslations` on the complete schema to audit expected labels. Supply extra resource keys for text calculated by the app at runtime.

## Export a view {#export}

The app can also turn the formatted comparison into a Markdown report.

{{code:output}}

Use `RenderHtml`, `RenderJson` or `RenderXml` for other destinations. A report captures the display choices. To reopen the user's selection, [save the selection separately](../migration/).

[API reference](../api/structuredisplaycomparison/) · [Tests for visibility and change counts]({{github}}/tests/DisplayContracts/DisplayChanges.cs)
