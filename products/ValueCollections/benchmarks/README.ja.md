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

# 公開版を固定した競合と、不変の結果を返す同等操作を比較
python3 benchmarks/run.py measure --profile competitive-dictionary --job short
python3 benchmarks/run.py measure --profile competitive-sequence --job short
python3 benchmarks/run.py measure --profile competitive-set --job short
python3 benchmarks/run.py retained --profile competitive-dictionary

# 既定・独自比較器の等価比較と所有権移管。後者は割り当て実験も保存します。
python3 benchmarks/run.py measure --profile equality-paths --job short
python3 benchmarks/run.py measure --profile ownership --job short

# 対象を絞り、BDN の既定の自動調整で測定
python3 benchmarks/run.py measure --profile construction --job default
```

追加パッケージが不要なプロジェクトでも、内容の一致を直接確認できます。

```sh
dotnet run --project benchmarks/Immutive.ValueCollections.Benchmarks -c Release -- --smoke
```

`smoke` は標準側と Value 側の結果、更新対象が実際に変更されること、元の内容と過去の Builder スナップショットが保持されることを検証します。処理時間は測定しません。BDN の `Dry` は生成プロジェクトのビルドと子プロセス実行を確認するためのもので、**Dry の時間・割り当て量は性能の根拠に使いません**。BDN の検証・子プロセスのビルド・実行が失敗した場合や、測定結果がない場合はコマンドが失敗します。

`Benchmarks` ワークフローは、関連する変更に応じて範囲を絞ったプロファイルを選びます。競合 workload、共通入力、依存プロジェクト、実行入口・スクリプト、ワークフローの変更では競合 3 プロファイルを別ジョブで実行します。対応する Array・List・Dictionary・Set の実装変更では、その競合プロファイルを選び、共通の等価比較変更では 3 種類とも選びます。Array の等価比較と所有権移管に関係するソース・workload の変更では、専用プロファイルも追加します。それ以外では Ordered の格納実装・共通 Builder・Ordered 用 workload の変更を `ordered`、残りを `core` とします。手動実行では 1 プロファイルと ShortRun／既定の自動調整を選択できます。各ジョブは先に smoke を行い、辞書の対象では保持量も測定します。通常の正しさの CI は別ワークフローです。共有 GitHub ランナーの ShortRun は観測値として扱い、誤差と警告を確認します。重要な比較は他の処理の少ないマシンで再測定してください。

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
| `competitive-dictionary` | 7 実装・4,096 件。構築、具体型での検索、単一更新、16 件更新後の最終 snapshot、列挙、内容等価性 |
| `competitive-sequence` | 6 実装・4,096 件。構築、位置参照、単一更新、16 件更新後の最終 snapshot、列挙、内容等価性 |
| `competitive-set` | 6 実装・4,096 件。構築、具体型での検索、単一追加、16 件追加後の最終 snapshot、列挙、内容等価性 |
| `equality-paths` | Array の 16 ケース。BCL Span／ValueArray、32／4,096 件、既定／独自比較器、独立した同値入力／末尾不一致を比較 |
| `ownership` | 12 ケース。新しい BCL source の作成＋コピー／危険な採用を Array・HashSet・Dictionary で比較し、16 件編集後の Build／MoveToImmutable も比較。ラッパー割り当て実験を別途出力 |

共通の構築・検索・単一更新と Array の等価比較専用プロファイルは `N=32,4096` を使います。従来の Builder、等価性、列挙、特殊コレクションは 4,096 件に固定します。ローカルで明示的に選べる `all` は実行ケースが大きく増えるため、通常の CI マトリクスには含めません。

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

可変 BCL の更新では、元の内容をコピーして編集し、専有した結果を返します。元の内容をその場で変更する処理を、不変更新と同じ条件として比較しません。不変 BCL はネイティブ Builder、Frozen は再構築を使います。可変 BCL の結果はハーネス内の専有で保護され、通常の Value コンストラクターは構造の不変性と比較方針を提供します。標準側の一括更新では Builder が外へ出ないためバッファをそのまま渡せますが、Value の `Build()` は Builder を再利用しても過去の結果を保護する必要があります。`MoveToImmutable()` は Builder を空にし、`UnsafeMoveFrom` は移管した可変ストレージへの全 alias を呼び出し側が使用停止することを追加の前提とします。この API の差も、構築時間・割り当て量の解釈に含めます。

## 所有権移管と等価比較の専用測定

`ownership` の構築ケースは、新しい `int[]`・`HashSet<int>`・`Dictionary<int,int>` の確保と内容設定から Value コレクションの作成までを含みます。コピーと危険な移管の両方で同じ 4,096 件の入力を使い、source の作成を時間へ含めます。移管時に source 変数を空へ交換する処理も含みます。Builder のケースは既存の不変 snapshot から Builder を作成し、実際に変化する 16 件を編集して `Build()` または `MoveToImmutable()` の結果を返します。移管後の Builder は空で再利用でき、その後の編集でも返した snapshot は保持されます。Array は件数と容量が一致する Builder を測定します。余剰容量がある場合の移管はコピーを必要とすることがあり、この時間には含まれません。

`measure --profile ownership` は `ownership-allocation.json` も生成します。別々の入力バッファと結果を保持する配列を事前確保し、`GC.GetAllocatedBytesForCurrentThread` でラッパー作成中の割り当てを測定します。各バッファは 1 回だけ使い、保存した alias は移管前に破棄します。3 型・コピー／移管・32／4,096 件の各条件で該当経路を warmup し、64 ラッパーを 1 バッチとして 5 回記録します。Value ラッパーと、コピー先ストレージまたは交換用の空コレクションを含みます。入力構築、JIT・native メモリ、結果保持用配列は除きます。これは**割り当て量であり、ラッパー作成だけの時間・保持量・ピークメモリではありません**。通常の BDN 構築ケースで全体の時間を測定し、iteration setup を使う微小な時間測定で移管速度を示すことはしません。

`equality-paths` は、独立して作成した配列を同じ比較方針で比較します。17 で割った剰余を使う独自比較器の入力は、整数としては異なる値でも同値となり、末尾不一致のケースでは最後の剰余を変更します。BCL Span にも同じ比較器を渡します。既定の高速経路と比較器の fallback、全件一致と末尾での不一致を区別できます。初回ハッシュの測定ではなく、他の要素型の意味論テストを代替するものでもありません。

入力は事前に用意した配列で、重複のない `int` キーと既定の比較方針を使います。Dictionary・Set のキーは奇数乗算で生成して seed 42 でシャッフルします。再現可能な 1 つの分布であり、ハッシュ衝突のストレス試験ではありません。検索は 1 呼び出しで 64 回、成功率 50% とし、BDN の結果は検索 1 回当たりに換算します。Array・List も 64 回のインデックス参照をまとめます。一括更新は Builder 作成と Build を含む **16 件の更新全体**の時間です。置換後の値は元と必ず異なり、Set への追加値は未登録です。

Array の構築・単一更新・Builder 一括更新は `ImmutableArray<int>` を構造体のまま返し、余分な boxing を加えません。従来の BCL／Value 比較では Dictionary・Set の検索と順序なし Dictionary の列挙を、両側とも共通の読み取り専用インターフェースで行います。Ordered と後述の競合比較は具体型の API を使います。Ordered の位置参照は 64 回をまとめ、結果を参照 1 回当たりに換算します。検索時間にはループと呼び出しのコストも含まれます。

BCL の参照同一性やオブジェクト識別用ハッシュは、値等価性の比較対象にしません。標準側は Array に `Span.SequenceEqual`、List・Queue・OrderedDictionary に順序付き列挙比較、Set に集合等価比較、順序なし Dictionary に件数・検索・値比較のループを使います。既定の `int` 比較方針では内容の判定結果は一致しますが、Value API は比較方針のドメインも確認します。特殊 PriorityQueue は同一優先度で FIFO を保つため、可変二分ヒープの `PriorityQueue` を同じ更新条件の基準にはしません。特殊コレクションは同じ Value 型の構築・更新経路を比較します。文字列キー、独自 Comparer、衝突が集中する入力、任意に分岐する版の履歴には、用途に合わせた測定の追加が必要です。

## 競合コレクション

第三者パッケージは BenchmarkDotNet 専用プロジェクトだけで参照します。製品パッケージと追加依存なしの smoke プロジェクトには含めません。

| パッケージ | 版・ライセンス | 使用する公開型 |
| --- | --- | --- |
| [Badeend.ValueCollections](https://www.nuget.org/packages/Badeend.ValueCollections/0.3.2) | 0.3.2・MIT | ValueDictionary、ValueList、ValueSet。不変の内容と値等価性を提供 |
| [ImTools.dll](https://www.nuget.org/packages/ImTools.dll/4.0.0) | 4.0.0・MIT | int 専用 API で統一した ImHashMap。永続更新 |
| [TunnelVisionLabs.Collections.Trees](https://www.nuget.org/packages/TunnelVisionLabs.Collections.Trees/1.0.0-alpha.74) | 1.0.0-alpha.74・MIT・プレリリース | ImmutableTreeDictionary、ImmutableTreeList、ImmutableTreeSet |

`ImTools.dll` は公開済みアセンブリのパッケージです。`ImTools` ソースパッケージをこの benchmark 内で再コンパイルしません。Trees は明示的に選んだプレリリースであり、安定版としての採用推奨ではありません。NuGet が解決したパッケージ情報は `dependencies.json` に保存します。

辞書は 3 パッケージと BCL ImmutableDictionary／FrozenDictionary、Immutive ValueDictionary／ValueHashDictionary を比較します。列は Badeend／Trees、BCL ImmutableArray／ImmutableList、Immutive ValueArray／ValueList を比較します。集合は Badeend／Trees、BCL ImmutableHashSet／FrozenSet、Immutive ValueSet／ValueHashSet が対象です。可変 BCL の専有コピー、Sorted、Value の Frozen、Ordered、特殊コレクションは従来のプロファイルで扱います。

競合の測定はすべて同じ再現可能な既定比較の int 入力 4,096 件です。検索・位置参照は 64 回をまとめ、1 回当たりへ換算します。列挙と等価比較はコレクション全体、一括更新は Builder／専有バッファの作成から最終 snapshot までの 16 件全体です。置換値は元と異なり、集合への追加値は未登録です。単一更新も元の内容を保ちます。公開 bulk API がある構築ではそれを使います。ImTools は int 専用表現と generic の unchecked bulk 構築を混用せず、純粋な AddOrUpdate の反復で作成します。同等の Builder がないため、一括更新も永続更新 16 回です。

競合の検索・列挙は ImTools の Enumerate を含め、各具体型の API を使います。インターフェース経由の従来プロファイルと同一操作として時間を混ぜません。ImmutableArray の結果に boxing は加えず、最終一括更新は MoveToImmutable で件数と容量が同じ専有バッファを一度だけ引き渡します。Frozen は専有の可変バッファから再構築します。全結果は返り値またはスカラーへ集約し、BDN に消費させます。

Badeend の Build は Builder の編集可能な期間を終了します。Immutive の Build は、その後に Builder を編集しても返した snapshot を保ちます。競合の一括更新は最終 snapshot を 1 つだけ作り、その Builder を再利用しません。Badeend で途中の snapshot を繰り返し取得する場合はコピーする ToValueDictionary／ToValueList／ToValueSet を使うため、終端 Build の時間をその用途のコストへ適用できません。測定前の smoke で実際の snapshot と Builder の挙動を確認します。

等価比較は独立構築した同じ内容を対象とし、Badeend／Immutive は値 Equals、BCL／Trees／ImTools は構造的な操作を使います。ImTools の Count は走査であり、件数が必要な比較ではそのコストも含めます。参照同一性や識別用ハッシュで代用しません。ここではウォームアップ後の反復比較を測ります。Immutive のキャッシュ初回特性は別の first-use で確認します。既定 int で結果が同じでも、API・比較方針のドメイン・null・Builder の寿命が互換とは限りません。

smoke は全競合操作の結果と元 snapshot の保持を検証します。benchmark 設定を確かめる範囲を絞ったチェックであり、第三者ライブラリ全体の正しさを証明するものではありません。1 サイズ・1 分布の結果から、全用途の速度順位、計算量、文字列・独自 Comparer・集中衝突・旧ランタイムの性能は断定しません。保持量の競合比較は辞書が対象です。

## 初回処理とメモリ

`FirstUseBenchmarks` と `OrderedFirstUseBenchmarks` は共通の準備処理を使い、初回測定の各反復前に 4,096 件の独立したスナップショットを 256 個用意します。初回等価比較には独立した等しい相手も作ります。準備時にこれらの等価比較・ハッシュを呼びません。反復側は同数のスナップショットを用意し、全体準備で比較・ハッシュを済ませます。結果はコレクション 1 個当たりに換算します。初回ハッシュは実際のインスタンスの `GetHashCode()` を呼び、既に参照したインスタンスの非キャッシュヘルパーで代用しません。

IterationSetup は反復ごとの呼び出しを 1 回にします。256 個をまとめて測ることでタイマーの影響を減らしますが、高速なケースでは反復時間が短くなります。BDN の最小反復時間・誤差の警告を確認し、必要なら対象を絞ってバッチ数を増やしてください。この診断用の測定で微小差を順位付けしません。「初回」はコレクションの等価比較・ハッシュ・列挙のキャッシュに関する状態であり、CPU キャッシュやプロセス起動のコールドスタートではありません。準備時の割り当ては測定外ですが、Queue の初回列挙による反転キャッシュは測定内で割り当てられます。

BDN の `MemoryDiagnoser` は測定操作のマネージドメモリ割り当て量と GC の動作を示します。到達可能な過去の全スナップショットの保持量は示しません。保持メモリの別コマンドは、最新 1 版、または初期版と 64 回の更新結果を保持し、件数を 4,096 に固定します。既定は永続ハッシュ・コピー型 Hash・Frozen の標準／Value 実装を 12 条件で比較します。`retained --profile ordered` は Ordered の標準／Value、最新のみ／全版保持の 4 条件だけを実行します。各条件を個別プロセスで起動し、ウォームアップ後に 5 サンプルを取得します。

保持対象を static フィールドから参照したまま `GC.GetTotalMemory(true)` の差分を取り、構築・更新中の当該スレッドの総割り当て量も記録します。入力は基準値取得より前に作ります。保持量の推定にはコレクションの格納領域とルート参照配列を含み、ネイティブ／JIT メモリ、断片化、入力自身の領域は含みません。ピークメモリでもありません。負の差分やばらつきも生データに残し、小さな単一の差分を正確なオブジェクトサイズとして扱いません。

`retained --profile competitive-dictionary` は同じ手順を辞書 7 実装へ適用します。最新のみ／初期版＋64 回の更新結果の 14 条件を別プロセスで測り、各 5 サンプルを取得します。ルート配列には不変の結果だけを保持します。一時的な Builder やコピーは割り当て量へ含まれますが、保持対象へ意図的に残しません。列・集合の競合保持量は未実装なので、そのプロファイルでの retained 指定はエラーにします。

## 辞書差分の実験（#17）

通常 CI とは別に `products/ValueCollections` から実行します。

```sh
dotnet build benchmarks/Immutive.ValueCollections.Benchmarks -c Release
DOTNET_TieredCompilation=0 dotnet benchmarks/Immutive.ValueCollections.Benchmarks/bin/Release/net10.0/Immutive.ValueCollections.Benchmarks.dll --dictionary-diff
```

CSV で単一の永続辞書、64 分割の全走査、**同じ 64 分割で共有された区画を省く方式**を比較します。省略の効果は後者 2 方式で判断します。単一辞書のコンストラクターと分割時の Builder では構築コストも変わります。同一参照なら全方式で走査を省きます。比較器のハッシュを符号なし整数として分割数で割った余りに振り分けるのは、この実験だけです。

連番 4,096 件と 65,536 件で、同一参照（`same`）、64 件を 1・8・64 区画に配置した変更（`one`・`eight`・`spread`）、更新・削除・追加を各 8 件（`mixed`）、全件変更（`dense`）、`one` と同じ変更後の内容を独立入力から再構築する場合（`rebuilt`）を比べます。各方式で 1 回の予備実行後、順番を入れ替えて 9 回測定し、毎回、走査件数の期待値と独立した単一辞書の全走査結果に照合します。走査件数には区画の参照比較や検索内部の処理を含めません。未変更区画の共有が残る場合に限り走査を省けます。

時間（µs）と現スレッドの割り当て（B）は構築、一括変更または再構築、ソート済み差分の生成までを含みます。保持量は変更前後と結果を保持した強制 GC 後の管理ヒープ増分です。準備済み入力とネイティブメモリは対象外で、ピーク使用量は分かりません。ばらつきがあるため同一環境の中央値と範囲で比較します。測定は整数の既定等価性に限定し、追加・削除、キーや値の代表値、比較器の参照不一致の拒否は `DictionaryDiffExperiment` で検査します。辞書差分の公開 API は未採用です。

## 出力

`artifacts/benchmarks/` にコミット・作業ツリー・ランタイムの情報、ログ、検出したメソッド、`dry/` と `measurement/<profile>/` の BDN レポート、`retained/` の条件別 JSON と `summary.json` を保存します。CI は失敗時も成果物をアップロードし、30 日間保持します。測定コミット、ランタイム、ハードウェア、入力、操作単位、BDN の信頼区間・警告・割り当て列を合わせて確認してください。結論や過去の比較は Issue・PR に記録します。

## 一次資料

- [BenchmarkDotNet 0.15.8 のリリース](https://benchmarkdotnet.org/changelog/v0.15.8.html)と[公開パッケージ](https://www.nuget.org/packages/BenchmarkDotNet/0.15.8)。プロジェクトはこの安定版に固定しています。
- [コマンドライン引数](https://benchmarkdotnet.org/articles/guides/console-args.html): `--list flat` と `--filter` で対象を確認・限定できます。固定した版で使える引数は実行ファイルの `--help` でも確認できます。
- [Setup and cleanup](https://benchmarkdotnet.org/articles/features/setup-and-cleanup.html) の原文: “forcing `UnrollFactor=1` and `InvocationCount=1`.” 初回処理をまとめて測定し、短い反復の警告を確認する根拠です。
- [Diagnosers](https://benchmarkdotnet.org/articles/configs/diagnosers.html) は割り当て測定に `GC.GetAllocatedBytesForCurrentThread` を使うと記載しています。割り当て量と保持量は別の指標です。
- [GC.GetTotalMemory](https://learn.microsoft.com/en-us/dotnet/api/system.gc.gettotalmemory?view=net-10.0) の原文: “The heap size, in bytes, excluding fragmentation.” 回収要求を出しても、到達不能領域の完全な回収は保証しません。
