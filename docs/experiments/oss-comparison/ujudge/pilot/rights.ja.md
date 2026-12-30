# Umbraco 予約公開の予備試験で扱う権利と範囲

## 対象の確定

対象は umbraco/Umbraco-CMS の PR 23127。Git オブジェクトから、統合版 `a5b7e0dac1f70c0318e72bcbc6f21c9ccd17f1c1` の唯一の親が変更前 `86abc3528df6d54fe7d89bc295d6e931ccb5f0d0` であることを確認した。差分は製品とツール8件、テスト4件。新規4件、変更8件、すべて C#。プロジェクト、依存指定、ライセンスやデータの変更なし。

両版の [LICENSE.md](https://github.com/umbraco/Umbraco-CMS/blob/86abc3528df6d54fe7d89bc295d6e931ccb5f0d0/LICENSE.md) は同じ blob `b8bda9d7a3879244bf75305a60b2729b3941a6a4`。Umbraco による MIT 許諾。ローカルでの複製、変更、実行に際し著作権表示と許諾全文を根のファイルごと維持する。[NOTICES.txt](https://github.com/umbraco/Umbraco-CMS/blob/86abc3528df6d54fe7d89bc295d6e931ccb5f0d0/NOTICES.txt) も同じ blob `b1a1b7ca5e3dec54f6ab6f14d717f15417a28f80`。第三者の通知には網羅性と許諾に関する留保があるので各依存の記載も調べた。追加の LICENSE 2件は Web UI クライアントの OpenID、ルーター配下。元の表示を保持する。これらの機能の動作や再配布は評価しない。

## C# ファイル別の確認

各ファイルと親のディレクトリの追加表示を調査した。「明示」は Umbraco 著作権と LICENSE 参照、「ルート」は個別指定なし。どちらもルート MIT のもとで扱う。調査した範囲では別主体の表示や例外を認めなかった。

|ファイル|変更|表示|
|---|---|---|
|src/Umbraco.Core/Configuration/Models/ScheduledPublishingSettings.cs|新規|ルート|
|src/Umbraco.Core/Configuration/Models/Validation/ScheduledPublishingSettingsValidator.cs|新規|明示|
|src/Umbraco.Core/Constants-Configuration.cs|変更|ルート|
|src/Umbraco.Core/DependencyInjection/UmbracoBuilder.Configuration.cs|変更|ルート|
|src/Umbraco.Infrastructure/BackgroundJobs/IDistributedBackgroundJob.cs|変更|ルート|
|src/Umbraco.Infrastructure/BackgroundJobs/Jobs/DistributedJobs/ScheduledPublishingJob.cs|変更|明示|
|src/Umbraco.Infrastructure/Services/Implement/DistributedJobService.cs|変更|ルート|
|tools/Umbraco.JsonSchema/UmbracoCmsSchema.cs|変更|ルート|
|tests/Umbraco.Tests.UnitTests/Umbraco.Core/Configuration/Models/Validation/ScheduledPublishingSettingsValidatorTests.cs|新規|明示|
|tests/Umbraco.Tests.UnitTests/Umbraco.Infrastructure/BackgroundJobs/Jobs/ScheduledPublishingJobTests.cs|変更|明示|
|tests/Umbraco.Tests.UnitTests/Umbraco.Infrastructure/Services/DistributedJobServiceTests.cs|新規|明示|
|tests/Umbraco.Tests.Integration/Umbraco.Infrastructure/Services/DistributedJobServiceTests.cs|変更|ルート|

関連箇所も確認した。ConfigurationValidatorBase、GlobalSetupTeardown、TestDatabaseFactory は明示。UmbracoOptionsAttribute、DistributedJobSettings、IUmbracoBuilder、UmbracoBuilder.BackgroundJobs、UmbracoBuilder.Services、DistributedBackgroundJobHostedService、DistributedBackgroundJobModel、IDistributedJobService、IDistributedJobRepository、DistributedJobRepository、SqliteTestDatabase はルート扱い。検証例に上流実装やテスト本文を転記しない。隔離した採点コピー内だけで参照版の4ファイルをそのまま適用する。

## 復元した依存

変更前の元の単体、統合プロジェクトで NuGet が解決したパッケージ名と版の組は各216、219、和集合230。依存先を含む復元済み22プロジェクトでは256組。ビルド工具なども含む。各パッケージの宣言、コミット、NuGet のダイジェストと参照元は `pilot-dependencies.tsv` に記録した。`inventory.py` は復元後の project.assets.json と NuGet キャッシュにある nuspec の宣言を読み、指定されたライセンスファイルの存在を確認する。件数はこの復元に限定し、製品全体の権利や実際にロードされた件数を表さない。

- 224組は式を明記。MIT 175、Apache-2.0 40、BSD-3-Clause 8、BSD-2-Clause 1。主なものは Microsoft.NET.Test.Sdk 18.4.0、NUnit3TestAdapter 4.6.0、Microsoft.Data.Sqlite 10.0.6（MIT）、Moq 4.20.72（BSD-3-Clause）、SQLitePCLRaw 2.1.11 の4パッケージ（Apache-2.0）。パッケージ内の表示や第三者通知を保持する。
- 同梱ファイル指定18組。NUnit 3.14.0 と Bogus 35.6.5 は MIT、J2N、Lucene.Net 本体と関連8組、NPoco、NCrontab は Apache-2.0。Microsoft.Data.SqlClient.SNI.runtime 5.2.0 と 6.0.2 はそれぞれの LICENSE.txt 第1項で開発・テスト用のインストールと使用を許諾。今回は SQL Server に接続しない。ImageSharp 3.1.12 と ImageSharp.Web 3.2.0 は同梱条件第2節のオープンソースソフトウェアでの利用条件を満たす MIT の Umbraco CMS 内に限り Apache-2.0 として扱う。別の製品や商用提供への流用判断はしない。
- 宣言なし3組。Dazinator.Extensions.FileProviders 2.0.0 は [nuspec のコミット](https://github.com/dazinator/Dazinator.Extensions.FileProviders/blob/03c3c8f867e12fa107a8a127cb7efc925eac437b/LICENSE) で MIT を確認。NPoco.Abstractions と NPoco.SqlServer 6.2.0 は NPoco 6.2.0 と同一のプロジェクト URL とソースコミット `e2f664d644ccf1b8acc6c612dce9a8ad548da9b2`。本体に Apache-2.0 の同梱表示あり。個別の配布物にはライセンス宣言がないので再利用判断を保留する。
- URL のみ11組。[DotNet.Glob](https://github.com/dazinator/DotNet.Glob/blob/3c09eba9417dfaf19e0106037880765fa7f85fad/LICENSE)、[Fare](https://github.com/moodmosaic/Fare/blob/v2.1.1/LICENSE)、[K4os.Compression.LZ4](https://github.com/MiloszKrajewski/K4os.Compression.LZ4/blob/1.3.8/LICENSE)、[NETStandard.Library 2.0.0](https://github.com/dotnet/standard/blob/v2.0.0/LICENSE.TXT) はコミットまたは該当版のタグで MIT を確認。[Markdown 2.2.1](https://github.com/hey-red/Markdown/blob/master/LICENSE) は指定 URL の blob `76ef8492e28b4acaa530ac952f99b6576f91ae1b` と第三者通知が MIT。該当バージョンの固定タグとの対応は未確認。旧 ASP.NET Core 1.0.2 の抽象化等4組、Microsoft.NETCore.Platforms 1.1.0 と NETStandard.Library 1.6.1 は旧 Microsoft 条項へのリンクで、同梱本文の確認はできていない。直接の素材利用・再配布の判断を留保する。

## スキーマ生成に伴う復元と追加製品

テストの前提を整えるため、Web UI クライアントでは `npm ci --ignore-scripts` の後に `npm run generate:jsonschema` を明示実行した。npm の初回取得は接続エラーとなり、再試行で復元・生成を確認した。内部リンク58件を含む1266パス、外部依存は固有の名前と版で1164組。typescript-json-schema 0.65.1 は BSD-3-Clause、TypeScript 5.9.3 は Apache-2.0。生成対象は umbraco-package-schema.json。UI 本体の動作・配布は試験外。

アプリ設定用 tools/Umbraco.JsonSchema を復元、ビルドして appsettings-schema.Umbraco.Cms.json を生成した。このプロジェクトの NuGet 45組のうち追加は MIT の4組で、上記の256組との和集合は260組。集計の再現手順、npm の内訳と留保は[4環境のスキーマ生成時の権利確認](../rights-main.ja.md)にまとめた。いずれも変更前の準備で、提出版のスキーマの内容まで保証しない。

B が追加指定したローカルの Immutive.Invariants 1.0.0 は nuspec に MIT を明記し、LICENSE、実行時ライブラリ、C# 生成器を同梱する。追加の NuGet 依存指定はない。上記の変更前の数には含めない。

## 素材の境界

対象の4テストファイルは C# で記述された値、モック、テスト専用 DB に生成する行を用いる。顧客データ、外部画像、文書、商標図版等を入力にしない。専用 DB は SQLite メモリ内、個別名、テストごとの新規スキーマ。既存 DB を流用しない。

元の統合プロジェクトには別の検査のための ImportResources.resx（uBlogsy、XsltSearch 等）、TestFiles.resx（XML、設定ファイル）、UrlAndDomains/package.xml の埋め込みがある。ビルドではローカルのアセンブリ等に含まれうる。これらの来歴、ルートの icon.png、静的資産全体の個別権利までは確認できていない。対象の入力に使わず、抽出・保存・再配布は保留する。未確認の依存・素材の直接利用が必要になった範囲は、許諾を確認するまで実行不能として区別する。

上流の一時コピー、上流差分、キャッシュ、データベース、ログ原本、シンボル、ビルド出力を持ち出さない。この調査結果は隔離したローカル評価用で、全依存の法的適合性の保証や別用途の許諾判断ではない。導入版で加わる製品と依存は各試行の復元後に差分を再確認する。
