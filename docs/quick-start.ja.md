# 最初の比較を試す

[English](quick-start.md) ・ [ガイド一覧](README.ja.md)

単価が 100 円から 50 円に変わった見積もりを比べます。使うのは **配布版 v0.3.0** と .NET 10 または 11 の SDK です。

## パッケージを追加する

空の作業フォルダーに `packages` フォルダーを作ります。[Immutive.StructuralView.0.3.0.nupkg](https://github.com/Immutive/StructuralView/releases/download/v0.3.0/Immutive.StructuralView.0.3.0.nupkg) をダウンロードし、展開せずに `packages` に置きます。作業フォルダーで次を実行します。

```sh
dotnet new console --name FirstView --no-restore
dotnet package add Immutive.StructuralView --project FirstView --version 0.3.0 --source ./packages
```

## 単価を選んで比べる

`FirstView/Program.cs` を次の内容に置き換え、同じ作業フォルダーから実行します。

```csharp
using Immutive.StructuralView;

var price = Quote.StructureFields.UnitPrice;
var view = Quote.StructureSchema.Select(price);
var result = view.Compare(new Quote(100), new Quote(50));
var change = result.Changes.Single();
Console.WriteLine($"{change.Before?.Value} → {change.After?.Value}");

[GenerateStructureSchema("quote")]
public sealed record Quote(int UnitPrice);
```

```sh
dotnet run --project FirstView -c Release --no-restore
```

```text
100 → 50
```

`Quote` に付けた属性から、生成器が型付きの項目を作ります。`Select` で単価を選び、`Compare` で変更前後の値を比べました。変更が 1 件と分かっているので `Single()` で取り出せます。

同じ単価の見積もりなら変更は 0 件です。最後の 2 行を `Console.WriteLine(result.Changes.Count());` に替え、二つの単価を同じにすると確認できます。

## 次に試すこと

- [配布版で明細を ID で追い、帳票に出す](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/package-usage.ja.md) ・ [配布版の全ガイド](https://github.com/Immutive/StructuralView/blob/v0.3.0/docs/README.ja.md)
- [開発版の Playground で明細を並べ替えた例を見る](https://immutive.github.io/StructuralView/ja/playground/?case=48&value=50) ・ [開発版の手順](package-usage.ja.md)
