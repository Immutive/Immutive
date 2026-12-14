# パッケージとエージェントの利用

[English](../en/package.md) · [README](../../README.ja.md)

## ランタイムパッケージ

PackageId、アセンブリ名、ルート名前空間は `Immutive.ValueCollections` です。`net10.0` を対象とし、ランタイムのXMLドキュメント、VC001 Analyzer、英日ドキュメント、エージェントスキルを含みます。

開発中は `python3 eng/validate.py` が生成したnupkgをローカルのパッケージソースから利用します。パッケージ公開にはライセンスと配布先の決定が必要です。このリポジトリから自動的にパッケージを公開する処理はありません。

VC001の重大度はWarningです。利用側でエラーにする場合は.editorconfigに `dotnet_diagnostic.VC001.severity = error` を指定できます。Analyzerは静的に識別できる値コレクションの組み込み参照比較を検出します。dynamicの実行時の値は解析しません。

## 同梱スキル

restoreされたパッケージの `skills/immutive-valuecollections/SKILL.md` と、隣接する参照資料を読みます。プロジェクトで解決されたパッケージバージョンに対応するスキルを使ってください。

`obj/project.assets.json` とNuGetのglobal-packagesディレクトリから検出できます。補助ツールの `dotnet-inspect` はスキルを列挙し、`dotnet-package-skills install` は `.agents/skills` へコピーできます。利用するエージェントに合わせて検出方法を設定し、パッケージ更新時には導入したスキルも更新します。restoreだけで、すべてのエージェントにスキルが登録されるわけではありません。

パッケージには、利用側リポジトリへ指示ファイルを自動コピーするビルドターゲットを含めません。

形式と配布方法の参照先:

- [Agent Skills仕様](https://agentskills.io/specification)。原文: “YAML frontmatter followed by Markdown content.”
- [Microsoft: Delivering Skills in NuGet packages](https://devblogs.microsoft.com/dotnet/delivering-skills-in-nuget-packages/)。原文: “updated skills can be co-located with updated binaries.”

## 検証

Harnessは、実際のパッケージ内の識別情報、XMLドキュメント、Analyzer配置、スキルのバイト一致を検証します。そのパッケージだけを参照する独立した利用プロジェクトをビルド・実行し、意図的に参照比較を行うサンプルでVC001の発生も確認します。コンパイル成功だけでAnalyzerが読み込まれたと判定しません。
