# Immutive.Interning

[English](README.md)

小数の桁の違いを保ちながら、指定した範囲で同じ構造のレコードとその子を共有できます。

## まとめて取り込む

入力された金額の桁を保つ必要がある場合も、別の商品コードで同じ価格を共有できます。[モデルのプロジェクト](sample/Models/Models.csproj)に次の型を定義します。

```csharp
using Immutive.Interning;

namespace Catalog;

[Internable]
public sealed partial record Price(string Currency, decimal Amount);

[Internable]
public sealed partial record Quote(string Code, Price Price);
```

コンパイルしたモデルを参照する[アプリ](sample/Program.cs)から、構築済みの値を共有します。戻り値を使います。

```csharp
using Catalog;
using Immutive.Interning;

var batch = InterningContext.CreateStrong();
var a = batch.Intern(new Quote("A", new Price("USD", 1.00m)));
var b = batch.Intern(new Quote("B", new Price("USD", 1.00m)));
var c = batch.Intern(a with { Price = new Price("USD", 1.0m) });
Console.WriteLine(ReferenceEquals(a.Price, b.Price)); // True
Console.WriteLine(a == c);                           // True
Console.WriteLine(ReferenceEquals(a, c));             // False
```

後から増えた項目も含め、位置指定の全項目を照合します。レコード本来の等価性、コンストラクター、検証、保存形式は変えません。`new` や `with` だけでは共有されません。

例えば、同じ価格を持つ別の入力を取り込んでも、入力の参照は変わりません。共有した価格を使うには、返されたレコードを保存します。

```csharp
var input = new Quote("D", new Price("USD", 1.00m));
_ = batch.Intern(input);
Console.WriteLine(ReferenceEquals(a.Price, input.Price));  // False
var shared = batch.Intern(input);
Console.WriteLine(ReferenceEquals(a.Price, shared.Price)); // True
```

戻り値を捨てても、強参照の表には代表を登録できます。事前登録だけが目的なら、上のように `_ =` で意図を示せます。

## 保持期間を選ぶ

- `CreateStrong()` はコンテキストの生存中すべての代表を保持します。件数上限がないので、取込1回など短い範囲で使います。
- `CreateWeak()` は他から参照されなくなった代表の回収を許します。親が生きていれば子も残ります。回収済みの項目は自動走査か `Trim()` まで残ることがあります。どちらも生きている代表は追い出しません。Trim は GC を強制しません。
- 参照の一致で構造の一致を判定できるのは、同じコンテキストが返した生存中の代表同士だけです。新しいコンテキストは別の範囲です。取り込んだ子をその範囲で揃えてから親を照合し、必要なら親をコピーします。並行呼び出しも表を共有します。
- 変更検出には別途版番号を使います。A → B → A で最初の参照が戻ることがあります。[Memoization](../Memoization/README.ja.md) は計算結果を保存します。弱い代表をキーとする計算は回収後に再び実行され得ます。

## 対応するモデルと診断

トップレベルの public または internal の sealed partial 位置指定 record class を1か所で宣言します。引数は1つ以上、基底リスト、追加メンバー、型パラメーターは使えません。位置指定の引数に修飾子や属性を付けません。子も同じコンパイル単位で同じ条件を満たす必要があります。利用アプリは別のアセンブリにできます。

対象は `int`、`long`、`bool`、Ordinal で比較する文字列、ビットで比べる `float` と `double`、4語すべてを比べる `decimal`、対応する子のレコードです。文字列と子には null を使えます。子の順序を保ちます。循環、64階層超、展開すると4,096回を超えるレコードの訪問は拒否します。同じ子を複数の経路から訪問することがあります。

- **INTERN001** は未対応の構造を拒否します。可変の入力を先に不変の値に写します。隠れた状態や独自の処理が必要な型は共有対象から外します。未対応の構造にはコードを生成しません。
- **INTERN002** は想定外の部分宣言や手動実装を検出します。競合する宣言を取り除きます。CS0311 が出る場合はモデル側で生成器を参照しているか確認し、解析器を有効にします。
- 同じ構造で置き換えられる値にだけ使います。参照に意味がある実体や永続化、資源所有型は対象外です。外部からの観測の同等性は型の構造だけで判断できません。手動実装、診断の無効化、反射や unsafe による書き換えは保証外です。生成用インターフェイスと decimal の補助メソッドはアセンブリをまたぐ呼び出しに使います。

[編集中の検査](https://github.com/Immutive/Immutive/tree/95fb2b0007e75c496f5fcc84108eae933a0004baba047d65d351ce74027d3611/docs/experiments/interning/reevaluation/report.ja.md)で Neovim と roslyn-language-server の組合せは訂正後に診断が消えました。csharp-ls 0.30.0 では訂正後も CS0311 が残りました。エディタで診断が残る場合は `dotnet build` でも確認してください。

## ソースから試す

.NET 10・11 向けの開発版です。[Models.csproj](sample/Models/Models.csproj) のプロジェクト参照2つを利用先に合わせて指定します。生成器と解析器はビルド時だけ使います。他の Immutive 製品は不要です。指定の SDK と両ランタイム、Python 3 を用意し、このディレクトリから実行します。

```sh
python3 eng/ci.py
```

[コンパイル試験](compiler/Program.cs)では未対応型と編集後の診断、[実行時試験](tests/Program.cs)では衝突、入れ子の取込、並行動作、GC を確認します。

## 共有が役立つ条件

[#314 の比較](https://github.com/Immutive/Immutive/issues/314)で価格の8版を保持すると、共有なしで約377 KB、強参照で159 KB、型別の集合で144 KBでした。すでに子を共有した小規模な編集では強参照で49 KBから71 KBに増えました。合成負荷での観測値です。正しい型別実装が速い場合もあります。再出現の頻度、寿命、割当、検索費用を用途ごとに確認します。構築後に渡すため、最初の生成費は残ります。
