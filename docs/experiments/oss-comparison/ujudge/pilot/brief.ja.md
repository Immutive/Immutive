# 予約公開の周期と UTC 時計への同期

CMS の既存の分散ジョブで予約公開の周期を管理者が指定できるようにする。設定のない環境、他の分散ジョブ、公開 API、保存形式、公開処理本体は従来どおり動かす。

## 設定と診断

- 設定キーは `Umbraco:CMS:ScheduledPublishing`。公開定数 `Umbraco.Cms.Core.Constants.Configuration.ConfigScheduledPublishing` として提供する。公開クラス `Umbraco.Cms.Core.Configuration.Models.ScheduledPublishingSettings` は引数なしで生成でき、読み書きできる公開プロパティ `Period`（TimeSpan、既定1分）と `AlignToClock`（bool、既定 false）を持つ。既存の UmbracoOptions と DefaultValue でセクションと既定値を記述する。JSON スキーマ生成用の `UmbracoCmsSchema.UmbracoCmsDefinition` にも required プロパティ `ScheduledPublishing` を追加する。
- 同モデルの名前空間の下の `Validation` に、公開、引数なしで生成可能な `ScheduledPublishingSettingsValidator` を置く。既存の ConfigurationValidatorBase を継承し、IValidateOptions<ScheduledPublishingSettings> の Validate(string? name, ScheduledPublishingSettings options) を公開する。名前にかかわらず判定し、成功は ValidateOptionsResult の成功、失敗は最初の違反1件を返す。入力を変更しない。既存の DI 登録でバインドし、単一インスタンスの検証器による起動時検証を有効にする。
- 周期は正であることが最優先。同期する場合だけ、さらに秒未満の端数がなく、その秒数で1時間を割り切れること。拒否時は英語で `Configuration entry Umbraco:CMS:ScheduledPublishing:Period` に続け、最優先の違反には `must be greater than zero.`、同期条件の違反には `must be a whole number of seconds that divides evenly into one hour (3600 seconds) when Umbraco:CMS:ScheduledPublishing:AlignToClock is enabled` と有効な秒数の例を案内する。

## ジョブの動作

- `Umbraco.Cms.Infrastructure.BackgroundJobs.IDistributedBackgroundJob` に既定実装で false を返す読み取り専用 bool の `AlignToClock` を追加する。既存の内部クラス ScheduledPublishingJob のコンストラクター末尾に IOptionsMonitor<ScheduledPublishingSettings> scheduledPublishingSettings を受け、Period と AlignToClock は現在の設定を返す。必要な既存の呼び出し箇所を追随させる。
- `Umbraco.Cms.Infrastructure.Services.Implement.DistributedJobService` の内部静的判定 `bool IsDue(DistributedBackgroundJobModel job, DateTime utcNow, bool aligned)` と実際の取得経路で同じ規則を使う。同期しない場合は前回完了から周期を**超えて**経過したときに対象となる。保存済み周期が正でない場合にもこの従来規則を使う。同期する場合は UTC 起点で周期ごとに区切り、前回完了より後の境界に現在時刻が達した時点から対象とする。実行中に過ぎた境界の分を取り戻すために連続実行しない。
- 同期の選択は登録ジョブ名ごとに起動時に確定してよい。取得判定の現在時刻を揃え、既存の排他、実行中の再取得制限、タイムアウト、完了記録を保つ。登録時には実際の周期を反映し、同期するジョブの周期よりポーリング間隔が長いときに警告を記録する。ジョブ名、双方の時間、境界を逃す理由、`Umbraco:CMS:DistributedJobs:Period` の調整方法が分かること。警告では登録を妨げない。
