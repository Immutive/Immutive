# [#527](https://github.com/Immutive/Immutive/issues/527)　汎用の計算に関数を渡す場合の検証

## 対象

次の例は明細の選別と金額の計算で異なる関数を渡す。これまで認めていた直接の `Apply<T,R>(T input, Func<T,R> f) => f(input)` に加え、引数を別の検査済みヘルパーや即時に実行する LINQ へ渡す場合を調べた。この例は追加の契約試験であり、通常メソッド調査の件数には加えない。

```csharp
using System;
using System.Collections.Immutable;
using System.Linq;
using Immutive.Purity;

readonly record struct Line(int Count, int Price);

static class Rules
{
    static ImmutableArray<R> Project<T, R>(ImmutableArray<T> items, Func<T, bool> keep, Func<T, R> select) =>
        items.IsDefault ? ImmutableArray<R>.Empty : items.Where(keep).Select(select).ToImmutableArray();

    [Pure] static ImmutableArray<int> Invoice(ImmutableArray<Line> items, int minimum) =>
        Project(items, line => line.Count > minimum, line => line.Count * line.Price);
}
```

## 保証の範囲

- 同じコンパイルのジェネリックヘルパーは型引数の中身に依存しない範囲で本体を検査する。要素に使える未確定の型は、今検査しているメソッド自身の型引数に限定する。コールバックの宣言と実際の引数は別々に調べる。
- 関数を呼び出すか、別の検査対象に引き渡す場合にも、呼び出すたびに具体的な型と関数を確かめる。一度検査したヘルパーをもう一度使うときも、その場で渡した関数を再検査する。
- 渡す関数はインラインのラムダ式、同じコンパイルで完全に署名が一致する非ジェネリックな静的メソッド、または上記の条件が付いた関数引数を直接利用する。対象は同期的な実行に限定し、遅延した列挙、関数の保存、書き換え、変更可能なキャプチャ、任意のデリゲートや外部のメソッドグループは対象外。
- ヘルパーに `[Pure]` を付けた場合も、検査対象外のコードが渡す関数や任意の型引数を保証しない。呼び出し側の検査が必要。値を渡す操作の検査から、その値を自由に比較したり複製したりできることは導けない。

## 変更前と反例

基点 `fe6c2f92666805a117f5f9e5e8b0037570445f3f3f3c801b0583fb8b3acdbe5a` の Purity beta.9 の隔離コピーに `tests/Contracts/Conditional.cs` の最初のケース（上記）を追加した。診断なしという期待に対し、実測は次の警告だった。

```text
PURE003: Cannot verify Rules.Invoice -> Rules.Project -> ImmutableArray.IsDefault (external implementation unavailable in this compilation)
```

条件付きの要素型と関数の受け渡しを検査する変更を加えると、同じケースでは診断なし。末尾の乗算を除算に変更してゼロの可能性を残すと PURE002、個数の判定に時計を混ぜると PURE001。関数を差し替えて同じヘルパーを呼ぶ試験でも、2回目に混ぜた可変状態を検出した。可変配列の型引数、関数の保存や上書き、索引付きの投影、比較処理が不明な最小値の計算は受理しない。

既存の確認項目では、関数の転送と静的メソッドグループを利用する計3件で、実装の検査に成功する場合の期待値を PURE003 から診断なしに変更した。標準ライブラリと同名の自作関数でも宣言された型引数を検査できるようになった。時計に依存する `Enumerable.Any<T>` は PURE001、常に例外を投げる `ImmutableList.Create<T>` は PURE002 を期待し、同名だからという理由で受理しない。

## 追試

製品候補の `products/Purity` から実行する。上記のケースと関連する反例は `Conditional.Run` にある。既存のテストにも上記の変更を反映した。必要な SDK とパッケージの準備は同ディレクトリの README.ja.md を参照。

```sh
dotnet build tests/Contracts -f net10.0 -m:1 --disable-build-servers -c Release
dotnet tests/Contracts/bin/Release/net10.0/Contracts.dll
```

実行例 `examples/InvoiceRules` は同じ処理を使い、既定の配列や複数の明細にも対応させた。手元で検証した候補の nupkg だけを置いたディレクトリの絶対パスを `feed` に指定する。

```sh
dotnet restore examples/InvoiceRules --source "$feed" -p:NuGetAudit=false
dotnet run --project examples/InvoiceRules --no-restore -c Release
```

この実行例では `180, 100` と `0` の2行になる。明細の単価を `Environment.TickCount` に置き換えると PURE001 が出る。

## 単独変更の結果

上記基点に関数とクエリの検査変更だけを加え、.NET SDK 11.0.101、net10.0、Release の隔離コピーで対象の5組を実行した。コンパイル時の警告とエラーは0件。実パッケージと統合版は全体の検証記録を参照。

```text
PASS Purity sequence contracts (150 cases)
PASS Purity collection contracts (90 cases)
PASS Purity conditional calls (55 cases)
PASS Purity generic contracts (49 cases)
PASS Purity generic expansion (40 cases)
```
