[English](README.md) · [研究 #440](https://github.com/Immutive/Immutive/issues/440)

# 型や規則を伝えると、どこまで再計算を省けるか

工場の電力単価を30円から40円に変えると、日産は48,000本のまま、1本の電力費だけが0.075円から0.1円に変わる。速度を変えた場合は生産量を計算し直す。この切り分けを生成し、実際のエディターで手書き版と比較した。計算を省ける根拠が増えても、時間が短くなるかは入力次第だった。

## 書くものと生成するもの

[数式](Math/Formulas.cs)は `static partial class Formulas` に置く。係数を変えずに繰り返し解くなら不変な `ValueArray<double>` に入れて保持する。[実行例](Math/Program.cs)では 64×64 の係数 `first` と長さ64の右辺 `rhs` を用意して、呼び出し側で生成されたセッションを1つ持つ。

```csharp
// Math/Formulas.cs
public static Vector<double> Solve(ValueArray<double> a, int n, DenseVector b) =>
    DenseMatrix.OfColumnMajor(n,n,a).Solve(b);
```

```csharp
// Math/Program.cs
var auto = new Formulas.Auto();
var firstAnswer  = auto.Solve(first, 64, rhs[0]);
var secondAnswer = auto.Solve(first, 64, rhs[1]);
```

2回目は同じ行列の LU 分解を使い、新しい右辺に対する別の解を返す。どこで分解して保存するかは利用者が書く必要がない。数式8例のうち既定で2例（連立方程式・線形補間）、呼び出し中の変更がないと約束して `verifyArrays: true` を指定すると3例を認識。可変配列ならコピーと全ビットを毎回照合する。不変なら参照で判定できる。別の配列を渡せば内容が同じでも不変版はやり直す。

| 対象 | 自動で判断したこと | 試作に組み込んだ前提 |
|---|---|---|
| [Math.NET](Math/Generator/Recipes.cs) | Roslyn で呼び出すメソッド・引数の形・型を認識し、式ごとに再利用か元の呼び出しかを選択 | [LU と線形補間の実装](Math/Plans.cs)は手で用意。MathNet.Numerics 5.0.0、固定の実行環境。LU はマネージド版、並列度1、一辺1〜256、補間は2〜65,536点 |
| [ValueCollections](Product/Program.cs) | 普通の集合演算6か所を C# インターセプターで置換。実行時の型・比較規則・件数から探索方法を選択 | [選択肢](Product/Relations.cs)は既定の比較を使う `ValueSortedSet<int>` に限定。配列には重複があり得る。未知の列挙や独自比較なら元の処理 |
| [工場の計算](Factory/Generator/FactoryPlan.cs)と[編集](FactoryEditor/Program.cs) | 既存の式とコンストラクターから生産量に必要な6表、検証用の製品表、単価の検査と電力費の式を抽出。既存エディターの2か所に接続 | 不変の行を持つ確認済みの Model.cs と Calculation.cs の版に限定。結果の配列と工程は毎回新しく返す。検証を省く条件と速度表の照合に専用の規則がある |
| [明細](Delta/Invoice.cs) | 実際の Purity アナライザー、LINQ の記号、更新元の同一性、加算の上限から全走査・同一入力の再利用・1件差分を選択 | [実験用 Roslyn ホスト](Delta/Derive.cs)が固定形のソースを解析・コンパイル。`[Pure]` の付いた点数関数、`ValueList<int>`、既知の `SetItem` と `Sum` に限定 |

## 比較

[測定記録](results.txt)から抜粋。時間は1回当たりの µs、割当は通常 → 自動 → 手書きのバイト数。手書きは個別の入力や比較方法を知っている独立の実装。

| 条件 | 通常 | 自動 | 手書き | 割当 B |
|---|---:|---:|---:|---:|
| LU、可変配列、既定 | 156.09 | 142.90 | 9.01 | 67,632 → 67,632 → 608 |
| LU、可変配列、毎回照合 | 148.52 | 10.96 | 13.48 | 67,632 → 608 → 608 |
| LU、不変、右辺のみ変更 | 184.30 | 7.54 | 8.66 | 67,664 → 608 → 608 |
| 4,096件の集合に8〜9件が含まれるか | 154.92 | 0.802 | 0.675 | 78,024 → 0 → 0 |
| 工場の単価変更、計算のみ | 17.50 | 0.213 | 0.197 | 9,112 → 208 → 208 |
| 同じ種類の変更、履歴・検証・プレビュー込み | 47.80 | 17.58 | 17.75 | 18,636 → 9,732 → 9,732 |
| 100万件の1件更新、初回走査後 | 98,636 | 1.050 | 0.829 | 1,032 → 960 → 960 |

- 工場では単価変更時の全体検証を残すと5.27 µs。変更箇所だけ検証すると0.213 µs。単価と速度の混合32操作では速度を一度編集すると同じ速度表が再構築され、参照だけでは12回しか再利用できなかった。ID・機械・製品コード・速度の小数桁まで照合すれば24回。速度変更8回は再計算。入力エラー、取り消し、やり直しも照合した。Web 描画は計測外。
- 100万件の例ではリスト1つと合計を保持し、更新前後の2件分だけ点数を評価する。リスト更新・参照は木の高さに依存。別の2,048回の試験では差分1,955回、初回を含む走査94回。点数が int なら最大件数でも long に収まる。long に変えると途中のオーバーフローを否定できず、差分化を撤回して例外を維持した。外部の可変な料率への依存や純粋性の診断があれば元の処理。
- 係数が毎回変われば LU は172.25 → 185.68 µs。重複の多い32,768件で木の検索を強制すると630 → 3,350 µs。件数で元のハッシュ方式に戻すと別の測定で532 → 615 µs、容量指定の手書きは287 µs。可変配列の手書き版は処理中の変更がない前提を使う。安全に省略できても常に最速とは限らない。

## 追試

.NET SDK 10.0.405、ランタイム10.0.16、Linux x64、Python 3、NuGet 復元を使用。先頭2行だけで記録を再生できる。HTML をローカルで開き「次の操作」で日産と電力費を確認する。`taskset -c 1` は環境に合わせて変更または省略する。

```bash
cd docs/experiments/optimize-contracts
python3 -B report.py results.txt replay.html
set -e
for p in Delta Math Product Factory FactoryEditor
do
  dotnet build "$p" -c Release -m:1 -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false
  dotnet "$p/bin/Release/net10.0/$p.dll" --check
done
dotnet Delta/bin/Release/net10.0/Delta.dll --show --check
for p in Delta Math Product Factory FactoryEditor
do
  DOTNET_TieredCompilation=0 taskset -c 1 dotnet "$p/bin/Release/net10.0/$p.dll"
done > my-results.txt
python3 -B report.py my-results.txt mine.html
```

[計測](Measure.cs)は1回慣らした後、順序を入れ替えた7組の中央値。短い処理は同じ入力列を反復。RUN 行は条件、方式、1組の操作数、ns/回、計測スレッドの割当 B/回、結果の検査値、7組の時間。共有環境で小差の優劣は判定しない。新規セッションも JIT 後で、原則として入力構築を除く。割当は保持メモリとは異なる。1セッションは単一スレッド用、各対象で直近1件のみ保持する。明細の初回解析・コンパイルと JIT は別途4.775秒。

生成した C# は明細685 B、Math 2,542 B、集合2,729 B、工場1,828 B、編集2,554 B（工場分を含む）。共通の実装・既存の生成器を除く。ビルド時の生成結果は各 `obj/Release/net10.0/generated` にある。工場は上のビルドに `-p:FactoryReview=false` を付け、`Factory.dll --expect-raw` で元の処理への復帰を確認できる。

別ディレクトリに展開し、上の順に初回ビルドした壁時計時間は63.28 / 22.03 / 17.46 / 78.44 / 24.92秒。ローカルの NuGet キャッシュから復元し、先にビルドした依存先は再利用した。1回ずつの全体時間なので生成器単体の追加費用は分からない。

任意の NuGet 内部やアプリ全体に通用する最適化器は未検証。次は、編集元から「どの行が変わったか」を渡して速度表の再比較を減らすことと、初回費用を回収できない入力では保存を見送る判断を検証する。
