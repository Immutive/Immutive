# 変更を 2 件とも残し、1 件だけ表示する

運用画面に必要なのは変更後のタイムアウトだけです。レビュー担当者には最大試行回数も変わったことを知らせたいとします。2 つの画面で同じ比較結果を共有できます。

## 比較前に絞るか、比較後に隠すか {#visibility}

[本番の設定 r42 と申請案 A](../examples/#service) で 3 通りの表示を試します。どれも変更後のタイムアウトは **2,000 ms** です。

| 表示 | 比較範囲内の変更 | 非表示 | 最大試行回数の扱い |
|---|---:|---:|---|
| [両方を確認](../playground/) | 2 | 0 | 2 から 3 に変更 |
| [時間だけ比較](../playground/?scope=time) | 1 | 0 | 比較対象外 |
| [試行回数を隠す](../playground/?compact=1) | 2 | 1 | 比較してから隠した |

2 番目では範囲を絞って新たに比較します。

{{code:time}}

3 番目では[2 項目を比較した結果](../examples/#compare)の `diff` を再利用します。表示に使う `CultureInfo` を `language` に渡し、`style` を用意します。

{{code:style}}

{{code:compact}}

この `WithMember` は、比較範囲にある**すべての** `Retry.MaxAttempts` に適用します。特定の位置だけに指定するには `WithPath` を使います。両方の項目を再び表示するには同じ比較結果に元の表示規則を適用します。

{{code:display}}

試行回数を隠したまま、申請案のタイムアウトを **1000** に戻します。`ChangeCount` は 1、[`HiddenChangeCount`](../api/structuredisplaycomparison/#member-hiddenchangecount) も 1 になります。表示中の変更一覧が空でも「非表示の変更 1 件」と伝えられます。

## 一覧表とツリーを連動させる {#mapping}

アプリは `view.Changes` の各 `StructureDisplayChange` から元の値を取得します。この例で変更した末端の項目は整数です。

{{code:change}}

`change.Path` とルートのキーで、両方の画面で同じ項目を選択します。書式を適用した文字列は表示ノードから取得します。変わらなかった枝を含めた現在のツリーが必要なら `diff.After` を使い、比較範囲を絞っていた場合は完全なスキーマで読み取ります。比較の既定表示は差分が中心です。`GetCounterpart` で反対側の対応ノードを探し、相手がない場合も扱います。

追加されたグループの子を一つ隠すと、変更の一部だけが見える場合もあります。画面に並んだ行数と変更件数は分け、件数を比較結果から取得します。

**非表示は見せ方の設定です。** 利用者に渡す前にサーバーで権限を確認し、送信内容を制限してください。生のキーや値、隠した変更も結果に残り得ます。

## 同じ比較結果を別の言語で使う {#language}

[プロジェクト]({{base}}sample.zip)では `[assembly: StructureDisplayResource(typeof(Labels))]` でアプリの表示名を登録します。表示言語を切り替えて同じ比較結果を再び書式化しても、経路、生の値、変更件数は変わりません。

| リソースキー | Labels.resx | Labels.ja.resx |
|---|---|---|
| `Policy_TimeoutMs` | Timeout | タイムアウト |
| `Retry_MaxAttempts` | Max attempts | 最大試行回数 |

完全なスキーマで `GetMissingTranslations` を使うと表示名の翻訳漏れを調べられます。実行時にアプリが決める文言はリソースキーを追加で指定します。

## 表示内容を出力する {#export}

表示用の比較結果から Markdown の変更報告も作れます。

{{code:output}}

ほかの出力先には `RenderHtml`、`RenderJson`、`RenderXml` を使えます。レポートには表示規則を適用した結果が残ります。利用者の選択を開き直すには[選択を別途保存](../migration/)してください。

[API リファレンス](../api/structuredisplaycomparison/) · [可視性と変更件数のテスト]({{github}}/tests/DisplayContracts/DisplayChanges.cs)
