# 開発方法

`global.json`で指定した.NET SDK、Python 3.10以降、Gitを使用します。製品の契約と開発規約の入口は[AGENTS.md](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/AGENTS.md)です。

## 変更を検証する

リポジトリのルートで、次のコマンドを実行します。

```bash
python3 eng/validate.py
```

WindowsでPython Launcherを使用する場合は、`py -3 eng/validate.py`でも同じ検証を実行できます。

リポジトリのメタデータ、警告・カバレッジ設定、文書内のローカルリンク、日英READMEとQuickStartの一致を確認します。検証スクリプトの高速なPython回帰テストも実行します。その後、restore、build、カバレッジ付きのtest、packを実行し、パッケージ内容、生成されたSource Linkの対応関係、独立した利用プロジェクトのコンパイル・実行を検証します。誤用を含む各ファイルで期待する`VC001`・`VC002`・`VC003`のいずれかが重大度の昇格なしでエラーになり、正常例への誤検出や無関係なコンパイルエラーがないことを確認します。同じサンプルを現行と最小対応ホストの両方で使用します。利用プロジェクトは新しいパッケージキャッシュから作成したnupkgを読み込み、ProjectReferenceには依存しません。

失敗した段階は画面と`artifacts/verification.json`に記録します。テスト実行ごとに`artifacts/test-results`配下へ新しいディレクトリを作ります。カバレッジの集計結果と開発パッケージは`artifacts`へ出力します。CIも同じ入口を使い、ジョブサマリーにカバレッジと未実行箇所を表示し、これらの成果物を7日間保持します。

対象を絞って確認する例です。

```bash
python3 eng/validate.py --check
python3 eng/validate.py --package-only
dotnet run --project examples/QuickStart -c Release
dotnet test tests/Immutive.ValueCollections.Tests -c Release --filter FullyQualifiedName~StandardInterface
dotnet test tests/Immutive.ValueCollections.Tests -c Release --filter FullyQualifiedName~ComplexityRegressionTests
```

計算量の回帰テストでは、ハッシュ計算に渡された値から集合全体の不要なコピーを検出します。現行.NETでは、互換Deque変換の割り当て量も、16要素と1024要素でwarm-up後に同一スレッドで比較します。この限定的な比較では定数サイズのwrapperを許容し、参照同一性、正確なバイト数、実行時間は固定しません。割り当て戦略を意図的に変更する場合は、測定条件も見直します。

`--check`は.NETを起動せず、リポジトリの検査と高速なPython回帰テストを実行します。`--package-only`には現在のバージョンに一致するnupkgとReleaseビルド出力が必要です。このモードでも、文書とパッケージ利用側の検証を行います。どちらのモードも製品のカバレッジは計測しません。Gitコミットがある場合、パッケージのメタデータと生成されたSource Linkは、このリポジトリの現在のコミットを指す必要があります。パッケージの生成と検証にはGitコミットが必要です。日英READMEはGitHub用の正本を維持し、`dotnet pack`でコミット固定の絶対URLに変換して`obj/package-readme/`に生成します。Python 3.10以降が必要です（Windowsは`python`、その他は`python3`。検証コマンドは自身のPythonを使用します）。パッケージ内のREADMEとメタデータを照合します。リンクは1行のインライン形式を使用し、画像はリポジトリ内画像または対応するHTTPSホストを使用します。未対応形式はエラーとして扱います。

Gitのオブジェクト形式はSHA-1とSHA-256に対応します。SHA-256では、このリポジトリのSource Linkに64桁すべてのコミットIDを設定します。SHA-1ではSDK標準の生成処理を使用します。

復元設定を明示する環境では、`--nuget-config path/to/nuget.config`を指定します。依存パッケージは、その設定の配布元または既存のNuGetキャッシュから利用できる必要があります。独立した利用プロジェクトは、常にローカルの`artifacts`フィードから復元します。

## 配布候補の品質報告書

CI の `verify` は、検証済みのnupkgを独立した利用側に復元し、整数4,096件のスナップショット構築を測定します。`release-preflight` は同じ実行のLinux・Windows検査記録、TRX、カバレッジ原本、パッケージを突き合わせます。ジョブの要約と `candidate-quality` 成果物（7日間）でMarkdown・JSONを確認できます。公開版と同じバージョンでも、検証対象はその実行でビルドした候補です。`release-candidate` には検証した nupkg と [版別の品質報告](quality.md) を含めます。通常の CI では公開しません。

- `payload_floor` は非圧縮の新しい連続領域が必要な場合の要素分（4,096 × 4 B）です。ヘッダー等を含む総割当量の下限とは区別します。所有権の移管や既存領域の再利用は対象外です。
- LinuxのReleaseビルドで階層型コンパイルを無効化し、1組のウォームアップ後、各64個を5組、順序を交互にして測定します。構築と事前確保した配列への格納を計測し、元の入力変更後の全要素を計測外で照合します。`paired_time_ratio` は各組のValueArray構築時間を同じ組のImmutableArray.CreateRangeで割った値の中央値です。測定ログには各組を残します。短時間の参考測定であり、最速値の保証や公開判定には使用しません。
- 手元で再集計するには、同じPR実行で使ったコミットをチェックアウトし、`verification` を `artifacts/`、`legacy-verification` を `artifacts/legacy/`、`release-candidate` を `artifacts/release/` に展開して `python3 eng/quality_candidate.py` を実行します。収集、生成、照合を各5回繰り返します。共通検査は `python3 -m unittest discover -s eng/quality`、製品固有の検査は通常の `--check` で実行できます。
- 保存済み報告書を再生成せずに検証する場合は、`candidate-quality` を `artifacts/` に展開して以下を実行します。未確認の組合せやカバレッジの適用範囲は報告書と[測定条件](#カバレッジ)で確認してください。

```bash
version=$(python3 -c 'import xml.etree.ElementTree as T; print(T.parse("Directory.Build.props").findtext("./PropertyGroup/Version"))')
python3 eng/quality/report.py verify artifacts/quality-input.json \
  "artifacts/release/Immutive.ValueCollections.$version.nupkg" artifacts/quality \
  --id Immutive.ValueCollections --version "$version" --commit "$(git rev-parse HEAD)"
```

### 履歴を更新する

PR の `release-preflight` で出力された `artifacts/quality/site/comparison.md` を確認します。測定条件が変わった場合は `eng/quality/policy.json` の profile を更新し、旧条件の結果とは比較しません。計測のぶれを確認するには同一コミットの検査を再実行し、実行回と両系列の時間を比較します。

1. 代表値として採用する実行の製品、版、コミット、nupkg、5対の測定値を照合します。複数回のうち都合のよい結果だけを採用しません。
2. `site/history.json` の新しい項目を `eng/quality/history.json` の末尾へ追加し、採用理由と CI 実行先を PR に記録します。履歴の編集・削除は PR 基準コミットと照合して拒否します。
3. 訂正は同じ版・条件で再測定した項目に `supersedes`（元の run URL）と `reason`（訂正理由）を追加します。過去の記録は残ります。

## 互換性

ランタイムパッケージは`netstandard2.0`と`net10.0`を対象にします。通常のCIでは現行.NET向けアセットを検証し、生成した同一のNuGetアーカイブをWindowsジョブへ渡して、Frameworkの共通契約テスト、利用コード、対応する最小のAnalyzerホストを検証します。4.7.2向けの利用コードは参照アセンブリに対してコンパイルし、net48の実行確認にはWindowsランナー搭載の4.8以降を使います。実行環境・利用側コンパイラー・このリポジトリをビルドするSDKの違いは[対応環境](compatibility.md)を参照してください。

CI では `python eng/windows_ci.py` で Framework 検証と Windows x64 のトリミング・Native AOT 検証を同時に実行します。両方が同じ候補パッケージを読み、専用の作業ディレクトリに復元します。両方が成功した場合のみ後続の `release-preflight` を実行します。Windows x64 の検証だけを再実行するには `python eng/check_aot.py artifacts --candidate-report artifacts/verification.json --rid win-x64` を使います。

WindowsでFrameworkの検証を再実行する場合は、`global.json`のSDK、SDK `8.0.100`、.NET Framework 4.8以降をインストールします。同じコミットのチェックアウトの`artifacts`へ検証済みパッケージを配置し、`py -3 eng/validate.py --legacy`を実行してください。製品を再ビルドせずに独立した利用プロジェクトを復元し、`artifacts/legacy-verification.json`とFrameworkのテスト結果を出力します。

通常CIとリリースCIでは、GitHub Releasesで公開した安定版 `1.0.0` を1.xの固定基準として毎回取得し、公開チェックサムとCIで固定したパッケージSHA-256の両方を照合してAPIを比較します。取得・照合の失敗時に比較を省略することはありません。開発版は公開版と異なるバージョンを使用し、公開要求とは区別します。基準の変更は公開契約のレビューを伴う変更として扱います。ローカル検証では比較対象を自動選択しません。比較対象のリリース版を明示する場合は、次のように指定します。

```bash
python3 eng/validate.py --baseline path/to/Immutive.ValueCollections.previous.nupkg
```

バージョンを固定したAPI互換性ツールは、この明示的な比較時にだけ復元します。基準には異なるバージョンのパッケージを指定し、自己比較は拒否します。API互換性の検査だけでは、利用側のコンパイル、オーバーロード解決、動作上の契約は検証できません。

## カバレッジ

通常の検証コマンドは、バージョンを固定した`coverlet.collector`と[eng/coverage.runsettings](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/eng/coverage.runsettings)を使い、VSTest経由で行・分岐カバレッジを収集します。テストSDKとcollectorのバージョン、実行したSDK、測定設定を結果に記録します。collectorにはVSTestのデータ収集機構を使用し、Microsoft Testing Platformは使用しません。設定の根拠は[Coverletの連携ガイド](https://github.com/coverlet-coverage/coverlet/blob/v10.1.1/Documentation/VSTestIntegration.md)を参照してください。

次の対象を独立して集計します。

ランタイムのカバレッジは`net10.0`アセットで測定します。Frameworkジョブでは互換用アセットの契約を別途実行検証しますが、全ターゲットの行・分岐カバレッジを測定するわけではありません。

| 対象 | アセンブリ | ソース |
| --- | --- | --- |
| ランタイム | `Immutive.ValueCollections` | `src/Immutive.ValueCollections` |
| アナライザー | `Immutive.ValueCollections.Analyzers` | `src/Immutive.ValueCollections.Analyzers` |

`artifacts/coverage-summary.json`には、実行済み数・総数、ファイル別の結果、未実行のクラス・メソッド・行、不完全な分岐の数を保存します。`artifacts/coverage-summary.md`には読みやすい一覧を出力します。元のCoberturaレポートとTRXは、そのテスト実行のディレクトリに残ります。製品の測定結果が欠落・空の場合、対象外のアセンブリが混入した場合、分岐データが不正な場合、詳細の集計値がCoberturaの総計に一致しない場合は検証を失敗させます。

VSTestが、同じCoberturaレポートの完全に同一なコピーを複数添付する場合があります。この場合は1回だけ集計し、すべての添付パスと内容のSHA-256を記録します。内容が異なるレポートは暗黙に結合せず、検証を失敗させます。テスト失敗時でもカバレッジが取得できた場合は、診断用であることを明記して保存します。最終結果はテスト失敗のままとし、そのレポートは以後の基準値に使用できません。

手書きの製品ファイルと自動プロパティは除外せず、属性による追加除外も設定しません。`obj`配下の生成ソースが計測された場合は別欄へ記録し、手書きコードの達成率には混ぜません。シーケンスポイントが報告されなかったファイルも、宣言だけのファイルを含めて確認用に列挙します。計数単位はCoverletの「メソッド内の行」に合わせるため、同じソース行にある別のメソッドも残ります。分母がゼロの場合は`n/a`とし、未実行箇所がある測定値を丸めて100%と表示することはありません。

Coverletは、コンパイラーが生成するすべての命令を計数するわけではありません。特に[Coverlet 10.1.1は到達不能分岐を除外します](https://github.com/coverlet-coverage/coverlet/releases/tag/v10.1.1)。これらの測定条件はレポートにも記載します。カバレッジが示すのは計測対象コードの実行状況であり、公開契約がすべて正しいことの証明ではありません。

各アセンブリの手書きコードについて、計測対象の行・分岐100%を目標にします。基準を明示しない通常の検証では、有効な測定結果を要求して不足をすべて表示し、根拠のない数値の下限は設定しません。実測値を基準にするには、レビュー済みの`coverage-summary.json`を別途保存して、次のように指定します。

```bash
python3 eng/validate.py --coverage-baseline path/to/reviewed-coverage-summary.json
```

各アセンブリの行・分岐カバレッジが、それぞれ基準を下回らないことを要求します。比較には丸めた割合ではなく正確な計数値を使い、テストに合格した実行のレポートだけを基準として受け付けます。ツールのバージョン、SDK、対象フレームワーク、ビルド構成、測定設定が異なる基準は、レビューと再測定が必要です。今回の出力ファイルを、それ自身の基準にはできません。

## Builderのモデルベーステスト

テスト用の`FsCheck.Xunit`を固定バージョンで参照し、.NET 10と実パッケージのFramework実行で同じプロパティを検証します。長さを制限した操作列を生成して、各操作の結果を独立したBCL参照モデルと比較します。以前のスナップショットを保持し、後続の編集後も内容・比較ポリシー・キャッシュ済みハッシュを再確認します。これらのプロパティでは製品のimmutable操作を参照モデルに使用しません。

プロパティだけを実行する場合は、次のコマンドを使います。

```bash
dotnet test tests/Immutive.ValueCollections.Tests -c Release --filter FullyQualifiedName~ModelProperties
```

各プロパティに生成件数、サイズ上限、再現用seedを指定しています。整数配列から操作と引数を生成するため、失敗時には操作列と値を縮小できます。小さな値域を使用し、重複、削除、比較規則、空状態への遷移を繰り返します。xUnitの件数はプロパティの数であり、生成ケースや個々の操作の総数ではありません。入力の上限を設け、自己挿入の無制限な増殖を防ぎます。

失敗時はFsCheckが出力したseed、縮小後の引数、失敗した操作、対象フレームワーク、コミットをIssueやPRに記録します。不具合を確認したら、短い再現例の回帰テストも追加してください。別の生成系列を探索する場合は、ローカルでプロパティの`Replay` seedを変更します。失敗を再現するには、その出力に示されたseedを使います。再現と縮小の詳細は[FsCheckの実行ガイド](https://fscheck.github.io/FsCheck/RunningTests.html)を参照してください。

## 対象を絞ったミューテーションテスト

コレクションの契約には、固定seedの参照モデルと小さな入力集合の網羅検査を使用します。更新履歴を分岐させて保持中のスナップショットと公開ビューを再検査し、単回列挙の入力、Builder自身の入力、独立した比較ポリシー、ハッシュの初回並列計算も検証します。アサーションの検出力を調べるミューテーション検査では、独自のリスト操作、検索操作、ソート検証、値の等価性、Orderedストレージ、ハッシュキャッシュ、Builder、永続ハッシュ集合を対象にします。

```bash
dotnet tool restore
cd tests/Immutive.ValueCollections.Tests
dotnet stryker --config-file stryker-config.json --output ../../artifacts/mutation
```

設定では`Builders.cs`、`SpecializedBuilders.cs`、`ValueSet.cs`を含む9つの製品ファイルに限定し、テスト単位のカバレッジを使用して、並列数2で実行します。関係するPRで自動実行し、手動起動にも対応します。通常の検証コマンドではミューテーションテストを実行しません。スコアの合格下限は設けず、生存した変更をレビューし、検出済み、生存、未実行、タイムアウト、無効をレポートで区別します。生存以外の結果をすべて欠陥検出と扱ってはいけません。ハッシュアルゴリズムの変更は、衝突分布が変わっても等価性の法則を維持する場合があります。その変更を検出するためだけに、特定のハッシュ値を公開契約へ加えないでください。結果はローカルまたはCIの成果物として保持し、ダッシュボードへは送信しません。

`break-on-initial-test-failure` を有効にし、初期テストが1件でも失敗したらミューテーションテストを停止します。

## 性能測定

既定のソリューションでは、QuickStartと追加依存のない動作確認用プロジェクトをビルドします。性能測定は実行しません。関係する変更の動作確認には、次のコマンドを使用します。

```bash
dotnet run --project benchmarks/Immutive.ValueCollections.Benchmarks -c Release -- --smoke
```

BenchmarkDotNetのプロジェクトは測定用の依存パッケージを復元するため、既定のソリューションと通常のCI検証の対象外です。スナップショット保持は別に測定し、JSONへ記録します。操作の比較表、comparer、実行時のフィルター、結果の解釈は[benchmarkガイド](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/benchmarks/README.ja.md)を参照してください。

性能の評価には、コミット、runtime、実行環境、負荷条件、割り当てメモリ量を併記します。測定結果に加えて、文書化した計算量の契約と正しさのテストを維持します。

## Harnessの改善

編集時は対象を絞ったテストを使い、完了前には全体の検証コマンドを実行します。複数のストレージ実装へ共通の契約テストを適用し、再現可能な参照モデルや小さい状態空間の全探索を活用します。法則テストやmutationは、残る具体的なリスクに応じて追加します。重い性能・mutation検証は、関係するコードが変わるときに実行します。

実際の失敗、見逃し、迷った手順、繰り返すコストを起点にHarnessを改善します。コマンドの再現性と、失敗後に次の行動が分かる出力を維持します。別の管理フレームワークや重複した規約文書は増やしません。

コミットする文書は、そのコミットの実装を説明します。コードの変更と同時に日英文書、XMLコメント、実行可能サンプルを更新します。設計の経緯、比較した案、作業履歴はIssue・PRへ記録し、現在の契約を理解するために必要な箇所だけリンクします。

## パッケージ

パッケージに `LICENSE` と `NOTICE` を含めます。配布は[製品別の手順](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md)、保守状況は [Issue #17](https://github.com/Immutive/Immutive/issues/17) で確認します。

## 公開用測定データ

`python3 eng/check_publication_evidence.py --write` でレビュー済みCSVから日英114行の比較表を再生成する。重点測定・保持メモリ・測定コミット・runを照合し、`docs/publication-evidence.json` のチェックサムを更新する。通常の検証では両言語の比較表、必須CSVケース、チェックサムを確認する。安定版preflightは測定基準とコミット済み性能関連入力も照合する（版番号だけの変更は許容）。API・計算量・XML・スキルの意味的なレビューは別途必要。
