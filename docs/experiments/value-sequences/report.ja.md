# SEM-PERF-09　ValueCollections で重複を保ったまま検索する

**整列済みの値を繰り返し検索する用途には、`IValueSequence<T>` と `IReadOnlyList<T>` を実装する型が成立する。** 注文・ログ・商品コード・動画・順位表で同じ API を使えた。次に採用を検討する単位は、重複を保持する整列済みの列と、規則が既知の整数列を作るファクトリー。新しい公開インターフェースと 1.x への追加は保留する。

[#61 の測定モデル](../semantic-collections/report.ja.md) から「順序」「同値範囲」「生成式」を取り出した。[共通方針第9版](../../../policy/development.md) を含む main `b652783` が基準。[#58](https://github.com/Immutive/Immutive/issues/58)・[#17](https://github.com/Immutive/Immutive/issues/17)・[#18](https://github.com/Immutive/Immutive/issues/18) の隔離実験で、製品への組み込み、配布、公開契約の変更はない。以下の新しい名前はすべてこの実験内に限る。

## 使う側から見た契約

`ValueSortedSequence<T>.FromSorted` は入力の順序を検査し、同値の要素をすべて保持する。`LowerBound` は指定の順序でキーに先行する要素数、`UpperBound` はそれに同値の要素数を加えた位置。両者の差は該当件数になる。

```csharp
decimal[] totals = [9.99m, 10m, 10.00m, 12.50m];
var orders = ValueSortedSequence<decimal>.FromSorted(totals);
int first = orders.LowerBound(10m);
int end = orders.UpperBound(10m);
var matches = orders.Slice(first, end - first);
Console.WriteLine(matches.Count); // 2
```

`Progression` は初項・公差・項数を指定する整数の等差数列。返り値は同じ整列型。等間隔性は内部表現を選ぶ根拠で、呼び出し側が編集後まで仮定できる型契約には含めない。

```csharp
var frames = ValueSortedSequence.Progression(start: 0, step: 24, count: 5);
var edited = frames.SetItem(2, 50);
Console.WriteLine(frames[2]); // 48
Console.WriteLine(edited[2]); // 50
```

| [実行例](DomainCases.cs) | 同じ操作で確認した結果 | 利用側に残した判断 |
|---|---|---|
| 受注金額 `decimal` | 10 と 10.00 を 2 件保持。順序を壊す 11 への更新を拒否 | 通貨、端数、合計や件数の集計 |
| 分散ログ `DateTimeOffset` | UTC と +02:00 の同一瞬間を 2 件抽出。元のオフセットを保持。1 tick 後は 0 件 | 日付の区切り、重複排除、表示時刻 |
| 商品カタログ `string` | 大小文字を無視した A1 と a1 の両方を元の表記で取得 | 同一品とみなす比較規則と表示名 |
| 動画のキーフレーム `int` | 24 刻みの 48 を 50 に移動。新版で 48 の検索結果は 0 件 | フレームレート、秒への換算、編集許可 |
| 降順の得点表 `int` | 91 点の 2 人が同率 2 位、75 点は 4 位 | 同率の次を 3 位とするか 4 位とするか |

名前は `ValueSortedSequence<T>` とした。`Sorted` は比較器に従う順序、`Sequence` は位置と重複を保つことを示す。`FromSorted` は順序違反を拒否し、入力を並べ替えない。`Progression` は数値の生成規則を伝え、確率分布や定数列という解釈を避ける。先の `Axis`、補間、単位、非負制約はこの型の責務に含めない。

## どの契約を使うか

[製品のインターフェース](../../../products/ValueCollections/src/Immutive.ValueCollections/Interfaces.cs) と [API 契約](../../../products/ValueCollections/docs/ja/api.md) を参照し、[試作型](ValueSortedSequence.cs) から配布済み 1.0.2 を直接参照した。

| 選択肢 | 判定 |
|---|---|
| `IValueSequence<T>` ＋ `IReadOnlyList<T>` | **採用候補**。前者は値コレクションとしての契約と ElementComparer、後者は件数と添字参照を提供する。整列の保証は検証経路を管理できる型に限定する |
| `IValueList<T>` | 任意の位置への挿入、追加、置換を許す。順序違反時に拒否する今回の更新とは異なる。通常のリストに戻したい時は明示的に ToValueArray / ToValueList へ変換する |
| `IValueSortedSet<T>` | 同値の観測が 1 件になり、同率人数を復元できない。順序を等価性に含めない集合の意味とも異なる |
| 新規 `IValueSortedSequence<T>` | 外部実装を受け入れる必要が生じた時に再検討。今は 2 表現を共通の型で返せる。任意の実装から検証を省ける根拠は得られない |
| `ValueArray<T>` と拡張メソッド | 単発処理や検証済みの配列を局所で管理できる処理に推奨。任意の列にも整列前提の検索を呼べるリスクを、検証とスコープ管理で抑える必要がある |

### 安全性、等価性、互換性

- `FromSorted` は配列をコピーし、それ以外は列挙結果を私有して隣接対を検査する。既知の同じ型・同じ比較器の場合だけ再利用する。[Interop.cs](Interop.cs) では順序比較器を公開する仮のインターフェースが Count=0 と申告しつつ [3, 1, 2] を返した。構築は失敗し、入力を整列した後の 3 要素は保持できた。外部の Count や整列の自己申告は使わない。要素の深いコピー、並行変更時の一貫性を保証しない。
- 比較器には安定した全順序と `Compare(a,b) == 0 ⇔ Equals(a,b)` を要求する。既定の文字列順は Ordinal。配列やリストへの変換・両 Builder で ElementComparer の同一参照を確認。Builder の変更後は再検査が必要。大文字・小文字を無視する `Contains` と LINQ の既定 `Contains` の結果は異なり得る。
- **修正した反例。** 大小文字を無視する ValueArray に "A" だけを入れて取り込むと、順序だけが Ordinal になり、"a" が二分探索では偽、IValueSequence 経由では真になった。1 件なので隣接検査は機能しない。[既存規則](../../../products/ValueCollections/src/Immutive.ValueCollections/Sorting.cs) に合わせ、独自の等価比較に対応する順序比較がなければ NotSupportedException とした。両方を指定しても任意のコードの整合性を証明できない。隣接対と検索中の同順位衝突を検査し、それ以外は利用側の前提として残す。
- 等価性の候補は同じ整列型の、同じ T、要素の並び、順序・等価比較器の参照同一性。単点 [5] でも 6 の LowerBound は昇順 1、降順 0 となるため順序規則を含めた。格納列と生成列は同じ値になり得る。双方向の比較、推移性、ハッシュ一致、HashSet での同一視を確認。ValueArray と整列型は両方向で異なり、リストに明示変換後はリスト同士として比較できる。これは既存の Set の等価性を変更しない。
- `Slice` は格納配列を共有し、短い部分列が元の大配列を保持し得る。整数の生成列は初項を更新するだけでよい。`SetItem` は最大 2 組の隣接対を再検査し、新しい格納列を作る。古い値は保持する。非常に長い生成列の配列化には .NET の配列長・メモリ上限がある。
- 整数の初項・公差・項数は Int32。公差 0、負の件数、末項の範囲外を拒否する。積、差、絶対値は Int64 で計算する。等差数列の両端が範囲内なら途中も範囲内。`int.MinValue` の公差と `int.MaxValue` 件の列でも全件展開せず境界検索と切り出しを確認した。`double` の格納列は .NET の比較規則に従い NaN も受け入れる。有限性を要求する用途は別の検査が必要。浮動小数点の生成規則は [#61](../semantic-collections/report.ja.md) の丸めと単調性の検討を要する。

## 費用の比較

[比較コード](Bench.cs)・[全 174 条件、3,906 標本](results.csv)。2026-12-24 UTC、主実装 `85803a6`、Debian 13 x64、Xeon Platinum 8573C の仮想環境、SDK 11.0.101、.NET 10.0.16 Release、CPU 2 に固定。数値は整数の合成入力で、5 分野の実データの速度には外挿しない。

- `observed` は `4 × floor(i / 3)` の値を持つ重複列。通常の int 配列を私有コピーした後に順序を検査する。`recipe` は `(start, step, count) = (0, 4, n)` の生成規則を全実装が持つ。両条件の検索キーは `Random(83)` で 1,024 件を選び、半数は節点、残り半数は節点に 1 を加えた値とする。順位は線形走査と照合し、同値検索、更新後と旧版の全要素も比較する。
- `ValueArray` は 1.0.2 に所有権を移した配列と int 専用の手書き二分探索。外部の別名を残さない。`ArrayComparer` は同じ配列上で比較器と同順位の整合性検査を使う手書きの検索。`Stored` は FromSorted、`Progression` は整数生成式。recipe では ValueArray が生成した配列を直接移管できる一方、Stored の外部入力経路は生成した配列をもう一度コピーする。`FixedStep` は今回の非負の小さなキーと固定刻み専用の算術式で参考扱い。
- [#61 と同じ計測器](../semantic-collections/Measure.cs) で予熱・校正後に実装順を交替・巡回。別プロセス 2 回 × 12 ラウンドの中央値。保持は 2 回 × 3 標本の生存インスタンスを用いた GC 前後差の概算。CSV 末尾の 4 列は反復数、ns、スレッド割当 B、保持 B。各標本を `|` 区切りで保存し、同値は 1 値にまとめる。比は同一ラウンドごとの対照時間 ÷ 対象時間の中央値。角括弧は第 1・第 3 四分位数。

### 構築後の LowerBound（ns、割当 0 B）

| 入力 | 件数 | ValueArray | ArrayComparer | Stored | Progression |
|---|---:|---:|---:|---:|---:|
| observed | 64 | 13.67 | 32.95 | 35.01 | — |
| observed | 4,096 | 65.81 | 86.39 | 98.08 | — |
| observed | 65,536 | 104.07 | 134.11 | 141.42 | — |
| recipe | 64 | 17.78 | 37.78 | 42.52 | 6.77 |
| recipe | 4,096 | 66.76 | 89.03 | 96.94 | 6.77 |
| recipe | 65,536 | 106.06 | 132.59 | 142.18 | 6.67 |

65,536 件の recipe で Progression は 6.67 [6.55, 6.75] ns、ValueArray 比 15.91 [15.73, 16.65] 倍。2 回のプロセス中央値は 6.67 と 6.64 ns。生成規則がわかれば手書きでも FixedStep 2.38 ns を得られる。既知の規則を再利用できることが利点である。

observed で Stored は ValueArray 比 0.74 [0.71, 0.75] 倍、ArrayComparer 比 0.94 [0.88, 0.97] 倍。比較器の参照が既定と一致する場合に JIT が既定の呼び出しを認識できるようにした。変更前 [4ba4458](https://github.com/Immutive/Immutive/commit/4ba44583241a072af827b93306fda55c0fe5f9b57f1d66768d2cb0f8784f4266) と同じ条件で、65,536 件の Stored は検索 155.49 → 141.42 ns、構築 460 → 282 µs。別プロセスでの前後比較であり、GC やホストの変動も含む。順序違反、同順位の衝突、独自比較器の検査は残した。

### 65,536 件での構築・運用

| 入力・実装 | 構築 µs | 構築＋64 検索 µs | 保持 B | 1 点更新 µs | 等価比較 µs | 構築＋初回ハッシュ µs |
|---|---:|---:|---:|---:|---:|---:|
| observed ValueArray | 128 | 145 | 262,205 | 27.4 | 9.82 | 809 |
| observed Stored | 282 | 267 | 262,221 | 65.9 | 9.76 | 680 |
| recipe ValueArray | 67.5 | 66.4 | 262,205 | 44.1 | 9.79 | 749 |
| recipe Stored | 291 | 285 | 262,224 | 54.3 | 10.18 | 710 |
| recipe Progression | 0.039 | 0.345 | 48 | 69.5 | 0.0082 | 431 |

- 保存する int の値領域は 4n = 262,144 B。規則だけなら O(1) で、構築も 48 B 割当。生成列の境界検索は符号をそろえた整数の割り算で O(1)、格納列は O(log n)。構築と 64 検索の合計は独立した測定であり、別々の中央値は足し合わせない。
- 各回の先頭を −1 に変更し、全要素を保持する配列に戻す費用は O(n)。Progression でも 262,224 B の割当。頻繁な変更には適さない。
- 等価比較は別々に構築した同値の 2 オブジェクトを使用。配列同士は Span の SequenceEqual、生成列同士は長さと、存在する最初の 2 項までで決まる。格納列と生成列の比較と初回ハッシュは同値性を合わせるため O(n)。キャッシュしたハッシュの取得は約 3 ns。ハッシュが 0 ならこの試作では再計算する。各型のハッシュ値そのものの一致を異なる等価性の単位に要求しない。
- **静的な型で探索の費用が変わる。** recipe の末尾検索は Progression のインスタンス Contains で 9.13 ns。同じオブジェクトを `IValueSequence<int>` として渡すと、配布済みの [Contains 拡張](../../../products/ValueCollections/src/Immutive.ValueCollections/ValueCollectionExtensions.cs) は線形走査のため 486 µs、40 B 割当。順序を前提とする処理の引数には検証済みの整列型を保つ。既存の拡張メソッドには変更を加えていない。

## 互換性の検査と残件

| 検査 | 結果 |
|---|---|
| [Oracle](Oracle.cs) | 96,375 件一致、1,290 件の拒否を確認。長さ 0〜4 の全 242 列を両方向込みで検査。整数生成は 210 条件で広い型の反復加算と照合。検索は線形走査、更新は変更後の並びと標準ソートを比較 |
| [Interop](Interop.cs) | 43 件成功。比較器、等価性、別名、外部実装、変換、Builder、列挙、異常系を検査 |
| [Program](Program.cs) の MISUSE | IValueList と IValueSortedSet への暗黙変換は CS0266、任意位置への Insert と未検証の IValueSequence からの LowerBound は CS1061。通常ビルドは警告・エラーとも 0 |
| Coverlet.Console 6.0.4 | 引数なしの検査で ValueSortedSequence.cs は 104/104 行、110/110 分岐。依存 DLL を除き計測器・失敗報告等を含む Sequences 全体は 299/393 行、201/320 分岐。性能測定には計装しない |

### Analyzer の境界

別プロジェクトに [試作型](ValueSortedSequence.cs) をリンクし、Immutive.ValueCollections 1.0.2 と [Immutive.Immutability 1.0.0](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0) の実パッケージで確認した。net10.0、ImplicitUsings 有効、既定重大度、次の例は診断を確認するために意図的にビルドを失敗させる。

```csharp
using Immutive.Immutability;
using Immutive.ValueCollections;

[Immutable] sealed record Ordered(ValueSortedSequence<int> Data); // IMM002
[Immutable] sealed record General(IValueSequence<int> Data);      // 警告なし
[Immutable] sealed record Standard(ValueArray<int> Data);        // 警告なし

static class Probe
{
    static void Verify(ValueSortedSequence<int> a, ValueSortedSequence<int> b, ValueArray<int> array)
    {
        IValueSequence<int> x = a, y = b;
        _ = x == y;                        // VC001
        _ = a == b;                        // VC001
        _ = a.Equals(b);                   // 診断なし
        _ = array == new ValueArray<int>([1, 2]); // 診断なし
        a.SetItem(0, 1);                   // 診断なし
        array.SetItem(0, 1);               // VC002
        a.Slice(0, 1);                     // 診断なし
        x.ToValueArray();                  // VC003
    }
}
```

4 エラー・1 警告で、該当する 5 行を外した対照は 0 件。既知の基底型の無警告を独自の実装や整列性の証明には使えない。外部の試作型の更新結果の破棄も現行の診断対象に含まれない。製品に実装したときの Analyzer の振る舞いは別途検証が必要。

## 判断

1. **汎用 API としての実現性はある。** 整列順と重複の保持を 1 型で表現できた。新規インターフェースは、外部実装間で守る必要がある契約と、信頼できる生成経路を具体化してから検討する。表現ごとの公開型も今は不要。
2. **既存製品への採用は保留。** 実測した格納列は局所的に管理できる ValueArray と手書き検索に対する速度面の利点がない。数列を規則から生成できる利用先では、共通型のまま低コストで検索できる。一方、値等価性とハッシュの維持、編集、基底インターフェース経由の性能には費用がある。
3. **再開条件。** 複数の実利用先で整列保証を API 境界を越えて渡す要求があり、比較器・更新・ハッシュの費用を含めても価値がある場合に、値の等価性の単位と型名、演算子、診断対象をレビューする。次に既存 1.x とのソース・バイナリ互換性、netstandard2.0、別 OS・CPU、実データでの再測定を行う。今回の結果から製品採用、対応環境・診断の拡大は決めない。

## 再現

リポジトリのルートから Linux で実行する。既存の [Release 照合](../semantic-collections/fetch-vc.py) とロックファイルを使う。CPU 番号は利用できるものを選ぶ。先に引数なしで結果を検証し、測定は独立したプロセスで実行する。

```sh
cd docs/experiments/value-sequences
work=$(mktemp -d)
python3 ../semantic-collections/fetch-vc.py "$work/feed"
dotnet restore --source "$work/feed" --packages "$work/packages" --locked-mode
dotnet build -c Release --no-restore -warnaserror
dll=bin/Release/net10.0/Sequences.dll
dotnet "$dll"
export DOTNET_TieredCompilation=0 DOTNET_gcServer=0
taskset -c 2 dotnet "$dll" 12 "$work/run1.csv"
taskset -c 2 dotnet "$dll" 12 "$work/run2.csv"
python3 ../semantic-collections/summarize.py "$work/run1.csv" "$work/run2.csv" > "$work/results.csv"
```

コンパイル負例は別途 `dotnet build -c Release --no-restore -p:DefineConstants=MISUSE` で確認する。計測コードの変更はなく、最終版では計測後に相互運用の検査を 6 件追加した。カバレッジの再現には通常ビルドの後に `DOTNET_ROLL_FORWARD=Major coverlet "$dll" --target dotnet --targetargs "$dll" --include '[Sequences]*' --include-test-assembly --format cobertura -o "$work/coverage.xml"` を使う。
