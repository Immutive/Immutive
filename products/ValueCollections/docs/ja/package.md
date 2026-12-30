# パッケージとエージェントの利用

[English](../en/package.md) · [README](../../README.ja.md)

## ランタイムパッケージ

PackageId、アセンブリ名、ルート名前空間は `Immutive.ValueCollections` です。`netstandard2.0`と`net10.0`のアセット、ランタイムのXMLドキュメント、VC001・VC002・VC003 Analyzer、英日ドキュメント、エージェントスキルを含みます。実行環境とコンパイラーの組み合わせは[対応環境](compatibility.md)を参照してください。

[GitHub Release 1.1.2](https://github.com/Immutive/Immutive/releases/tag/valuecollections/v1.1.2) から `.nupkg` をダウンロードし、同じ版の `release.json` にある SHA-256 と照合します。[導入例](../../README.ja.md#クイックスタート)と[1.1.2 の品質報告](https://immutive.github.io/Immutive/ja/reports/#Immutive.ValueCollections-1.1.2)を参照してください。

旧版 1.0.1 と 1.0.2 は NuGet.org で一覧非表示・非推奨です。[配布手順](https://github.com/Immutive/Immutive/blob/main/docs/release-route.md)を参照してください。

ソースとパッケージには Apache-2.0 を適用し、アーカイブに `LICENSE` と `NOTICE` を含めます。

## 開発版を試す

モノレポの `products/ValueCollections` から `dotnet run --project examples/QuickStart` を実行すると、リストの値比較と辞書の編集前後の振る舞いを確認できます。

## ライブラリのソースコードをデバッグする

Runtimeの両TFMとAnalyzerのDLLにはPortable PDBを埋め込み、Source Linkでビルド時のGitコミットのソースを参照します。別のシンボルパッケージは不要です。

Visual Studioで利用プロジェクトをデバッグするには、[デバッグ設定](https://learn.microsoft.com/ja-jp/visualstudio/debugger/how-to-improve-diagnostics-debugging-with-sourcelink)の「ツール > オプション > デバッグ > 全般」で「マイ コードのみを有効にする」を無効にし、「Source Link サポートを有効にする」を有効にします。ライブラリの呼び出しでステップイン（F11）するか、モジュールウィンドウでシンボルの状態を確認してください。

GitHub上の対応するコミットへアクセスできることが必要です。Releaseビルドでは最適化によりステップ位置やローカル変数の表示が変わる場合があります。デバッグシンボルの埋め込みは最適化を無効にしません。

## Analyzer

VC001・VC002・VC003は既定でエラーです。VC001は1.0.0では警告だったため、更新時には組み込み参照比較の修正が必要になる場合があります。参照同一性の比較が意図的なら `ReferenceEquals` を使用してください。Analyzerは静的に識別できる値コレクションの組み込み参照比較を検出します。dynamicの実行時の値は解析しません。

VC002はライブラリの値コレクション型とライブラリ自身の更新用拡張メソッドに対する不変更新の戻り値を破棄した場合（直接の条件付き呼び出しを含む）のエラーです。戻り値を保持する（`values = values.Add(item)`）か、意図的な破棄を明示（`_ = values.Add(item)`）します。Builderの更新、標準不変インターフェース型からの呼び出し、ref/out引数のあるメソッド、外部メソッド・外部拡張メソッドはこの診断の対象外です。

開発版では、C# のコレクション初期化子が暗黙に呼ぶ不変更新の `Add` も要素ごとに VC002 で検出します。公開済みの 1.1.2 ではこの誤りを検出できません。たとえば `var values = new ValueList<int>(new[] { 1 }) { 2 };` には `1` だけが残ります。初期化子が `Add(2)` の返すスナップショットを破棄するため、エラーは `2` を指します。`Items` が `IValueList<int>` 型の場合の `new Model { Items = { 2 } }` でも同じです。

両方の値をコンストラクターに渡すには `var values = new ValueList<int>(new[] { 1, 2 });` と書きます。C# 12 以降なら `ValueList<int> values = [1, 2];` でも両方の値が残ります。既存の値を編集するときは `values = values.SetItem(0, 3);` として結果の `[3, 2]` を保持します。変更可能な Builder では `var values = new ValueListBuilder<int> { 1, 2 }.Build();` のように初期化子が使えます。

VC003は、ライブラリのスナップショット構築・変換（`Build`、`ToValue*`、`SelectToValueArray`、コレクションファクトリー）と `ToBuilder` の戻り値の直接破棄を検出します。`ToValueLookup`、`ToValueMultiSet`、両方の Builder の `Build()`、`ValueMultiSet` のファクトリーも対象です。戻り値を保持するか意図的な破棄を明示します。直接のコンストラクター式、`MoveToImmutable`、`UnsafeMoveFrom`、ref/out引数のあるメソッド、外部メソッドはVC003の対象外です。Analyzerは所有権の独占や要素の深い不変性を証明しません。移行時には.editorconfigで `dotnet_diagnostic.VC001.severity = warning` などの設定もできますが、明示的に正しい操作を記述することを推奨します。

1.1.0 以降では、条件付きアクセスが続く式でも最後の戻り値を破棄すると VC002 または VC003 が出ます。たとえば `ValueLookup<int, int>?[]? groups` が null または要素数 1 以上のとき、`groups?[0]?.RemoveKey(1);` は元のグループを変更しません。更新結果を使うには `var updated = groups?[0]?.RemoveKey(1);` とし、意図して破棄するときは `_ = groups?[0]?.RemoveKey(1);` と明示します。

## 同梱スキル

restoreされたパッケージの `skills/immutive-valuecollections/SKILL.md` と、隣接する参照資料を読みます。プロジェクトで解決されたパッケージバージョンに対応するスキルを使ってください。

`obj/project.assets.json` とNuGetのglobal-packagesディレクトリから検出できます。補助ツールの `dotnet-inspect` はスキルを列挙し、`dotnet-package-skills install` は `.agents/skills` へコピーできます。利用するエージェントに合わせて検出方法を設定し、パッケージ更新時には導入したスキルも更新します。restoreだけで、すべてのエージェントにスキルが登録されるわけではありません。

パッケージには、利用側リポジトリへ指示ファイルを自動コピーするビルドターゲットを含めません。

形式と配布方法の参照先:

- [Agent Skills仕様](https://agentskills.io/specification)。原文: “YAML frontmatter followed by Markdown content.”
- [Microsoft: Delivering Skills in NuGet packages](https://devblogs.microsoft.com/dotnet/delivering-skills-in-nuget-packages/)。原文: “updated skills can be co-located with updated binaries.”

## 検証

Harnessは、実際のパッケージ内の識別情報、XMLドキュメント、Analyzer配置、スキルのバイト一致を検証します。そのパッケージだけを参照する独立した利用プロジェクトをビルド・実行し、誤った参照比較・不変更新結果の破棄・構築結果の破棄を行うサンプルを重大度の昇格設定なしでビルドし、対応するVC001・VC002・VC003のエラーで失敗することも確認します。コンパイル成功だけでAnalyzerが読み込まれたと判定しません。
