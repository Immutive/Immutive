# #521 休日編集で参照した権利表示

研究ブランチに残すのは自作の提出物・検査、再現手順、集計と識別用ハッシュ。追試では[固定した Quartz.NET](https://github.com/quartznet/quartznet/tree/f864a7d5c909a39d77e6baf1881c9685d33b6223) と依存を別途取得し、原本の表示を保持する。

## 上流

- [license.txt](https://github.com/quartznet/quartznet/blob/f864a7d5c909a39d77e6baf1881c9685d33b6223/license.txt) と `Directory.Build.props` は Apache-2.0。`HolidayCalendar.cs` と [選択したテスト5本・補助2本](Selected.csproj.in) のヘッダーには Marko Lahma の表示がある。ルートに独立した NOTICE はない。`src/Quartz.Dashboard/THIRD-PARTY-NOTICES.txt` は対象外の Lucide・Feather アイコンに関するもの。
- 本体には James House（`SQLiteDelegate.cs`）、Terracotta（`FileUtil.cs` 等）の表示もある。`Util/QueuedTaskScheduler.cs` は Microsoft の著作権表示があり、ファイル内に許諾条項を確認できなかった。本体の再配布前に出所と条件を確認する。

## NuGet の照合

`selected/obj` と `base/artifacts/obj` 配下の Quartz、Quartz.Analyzers、Quartz.Serialization.Newtonsoft の各 `project.assets.json` から、`targets` の `type=package` を ID と解決版で重複排除。Quartz の復元結果は群ごとに上書きされるため、C の復元時点を使った。他群では ValueCollections が1組減る。キャッシュの `.nuspec` と同梱文書を確認した。

| 対象 | 組数 | MIT | Apache-2.0 | Microsoft 独自条項 |
|---|---:|---:|---:|---:|
| net10.0 と解析器の netstandard2.0 | 49 | 46 | 2 | 1 |
| 復元した net11.0 も含む | 50 | 47 | 2 | 1 |

差は `Microsoft.NET.ILLink.Tasks 11.0.1`。SDK・OS は集計外。実行時に読み込んだ数は測定していない。

- ライセンス式のない6組のうち `NETStandard.Library 2.0.3`、`System.Buffers 4.5.1`、`System.Memory 4.5.5`、`System.Numerics.Vectors 4.5.0`、`System.Threading.Tasks.Extensions 4.5.4` は同梱の `LICENSE.TXT` が MIT。`Microsoft.NETCore.Platforms 1.1.0` は `dotnet_library_license.txt` §1 が開発・試験、§2 が配布条件を定める。
- Apache-2.0 は AwesomeAssertions 9.6.0 と Immutive.ValueCollections 1.1.1。後者は Immutive の著作権表示を含む NOTICE と LICENSE を同梱。49組中34組でファイル名に `notice` を含む文書を確認した（大小文字を区別せず、NUnit の旧版・第三者表示等を含む）。

## 保存範囲

上流・ライブラリの実装、テスト、変更済みコピー、DLL、パッケージ、画像、署名素材は保存対象外。`quartz.net.snk` は隔離ビルドでのみ参照し、成果物を公式版として扱わない。旧形式は上流テスト内で再構成し、保存データやテストログは転載しない。TimeZoneConverter 7.1.0 の README が挙げる CLDR・IANA・Windows・Rails 由来の対応表や OS の時刻帯データも取り込まない。

再配布を検討する場合は、対象ごとに Apache-2.0 §4 のライセンス添付・変更表示・帰属表示の保持・該当 NOTICE の伝達、MIT の著作権・許諾表示、個別条項とデータの条件を改めて照合する。
