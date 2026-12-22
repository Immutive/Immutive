# パッケージとエージェントの利用

[English](../en/package.md) · [README](../../README.ja.md)

## ランタイムパッケージ

PackageId、アセンブリ名、ルート名前空間は `Immutive.ValueCollections` です。`netstandard2.0`と`net10.0`のアセット、ランタイムのXMLドキュメント、VC001・VC002・VC003 Analyzer、英日ドキュメント、エージェントスキルを含みます。実行環境とコンパイラーの組み合わせは[対応環境](compatibility.md)を参照してください。

## リリース版の導入

### NuGet.org（推奨）

[Immutive.ValueCollections](https://www.nuget.org/packages/Immutive.ValueCollections)の正式版を追加します。例えば次のように版を指定します。

```bash
dotnet add package Immutive.ValueCollections --version 1.0.1
```

通常のNuGet.orgパッケージソースを使用します。Visual StudioではNuGetパッケージマネージャーでnuget.orgを選択し、`Immutive.ValueCollections`を検索して使用する正式版を選びます。NuGet.org上のパッケージ所有者は`Immutive`です。

### GitHub Releaseからの導入

利用する[GitHub Release](https://github.com/Immutive/ValueCollections/releases)から`.nupkg`と`SHA256SUMS`をダウンロードします。チェックサムを確認し、パッケージをローカルのディレクトリに置きます。そのディレクトリをNuGetのパッケージソースとして登録し、取得した版を指定します。

```bash
dotnet nuget add source /absolute/path/to/packages --name ImmutiveReleases
dotnet add package Immutive.ValueCollections --version RELEASE_VERSION
```

ディレクトリと`RELEASE_VERSION`を実際の値に置き換えてください。依存パッケージを復元するため、nuget.orgなどのソースも有効にします。GitHub ReleaseのダウンロードURL自体はNuGetフィードではありません。Visual StudioではNuGetパッケージマネージャーの「パッケージソース」に同じローカルディレクトリを登録できます。

[リリースワークフロー](releasing.md)は、現行.NETとWindowsの.NET Frameworkでパッケージを検証してから、バージョン付きのGitHub Releaseへ添付します。NuGet.orgの正式版はこのアーカイブを再ビルドせず公開し、公開フィードで所有者・署名・内容一致・Source Link・隔離consumerの実行を検証します。NuGet.orgでリポジトリ署名が付与されるため、GitHub Releaseのアーカイブのチェックサムは公開フィードの署名付きパッケージとは異なります。開発用パッケージは`python3 eng/validate.py`で生成し、CIのartifactとして保持します。

ソースとパッケージにはApache-2.0を適用します。アーカイブに`LICENSE`と`NOTICE`を含め、NuGetのライセンス式は`Apache-2.0`です。

## ライブラリのソースコードをデバッグする

Runtimeの両TFMとAnalyzerのDLLにはPortable PDBを埋め込み、Source Linkでビルド時のGitコミットのソースを参照します。別のシンボルパッケージは不要です。

Visual Studioで利用プロジェクトをデバッグするには、[デバッグ設定](https://learn.microsoft.com/ja-jp/visualstudio/debugger/how-to-improve-diagnostics-debugging-with-sourcelink)の「ツール > オプション > デバッグ > 全般」で「マイ コードのみを有効にする」を無効にし、「Source Link サポートを有効にする」を有効にします。ライブラリの呼び出しでステップイン（F11）するか、モジュールウィンドウでシンボルの状態を確認してください。

GitHub上の対応するコミットへアクセスできることが必要です。Releaseビルドでは最適化によりステップ位置やローカル変数の表示が変わる場合があります。デバッグシンボルの埋め込みは最適化を無効にしません。

## Analyzer

VC001・VC002・VC003は既定でエラーです。VC001は1.0.0では警告だったため、更新時には組み込み参照比較の修正が必要になる場合があります。参照同一性の比較が意図的なら `ReferenceEquals` を使用してください。Analyzerは静的に識別できる値コレクションの組み込み参照比較を検出します。dynamicの実行時の値は解析しません。

VC002はライブラリの値コレクション型とライブラリ自身の更新用拡張メソッドに対する不変更新の戻り値を破棄した場合（直接の条件付き呼び出しを含む）のエラーです。戻り値を保持する（`values = values.Add(item)`）か、意図的な破棄を明示（`_ = values.Add(item)`）します。Builderの更新、標準不変インターフェース型からの呼び出し、ref/out引数のあるメソッド、外部メソッド・外部拡張メソッドはこの診断の対象外です。VC003は、ライブラリのスナップショット構築・変換（`Build`、`ToValue*`、コレクションファクトリー）と `ToBuilder` の戻り値の直接破棄を検出します。戻り値を保持するか意図的な破棄を明示します。直接のコンストラクター式、`MoveToImmutable`、`UnsafeMoveFrom`、ref/out引数のあるメソッド、外部メソッドはVC003の対象外です。Analyzerは所有権の独占や要素の深い不変性を証明しません。移行時には.editorconfigで `dotnet_diagnostic.VC001.severity = warning` などの設定もできますが、明示的に正しい操作を記述することを推奨します。

## 同梱スキル

restoreされたパッケージの `skills/immutive-valuecollections/SKILL.md` と、隣接する参照資料を読みます。プロジェクトで解決されたパッケージバージョンに対応するスキルを使ってください。

`obj/project.assets.json` とNuGetのglobal-packagesディレクトリから検出できます。補助ツールの `dotnet-inspect` はスキルを列挙し、`dotnet-package-skills install` は `.agents/skills` へコピーできます。利用するエージェントに合わせて検出方法を設定し、パッケージ更新時には導入したスキルも更新します。restoreだけで、すべてのエージェントにスキルが登録されるわけではありません。

パッケージには、利用側リポジトリへ指示ファイルを自動コピーするビルドターゲットを含めません。

形式と配布方法の参照先:

- [Agent Skills仕様](https://agentskills.io/specification)。原文: “YAML frontmatter followed by Markdown content.”
- [Microsoft: Delivering Skills in NuGet packages](https://devblogs.microsoft.com/dotnet/delivering-skills-in-nuget-packages/)。原文: “updated skills can be co-located with updated binaries.”

## 検証

Harnessは、実際のパッケージ内の識別情報、XMLドキュメント、Analyzer配置、スキルのバイト一致を検証します。そのパッケージだけを参照する独立した利用プロジェクトをビルド・実行し、誤った参照比較・不変更新結果の破棄・構築結果の破棄を行うサンプルを重大度の昇格設定なしでビルドし、対応するVC001・VC002・VC003のエラーで失敗することも確認します。コンパイル成功だけでAnalyzerが読み込まれたと判定しません。
