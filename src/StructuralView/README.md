# Immutive.StructuralView 0.3.0-alpha.1

.NET 10 以降で、注文などのデータから必要な項目を選び、値の取得・比較・表示を行います。ライブラリと C# 14 用のソース生成器が含まれます。

1. `using Immutive.StructuralView;` を追加し、注文モデルに `[GenerateStructureSchema("orders")]` を付けます。
2. `Order.StructureFields` から項目を選び、`Order.StructureSchema.Select(...)` で比較対象を決めます。
3. `Read(order)` で一つの注文を読み、`Compare(before, after)` で二つの注文を比較できます。

[開発版の利用例](https://github.com/Immutive/StructuralView/blob/main/README.md) ・ [属性を使わない定義](https://github.com/Immutive/StructuralView/blob/main/docs/views.md) ・ [配布版 v0.2.0 の導入手順](https://github.com/Immutive/StructuralView/blob/v0.2.0/README.md)
