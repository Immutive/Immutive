# 明細の照合には ID、表示には商品名を使う

[実行できる例](../tests/DisplayContracts/CollectionDisplay.cs)では、商品 ID 11 の明細を商品名 A で表示します。表示名の変更や並べ替えがあっても、元の ID は `GetSourcePath()` で取得できます。

```csharp
var lines = Cart.StructureFields.Lines;
var style = new StructureStyle()
    .WithMember(lines.Source, new()
    {
        DisplayKey = StructureDisplayKey.FromMember(lines.Source, lines.Product)
    })
    .WithMember(lines.Product, new() { Hidden = true })
    .WithMember(lines.Amount, new() { UseDefaultFormat = false });

var screen = Cart.StructureSchema.Read(model).ForDisplay(style);
```

`FromMember` は要素の直下にある項目を参照します。項目を非表示にしても、表示キーにはその値が現れます。選択に含まれず参照先がないときは元の要素名に戻ります。非表示を権限制御には使えません。

| 目的 | StructureItemStyle の指定 |
|---|---|
| 照合に使った ID を表示する | `DisplayKey = StructureDisplayKey.Identity` |
| 非表示や表示順の変更前の位置を表示する | `DisplayKey = StructureDisplayKey.SourceIndex` |
| 画面上の位置を 0 から付け直す | `DisplayKey = StructureDisplayKey.DisplayIndex` |
| キー付き一覧を表示位置で番号付けする | `CollectionDisplay = StructureCollectionDisplay.List` |
| 辞書の一つの要素をキーと値に分ける | `CollectionDisplay = StructureCollectionDisplay.Entries` |

辞書を表示時に展開すると、取得した値も画面に表示されます。キーだけを選んで比較する操作とは別です。

[辞書を展開した表](../tests/RenderContracts/DictionaryTables.cs)では、表示順を表す 0 始まりの番号でキーと値をまとめます。横持ちならキーと値を別の列に、縦持ちなら別の行に出力します。たとえば商品コード Tea の価格が 100 から 120 に変わると、横持ちの比較表では同じ行に「Tea → Tea」と「100 → 120」が並びます。

`WithType<T>` で型全体、`WithMember` でその型のメンバー、`WithPath` で一か所を指定できます。後者ほど優先します。同じ指定先への設定は置き換えです。`UseDefaultLabel`、`UseDefaultFormat`、`UseDefaultKeyFormat` を個別に false にすると、その項目の既定値だけを使わずに済みます。`ClearOrder = true` は指定された順序を解除します。

## 辞書の値や配列の要素をまとめて表示する

[料金の一覧の実行例](../tests/DisplayContracts/ElementStyles.cs)では、既読のツリーに二つの画面用の設定を適用します。新しい商品が追加されてもキーごとに書式を登録する必要はありません。

```csharp
var fields = Fees.StructureFields;
var plain = new StructureStyle().WithTypeFormat<int>((n, c) => n.ToString("D2", c));
var style = plain
    .WithMember(fields.Prices.Source, new StructureItemStyle
    {
        CollectionDisplay = StructureCollectionDisplay.Entries
    }.WithKeyFormat<string>((key, _) => "商品" + key))
    .WithElement(fields.Prices.Source, new StructureItemStyle()
        .WithFormat<int>((n, c) => n.ToString("D4", c)))
    .WithElement(fields.Amounts.Source, new StructureItemStyle()
        .WithFormat<int>((n, c) => n.ToString("D3", c)));

var tree = Fees.StructureSchema.Read(new Fees(
    new() { ["A"] = 7 }, [8], 9, [], new([]), new([])));
var summary = tree.ForDisplay(plain);
var details = tree.ForDisplay(style);
```

`summary` で 07、08、09 と表示する値が、`details` では商品 A の値 0007、料金 008、合計 09 になります。値の書式は個々の `WithPath`、`WithElement`、型の設定の順で優先します。キーの書式を `WithElement` にも指定した場合は、繰り返しの `WithMember` より優先します。左右の書式は `StructureSide.Before` と `StructureSide.After` で変えられます。

`WithElement` はルートの型と、そこから繰り返しに至るメンバー ID の並びで対象を決めます。`fields.Current.Amounts.Source` の設定は同じ型の `fields.Previous.Amounts.Source` に及びません。要素がグループの場合、その中の各値に同じ書式が伝わることもありません。別の繰り返しの内側を指定すると例外になります。特定の明細の一部分だけを変える場合は、実際の要素の位置で `WithPath` を指定してください。
