# Immutive.PrefixSums

[English](README.md)

過去の記録を訂正すると、途中の残高が最初に限度を超える位置を検索できます。訂正前の記録も引き続き使えます。[#552](https://github.com/Immutive/Immutive/issues/552) で検証する .NET 10 向けのローカル試作で、依存パッケージはありません。

## 訂正を試す

```csharp
using System;
using Immutive.PrefixSums;

var stock = PrefixSumIndex.Create([8, -9, 5]);
Console.WriteLine(stock.IndexOfFirstOutside(0, 10)); // 1
var revised = stock.SetItem(1, -3);
Console.WriteLine(revised.IndexOfFirstOutside(0, 10)); // -1
Console.WriteLine(revised.Total); // 10

var ledger = PrefixSumIndex.Create([500, -800, 600]);
Console.WriteLine(ledger.IndexOfFirstOutside(-200, Int128.MaxValue)); // 1
Console.WriteLine(ledger.SetItem(0, 600).CheckedSum()); // 400
```

最初の在庫は最終的に4個残りますが、2件目の出庫でいったん負になります。出庫数を3個に訂正すると最終在庫は上限ちょうどの10個です。後半はセント単位の入出金で、200セントの貸越を許します。単位、順序、初期残高の扱い、上下限は呼び出し側が選びます。

## 保証範囲

- `Create(ReadOnlySpan<long>)` は O(n) の時間と領域で値を複製します。構築中は入力を変更しないでください。構築後は複数のスレッドが同時に読み、独立に訂正できます。
- `Count` は総件数です。添字と `SetItem` は0始まりで時間は O(log n)、範囲外では `ArgumentOutOfRangeException` になります。1件の訂正で複製するのは最大32件のブロックとその経路で、追加領域は O(log n) です。旧版を保有している間は対応するデータも残ります。
- `IndexOfFirstOutside(minimum, maximum)` は各記録を**足した後**の残高を調べます。上下限と同じ値は許します。最初に範囲外になった位置を O(log n) で返します。違反がなければ空列も含めて O(1) で -1 を返します。下限が上限を超える指定は `ArgumentException` になります。
- `Total` は正確な `Int128` の合計です。`CheckedSum()` は `long` の合計で、順に加算して途中で一度でも符号付き64ビット整数の範囲を超えたら `OverflowException` になります。どちらも O(1) で空列は0です。`[long.MaxValue, 1, -1]` は最後の合計が収まっても `CheckedSum()` で例外になります。
- 追加・削除・並べ替えには再構築が必要です。別のコレクションの追跡、C# の呼び出しの自動置換、decimal の丸めは対象外です。短い列、1回だけの利用、冒頭で違反が判明する場合は単純な走査のほうが安く済むことがあります。

## ローカルで実行する

.NET 10 SDK でこのディレクトリからパッケージと利用側を作ります。最後のコマンドの前に、上の例を利用側の `Program.cs` に貼り付けます。

```sh
dotnet pack src -c Release -o artifacts/feed -p:NuGetAudit=false
dotnet new console -o artifacts/Demo --framework net10.0 --no-restore
dotnet add artifacts/Demo package Immutive.PrefixSums --version 0.1.0-alpha.1 --source artifacts/feed
dotnet run --project artifacts/Demo --no-restore
```

リポジトリでは空のキャッシュと新しいプロジェクトからの検査も自動実行できます。Python 3.10 以上を使用します。任意の計測は他のビルドを止めて新しい出力先を指定してください。

```sh
python3 run.py
python3 run.py --measure artifacts/recheck.csv
```

[実験記録](results.ja.md) に入力条件、初期費用の回収目安、保持量、未対応の条件をまとめています。
