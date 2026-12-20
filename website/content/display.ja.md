# 表示と出力

同じ比較結果から `ForDisplay` で[項目を隠す](#visibility)、[言語を切り替える](#language)、[表に出力する](#tables)といった操作ができます。元の変更は残ります。

## 座標を 3 桁で表示する {#export}

[一覧全体の比較](../guide/#run)の直後に次のコードを追加します。`RenderMarkdown` は文字列を返します。

{{code:basicDisplay}}

| 項目 | `diff` の整数 | `markdown` の表示文字列 |
|---|---|---|
| A / Position / X | 10 → 15 | `010` → `015` |
| B / Position / X | 20 → 25 | `020` → `025` |

`Console.WriteLine(markdown)` で出力し、`"D3"` を `"D4"` に変えて再実行すると、A の変更後の X は `0015` になります。ほかの形式には `RenderHtml`、`RenderJson`、`RenderXml` を使えます。

## 比較から外すか、表示だけ隠すか {#visibility}

両方の点の X が変わり、**A（10 → 15）だけを見せる**場合、B を集計に含めるかで選びます。

| 操作 | 全件 | 非表示 | B（20 → 25） |
|---|---:|---:|---|
| [比較前に `Select` で A の X を指定](../comparison/#select) | 1 | 0 | 比較対象外 |
| 両方を比較してから `ForDisplay` | 2 | 1 | 結果に残る |

[実行例](../core/#start)は後者です。対象を絞って読み取るのは B の X 座標の[経路](../selection/#identity)を調べるためです。表示には一覧全体の比較結果 `diff` を使います。

{{code:coreHide}}

`compact.Changes` には B も残り、`ChangeCount` は **2**、`HiddenChangeCount` は **1** です。隠した値や元のキーも結果に残ることがあるため、**サーバー側で権限を確認し、閲覧できる情報だけを送ります**。

各変更の [`Visibility`](../api/structurechangevisibility/) を確認します。非表示の子があるグループは `PartiallyVisible` になる場合があります。`UnrepresentedChangeCount` は見える変更のうち直接表す表示ノードがないものを数えます。

[`Hidden` や `Order`](../api/structureitemstyle/) の適用先を指定します。1 か所なら `WithPath`、一覧の各要素には `WithElement`、同じメンバーの全配置には `WithMember`、宣言型には `WithType` を使います。より具体的な規則を優先し、同じ対象に再指定すると設定を置き換えます。変更のない行も出す場合は `DifferencesOnly = false` にします。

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

両方を表示する場合は [2 項目を比較した](../examples/#compare) `diff` を使います。`language` には表示言語に対応する `CultureInfo` を渡します。

{{code:style}}

{{code:display}}

[試行回数を隠したまま待ち時間を 1000 に戻します](../playground/?compact=1&ms=1000)。画面の変更一覧は空ですが、`ChangeCount` と [`HiddenChangeCount`](../api/structuredisplaycomparison/#member-hiddenchangecount) はどちらも 1 です。利用者に「非表示の変更 1 件」と伝えられます。

## 一覧表とツリーを連動させる {#mapping}

`view.Changes` にある各 `StructureDisplayChange` を `item` として元の値を取得します。この例で変更した項目は整数です。

{{code:change}}

`change.Path` とルートのキーを使うと、両方の画面で同じ項目を選択できます。書式を適用した文字列は表示ノードから取得します。`GetCounterpart` で反対側の対応ノードを探し、相手がない場合も扱います。

変更のない枝を含むツリーには `diff.After` を使い、比較範囲を絞っていた場合は完全なスキーマで読み取ります。追加したグループの子を隠すと変更の一部だけが見えるため、画面の行数と変更件数が異なることがあります。件数は比較結果から取得します。

[表示ノード](../api/structuredisplaynode/)には商品名などの分かりやすい見出しを付けられます。`StructureDisplayKey.FromMember` は直下の子を見出しに使います。元のキーなら `Identity`、元の位置なら `SourceIndex`、非表示や並べ替えを適用した位置なら `DisplayIndex` です。これらは異なる値を取ります。見出しに使った子を隠しても、見出しの文字は残ります。

論理位置には `GetSourcePath()` で戻れます。`DirectChange` はこのノード自体の変更、`RelatedChange` は先祖の追加なども指します。異なるレイアウトを対応付けるには `EnumeratePairs()` を使い、片側がない場合も処理します。[コレクションの例]({{github}}/tests/DisplayContracts/CollectionDisplay.cs)

## 言語を切り替えて非表示の変更を確認する {#language}

**同じ `diff` を再利用**します。`language` に `CultureInfo.GetCultureInfo("ja")` または `CultureInfo.GetCultureInfo("en")` を指定し、`ForDisplay` を呼び直します。[サンプル]({{base}}sample.zip)では `[assembly: StructureDisplayResource(typeof(Labels))]` で表示名を登録しています。

[2 項目の比較](../examples/#compare)で試行回数だけを隠して出力します。

{{code:style}}

{{code:compact}}

{{code:output}}

| リソースキー | Labels.resx | Labels.ja.resx |
|---|---|---|
| `Policy_TimeoutMs` | Timeout | タイムアウト |
| `Retry_MaxAttempts` | Max attempts | 最大試行回数 |

[試行回数を隠した帳票](../playground/?compact=1&tab=report)で言語を切り替えてください。日英とも `view.ChangeCount` は **2 件**、うち `view.HiddenChangeCount` は **1 件**です。`view.Changes` を `item.Change.Path` で照合すると、隠した試行回数の **2 → 3** も残り、表示名だけが変わったと確認できます。

翻訳漏れは完全なスキーマで `GetMissingTranslations` を使って調べます。実行時に決める文言はリソースキーを追加で指定します。

見出しや注記には [`StructureLabels`](../api/structurelabels/) を使います。直接指定した表示名を優先し、それ以外は `ResourceResolver` が `RenderLabels.Added` などのキーと表示言語を受け取ります。null を返すと ja とその地域別言語では日本語、それ以外では英語になります。件数の書式で必須の `{0}` を省くと `FormatException` が発生します。

[表示の API](../api/structuredisplaycomparison/) · [可視性と件数のテスト]({{github}}/tests/DisplayContracts/DisplayChanges.cs)
