# SEM-PERF-01　配列を渡した後の書き換えを検出できるか

**移管前に作った別名から書く誤りを、限定した C# のコードで検出できた。** 分岐や外部の処理を含むと未判定が多く、一般の所有権を保証する機能としての採用は見送る。[計画 #6](https://github.com/Immutive/Immutive/issues/6#issuecomment-8035101283) の配列に絞った初回実験。[設定の保存例 #18](https://github.com/Immutive/Immutive/issues/18#issuecomment-8047152688) では引き続き通常のコピーを使う。

```csharp
var a = new int[8];
var b = a;
var v = ValueArray<int>.UnsafeMoveFrom(ref a);
b[7] = 5;  // 移管後の書き込み。v[7] まで 0 から 5 に変わる
```

[契約](../../../products/ValueCollections/docs/ja/api.md#外部ストレージの所有権を移管する)に従えば、`a` は空に置き換わるが `b` は渡した配列を指し続ける。`b` を別の新しい配列に代入し直してから書けば元の配列は変わらない。書き込み可能な別名からの読み取りや再移管も今回の違反に含めた。書き換えの有無と契約違反は区別する。

## 切片の追試（2026-12-27、[#18](https://github.com/Immutive/Immutive/issues/18)）

**移管後に元配列の一部へ書き込む誤りを、同じメソッド内で位置と長さが分かる場合に検出できた。** 先行84例のうち、コピーと結果が異なる34例で検出は13件から14件、未判定は21件から20件になった。変化は `b.AsSpan(0)` の1件。製品の診断は変更していない。

```csharp
var a = new int[4];
var s = a.AsSpan(2, 1);
var v = ValueArray<int>.UnsafeMoveFrom(ref a);
s[0] = 7;  // v[2] が 0 から 7 に変わる。コピーした対照では 0 のまま。
```

切片の添字はその切片の長さで検査し、移管したかどうかは配列全体で共有する。移管前に書き終える場合と、移管後に別配列を `s` に代入してから書く場合は違反を報告しない。分岐の片側でしか代入し直さない場合は未判定とする。切片同士の重なりを推定する必要はない。

| [実行例](Program.cs) | 正常と判定 | 違反を検出 | 未判定 | 対象外 | コピーとの差が出た例のうち検出 |
|---|---:|---:|---:|---:|---:|
| 先行84例の追試 | 40 | 16 | 27 | 1 | 14 / 34 |
| 追加16例 | 6 | 4 | 6 | 0 | 3 / 8 |

追加例は Span、Memory、入れ子の切片で移管前後・再代入・分岐を比較し、空、読み取り、Range、可変位置も検査した。確定違反は式の位置も一致し、正常対照46件への誤警告は0件。移管後の読み取りは値が変わらなくても契約違反になる。範囲外の開始位置・長さ・子切片・添字は例外になるため、別の4例で静的に未判定を確認した。未判定は許可を意味しない。

Windows x64、SDK 11.0.101、.NET 11.0.1、C# 12。固定した1.0.2と、隔離コピーで参照を [1.1.0](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.0) に変更して復元した結果を比較した。Roslyn 5.12 で両版、4.8 で1.1.0の100行の出力が一致。既存診断0件、コンパイラーの CS1701 は初回と同じ。

同じ84メソッドで解析費を比較した。1.1.0、Roslyn 5.12、CPU 4 に固定、階層型コンパイルと Server GC を無効化。変更前は [先行実装](https://github.com/Immutive/Immutive/tree/5cb9e66340bd3ced578c02541f7139997644706b4467e13e169ef139d0203515/docs/experiments/ownership)、変更後は同じ入力に今回の [Inspection.cs](Inspection.cs) を使い `slice` の期待値と位置だけ変更。実行順を交替し各4プロセス、各3回準備後10回、計40回ずつ。中央値 2.96 → 2.29 ms、p95 5.45 → 4.37 ms、範囲 1.58〜8.22 → 1.53〜6.77 ms。プロセスごとに時間の優劣が変わる。割当は毎回 734,544 → 738,472 B。IDE の待ち時間は未測定。

## 初回の対象と実行結果

[局所解析](Inspection.cs) は配布 DLL から取得した `ValueArray<T>.UnsafeMoveFrom` の定義と呼び出し先をシンボルで照合する。Roslyn の制御フローグラフ上で、引数の bool が真と偽の両方を実行し、同じ条件を何度使っても結果が変わらないことを利用する。新規配列ごとに領域を分け、代入や一部の Span・Memory 変換で同じ領域を共有する。移管成功後は受け渡した領域を消費済みとし、ref 元の変数に空の領域を割り当てる。変更の可能性がある別名の最後の使用が移管前なら許す。

対象はコンパイル可能な同期 static メソッド、bool 引数一つ、int または double の新規配列、正の長さと範囲内の定数添字、既定の比較器、局所代入、単純な分岐と移管後の一要素の返却。C# の安全な実行、対象パッケージとランタイムを前提にする。配列要素の深い不変性、任意の変換や外部関数、並行変更までは証明しない。長さ 4,096 文字を超えるメソッドや未対応の処理は未判定にする。

[テスト](Program.cs) は個別の 36 件と、要素型 2 通り、if と else の別名選択各 2 通り、再代入 3 通り、移管の前後 2 通りの直積 48 件。各メソッドに対し、入力をコピーしてから同じく変数を空にする対照も生成し、実際に両方をコンパイルして両条件で返却値を比較した。静的な期待分類と違反箇所の式も照合した。[全 84 件](cases.csv) は Roslyn 4.8.0 と 5.12.0 で一致。事前キャンセルも検査した。

| 結果 | 意味 | 件数 | 少なくとも片方の条件でコピーと結果が異なる件数 |
|---|---|---:|---:|
| Local | 両経路を解釈し、対象範囲で違反を認めない | 40 | 0 |
| Violation | 両経路で同じ箇所に確実な違反がある | 15 | 13 |
| Unknown | 判定が分かれる、または追跡できない | 28 | 21 |
| NotTarget | 別の型の同名メソッド | 1 | 0 |

- 旧領域の読み取りと二重移管は返却値が変わらない違反 2 件。限定した規則の確定違反 15 件は全件検出、指定した正常例への誤検出は 0 件。これは有限のケースでの確認である。
- 実際に結果が変わった 34 件のうち、確定診断にできたのは 13 件。片方だけ変わる 15 件、両方で変わるが切片・ヘルパー・フィールド・クロージャー・ループ・例外処理を含む 6 件は未判定。未判定を通過扱いにすると 21 件を見逃す。プール、ref ローカル、未知の呼び出しなどを含む残り 7 件も未判定。
- 同じ入力に配布済みの VC001〜003 を実行し、診断は 0 件。コンパイラーは .NET 10 用 DLL と .NET 11 の参照バージョンに対して CS1701 を出した。実行時に上記の結果を確認した。既存の診断・API は変更していない。

## 費用

[局所解析の計測](timing.csv) は既に取得した 84 メソッドの IOperation からグラフの作成、解析と期待分類の照合まで。Roslyn 5.12、準備 3 回後の 10 回で中央値 10.97 ms、範囲 5.17〜13.65 ms、同一スレッドの割当は毎回 734,544 B。共有環境での参考値。コンパイラーの起動、バインド、本番ビルドへの追加率、IDE の応答時間は未測定。

[配列の確定処理](Allocation.cs) は解析と別に測った。外部に別名を残さず、事前に用意した入力から同じ順序と値の `IReadOnlyList<T>` を得て元変数を空にし、全要素と件数を検査した。標準は `ImmutableArray.CreateRange` の結果をボックス化する。値等価性の差は測定対象外。1 回準備後、100 万を要素数（空の場合は 1）で割り、3〜256 回に収めた同一スレッドの平均割当。入力作成と検査を除く。[1 回目](allocations.csv)・[2 回目](allocations-2.csv) の別プロセスでの値を示す。

| 入力 | 標準コピー B | ValueArray コピー B | UnsafeMoveFrom B |
|---|---:|---:|---:|
| 空 | 24 | 40 | 40 |
| int 1,024 件 | 4,144 | 4,160 | 40 |
| double 100 万件 | 8,000,048 | 8,000,064〜8,005,504 | 40 |

double 100 万件ではコピー先の要素だけで 8,000,000 B。移管は既存の配列を保持するので追加の配列を省ける。元配列のメモリは引き続き必要。測定用の汎用コード自体は局所解析の対象外。手作業で独占を確認した場合と同じ API を使い、解析導入による高速化は主張しない。

## 再現

main `d1ae5fe` を基にした隔離実験。Debian 13 x64、Xeon Platinum 8573C、SDK 11.0.101、.NET 11.0.1。Roslyn は SDK 同梱版、動的コンパイルは C# 12。ValueCollections 1.0.2（Apache-2.0）は既存の [取得スクリプト](../semantic-collections/fetch-vc.py) で Release の SHA-256 と照合する。CPU 番号は環境に合わせる。

```sh
cd docs/experiments/ownership
work=$(mktemp -d)
python3 ../semantic-collections/fetch-vc.py "$work/feed"
dotnet restore --locked-mode --source "$work/feed"
dotnet build -c Release --no-restore -warnaserror
dll=bin/Release/net11.0/Ownership.dll
export DOTNET_PROCESSOR_COUNT=1 DOTNET_TieredCompilation=0
taskset -c 2 dotnet "$dll" measure "$work/timing.csv" > "$work/cases.csv"
# 初回の cases.csv は84件の記録。現行版は追試を含む100件の判定・違反位置・コピーとの差を自動照合する。
sed 's/^slice,Unknown,Unknown,2,$/slice,Violation,Violation,2,s[0]/' cases.csv > "$work/expected84.csv"
head -n 85 "$work/cases.csv" | diff -u "$work/expected84.csv" -
test "$(wc -l < "$work/cases.csv")" -eq 101
taskset -c 2 dotnet "$dll" allocations > "$work/allocations.csv"
```

Roslyn 4.8.0 では [Common](https://www.nuget.org/packages/Microsoft.CodeAnalysis.Common/4.8.0) と [CSharp](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp/4.8.0)（MIT）の lib/net7.0 にある二つの DLL を同じディレクトリに置く。`dotnet build -c Release --no-restore -p:RoslynHost=/absolute/path/to/dlls -o "$work/host48"` の後、`dotnet "$work/host48/Ownership.dll"` の標準出力を今回の `"$work/cases.csv"` と照合する。ランタイムは両方とも .NET 11。

## 採否と再評価

診断なしを移管許可に使わない。所有権を制御できないときはコピー、内部で構築できるときは既存の Builder を優先する。切片の追試後も、元の34例のうち20例で変更を検出できない。[設定・受注の比較用コード](../../../examples/ConfigurationEditor/SnapshotComparison.cs) はループを含み、今回の解析だけでは移管の前提を確認できない。実際の呼び出しで、外部に別名を残さない処理と流出する処理を区別でき、誤警告とビルド費を検査できるときに任意診断を再評価する。セット・辞書、実プロジェクトでのコンパイル費、[既存の調査](https://github.com/Immutive/Immutive/issues/6#issuecomment-8035101283) で挙げた MeticulousAnalyzer の構造体コピー制限や TedToolkit のリソース寿命診断との実行比較は未実施。
