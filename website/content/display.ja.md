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

一覧全体の比較から A の X 座標だけを隠すには、その項目の[論理位置](../selection/#identity)を求めます。対象を絞って読むのは位置を調べるためです。`diff` は引き続き**両方の点**を比較した結果です。

{{code:coreHide}}

[Core の実行例](../core/#start)では `compact.ChangeCount` は **2** のまま、`HiddenChangeCount` は **1**、全体が見えるのは B の X 座標の 20 → 25 だけです。`compact.Changes` には非表示の変更も含まれます。各項目の [`Visibility`](../api/structurechangevisibility/) を確認します。非表示の子があるグループは `PartiallyVisible` になることがあります。`UnrepresentedChangeCount` は見える変更の中で、直接表す表示ノードがないものを数えます。

宣言型には `WithType`、同じメンバーの全配置には `WithMember`、一覧の要素には `WithElement`、1 か所だけなら `WithPath` で[項目のスタイル](../api/structureitemstyle/)に `Hidden` や `Order` を指定します。より具体的な規則を優先し、同じ対象に再指定すると設定を置き換えます。比較で変わらない行も表示するなら `DifferencesOnly = false` にします。

## 等価性を保ったまま数値の書式を変える {#formats}

[`StructureStyle`](../api/structurestyle/) の `Culture` は数値と日付の書式、`UICulture` は項目名や見出しの言語を指定します。数値の型に合わせて、今回の整数には `D3`、小数を桁区切り付きで小数点以下 2 桁まで表示するには `N2` などを選びます。

書式は経路、要素やメンバー、型、スキーマの `WithFormat`、`NumberFormat` の順で優先されます。`WithTypeFormat<T>` で左右別に指定したり、`ForDisplay` にスタイルを 2 つ渡したりできます。`UseDefaultPlacement = false` では既定の配置を、`UseDefaults = false` ではさらに既定の表示名や書式も外します。

異なる金額が丸めで同じ文字列になると [`HasDisplayCollision`](../api/structuredisplaynode/#member-hasdisplaycollision) で分かります。何が変わったかは元の `change.Before` と `change.After` で確認します。同額と判定する条件を変えたいなら[比較規則を変更](../comparison/#equality)してください。

## ツリーと横持ちの表を出力する {#tables}

一覧全体の `diff` を使い、`System.Globalization` と `System.IO` をインポートします。最初の書式指定を次の例に置き換えます。[手元で実行](../core/#start)すると、点ごとに 1 行の Markdown 表を確認できます。

{{code:coreTables}}

| Items | Position / X |
|---|---|
| A | 010 → 015 (Modified) |
| B | 020 → 025 (Modified) |

`view.After` には表示対象の変更後の値 **015** と **025** が含まれます。HTML では前後の値が別のセルになります。同じ表示結果の[レイアウト](../api/structurelayout/)を変えて出力すると、書式化したテキストを再利用できます。

| 出力の目的 | 設定 |
|---|---|
| 階層を見せる | 1 つの入力に `Tree`。スナップショット全体の場合は完全なスキーマで `Read` |
| 変更点を一覧にする | `Flat` で経路ごとに 1 行なら `Path`、繰り返しの中で項目ごとに 1 行なら `Long` |
| 複数の項目を列で見比べる | `Wide`。`InlineValues = false` で各項目を変更前・後・判定の 3 列に分ける |
| 親ごとに節を分ける | `Grouped` と、グループ化する深さ `Depth` |

`ComparisonOrder` の既定は `After` です。変更前の表示順にする場合は `Before` を選びます。`ChangedSubtreeDepth` の既定の 0 では変わった枝の起点までを表示します。直下の子までなら 1、すべて展開するなら null です。

`RenderHtml` は文字列を返します。`WriteHtml` に渡した `TextWriter` は呼び出し側で閉じます。書き込みに失敗したら途中までの出力を破棄します。JSON と XML に入るのは書式化したセルなどの帳票の内容です。[型付きの選択](../selection/#restore)は別に保存します。[各形式の出力テスト]({{github}}/tests/RenderContracts/StructuredReports.cs)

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

## 一覧表とツリーを連動させる {#mapping}

`view.Changes` にある各 `StructureDisplayChange` を `item` として元の値を取得します。この例で変更した項目は整数です。

{{code:change}}

`change.Path` とルートのキーを使うと、両方の画面で同じ項目を選択できます。書式を適用した文字列は表示ノードから取得します。`GetCounterpart` で反対側の対応ノードを探し、相手がない場合も扱います。

変更のない枝を含むツリーには `diff.After` を使い、比較範囲を絞っていた場合は完全なスキーマで読み取ります。追加したグループの子を隠すと変更の一部だけが見えるため、画面の行数と変更件数が異なることがあります。件数は比較結果から取得します。

[表示ノード](../api/structuredisplaynode/)には商品名などの分かりやすい見出しを付けられます。`StructureDisplayKey.FromMember` は直下の子を見出しに使います。元のキーなら `Identity`、元の位置なら `SourceIndex`、非表示や並べ替えを適用した位置なら `DisplayIndex` です。これらは異なる値を取ります。見出しに使った子を隠しても、見出しの文字は残ります。

論理位置には `GetSourcePath()` で戻れます。`DirectChange` はこのノード自体の変更、`RelatedChange` は先祖の追加なども指します。異なるレイアウトを対応付けるには `EnumeratePairs()` を使い、片側がない場合も処理します。[コレクションの例]({{github}}/tests/DisplayContracts/CollectionDisplay.cs)

## レポートの言語を切り替える {#language}

[サンプルプロジェクト]({{base}}sample.zip)では `[assembly: StructureDisplayResource(typeof(Labels))]` で表示名を登録します。表示言語を切り替えて `ForDisplay` を再び呼び出し、新しい表示内容を出力します。

{{code:output}}

| リソースキー | Labels.resx | Labels.ja.resx |
|---|---|---|
| `Policy_TimeoutMs` | Timeout | タイムアウト |
| `Retry_MaxAttempts` | Max attempts | 最大試行回数 |

経路、元の値、変更件数は変わりません。完全なスキーマで `GetMissingTranslations` を使うと表示名の翻訳漏れを調べられます。実行時にアプリが決める文言はリソースキーを追加で指定します。

レポートの見出しや注記には [`StructureLabels`](../api/structurelabels/) を使います。直接指定した表示名が優先されます。それ以外は `ResourceResolver` が `RenderLabels.Added` などのキーと表示言語を受け取ります。null を返すと ja とその地域別の言語では日本語、それ以外では英語になります。件数の書式には `{0}` を含めます。必要なプレースホルダーが欠けると `FormatException` が発生します。

[API リファレンス](../api/structuredisplaycomparison/) · [可視性と変更件数のテスト]({{github}}/tests/DisplayContracts/DisplayChanges.cs)
