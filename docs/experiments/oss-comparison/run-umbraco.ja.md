# Umbraco の追試手順と今回の実行条件

[事前の設計](design.ja.md)・[変更前と統合版の SHA と tree](pins.csv)・[権利確認（予備）](ujudge/pilot/rights.ja.md)・[権利確認（本試験）](ujudge/rights-main.ja.md)を先に確認する。対象 PR の番号はすべて上流内の番号。上流のソースとバイナリ、元のテスト、素材、実行時のファイル、TRX は手元の一時領域に置く。引継ぎには自作の操作、検査、計数結果だけを使う。

## 元の版を用意する

Git、Python 3、Debian 13 x64、Node.js 24.22.3、npm 11.19.1、.NET SDK 10.0.405（ランタイム10.0.16）、製品用 SDK 11.0.101。共有 CPU 上限4、メモリ16 GiB。新しい一時ホームとパッケージキャッシュを指定。秘密情報や既存接続先を引き継がない。PowerShell 等の移植版、CMS の別パッケージの置換を使わない。

```bash
# UP は空の絶対パス、REF は pins.csv の merged。GitHub への送信先を設定しない
git init --object-format=sha1 "$UP"
git -C "$UP" fetch --no-tags --depth=2 https://github.com/umbraco/Umbraco-CMS.git "$REF"
git -C "$UP" log -1 --format='%H %P %T' "$REF"
git -C "$UP" rev-parse "$REF^1^{tree}"
```

親を採点前、A、B 用に別々に展開し、R 用には統合版を展開する。浅い履歴では版計算が失敗したため、各展開先の Git には単一の tree のみを持たせた。例の COPY は空の絶対パス、REV は親または統合版。復元前に元と同じ tree であることを確認する。この複製のコミット ID、履歴長に基づく版情報と公式ビルドは異なる。上流の権利表示を保持する。

```bash
tree=$(git -C "$UP" rev-parse "$REV^{tree}")
git init --object-format=sha1 -b snapshot "$COPY"
git -C "$UP" rev-list --objects "$tree" | git -C "$UP" pack-objects --stdout | git -C "$COPY" index-pack --stdin
git -C "$COPY" read-tree "$tree"
git -C "$COPY" checkout-index --all
git -C "$COPY" -c user.name=Snapshot -c user.email=snapshot@example.invalid commit -m "Baseline $REV"
test "$tree" = "$(git -C "$COPY" rev-parse HEAD^{tree})"
```

初回の実装を再生する場合は [replay](replay/README.ja.md) に従う。独立の新試行を行うなら実装者には対応する brief.ja.md、親、同じ資料と予算だけを渡す。成果の再生と新たな初回成功率を混ぜない。B の製品は [design.ja.md](design.ja.md) のソースで products/StructuralView に移動し、`dotnet pack src/Immutive.Invariants -c Release -o "$FEED"`。配布済み同番号とは別。初回の予備 B は既存の依存が親の復元で揃ったキャッシュを使い、製品1個のローカル取得元だけを指定した。使用した製品ファイルのハッシュも確認した。これは空の環境では不足する。標準の追試では取得先・ID の割り当てをそれぞれ最後のクリア指示より後に置く。[導入時の失敗と追試](adoption.ja.md)も参照。

## 依存とスキーマ

変更前の単体・統合を対象ごとに復元。Umbraco の global.json は 10.0.100 と latestFeature 指定。Web UI はパッケージスキーマの生成に使い、UI 操作や配布用ビルドは含めない。既存 DB の流用を避け、メモリ内 SQLite に固定する。

```bash
cd "$COPY"
export DOTNET_PROCESSOR_COUNT=4 Tests__Database__DatabaseType=SQLite
export DOTNET_CLI_USE_MSBUILD_SERVER=0 MSBUILDDISABLENODEREUSE=1
flags=(-c Release -m:1 -p:UmbracoBuild=true -p:RunAnalyzers=false -p:GenerateDocumentationFile=false -p:UseSharedCompilation=false -p:EmitCompilerGeneratedFiles=true)
for p in tests/Umbraco.Tests.UnitTests tests/Umbraco.Tests.Integration tools/Umbraco.JsonSchema; do
    dotnet restore "$p" -m:1 -p:UmbracoBuild=true -p:NuGetAudit=false
done
(
    cd src/Umbraco.Web.UI.Client
    npm ci --ignore-scripts --no-audit --no-fund --prefer-offline --fetch-retries=1
    npm run generate:jsonschema -- --out ../Umbraco.Cms.Targets/umbraco-package-schema.json tsconfig.json UmbracoPackage
)
dotnet build src/Umbraco.Infrastructure --no-restore "${flags[@]}"
dotnet build tools/Umbraco.JsonSchema --no-restore -c Release -m:1 -p:RunAnalyzers=false -p:UseSharedCompilation=false -p:GenerateDocumentationFile=false -p:BuildProjectReferences=false
dotnet tools/Umbraco.JsonSchema/bin/Release/net10.0/Umbraco.JsonSchema.dll --outputFile "$PWD/src/Umbraco.Cms.Targets/appsettings-schema.Umbraco.Cms.json"
```

この検査は復元と動作が目的。一般アナライザーと依存監査全体、警告解消、運用環境の適合性は判定していない。ソース生成器は作動。予備の実装者自身のビルドは XML 文書警告を含む。#23834 の親の単体ビルドのみ共有コンパイル指定。採点前の準備時間を実装時間や負担差に加えない。

## 採点する

1. 元のプロジェクトで、親の該当フィクスチャを変更前のまま確認。#23834 は単体のみ。採点側の追加ファイルは、A と B の初回提出を固定してから使う。
2. [予備](ujudge/pilot/README.ja.md) または [本試験](ujudge/main.ja.md) からは stage と検査のフィルターを使用する。初回 A/B の #23127・#23834・#23967 を再生した採点用コピーでは stage に `--replace-adapted-fixture` を付ける。#23967 の新設ディレクトリが親に無かったため、配置時にその一階層を作るようにした。初回の停止時は書込み前。検査の内容・期待値はそのまま。#23967 の親で単体はサービス25件とルーティング17件を両方実行した。追試用の実行例でこの17件が落ちないよう、#23967・#24441 は単体と統合で実行時と同じ OR 条件に揃えた。#23834 の提出側が置換した2ファイルも採点用には上流で揃える。
3. 集計用の実行には、個別手順の分割試験を省き、各コピーで次のコマンドだけを使う。K は UnitTests または Integration。結果を空の専用 OUT に分け、FILTER は前項の対象を OR 結合する。予備の単体は `FullyQualifiedName~.DistributedJobServiceTests|FullyQualifiedName~.ScheduledPublishingJobTests|FullyQualifiedName~.ScheduledPublishingSettingsValidatorTests|FullyQualifiedName~.PilotAcceptance`、統合は `FullyQualifiedName~.DistributedJobServiceTests`。

```bash
dotnet build "tests/Umbraco.Tests.$K" --no-restore "${flags[@]}"
dotnet test "tests/Umbraco.Tests.$K" -c Release -m:1 --no-build --no-restore -p:UmbracoBuild=true --filter "$FILTER" --results-directory "$OUT" --logger "trx;LogFileName=$K.trx"
```

今回の採点では一つの対象につき上流のフィクスチャと独立検査のアセンブリを共用した。上流統合版の製品 DLL を参照して元のテストプロジェクトを `-p:BuildProjectReferences=false` でコンパイル。A・B・R ごとに実際にコンパイルした Umbraco.Core と Umbraco.Infrastructure の DLL 2個をテスト出力先に配置し、それぞれバイト一致を確認し、新しいテストプロセスを使用。共用はテストが呼ぶ契約が同じ部分に限る。各版のソリューション全体を一からビルドできるとの保証ではない。予備 B ではローカルの Invariants DLL を加え、テストの deps.json の実行対象と libraries に B の Core の依存情報を追加。最初に同名に近い参照名を選んだため、テスト起動前に停止。プロジェクト ID の Umbraco.Cms.Core に訂正。VSTest のローカル通信を許可しない環境での開始失敗も採点外。テスト用 SQLite 以外の DB や外部サービスは利用していない。

A/B が調整した単体フィクスチャは別途、凍結したファイル、元プロジェクトのグローバル using、参照 DLL と各製品 DLL を指定して同じアセンブリ名で C# コンパイラに渡し、独立した出力先で VSTest に渡した。これは前提調整の確認用。上流の結果や分母を置換しない。

結果ディレクトリ名は予備、9月、10月、11月の順に first、u09、u10、u11 を使い、ドットと base、R、A、B を続ける。例は u09.B/UnitTests.trx。各回の TRX を手元に置いて `python3 -B metrics.py "$RESULTS"` で集計。各スイートの発見数と3版のテスト一覧が一致しない場合は CSV を出力しない。終了コードを必ず確認する。該当の `score_main.py` でも上流追加の識別と件数を照合する。ソースの分岐とテストで観察した作用は [独立レビュー](ujudge/static.ja.md) と併読する。

#23967 の A は初回ファイルを残し、訂正を A2 として親から再生。同じ採点用アセンブリで再実行し、u10.A2 に保存した。集計は `python3 -B metrics.py "$RESULTS" --repair`。初回だけを追試するときはこのオプションを外す。試験の欠落を検出することは、親の集計入力からルーティング17件を一時的に取り除き、42件に対して25件で停止することでも確認した。テスト数と合否は別の検査であり、実際に検出した失敗も出力する。
