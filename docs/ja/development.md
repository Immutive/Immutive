# 開発方法

`global.json`で指定した.NET SDK、Python 3.10以降、Gitを使用します。製品の契約と開発規約の入口は[AGENTS.md](https://github.com/Immutive/ValueCollections/blob/main/AGENTS.md)です。

## 変更を検証する

リポジトリのルートで、次のコマンドを実行します。

```bash
python3 eng/validate.py
```

WindowsでPython Launcherを使用する場合は、`py -3 eng/validate.py`でも同じ検証を実行できます。

リポジトリのメタデータ、警告設定、文書内のローカルリンク、日英READMEとQuickStartの一致を確認し、restore、build、test、packを実行します。その後、パッケージ内容、生成されたSource Linkの対応関係、独立した利用プロジェクトのコンパイル・実行を検証します。誤用を含む別の利用コードでは、`VC001`だけが検出される必要があります。利用プロジェクトは新しいパッケージキャッシュから作成したnupkgを読み込み、ProjectReferenceには依存しません。

失敗した段階は画面と`artifacts/verification.json`に記録します。テスト結果は`artifacts/test-results`、開発パッケージは`artifacts`へ出力します。CIも同じ入口を使い、これらの成果物を7日間保持します。

対象を絞って確認する例です。

```bash
python3 eng/validate.py --check
python3 eng/validate.py --package-only
dotnet run --project examples/QuickStart -c Release
dotnet test tests/Immutive.ValueCollections.Tests -c Release --filter FullyQualifiedName~StandardInterface
```

`--check`はリポジトリの静的検査だけを実行します。`--package-only`には現在のバージョンに一致するnupkgとReleaseビルド出力が必要です。このモードでも、文書とパッケージ利用側の検証を行います。Gitコミットがある場合、パッケージのメタデータと生成されたSource Linkは、このリポジトリの現在のコミットを指す必要があります。Gitコミットがない場合は、その対応関係を未検証として記録します。

Gitのオブジェクト形式はSHA-1とSHA-256に対応します。SHA-256では、このリポジトリのSource Linkに64桁すべてのコミットIDを設定します。SHA-1ではSDK標準の生成処理を使用します。

復元設定を明示する環境では、`--nuget-config path/to/nuget.config`を指定します。依存パッケージは、その設定の配布元または既存のNuGetキャッシュから利用できる必要があります。独立した利用プロジェクトは、常にローカルの`artifacts`フィードから復元します。

## 互換性とカバレッジ

公開済みパッケージとの比較は暗黙に実行しません。比較対象のリリース版を明示する場合は、次のように指定します。

```bash
python3 eng/validate.py --baseline path/to/Immutive.ValueCollections.previous.nupkg
```

バージョンを固定したAPI互換性ツールは、この明示的な比較時にだけ復元します。基準には異なるバージョンのパッケージを指定し、自己比較は拒否します。API互換性の検査だけでは、利用側のコンパイル、オーバーロード解決、動作上の契約は検証できません。

テストプロジェクトに`coverlet.collector`が設定されている場合、通常の検証コマンドはXPlat Code Coverage collectorを使ってlineとbranchのカバレッジを収集します。設定されていない場合、結果には未設定と記録します。テストが成功したという理由だけで、カバレッジ100%とは報告しません。

## 性能測定

既定のソリューションでは、QuickStartと追加依存のない軽量benchmarkをビルドします。通常の検証コマンドは性能測定を実行しません。関係する変更を測定する場合は、次のコマンドを使用します。

```bash
dotnet run --project benchmarks/Immutive.ValueCollections.Benchmarks -c Release
```

BenchmarkDotNetのプロジェクトは測定用の依存パッケージを復元するため、既定のソリューションとCI検証の対象外です。次のように、変更に関係するケースへ絞って測定します。

```bash
dotnet run --project benchmarks/Immutive.ValueCollections.BenchmarkDotNet -c Release -- --filter '*SequenceBenchmarks.Index*'
```

性能の評価には、コミット、runtime、実行環境、負荷条件、割り当てメモリ量を併記します。測定結果に加えて、文書化した計算量の契約と正しさのテストを維持します。

## Harnessの改善

編集時は対象を絞ったテストを使い、完了前には全体の検証コマンドを実行します。複数のストレージ実装へ共通の契約テストを適用し、再現可能な参照モデルや小さい状態空間の全探索を活用します。法則テストやmutationは、残る具体的なリスクに応じて追加します。重い性能・mutation検証は、関係するコードが変わるときに実行します。

実際の失敗、見逃し、迷った手順、繰り返すコストを起点にHarnessを改善します。コマンドの再現性と、失敗後に次の行動が分かる出力を維持します。別の管理フレームワークや重複した規約文書は増やしません。

コミットする文書は、そのコミットの実装を説明します。コードの変更と同時に日英文書、XMLコメント、実行可能サンプルを更新します。設計の経緯、比較した案、作業履歴はIssue・PRへ記録し、現在の契約を理解するために必要な箇所だけリンクします。

## パッケージ

CIは開発用の成果物を作成し、公開は行いません。レジストリへの公開前に、ライセンスと配布先を決定します。現在の作業は[移植Issue](https://github.com/Immutive/ValueCollections/issues/7)で管理します。
