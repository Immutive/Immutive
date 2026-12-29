# どの条件が変わったら、もう一度明細を確認する必要があるか

## 最短の根拠を失っても、結論が残るとき

このディレクトリで .NET 10 SDK を使う。別のファイル名で再生成できる。

```sh
dotnet run --project Playground -c Release -- --decisions decisions.html
dotnet run --project Playground -c Release -- --evidence
DOTNET_TieredCompilation=0 dotnet run --project Playground -c Release -- --evidence --bench
```

`decisions.html` を開く。高額・延滞・要確認がそろう注文が1件以上あるかを調べる。「緊急」は10万円以上で延滞・要確認の注文。緊急1件だけで答えは「あり」。緊急が消えても、4件中、高額・延滞・要確認が各3件なら、3条件のうちどれかを外せるのは最大3件。少なくとも1件は残る。

「3番を変更」と「1番を変更」を比べる。いずれも「緊急なし」から要確認を1つ外した例。集計だけだと0〜2件。3番はもともと期限内だったので、変更しても前の該当行が残る。1番は該当していたので、最後の1件を失った可能性がある。2番と3番を「見る」と「なし」に絞れる。

```csharp
using static BillsIndex;

var plan = new Plan<Bill>(Rules, count: [Large, Late, Flag, Urgent], first: []);
var rows = plan.Capture(DecisionCases.Initial);
var question = rows.Observe(Joint, atLeast: 1);
var proof = question.Explain(rows.Detach());
// proof.Explanations は Urgent または Large + Late + Flag
// proof.Risks は Urgent と、残りのうちどれか1つの組
bool risk = proof.MayChange(Urgent);           // false
var next = rows.Set(0, rows[0] with { Yen = 20_000 });
var check = proof.Check(next.Detach());        // Preserved

var watch = question.Track(next);
var a = watch.Set(2, next[2] with { Review = false }); // Yes == true
var b = watch.Set(0, next[0] with { Review = false }); // Yes == null
var after = b.Inspect(1).Inspect(2);                  // Yes == false
```

[業務コード](Playground/EvidenceModels.cs) は型と述語を定義する。生成器が各行で実現できる真偽の組を導き、[汎用部分](Playground/Observation.cs) がその組から次を求める。呼び出し側が総数、どの件数を使うか、質問と基準を選ぶ。式を追加したら再ビルドする。

- [#350](https://github.com/Immutive/Immutive/issues/350) 総数と質問を固定し、指定した件数のどれを残せば答えが確定するか全ての部分集合を調べる。1つでも外すと不足する根拠を、使う件数の少ない順に返す。最短が複数の場合もある。情報が足りないときは `proof.Example(false)` と `proof.Example(true)` で両端を実現する行を作る。中間の全整数が可能とは限らない。
- [#353](https://github.com/Immutive/Immutive/issues/353) 変わり得る項目以外を固定しても反対の答えが可能なら、その変更は要注意。これはどの根拠も少なくとも1項目が動き得る場合と一致する。`MayChange` は任意の置換が可能なときの予告。`Check` は同じ計画の新しい集計を比較し、根拠が無傷、値が変わっても同じ項目で証明、別の根拠で証明、反転、指定した集計では不足を区別する。新しい版の根拠は改めて `Explain` で得る。
- [#354](https://github.com/Immutive/Immutive/issues/354) `Track` 以降に編集・確認した位置だけを覚え、未確認の件数と行数で同じ問いを解く。再編集では既知の寄与だけを更新する。未確認の行は独立で、達成できる上下限に既知の該当数を足す。追加の位置集合は見た行数に応じて増える。最初から質問が決まっていれば `count` に `Joint` を加える方が単純である。

### 変更の規模しか分からない場合

[#358](https://github.com/Immutive/Immutive/issues/358) の [検査](Playground/EditDistanceChecks.cs) では、100万行中の該当件数が70万〜90万件で、質問は「50万件以上か」。1行の置換で該当件数は最大1件しか動かない。`proof.HoldsAfter(200_000)` は真。20万1件で結論を覆せる入力が初めて現れる。同じ20万1件を置換しても結論が残る入力もある。

上限は**根拠を得た版からの累計**を渡す。相違行数の上限を信頼できることが前提。変更ごとに同じ余裕を使い直してはいけない。`MinEditsToFlip` は元の判断が未確定なら0、全行を置換しても反対があり得なければ null。該当件数の最小値 L、最大値 H、基準 k のとき、真なら L−k+1、偽なら k−H 行で初めて反転し得る。両端を達成する入力を選び、その行数だけ該当と非該当を入れ替えればよい。

### 適用範囲と限界

1〜8件数に限定。[一般の計算](Playground/Evidence.cs) は行を1つずつ加え、同じ件数の組に到達したときは最小・最大と代表例を残す。各段の到達数を S、行分類数を C、件数の種類を F とすれば、各段で最大 S×C 回、最後に最大 S×2^F 回の更新。64行か計100万回の上限を超えたら `SearchLimit` で打ち切る。これと反例が実在する `Yes == null` は別の結果。

[大規模向けの計算](Playground/Box.cs) は、独立な真偽値の論理積（否定を含む）と、その中の特定の1組を表す任意の補助条件1つに対応する。分類からこの性質を検査できた場合だけ、補助条件で確定した行を引き、残りで各条件の不一致を可能な限り重ねるか分散させる。上下限の計算は O(F)、根拠の列挙は O(F × 2^F)。反例の行への展開は4,096行まで。一般の計算では未確認行数が変わるたびに表を作り直す。

固定長で各行を自由に選べることが前提。人の承認、期限、途中で一度でも違反したか、行間の制約を推定しない。未確定でも、指定外の集計や別の索引を使えば答えが出る場合がある。スナップショットの初回作成では原本を全件読む。

## 前回の例　高額かつ延滞の注文を数える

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
