# Immutive.StructuralView 0.2.0

.NET 10 以降で、注文などのデータから必要な項目を選び、値の取得・比較・表示を行います。ライブラリと C# 14 用のソース生成器が含まれます。

1. `using Immutive.StructuralView;` を追加し、注文モデルに `[GenerateStructureSchema("orders")]` を付けます。
2. `Order.StructureFields` から項目を選び、`Order.StructureSchema.Select(...)` で比較対象を決めます。
3. `Read(order)` で一つの注文を読み、`Compare(before, after)` で二つの注文を比較できます。

[注文の実行例と導入手順](https://github.com/Immutive/StructuralView/blob/v0.2.0/README.md) ・ [v0.1.0 からの移行](https://github.com/Immutive/StructuralView/blob/v0.2.0/docs/upgrade-0.2.md) ・ [属性を使わない定義](https://github.com/Immutive/StructuralView/blob/v0.2.0/docs/views.md)
