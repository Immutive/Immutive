# Immutive.Memoization

[English](README.md)

不変な入力に対する同期計算の結果を、関数や一致条件、保持期間を取り違えずに再利用できます。

## 一致条件を選ぶ

同じ文書を再び開くと解析結果を再利用できます。同じ内容でも別のレコードなら再計算します。編集を続ける間は同じメモを使います。

```csharp
using Immutive.Memoization;

var original = new Document("one\ntwo");
var reload = original with { Text = new string(original.Text.AsSpan()) };
var documents = Memoize.ByIdentity<Document, Report>(d => Analyze(d.Text));
var first = documents.Get(original);
Console.WriteLine(ReferenceEquals(first, documents.Get(original))); // True
Console.WriteLine(ReferenceEquals(first, documents.Get(reload)));   // False

var texts = Memoize.ByValue<string, Report>(Analyze, StringComparer.Ordinal, capacity: 32);
Console.WriteLine(ReferenceEquals(texts.Get(original.Text), texts.Get(reload.Text))); // True

static Report Analyze(string text)
{
    int lines = 0;
    foreach (var line in text.AsSpan().EnumerateLines()) lines++;
    return new Report(lines);
}

sealed record Document(string Text);
sealed record Report(int Lines);
```

後半は文字列だけで結果が決まるため、同じ内容を読み直したときも結果を共有できます。計算と不変の設定の組ごとにメモを作ります。`Get(key)` には別の計算を渡せません。規則が変わる場合は別のメモを使うか、結果を左右する設定をすべてキーに含めます。

| 作成方法 | 一致条件 | 保持のしかた |
|---|---|---|
| `ByIdentity` | null でない同一参照。型独自の等価判定を使わない | 弱参照テーブルでキーの生存中に結果を関連付ける。結果からキーへの逆参照だけでは両者は生き残らない。件数の上限なし |
| `ByValue` | 値型を含む null でないキーを指定の比較器で照合 | 最大 `capacity` 件を強参照し、挿入が古い順に除く。ヒットしても順序は変わらない。バイト数や計算中の件数は制限しない |

メモは関数とそのキャプチャを保持します。クロージャ、履歴、呼び出し側が持つ結果からキーが生き残ることがあります。利用期間が終わればメモを手放します。GC の回収時期は保証しません。null の引数では `ArgumentNullException`、正でない上限では `ArgumentOutOfRangeException` が発生します。結果は null も値型も保存できます。

## 開発版を試す

[プロジェクト](src/Immutive.Memoization/Immutive.Memoization.csproj)を直接参照します。パッケージ、生成器、他の Immutive 製品は不要です。指定版の .NET 11 SDK と .NET 10・11 のランタイム、Python 3 を用意し、このディレクトリから[使用例](samples/Program.cs)と[契約試験](tests/Contracts.cs)を実行します。

```sh
python3 eng/ci.py
```

価格の木では子の計算にも同じメモを使います。原版から別々に編集し、原版に戻ると合計は 140、130、150、140 セント、追加計算は順に 4、2、2、0 ノードです。変更しなかった部分の参照が同じなので、前版を渡す必要はありません。ノードの合計が親や位置に依存しないことが前提です。値型を毎回ボックス化すると別の参照になり、再利用できません。訪問回数は単一スレッドの検証用に数えます。上の文書を再読込した結果は 2 行です。

## 安全に使い、失敗から回復する

- 深く不変な入力、決定的で繰り返しや並行実行が安全な関数、共有してよい結果を利用側で用意します。レコードの `with` でも内部の可変オブジェクトは共有されるため、先に不変な値に写します。配列を返すと利用側の書き換えで次の結果も壊れます。不変な値を返し、時計、変化するカルチャ、可変なキャプチャへの依存を避けます。これらは自動判定されません。
- 等しいキーなら失敗を含め観測結果が一致する必要があります。例えば double の既定の等価判定は正負のゼロを同一視します。符号が重要ならビット表現をキーにします。比較器は等価判定とハッシュが安定して整合し、並行動作でき、ブロック、例外、メモへの再入がないものを使います。
- 同時に結果が見つからないと、ロックの外で複数回計算できます。保存中の結果があれば成功した競合呼び出しもその値を返します。追い出された後は再び別の結果を保存できます。例外や取消はその呼び出しに伝わり、失敗は保存されません。別の呼び出しは独立に成功でき、結果がなければ次回に再試行します。一度だけの副作用や破棄が必要な結果には使えません。
- 同一スレッドで同じメモの計算中のキーに再入すると `InvalidOperationException` が発生します。別キーは計算できます。スレッドをまたぐ循環、再帰の深さ、非同期の完了は検出しません。`Task` を返すと後から失敗してもそのオブジェクト自体が保存されるため、同期の結果だけを使います。

## 費用を判断する

実際の履歴とヒット率で、省ける処理と検索、競合、割当、生存メモリを比べます。[#566 の比較](https://github.com/Immutive/Immutive/issues/566)では長さの取得だけなら 100% ヒットしても遅くなりました。64 文字を 16 回走査する単一スレッドで参照方式が有利になる境界は .NET 10 で 25〜50%、.NET 11 で 10〜25% の間でした。研究版で観測した値であり、用途ごとに変わります。多数の版を残すと大きな結果とその参照先が生き残るため、計算が軽い場合や安全に共有できない場合は直接計算します。
