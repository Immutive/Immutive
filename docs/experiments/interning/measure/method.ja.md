# SEM-PERF-02 測定条件と再現手順

[判断と結果](../report.ja.md) ・ [固定した依存](packages.lock.json) ・ [入力一覧](run.py)

## 実行

Immutive/Immutive の `dfa2a65` を基準にした実験。計測コードは `642c37e`。Debian 13、linux-x64、Xeon Platinum 8573C の共有環境、SDK 10.0.405、.NET 10.0.16、ワークステーション GC。実験ルート `docs/experiments/interning` に移動し、各行の終了を待つ。ネットワークが使える環境では通常の NuGet 復元を使う。Linux の NativeAOT は GCC と zlib の開発用ファイルも必要。実測時はパッケージキャッシュを準備後、オフラインのビルドで `NuGetAudit=false` を指定した。製品の CI 設定には影響しない。

```sh
dotnet --version
dotnet run -c Release
dotnet run --project core/tests -c Release
dotnet run --project compiler -c Release
dotnet run --project compiler/native -c Release
dotnet publish compiler/native -c Release -r linux-x64 -p:PublishAot=true
compiler/native/bin/Release/net10.0/linux-x64/publish/Native
bash fixtures/check.sh
bash fixtures/check.sh native
dotnet restore measure --locked-mode
dotnet build measure -c Release --no-restore
export DOTNET_TieredCompilation=0 DOTNET_gcServer=0
taskset -c 2-4 python3 -B measure/run.py
taskset -c 2-4 dotnet compiler/bin/Release/net10.0/Compiler.dll --measure > measure/results/build.csv
app=fixtures/obj/out/bin/Integration/release/Integration.dll
taskset -c 2-4 dotnet "$app" measure > measure/results/integration.csv
taskset -c 2-4 dotnet "$app" reload > measure/results/reload.csv
python3 -B measure/summary.py
```

`taskset` は使用可能な論理 CPU 3 個に合わせて調整する。これは制御した比較で、既定の階層型 JIT や専有機での予測値には使わない。単体の試験、計測のビルド、本計測を分ける。既存の製品ワークフローから実験を起動しない。ビルド用 SDK の GitHub SourceLink はこの環境の64桁リビジョンを受理しないため、実験のローカルビルドではソース管理の照会を無効にした。新しいパッケージは作らない。

## 条件と単位

- [時間と割当](results/time.csv)は入力条件ごとに別プロセス、各方式2周準備（最大2,000件）、順番を反転しながら12周、100万件のみ4周。各バッチの前に GC を終え、方式の初期化から生成完了までの総時間とプロセス割当量を件数で割る。時間内に試験側から GC を要求しない。GC回数と `Monitor.LockContentionCount` の差はバッチ単位の参考値。すべてのロックの競合や待ち時間を表さない。2/8/32スレッドでは開始・バリア・終了も含む。固定の3 CPUで過剰並列を含む。試行数から計算した最近順位の p95 は12周なら最大値。個々の検索の遅延分布は未測定。
- [保持量](results/heap.csv)は別実行3回。出力配列を用意した後の `GC.GetTotalMemory(true)` との差。全出力とプール、使用したキャッシュを生存させ、オラクルの作業領域を含めない。共有 DAG は実際の参照ごとに1回だけ数える。プロセス RSS、ピーク、ネイティブハンドルの実メモリを含む総量は未測定。小さい差は GC と実行環境の揺れを含む。
- [寿命](results/lifetime.csv)は方式・保持条件を変えるごとに別プロセスで1回。空の context の用意後を基準に、ここだけ長さ10万のルート配列も差分に含む。`keep_every` が 0 / 10 / 1 なら保持は 0 / 10 / 100%。`before_slots` は投入中の自動掃除で減る。明示 Trim の時点で生きた全代表を再検索。`implicit` は明示 opt-in の比較用。通常の時間測定では既定 Weak の掃除を時間外に行い、登録済みの型表を再利用する。新規 Weak の方には初期化も含む。
- 入力は乱数を使わず `id = i % U`、`U = N × (100 − dup) / 100`。実行時の参照ハッシュや文字列ハッシュの値は固定していない。出力の全件について ID、表記、長さ、代表の同一性を計測後に確認。`Option` は ID と長さから本文が一意に決まる閉じた構築契約。長さ 0、484、32740 の非共有時は約32、1,024、65,536 B/件。長さ1は全ハッシュ衝突専用で、別ハッシュを使うタプル辞書を除いた。
- `raw` は同じ内容を生成するが代表は保証しない。`bare` は単一スレッド専用。`lock` はロック付き HashSet、`concurrent` は ConcurrentDictionary、`typed` はロック内で単純構築する専用辞書、`alternate` は [AlternateLookup](https://learn.microsoft.com/dotnet/api/system.collections.generic.hashset-1.getalternatelookup) で検索しロック外で構築後再確認。`-post` は常に構築してから共有し、`strong` と `weak` は一時キーから検索。列挙したすべての方式を単一の性能順位にまとめない。
- [式](Trees.cs)は根の種類数500、深さ1/3/5、分岐1/2。`groups` は根の直下で区別する部分木の組数。`reuse` は組のうち事前に共有した子として再利用する対象割合で、キャッシュの初回登録も含む。64組で50は32組、実際には5,000根中2,560根が対象。`full-post/pre` は全構造の再帰走査を各節で行う対照、`shallow` は正規化した子だけを使う専用のロック付き HashSet。`normalize` は既存の木の生成と正規化を含む。`strong/weak` は子から順に構築。測定後に高さ・記号・辺を独立に照合し、分割と誤統合の両方向を検査。[訪問回数](results/visits.csv)は別ビルドで温まった同じ木をもう一度要求したもの。
- [更新](results/edits.csv)は深さ5、根1万件、1/10/100%で根の記号を変更し、直前の最大4件に対して0/1/16回比較。通常側は参照一致で短絡する構造比較、共有側は初回の子の正規化を含む。出力の内容と一致件数を照合。
- [生成負荷](results/build.csv)は20型、2組の準備後に順序を交替して8組。両方に実験 runtime を含め、同じソースを Roslyn で parse して Release DLL をメモリに出力。生成器側は生成量の集計も含む。別の最終形状 Analyzer、MSBuild 起動と IDE 増分実行は含まない。IL はメソッド本体の合計。
- [生成と復元](results/integration.csv)は[統合試験の条件](../fixtures/notes.ja.md)を参照。[再ロード](results/reload.csv)は各1万種類の同じ JSON を4回。先行する全結果を保持。各回別の Strong、共有 Strong、共有 Weak、通常復元を比較する。2回準備後、時間8回と GC 後の保持量3回を別の周で計測する。コンバーターが復元中に必要とする DTO を含む。

## 比較先

- [.NET runtime 10.0.16](https://github.com/dotnet/runtime/tree/70751fcf866e05a69b085a8d9e233b5da81aef80)（MIT）。ConditionalWeakTable は型の登録に使い、値検索には用いない。文字列専用の String.Intern はプロセス寿命で、周ごとに異なる接頭辞を使う。
- [CommunityToolkit.HighPerformance 8.4.1](https://github.com/CommunityToolkit/dotnet/blob/627270f7decc0c250f070b30349131fe7f3ec67d/src/CommunityToolkit.HighPerformance/Buffers/StringPool.cs)（MIT）。StringPool は追い出しがあるためベストエフォート。文字列専用の2方式は値を照合し、保持中の異なる参照数を観測する。
- [Podaga.Interning 1.0.3](https://github.com/zvrba/Podaga/blob/fcedb3e6989388ea98fb2fa1ba3b3f123201c674/Podaga.Interning/WeakHash.cs#L73-L97)（MPL-2.0）。NuGet の版とリポジトリ情報を固定。配布ライブラリを外部から呼ぶ。ソースの移植なし。ここだけ V と S が一致する専用 Option を使い、`InternCode`、GetHashCode、Equals を同じ状態に揃えた。[再登録の独立検査](results/podaga.csv)で13件から異なる参照を観測した。該当リビジョンの Resize は再挿入時の走査を生存数で止めるため、その範囲より後ろの生存スロットを拾えない場合がある。実測と整合する説明で、配布 DLL とソースの同一ビルドは未確認。比較は一意性を確認できた10種類・単一スレッドに限定。外部実装が拡張時に要求する GC の影響は一般化しない。
- [Guava 33.4.8](https://github.com/google/guava/blob/f06690fa3e874f65515e8fd338a74d636e2c792f/guava/src/com/google/common/collect/Interners.java)（Apache-2.0）。Strong/Weak の API 設計を参照。Java の実行時間は比較しない。
