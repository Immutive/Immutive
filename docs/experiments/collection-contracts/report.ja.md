# 整列した列を実装に依存せず検索するための契約と配布単位

[調査 #618](https://github.com/Immutive/Immutive/issues/618) ・ [開発版への適用 #620](https://github.com/Immutive/Immutive/issues/620) ・ [基準の main](https://github.com/Immutive/Immutive/tree/6864bd2e3d2e92508dc19bc4c79582ea3383c536c4324786c09f6dc645b90389)

**案Aを段階的に採用する。** 読み手が共通して必要とする順序と検索の契約を独立させる。生成方法、保持方法、変更の可否は実装に残す。既存の ValueCollections 1.x は移動も複製もしない。下記の3案の配置実験は、将来値の契約も置いた場合を含む比較用の模型である。今回の実装に値の契約は含めない。

## 利用側から決める境界

時刻の列が生成式から実測値に替わった後も、検索関数を作り直さずに使いたい。降順の得点は同点の全員を数えたい。[CountInRange](sample/Queries/Search.cs) は端点を列の比較順に揃え、上側境界から下側境界を引く。線形走査を契約で要求せず、実装が境界の求め方を選べる。

|参照先|引き受ける責務|含めない保証|
|---|---|---|
|.NET の IReadOnlyList&lt;T&gt;|添字・個数・列挙を読む|原本の安定性、比較順、境界|
|[Immutive.Collections.Abstractions](src/Immutive.Collections.Abstractions/ISortedSequence.cs)（netstandard2.0）|ISortedSequence&lt;T&gt; の安定した位置・列挙・全前順序と両境界。ISteppedSequence は有限 double の生成規則と符号付き刻みを追加|等価性・ハッシュ、全要素の深い不変性、外部実装の正しさ、計算量、変更操作|
|[Immutive.SemanticCollections](src/Immutive.SemanticCollections)（.NET 10・11）|有限 double の生成列とコピー済みの保存列。検査、切出し、補正、数値順で渡す閉区間|単位や得点制度など個別の規則、内容による等価性|
|[ValueCollections](../../../products/ValueCollections/README.ja.md) 1.x|コレクションの型ごとの値等価性・ハッシュ、比較器、生成・永続的な更新|要素が並んでいるというだけでの単調性や刻み|

計算 DLL → 共通契約 ← SemanticCollections。両製品を利用するアプリが必要なら ValueCollections も参照する。共通契約と SemanticCollections は別々のビルド単位とし、既存の製品枠内で扱う。両方とも IsPackable=false。単独の参照が可能であることと、正式版の配布・採番は別に判断する。

- [基本試験と例](data/basic.txt) では各実行版で926列を照合し、977件の不正な操作を拒否。時刻を補正すると最初の位置が5から4へ、[1, 1.0625] 内は1件から0件へ移る。降順の得点60～72は3件で、60だけなら2件。旧 Axes の生成・保持費の検討は [#270 の再評価](https://github.com/Immutive/Immutive/blob/9712c6e6dbc1eed5a916d216dce96f38e64cb4d7e5a9cdac71944ffc3c8e1c69/docs/experiments/semantic-collections/revisit/report.ja.md) を参照。今回増えた境界と利用側を評価した。
- [利用側への組込み](replay/Program.cs) では実際の 1.1.3 の ValueArray&lt;int&gt; を[アプリ側で一度検査](replay/CheckedScores.cs)。同じ計算 DLL が降順得点、実測時刻、生成時刻を3件、3件、2件と返した。逆順を拒否してから訂正。得点の121通りが線形計算と一致した。計算 DLL の参照は共通契約と netstandard のみ（[記録](data/replay.txt)）。この適合例は任意の IValueList の内容を信用するものではない。
- [ビルド試験](data/negative.txt) では契約だけでの計算が成功し、具象型への直接依存は CS0234。補正後は必ず StoredSequence に戻すため、刻みを残す代入、Step の参照、刻みを要求する引数は CS0029、CS1061、CS1503。添字と境界へ直せば通る。重複の許可は更新規則とし、現時点で重複がないという理由で一意性の型を与えない。

### 既存の型をどこまで共通化するか

[値のインターフェース群](../../../products/ValueCollections/src/Immutive.ValueCollections/Interfaces.cs) と [特化した操作](../../../products/ValueCollections/src/Immutive.ValueCollections/SpecializedCollections.cs) を読み手の必要性で分けた。表の分類は別々のパッケージを作る提案ではない。

|型|保持する規則と、今回の読取契約との関係|
|---|---|
|IValueCollection、IValueSequence|内容等価の宣言と要素の等価比較器。比較器の同一性が関与する。列挙順があっても整列済みとは限らない。|
|IValueList、IValueStack、IValueQueue、IValueDeque|操作する位置と更新結果が異なる。任意位置の読出しや両境界を一律に追加しない。|
|IValueSet、IValueSortedSet、[IValueMultiSet](../../../products/ValueCollections/src/Immutive.ValueCollections/ValueMultiSet.cs)|要素の一意性や多重度が意味を持つ。ソート済み集合では比較の零と等価性が一致する。検索時の同順位にはこの制限を置かない。|
|IValueDictionary、IValueSortedDictionary、IValueOrderedDictionary|キーと値の等価性を区別する。キーによる整列と、対応に順序があることは区別する。|
|[IValueLookup](../../../products/ValueCollections/src/Immutive.ValueCollections/ValueLookup.cs)、IValueMultiMap|グループの読み方やキーから得る値集合が必要。単純な添字の境界だけでは表せない。|
|IValuePriorityQueue|優先度と同順位での取出し順も値の意味を持つ。境界検索を保証する型に置き換えない。|

既存契約のない処理には、まず標準の読取型と比較器をそのまま渡せるかを確認する。複数の実装が共通の位置・比較規則を保ち、実装を隠して境界検索を委ねる必要があるときに今回の型を使う。契約の実装者に新たな義務を追加する変更は破壊的になり得る。別の能力が必要なら、その能力を必要とする呼出しと、失う操作を区別する例から始める。

## 比較と見送りの条件

[配置試作](layout/report.ja.md) では比較器の異なる2つの計算を併用した。文字 b を大文字小文字を区別せず数えると3件、Ordinal の同順位は1件。検索の同順位を値等価に転用すると答えが変わる。

|案|両方を使う計算の依存数と DLL 合計|具象実装の参照なしで計算をビルド|基本アプリ全体の依存数|整列だけ 2.0、旧値側に上限あり|
|---|---:|---|---:|---|
|A 共通契約|1 / 3,072 B|可|6|NU1608|
|B 各製品の契約を個別に分離|2 / 5,120 B|可|7|成功|
|C 各製品の実装と同居|2 / 7,680 B|不可|5|成功|

- 各実行版で成功した11構成は計算 DLL を再コンパイルせず同じ結果。C でも実装内部の差し替えはできる。具象パッケージのない場所から参照できる利点が A/B にある。アプリ全体の数は計算側3パッケージを含む。片方だけを使う計算の契約 DLL は B の方が小さい。製品サイズの予測には使えない。
- A は新しい読取契約だけを小さく保てる間に採用する。別の契約に破壊的な変更が入ると、値側の [1, 2) と整列側の [2, 3) が衝突した。警告をエラーとするため復元失敗。上限なしでは成功。別々のメジャー更新や片側だけの追加依存が必要なら B を再検討する。実装と常に一緒に使う構築・更新には C が適している。
- [ValueCollections 移行試作](compat/report.ja.md) では公開済み 1.0.0 と 1.1.3 の利用 DLL が、15契約を全移動すると TypeLoadException。型転送で対象例の実行は回復した。一方、実装のファクトリに依存する CollectionBuilder を11契約から外すと IValueList 宛てのコレクション式は CS9174。公開済み分析器の検出も4件中2件に低下。型転送で基底の2契約だけを移すと式は成功したが、既存ラッパーに実装への参照が残り、検出は1件となった。移行に伴う作業は A と B に共通する。今回の検索は既存型への適合で足りる。複数の外部実装が値の更新規則まで共有する必要があり、適合では解決できない場合に、式と診断の移行を含む次メジャーを再評価する。
- [独立した反例試験](safety/report.ja.md) は各実行版で425列、8,644組の境界、105,419閉区間、2,554件の拒否を照合。降順で端点を逆にすると4件が −2 件になる。切出しの先頭から再生成すると丸めが変わる。虚偽の上側境界、借用入力の変化、比較器の変化はそれぞれ1件を0件にした。外部実装の宣言だけを根拠に Optimize で検査を省略したり、等価性を推定してキャッシュを共有したりしない。信頼境界では安定した間にコピーし、所有する側で順序を検査する。

## 範囲検索にかかる費用

[計測コード](replay/Program.cs) で、構築済みの昇順 double 列から閉区間の件数を調べた。生成列は刻み 0.25、保存列は整数除算 i / 3 による同点あり。配列は同じ値を保持して2回の二分探索を直接実行。具象側は SortedSequence.Range、契約側は端点を比較する汎用 CountInRange。配列は入力検査を省き、他の2つも端点の扱いが異なる。呼出し方式だけの差、またはパッケージ数の効果とは解釈できない。

257個の開始点で幅2を2,000回ずつ検索し、1バッチ514,000件。線形走査で求めた合計と各バッチを照合。順序を循環・反転し、6回の予熱後に18回測定した。各欄は1件あたりの中央値（ns）。比は各回で対応する契約側の時間を具象側で割った値の中央値。

|.NET|要素数|表現|配列|具象|契約|比|
|---|---:|---|---:|---:|---:|---:|
|10|1,024|生成|78.14|25.37|33.45|1.35|
|10|1,024|保存|80.19|214.27|210.42|0.99|
|10|65,536|生成|326.15|22.55|32.22|1.37|
|10|65,536|保存|337.78|456.40|429.78|0.95|
|11|1,024|生成|77.03|25.26|32.08|1.37|
|11|1,024|保存|71.36|244.57|248.02|1.04|
|11|65,536|生成|318.58|26.79|35.91|1.28|
|11|65,536|保存|333.31|452.92|457.78|1.00|

[.NET 10](data/timing-10.csv) と [.NET 11](data/timing-11.csv) の全432バッチでスレッド割当は0 B。生成列では逆算の効果が大きく、契約経由でも配列より短い一方、具象との比は1.28～1.37。保存列は0.95～1.04で、どちらも検査済み配列の直接検索に時間で劣った。各条件の比の最小値と最大値は1をまたぎ、保存列で小差の優劣を断定できない。境界の意味や実装の切替えを共通化したい計算には契約を使う。実装が決まっていて反復の費用が重要なら、生成列の Range や原本の安全性が別途分かっている場合の配列直接検索も比較に残す。

測定環境は共有された Linux x64（Debian 13、Xeon Platinum 8573C、CPU 上限は4コア相当）。論理 CPU 4 に固定し、階層コンパイルを無効にした。ブラウザー検査などと重なった初回の [生データ](data/loaded) では、同一条件の契約／具象の比が最大で 0.08～14.19（.NET 11、1,024点の生成列）まで振れた。他の検査が終わってから同じ100反復で[短い測定](data/short)を繰り返しても、0.06～22.71（.NET 10、1,024点の生成列）となった。そこで初回と短い測定は別に保存し、反復数を20倍にして全条件を測定し直した。100反復は下の time の後の引数を100に変更して再現できる。計測したのは同期処理のスレッド割当と経過時間。生成、アダプターの初期検査、列挙、補正、保持サイズ、並行負荷、AOT は今回の時間に含まない。

## 追試

この研究コミットをチェックアウトし、docs/experiments/collection-contracts で実行する。.NET SDK 11.0.101 と同じインストール先に 10.0.16 の参照パックと .NET 10.0.16 / 11.0.1 のランタイム、Python 3、curl、taskset を用意する。復元には NuGet、初回の互換試験には公開済み GitHub Release へのアクセスを使う。実験用パッケージは layout 内で生成し、ローカルでのみ使用する。

```sh
set -eu
(
  cd compat
  ulimit -c 0
  mkdir -p obj
  python3 replay.py > obj/result.txt
  diff -u observed.txt obj/result.txt
)
(
  cd layout
  dotnet build driver -c Release --disable-build-servers -m:1 -p:UseSharedCompilation=false
  python3 compare.py
)
for p in sample tests replay; do
  dotnet build "$p" -c Release -warnaserror --disable-build-servers -m:1 -p:UseSharedCompilation=false
done
mkdir -p obj
python3 negative.py > obj/negative.txt
diff -u data/negative.txt obj/negative.txt
for v in 10 11; do
  dotnet "tests/bin/Release/net$v.0/Tests.dll"
  dotnet "sample/bin/Release/net$v.0/Sample.dll"
done > obj/basic.txt
diff -u data/basic.txt obj/basic.txt
for v in 10 11; do
  dotnet "replay/bin/Release/net$v.0/Replay.dll"
done > obj/replay.txt
diff -u data/replay.txt obj/replay.txt
(
  cd safety
  dotnet build Safety.csproj --artifacts-path "$PWD/obj/verify" -c Release -warnaserror -m:1 --disable-build-servers -p:UseSharedCompilation=false
  for v in 10 11; do
    dotnet "obj/verify/bin/Safety/release_net$v.0/Safety.dll" > "obj/result-$v.txt"
    diff -u "result-$v.txt" "obj/result-$v.txt"
  done
)
for v in 10 11; do
  DOTNET_TieredCompilation=0 taskset -c 4 dotnet "replay/bin/Release/net$v.0/Replay.dll" time 2000 > "obj/timing-$v.csv"
done
python3 summary.py obj
python3 summary.py data
python3 summary.py data/loaded
python3 summary.py data/short
```

CPU 4 が使えない場合は利用可能な論理 CPU を指定する。時刻・実行版・診断の表示は環境に依存する。復元内容・入力の範囲と未検証項目は [配置](layout/report.ja.md)、[移行](compat/report.ja.md)、[安全性](safety/report.ja.md) の各記録を参照。
