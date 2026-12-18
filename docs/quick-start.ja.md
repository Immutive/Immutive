# 最初の比較を試す

[English](quick-start.md) ・ [ガイド一覧](README.ja.md)

単価が 100 円から 50 円に変わった見積もりを比べます。使うのは **配布版 v0.4.0** と .NET 10 または 11 の SDK です。

## パッケージを追加する

空のフォルダーでコンソールアプリを作り、[NuGet.org から StructuralView](https://www.nuget.org/packages/Immutive.StructuralView/0.4.0) を追加します。ソース生成器も一緒に入ります。

```sh
dotnet new console --name FirstView --no-restore
dotnet package add Immutive.StructuralView --project FirstView --version 0.4.0 --source https://api.nuget.org/v3/index.json
```

手元のファイルを使う場合は、[Immutive.StructuralView.0.4.0.nupkg](https://github.com/Immutive/StructuralView/releases/download/v0.4.0/Immutive.StructuralView.0.4.0.nupkg) を `./packages` に保存し、`--source` の後ろの URL を `./packages` に替えてください。

## 単価を選んで比べる

レコードに `[GenerateStructureSchema("quote")]` を付けると、項目を指定する `Quote.StructureFields` と、見積もりを読んだり比較したりする `Quote.StructureSchema` が生成されます。`FirstView/Program.cs` を次の内容に置き換えます。

```csharp
using Immutive.StructuralView;

var price = Quote.StructureFields.UnitPrice;
var schema = Quote.StructureSchema.Select(price);
var before = new Quote(100, 2);
var after = before with { UnitPrice = 50 };
var result = schema.Compare(before, after);
var change = result.Changes.Single();
Console.WriteLine($"{change.Before?.Value} → {change.After?.Value}");

[GenerateStructureSchema("quote")]
public sealed record Quote(int UnitPrice, int Quantity);
```

```sh
dotnet run --project FirstView -c Release --no-restore
```

```text
100 → 50
```

`Select` で単価だけを選び、`Compare` で変更前後の値を比べました。変更は 1 件なので `Single()` で取り出せます。見積もりが一つなら、[単価の読み取り、実行時の項目指定、小計の追加](first-schema.ja.md)を試せます。

同じ単価の見積もりなら変更は 0 件です。最後の 2 行を `Console.WriteLine(result.Changes.Count());` に替え、二つの単価を同じにすると確認できます。

## 次に試すこと

- [明細を ID で追い、帳票に出す](package-usage.ja.md) ・ [v0.3.0 からの更新](compatibility.ja.md#v030-から更新する)
- [Playground で明細を並べ替えた例を見る](https://immutive.github.io/StructuralView/ja/playground/?case=48&value=50)
