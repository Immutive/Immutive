# 注文の表示と検索

[実行例](../examples/OrderReview/Program.cs) では、変更前に単価 100 の明細が、変更後に 50 になりました。どの値を比較するかは選択で決めます。どの順序で読者に見せるかは出力時に指定します。

## 送料を比較から外すか、表示だけで隠すか

[注文の例](../README.md#比較する項目を決める) では、明細 7 の単価と送料が変わりました。小計は同じです。

| 目的 | 操作 | `Changes` に残る変更 | 送料の取得 |
|---|---|---|---|
| 明細 7 の単価だけを調べる | `schema.Select(line.UnitPrice)` で絞ってから比較 | 単価の 1 件 | なし |
| 送料を含めて比較し、単価だけを見せる | 比較後に送料の経路を `HiddenPaths` に指定 | 単価と送料の 2 件 | 左右で各 1 回 |

送料を隠した表には「非表示の差分は1件です。」と表示されます。表示言語や項目の順序を変えても、送料の変更は `Changes` に残り、元のツリーから金額を参照できます。取得を避けたい項目は、最初に選択から外してください。

## 表示言語と数値書式

項目名には .NET の `Display`、送料の金額には `DisplayFormat` を付けます。[モデル](../tests/OrderExample/Order.cs) と [日本語](../tests/OrderExample/Labels.ja.resx)・[既定言語](../tests/OrderExample/Labels.resx) のリソースを参照してください。

- `UICulture` は見出し、項目名、列挙値の翻訳に使います。`Culture` は数値や日付の書式に使います。
- `GetFields()` で最上位、`GetFields(parent)` で直下を取得できます。項目の `GetDisplayName(ja)` は注文がまだなくても呼び出せます。
- `DisplayFormat` の `DataFormatString` は値があるとき、`NullDisplayText` は値が null のときに使います。明細が存在しない場合は別の状態です。グループ全体に単一値用の表示書式は指定できません。

## 見せ方を切り替える

`japanese` は [README の表示設定](../README.md#同じ変更を日本語と英語で表示する) です。同じ比較結果に次の設定を渡せます。

```csharp
var treeMarkdown = comparison.RenderMarkdown(japanese with { Layout = StructureLayout.Tree });
var grouped = comparison.RenderHtml(japanese with { Layout = StructureLayout.Grouped });
var byShipping = japanese.WithMember<Order>(nameof(Order.Shipping), new() { Order = 1 });
var table = comparison.RenderMarkdown(byShipping);
```

- `WithMember` は宣言した型とメンバー ID に合う全箇所、`WithPath` は元の経路の 1 箇所に適用します。翻訳された名前は ID に使いません。
- 表は `UseFullPath` と `PathSeparator` で階層の見せ方を選べます。`Flatten` は表示上の親を一段省き、`FlattenSeparator` で親と子の表示名をつなげます。
- 元の経路、メンバー、型の順で書式を探します。同じ範囲では `StructureSide.Before` や `After` に指定した書式が共通の書式に優先します。
- 出力先を指定するときは `comparison.WriteMarkdown(writer, japanese)` または `WriteHtml` を使います。呼び出し元がライターを閉じます。

> `WithPath` や `WithMember` で同じ対象を再指定すると、その対象の設定全体を置き換えます。たとえば `Hidden = true` の後に `Label` だけを指定すると、項目が再び表示されます。両方を一つの `StructureItemStyle` にまとめるか、非表示にする経路を `HiddenPaths` に指定してください。

## 表示文字列で明細を探す

[項目選択の例](selection.md) で取得した `fields` は `Order.StructureFields` です。

```csharp
var lines = fields.Lines;
var display = japanese with { NumberFormat = "N2" };
var byText = lines.WhereDisplayValue(lines.UnitPrice, display, text => text == "100.00");
var byValue = lines.Where(lines.UnitPrice, amount => amount >= 100m);
```

`byText` は画面に表示する共通書式で金額が「100.00」になる行を選びます。`byValue` は元の数値を使います。比較では片側だけが一致する場合も両方の行を調べるので、明細 7 の単価が 100 から 50 に変わったことを確認できます。

## 選んだ項目を次回も使う

キーや位置で指定した項目は、次のように保存して別の言語で表示できます。任意の関数を含む選択は保存できません。

```csharp
var saved = selected.SaveSelection();
var restored = schema.RestoreSelection(saved);
var replay = restored.Compare(before, after);
```

> レコードの位置パラメーターでは `[property: StructureIgnore]` のように公開プロパティを対象にします。`field:` は非公開の格納先に付くため、公開プロパティの値は除外されません。`[StructureIgnore]` で単独の項目を除外しても、`[StructureKey]` を兼ねる値は行の見出しや経路に現れます。`ByKey` で選ぶと保存した JSON にもキーが含まれます。照合には共有してよい識別子を使ってください。
