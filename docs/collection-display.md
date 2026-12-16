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
