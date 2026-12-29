# 高額かつ延滞の注文を数えるには、どの明細を読み直す必要があるか

分野ごとに書くのは [行の型と C# の条件](Playground/Examples.cs)。何を覚えておくか、後から何を知りたいかを [呼び出し側](Playground/Program.cs) で選ぶ。受注と設備の両方で同じ仕組みを試した。

## 動かす

このディレクトリで .NET 10 SDK を使う。10.0.405 で確認した。SDK 同梱の Roslyn と、同じコミットの `products/Purity` のソースを直接参照する。試作用のビルドで、製品のプロジェクトは変更しない。

```sh
dotnet run --project Playground -c Release
dotnet run --project Playground -c Release -- --demo orders.html
DOTNET_TieredCompilation=0 dotnet run --project Playground -c Release -- --bench
```

`orders.html` を開き、初期状態のまま「正確な件数」「1件以上か」「3件以上か」を順に選ぶ。原本の再読が 2 → 1 → 0 行に変わる。「正確な件数」に戻して延滞を 5 件にすると、期限内の 1 行を使う。各行を押して変えてもよい。2分野で6行の全 4,096 配置を C# で実行し、答えと実際に読んだ行が一致した記録を使う。再生成時は別のファイル名を指定する。

## 開発者が選ぶもの

```csharp
using static OrdersIndex;

// 高額と延滞を数え、延滞の先頭を探せるようにしておく。
var book = new Plan<Order>(Rules, count: [Large, Late], first: [Late], trackGroups: true);
var rows = book.Capture([
    new(12_000, 2, false), new(5_000, 0, false), new(12_000, 0, false),
    new(5_000, 2, false), new(12_000, 0, false), new(5_000, 0, false)]);

var question = book.Compare(Both, Large, Late);
var bounds = question.Range(rows.Detach());   // (0, 2) 原本を持たない要約
var any = rows.AtLeast(question, 1);         // はい。1行読んで1〜2件に絞った
var exact = rows.Ask(book.Prepare(Both));    // 2行読んで1件に確定
var paid = rows.Set(0, rows[0] with { Paid = true });
// rows.First(Late) は 0 のまま。paid.First(Late) は 3（0始まり）。
```

高額は1万円以上、延滞は期限を過ぎて未払い。両方の件数は保存していない。実行時に選べる質問はコンパイル済みの条件に限る。新しい C# 式を足すには再生成が必要。

## 何を導いたか

- [#342](https://github.com/Immutive/Immutive/issues/342) [生成器](Compiler/Classifier.cs) は Purity で検査後、独立した `int` と `bool` のみの読み取り専用レコード、整数と定数の比較、論理演算、同じ行を渡す判定に限定する。比較の真偽は整数の境界で区切った区間内で一定。受注は 2⁶⁵ 入力を 36 区画で調べ、10条件に対して可能な真偽の組は6通り。型付きの条件、代表行、分類関数を生成する。上限は16項目、16条件、4,096区画。生成物は `Playground/obj/generated/Compiler/Classifier/` にある。非対応例は `dotnet build Playground -c Release -p:DefineConstants=NEGATIVE` が7件の OBS001 で失敗することで確認できる。
- [#343](https://github.com/Immutive/Immutive/issues/343) [件数](Playground/Basis.cs) は各分類の行数に対する一次式。総数を既知とし正確な整数演算で独立な式を選ぶ。高額・延滞・どちらか一方だけの件数から、両方は `(Large + Late - One) / 2`。常に求まる式がなければ、既知の件数を変えない整数の差を正負に分け、答えが異なる2入力を作る。任意の長さで行を独立に選べる場合の結論で、特定の集計値では答えが決まることもある。
- [#344](https://github.com/Immutive/Immutive/issues/344) [位置](Playground/Positions.cs) は条件ごとのビット列か、共有した分類番号を保持する。置換時に正しい旧行・新行を読めても、他の行を再読できない場合、位置条件の真偽が C 通りなら N 行で Cᴺ 状態が必要。2列の最初に異なる場所で真偽が分かれる条件を選び、共通の前半をその条件が偽の行に置換すれば先頭が分かれる。[小規模検査](Playground/PositionProof.cs) も参照。件数だけなら1条件につき N+1 状態で済む。
- [#346](https://github.com/Immutive/Immutive/issues/346) [後からの照会](Playground/Later.cs) は `book.Derive(Both).Read(rows.Detach())` で試せる。件数だけ、位置索引だけ、両方、不足の4通り。この例では不足で結果は `null`。位置索引から復元できるグループ別件数を式に加える。先頭の番号だけを公開するつもりでも、内部索引にはそれ以上の情報がある。要約をアクセス制御には使えない。最大32グループ、反例の展開は片側4,096行まで。
- [#347](https://github.com/Immutive/Immutive/issues/347) [正確な件数](Playground/Probe.cs) は位置索引で区別できるグループの部分集合を列挙する。`trackGroups` は各グループの件数と木の各部分にあるグループを記録する。読む側の寄与を件数から除き、残り全体に使える式がある候補から再読行数が最小のものを選ぶ。最大8グループ。グループ単位の選択と常に成立する加算式に限った最小性。実行時間の最小化はしていない。
- [#348](https://github.com/Immutive/Immutive/issues/348) [何件以上か](Playground/Threshold.cs) は総数 N と指定した2条件の件数 a, b を使う。両方に当たる行数を x とすると4区分の件数は N−a−b+x、a−x、b−x、x。実現不能な区分を0に固定し、各区分で新しい条件が必ず真か、真になり得るかを分類から求める。最小・最大はそれぞれ x の端点で達成できる。途中の全整数が実現できる保証はない。読んだ行を除くたびに上下限を更新し、判断が確定した時点で止める。

## 計測の読み方

[計測](Playground/Measure.cs) は100万行、ウォームアップ後5バッチの中央値と同じバッチのスレッド割当量。原本は初回に全件を読み、木にコピーする。置換では旧版と変更経路以外を共有する。`payload` は件数、ビット列、検索用の集約値の論理的なバイト数。総数、原本、参照、オブジェクト管理領域、計画や一時配列を含むヒープ総量は表さない。

この例では10件数を4カウンターに減らせたが、全件数の復元は配列から読むより遅い。10個の位置条件の共有は行あたり10ビットを3ビットに減らす一方、先頭検索が遅くなった。散らばった1万行の再読では、連続配列の手書き全走査が勝った。初回構築、更新、照会は別々に測る。詳細は各 Issue を参照。
