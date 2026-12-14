# ベンチマーク

[English](README.md) · [計算量とメモリ](../docs/ja/complexity.md)

構築、参照、スナップショット更新、Builder、値等価性、ハッシュ、割り当て量、過去のスナップショットの保持を調べるための測定です。性能保証や回帰判定のしきい値は定めません。結果は CI の成果物と Issue・PR に保存し、履歴の測定表を現行仕様のドキュメントへ追加しません。

## 実行方法

リポジトリのルートで実行します。`global.json` が指定する SDK、Python 3、BenchmarkDotNet 0.15.8 を復元する際の NuGet 接続が必要です。SDK が `PATH` にない場合は `DOTNET_EXE` で実行ファイルを指定できます。

```sh
# 処理内容の一致、Release ビルド、検出、BDN の Dry 実行 2 ケースを確認
python3 benchmarks/run.py smoke

# 辞書 5 形式 × 同じ 16 件を更新する 3 方式、計 15 ケースを実測
python3 benchmarks/run.py measure --profile core --job short

# 保持メモリの推定。12 条件を個別プロセスで測定
python3 benchmarks/run.py retained

# OrderedDictionary のみ。BDN 24 ケースと保持メモリ 4 条件
python3 benchmarks/run.py measure --profile ordered --job short
python3 benchmarks/run.py retained --profile ordered

# 対象を絞り、BDN の既定の自動調整で測定
python3 benchmarks/run.py measure --profile construction --job default
```

追加パッケージが不要なプロジェクトでも、内容の一致を直接確認できます。

```sh
dotnet run --project benchmarks/Immutive.ValueCollections.Benchmarks -c Release -- --smoke
```

`smoke` は標準側と Value 側の結果、更新対象が実際に変更されること、元の内容と過去の Builder スナップショットが保持されることを検証します。処理時間は測定しません。BDN の `Dry` は生成プロジェクトのビルドと子プロセス実行を確認するためのもので、**Dry の時間・割り当て量は性能の根拠に使いません**。BDN の検証・子プロセスのビルド・実行が失敗した場合や、測定結果がない場合はコマンドが失敗します。

`Benchmarks` ワークフローは、関連するソースやベンチマークが変わる PR で smoke、1 つのプロファイルの ShortRun、保持メモリ測定を実行します。Ordered の格納実装、共通 Builder、Ordered 用 workload の変更では `ordered`、それ以外では `core` を選びます。全 PR で両方のマトリクスを実行しません。手動実行では対象と ShortRun／既定の自動調整を選択できます。通常の正しさの CI は別のワークフローです。共有 GitHub ランナーの ShortRun は観測値として扱い、誤差と警告を確認します。重要な比較は他の処理の少ないマシンで再測定してください。

## 測定の対象

| プロファイル | 測定する処理 |
| --- | --- |
| `core` | 4,096 件の辞書に対する既存値 16 件の変更と 1 つのスナップショット作成。標準 Builder／専有コピー、Value の単一更新反復、Value Builder を比較 |
| `construction` | Dictionary・Set・Array・List の直接構築と入力付き Builder からの構築。特殊コレクションは直接構築と逐次追加 Builder を比較 |
| `read` | Dictionary・Set の検索成功／失敗の混合、Array・List のインデックス参照、Dictionary の列挙 |
| `update` | 内容が変わる単一更新、または 16 件の一括更新。操作単位でクラス・カテゴリを分離 |
| `equality` | 独立に構築した同じ内容 4,096 件。標準の構造的な比較処理と Value の反復等価比較 |
| `first-use` | 値等価性の初回／反復比較、インスタンスの初回／キャッシュ済みハッシュ。初回測定の各反復前に新しいスナップショットを準備 |
| `specialized` | 標準の不変 Stack・Queue との比較。Deque・MultiMap・PriorityQueue は Builder と単一更新反復を比較 |
| `ordered` | 4,096 件に固定した OrderedDictionary。構築、検索成功／失敗の混合、位置参照、置換、中央への挿入・削除、16 件の Builder 更新、具体型の列挙、等価性、初回／キャッシュ済みハッシュ |

共通の構築・検索・単一更新は `N=32,4096` を使います。Builder、等価性、列挙、特殊コレクションは 4,096 件に固定します。ローカルで明示的に選べる `all` は実行ケースが大きく増えるため、通常の CI マトリクスには含めません。

さらに絞る場合は BDN を直接実行します。

```sh
dotnet run --project benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release -- --list flat
dotnet run --project benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release -- --filter '*ArrayBenchmarks*' --job short
```

## 比較条件

| Value の格納形式 | 標準 .NET の比較対象 |
| --- | --- |
| Array / 永続 List | `ImmutableArray<int>` / `ImmutableList<int>` |
| 永続ハッシュ / Hash / Sorted / Frozen Set | `ImmutableHashSet<int>` / `HashSet<int>` / `ImmutableSortedSet<int>` / `FrozenSet<int>` |
| 永続ハッシュ / Hash / Sorted / SortedArray / Frozen Dictionary | `ImmutableDictionary<int,int>` / `Dictionary<int,int>` / `ImmutableSortedDictionary<int,int>` / `SortedList<int,int>` / `FrozenDictionary<int,int>` |
| Stack / Queue | `ImmutableStack<int>` / `ImmutableQueue<int>` |
| 挿入順序付き Dictionary | `OrderedDictionary<int,int>`。スナップショット更新ごとに専有コピーを作成 |

可変 BCL の更新では、元の内容をコピーして編集し、専有した結果を返します。元の内容をその場で変更する処理を、不変更新と同じ条件として比較しません。不変 BCL はネイティブ Builder、Frozen は再構築を使います。可変 BCL の結果はハーネス内の専有で保護され、Value API は構造の不変性と比較方針を提供します。標準側の一括更新では Builder が外へ出ないためバッファをそのまま渡せますが、Value の `Build()` は Builder を再利用しても過去の結果を保護する必要があります。この API の差も、構築時間・割り当て量の解釈に含めます。

入力は事前に用意した配列で、重複のない `int` キーと既定の比較方針を使います。Dictionary・Set のキーは奇数乗算で生成して seed 42 でシャッフルします。再現可能な 1 つの分布であり、ハッシュ衝突のストレス試験ではありません。検索は 1 呼び出しで 64 回、成功率 50% とし、BDN の結果は検索 1 回当たりに換算します。Array・List も 64 回のインデックス参照をまとめます。一括更新は Builder 作成と Build を含む **16 件の更新全体**の時間です。置換後の値は元と必ず異なり、Set への追加値は未登録です。

Array の構築・単一更新・Builder 一括更新は `ImmutableArray<int>` を構造体のまま返し、余分な boxing を加えません。Dictionary・Set の検索と順序なし Dictionary の列挙は両側で共通の読み取り専用インターフェースを使います。Ordered の列挙は各具体型の構造体列挙子を使います。Ordered の位置参照は 64 回をまとめ、結果を参照 1 回当たりに換算します。検索時間にはループと呼び出しのコストも含まれ、具体型から直接呼ぶ 1 回のレイテンシとは限りません。

BCL の参照同一性やオブジェクト識別用ハッシュは、値等価性の比較対象にしません。標準側は Array に `Span.SequenceEqual`、List・Queue・OrderedDictionary に順序付き列挙比較、Set に集合等価比較、順序なし Dictionary に件数・検索・値比較のループを使います。既定の `int` 比較方針では内容の判定結果は一致しますが、Value API は比較方針のドメインも確認します。特殊 PriorityQueue は同一優先度で FIFO を保つため、可変二分ヒープの `PriorityQueue` を同じ更新条件の基準にはしません。特殊コレクションは同じ Value 型の構築・更新経路を比較します。文字列キー、独自 Comparer、衝突が集中する入力、任意に分岐する版の履歴には、用途に合わせた測定の追加が必要です。

## 初回処理とメモリ

`FirstUseBenchmarks` と `OrderedFirstUseBenchmarks` は共通の準備処理を使い、初回測定の各反復前に 4,096 件の独立したスナップショットを 256 個用意します。初回等価比較には独立した等しい相手も作ります。準備時にこれらの等価比較・ハッシュを呼びません。反復側は同数のスナップショットを用意し、全体準備で比較・ハッシュを済ませます。結果はコレクション 1 個当たりに換算します。初回ハッシュは実際のインスタンスの `GetHashCode()` を呼び、既に参照したインスタンスの非キャッシュヘルパーで代用しません。

IterationSetup は反復ごとの呼び出しを 1 回にします。256 個をまとめて測ることでタイマーの影響を減らしますが、高速なケースでは反復時間が短くなります。BDN の最小反復時間・誤差の警告を確認し、必要なら対象を絞ってバッチ数を増やしてください。この診断用の測定で微小差を順位付けしません。「初回」はコレクションの等価比較・ハッシュ・列挙のキャッシュに関する状態であり、CPU キャッシュやプロセス起動のコールドスタートではありません。準備時の割り当ては測定外ですが、Queue の初回列挙による反転キャッシュは測定内で割り当てられます。

BDN の `MemoryDiagnoser` は測定操作のマネージドメモリ割り当て量と GC の動作を示します。到達可能な過去の全スナップショットの保持量は示しません。保持メモリの別コマンドは、最新 1 版、または初期版と 64 回の更新結果を保持し、件数を 4,096 に固定します。既定は永続ハッシュ・コピー型 Hash・Frozen の標準／Value 実装を 12 条件で比較します。`retained --profile ordered` は Ordered の標準／Value、最新のみ／全版保持の 4 条件だけを実行します。各条件を個別プロセスで起動し、ウォームアップ後に 5 サンプルを取得します。

保持対象を static フィールドから参照したまま `GC.GetTotalMemory(true)` の差分を取り、構築・更新中の当該スレッドの総割り当て量も記録します。入力は基準値取得より前に作ります。保持量の推定にはコレクションの格納領域とルート参照配列を含み、ネイティブ／JIT メモリ、断片化、入力自身の領域は含みません。ピークメモリでもありません。負の差分やばらつきも生データに残し、小さな単一の差分を正確なオブジェクトサイズとして扱いません。

## 出力

`artifacts/benchmarks/` にコミット・作業ツリー・ランタイムの情報、ログ、検出したメソッド、`dry/` と `measurement/<profile>/` の BDN レポート、`retained/` の条件別 JSON と `summary.json` を保存します。CI は失敗時も成果物をアップロードし、30 日間保持します。測定コミット、ランタイム、ハードウェア、入力、操作単位、BDN の信頼区間・警告・割り当て列を合わせて確認してください。結論や過去の比較は Issue・PR に記録します。

## 一次資料

- [BenchmarkDotNet 0.15.8 のリリース](https://benchmarkdotnet.org/changelog/v0.15.8.html)と[公開パッケージ](https://www.nuget.org/packages/BenchmarkDotNet/0.15.8)。プロジェクトはこの安定版に固定しています。
- [コマンドライン引数](https://benchmarkdotnet.org/articles/guides/console-args.html): `--list flat` と `--filter` で対象を確認・限定できます。固定した版で使える引数は実行ファイルの `--help` でも確認できます。
- [Setup and cleanup](https://benchmarkdotnet.org/articles/features/setup-and-cleanup.html) の原文: “forcing `UnrollFactor=1` and `InvocationCount=1`.” 初回処理をまとめて測定し、短い反復の警告を確認する根拠です。
- [Diagnosers](https://benchmarkdotnet.org/articles/configs/diagnosers.html) は割り当て測定に `GC.GetAllocatedBytesForCurrentThread` を使うと記載しています。割り当て量と保持量は別の指標です。
- [GC.GetTotalMemory](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalmemory?view=net-10.0) の原文: “The heap size, in bytes, excluding fragmentation.” 回収要求を出しても、到達不能領域の完全な回収は保証しません。
