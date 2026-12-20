# 表示と出力

比較結果には、どの値がどう変わったかが記録されています。`ForDisplay` で見せ方を指定すると、同じ比較結果を表やツリー、帳票に合わせて書式化できます。

## 座標を 3 桁で表示する {#export}

[一覧全体を比較するコード](../comparison/#compare)に戻し、A と B の両方を含む `diff` を使います。整数の書式に `"D3"` を指定し、`RenderMarkdown` でレポートを文字列として取得します。

{{code:basicDisplay}}

`markdown` から変更のあった 2 行を抜き出すと、X 座標の先頭に 0 が付きます。

| 経路 | 変更前 | 変更後 |
|---|---:|---:|
| Items / A / Position / X | `010` | `015` |
| Items / B / Position / X | `020` | `025` |

`diff` の値は整数のままです。[最小例](../guide/#run)の比較の直後に上のコードを追加し、`Console.WriteLine(markdown)` で出力してみましょう。`"D3"` を `"D4"` に変えて再実行すると、点 A の変更後の X 座標は `0015` と表示されます。

ほかの形式には `RenderHtml`、`RenderJson`、`RenderXml` を使えます。利用者の選択を後で開き直すには、[選択を別途保存](../migration/)します。

## 表示する項目を選ぶ {#visibility}

[点 A だけを選んで比較](../comparison/#select)すると、点 B は比較対象から外れます。画面によって一部の変更だけを見せたい場合は、両方の点を比較してから、画面ごとに不要な項目を隠します。

**非表示は見せ方の設定です。** 元のキーや隠した値は結果に残ることがあります。サーバー側で権限を確認し、利用者が閲覧できるデータだけを送信してください。

## 応用例　サービスの設定を表示する {#service}

[決済サービス](../examples/#service)では、支払いの待ち時間と最大試行回数を設定できます。[申請案](../examples/#compare)ではこの 2 項目が変わりました。同じ入力で次の 3 通りを試します。

| 表示 | 変更件数 | 非表示 | 最大試行回数の扱い |
|---|---:|---:|---|
| [2 項目](../playground/) | 2 | 0 | 2 回から 3 回に変更 |
| [時間のみ](../playground/?scope=time) | 1 | 0 | 比較対象外 |
| [試行回数を隠す](../playground/?compact=1) | 2 | 1 | 比較してから隠す |

「時間のみ」では、範囲を絞って比較します。

{{code:time}}

「試行回数を隠す」では、元の 2 項目を比較した `diff` を使います。`language` には表示言語に対応する `CultureInfo` を渡します。

{{code:style}}

{{code:compact}}

`WithMember` はこの表示に含まれるすべての `Retry.MaxAttempts` を隠します。特定の位置だけに適用するには `WithPath` を使います。両方の項目を再び表示するには、最後のコードを次の 1 行に置き換えます。

{{code:display}}

試行回数を隠したまま待ち時間を **1000** に戻します。画面の変更一覧は空ですが、`ChangeCount` と [`HiddenChangeCount`](../api/structuredisplaycomparison/#member-hiddenchangecount) はどちらも 1 です。利用者に「非表示の変更 1 件」と伝えられます。

### 一覧表とツリーを連動させる {#mapping}

`view.Changes` にある各 `StructureDisplayChange` を `item` として元の値を取得します。この例で変更した項目は整数です。

{{code:change}}

`change.Path` とルートのキーを使うと、両方の画面で同じ項目を選択できます。書式を適用した文字列は表示ノードから取得します。`GetCounterpart` で反対側の対応ノードを探し、相手がない場合も扱います。

変更のない枝を含むツリーには `diff.After` を使い、比較範囲を絞っていた場合は完全なスキーマで読み取ります。追加したグループの子を隠すと変更の一部だけが見えるため、画面の行数と変更件数が異なることがあります。件数は比較結果から取得します。

### レポートの言語を切り替える {#language}

[サンプルプロジェクト]({{base}}sample.zip)では `[assembly: StructureDisplayResource(typeof(Labels))]` で表示名を登録します。表示言語を切り替えて `ForDisplay` を再び呼び出し、新しい表示内容を出力します。

{{code:output}}

| リソースキー | Labels.resx | Labels.ja.resx |
|---|---|---|
| `Policy_TimeoutMs` | Timeout | タイムアウト |
| `Retry_MaxAttempts` | Max attempts | 最大試行回数 |

経路、元の値、変更件数は変わりません。完全なスキーマで `GetMissingTranslations` を使うと表示名の翻訳漏れを調べられます。実行時にアプリが決める文言はリソースキーを追加で指定します。

[API リファレンス](../api/structuredisplaycomparison/) · [可視性と変更件数のテスト]({{github}}/tests/DisplayContracts/DisplayChanges.cs)
