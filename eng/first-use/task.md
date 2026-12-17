# 初めての注文アプリ

[English](task.en.md)

.NET 10 以上の空のコンソールアプリで、`Immutive.StructuralView` の生成機能を使います。
入力を変更せず、型付きの選択を保存し、もう一度復元して使える例を書いてください。保存した文字列はライブラリの標準の復元機能で読めること、標準の保存機能で書いた文字列も読み取れることが条件です。

- `[GenerateStructureSchema("trial")]` を付けた公開レコード `Order(Line[] Lines)` と公開レコード `Line(int Id, decimal? UnitPrice)` を宣言します。`Id` が明細の照合キーです。
- 名前空間は付けずに `public static class Review` と、次の二つの公開静的メソッドを実装します。
- `string Save(int id)` は明細 ID で単価だけを選んだ設定を返します。
- `(int Count, decimal? Price, StructureValueStatus Status) Read(string saved, Order before, Order after)` は設定を復元し、比較の変更件数、変更後の単価、取得状態を返します。単価未入力と明細の欠損を区別します。

プログラムの起動処理とテストは別に用意します。提出するのは上記の宣言と必要な using を含む `Answer.cs` のみです。手元でコンパイルする前の初稿を残してください。参照した資料と、迷った点も記録してください。
