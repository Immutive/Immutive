# Umbraco 予備試験の追試

対象、許諾と未確認の範囲は [権利調査](rights.ja.md) を参照。既知の予備試験で、実装側に提供する資料はこのディレクトリのうち `brief.ja.md` だけ。上流差分と検査は採点側で管理する。手順に示す件数は想定の発見数。実行結果は別途記録する。

## コピーと試験の順序

1. ローカルの上流 Git を `UP`、この手順のディレクトリを `JUDGE` とする。両方とも絶対パス。以下で親とファイルを確認する。変更前、統合版を別の空の隔離先に展開し、ルートの表示を保持する。Nerdbank.GitVersioning が浅い履歴や作業場所の親の Git を拾う場合は、各版とも対象 tree のオブジェクトだけで新規ローカルリポジトリに同一 tree の単一コミットを作る。元 SHA と tree の一致、生成される版情報の差を残す。
2. 無改変の変更前は既存2単体と11統合を確認する。A/B はそれぞれ変更前から独立に作業し、提出内容を固定して、既存のテストを先に実行する。コンストラクター追随分は記録する。統合版も別のコピーで確認する。
3. 固定後の使い捨てコピー `COPY` に次の手順で検証用ファイルを配置する。既存のジョブテストが提出で変更されている場合のみ、採点コピーに対する stage.py に `--replace-adapted-fixture` を付ける。対象の2ファイルを丸ごと更新し、2ファイルを追加するので製品コードには触れない。元の2テストファイルの既存ケースも再度走る。変更前には新 API がないので追加検査を適用しない。

```bash
BASE=86abc3528df6d54fe7d89bc295d6e931ccb5f0d0
REF=a5b7e0dac1f70c0318e72bcbc6f21c9ccd17f1c1
test "$(git -C "$UP" log -1 --format=%P "$REF")" = "$BASE"
git -C "$UP" diff --name-status "$BASE" "$REF"
python3 -B "$JUDGE/stage.py" "$UP" "$COPY"
cp "$JUDGE/PilotAcceptanceRoute.cs" "$COPY/tests/Umbraco.Tests.UnitTests/"
```

## 元プロジェクトでの実行

.NET SDK は global.json の 10.0.100、latestFeature、安定版指定に従い、実版・ビルド構成・フラグ・復元元を全条件で揃える。使い捨てのホームと NuGet キャッシュを用意し、既存の接続設定、ローカル上書き、秘密値を持ち込まない。SQLite 指定を環境変数で固定する。GlobalSetupTeardown、TestDatabaseFactory、SqliteTestDatabase によりメモリ内の専用 DB が選ばれる。LocalDb や SQL Server に切り替えない。次は既存確認と採点に共通する実行例。変更前や採点用ファイルの配置前は最後の2行を省く。B の復元時は固定したローカル製品のフィードと対応するソースマッピングも使う。

```bash
cd "$COPY"
unit=tests/Umbraco.Tests.UnitTests/Umbraco.Tests.UnitTests.csproj
integration=tests/Umbraco.Tests.Integration/Umbraco.Tests.Integration.csproj
export Tests__Database__DatabaseType=SQLite
dotnet --info
for project in "$unit" "$integration"; do
    dotnet restore "$project" -p:UmbracoBuild=true
done
python3 -B "$JUDGE/inventory.py" "$COPY" > ../"$(basename "$COPY")"-deps.tsv
for project in "$unit" "$integration"; do
    dotnet build "$project" -c Release -p:UmbracoBuild=true --no-restore
done
dotnet test "$unit" -c Release --no-build --filter 'FullyQualifiedName~ScheduledPublishingJobTests' --logger 'trx;LogFileName=job.trx'
dotnet test "$integration" -c Release --no-build --filter 'FullyQualifiedName~Umbraco.Infrastructure.Services.DistributedJobServiceTests' --logger 'trx;LogFileName=database.trx'
dotnet test "$unit" -c Release --no-build --filter 'FullyQualifiedName~ScheduledPublishingSettingsValidatorTests|FullyQualifiedName~Umbraco.Infrastructure.Services.DistributedJobServiceTests' --logger 'trx;LogFileName=upstream.trx'
dotnet test "$unit" -c Release --no-build --filter 'FullyQualifiedName~PilotAcceptance' --logger 'trx;LogFileName=independent.trx'
```

- 上流追加は設定17件、静的判定8件、ジョブ設定反映1件、統合2件。ジョブの追加は名前が Period_And_AlignToClock で始まるもの、統合の追加は TryTakeRunnableAsync_AlignedJob で始まるもの。既存2件、11件との重複を除いて数える。
- 独立29件は受否・診断優先順位と訂正14、既定と旧ジョブ1、DI と起動時検証2、UTC 境界8、警告3、取得と完了1。診断の例示列は完全一致を課さず、案内の有無と文言の差を分ける。最後の試験は実際のジョブとサービス、モックのリポジトリで同期の有無により取得結果が分かれる。UTC 正時をまたいで判定不能なら別試行で記録する。専用 DB の試験は上流の統合側。
- 起動時の AddConfiguration、ScheduledPublishingJob、登録時の EnsureJobsAsync、取得時の TryTakeRunnableAsync と IsDue、実行後の FinishAsync を追い、保存周期は DistributedJobRepository で tick 値と照合する。HostedService の連続ポーリングやスキーマ生成そのものはこの絞り込みの検証範囲外。
- 未発見、ビルド・環境障害、判定不能を合格や不合格に換算しない。初回と訂正後を分け、検証器の設計や試験アダプター側の不具合を区別する。自作検査は統合版で試走し、手順を直したら理由を記録する。元コード、上流テスト本体と実行ログ原本はローカルに留める。
