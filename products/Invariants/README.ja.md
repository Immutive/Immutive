# Immutive.Invariants の開発

[English](README.md)

Invariants は条件を満たすデータだけでモデルを作ります。たとえば配達時間帯に「終了時刻が開始時刻より後」という条件を指定できます。[パッケージの使用例](../StructuralView/src/Immutive.Invariants/README.ja.md)を参照してください。

## 契約テストを実行する

Python 3.10 以降、[global.json](../StructuralView/global.json) で指定した .NET SDK、.NET 10 と 11 のランタイムを用意します。このディレクトリで次のコマンドを実行すると、本体とソース生成器の契約を単独で検証できます。

```sh
python eng/ci.py
```

一時ディレクトリで両バージョンのテストを Release 構成でビルドして実行します。ビルドやテストに失敗すると停止します。

## モノレポの外で開発する

出力先に新規ディレクトリを指定します。次の例ではリポジトリと同じ階層に作成します。

```sh
python eng/ci.py --export ../../../Invariants-work
cd ../../../Invariants-work
python eng/ci.py
```

出力先には本体、ソース生成器、契約テスト、ビルドに必要なファイルが揃います。編集内容は自動で同期されません。変更を提出する前に、リポジトリ内の[ソース](../StructuralView/src)と[テスト](../StructuralView/tests/InvariantsContracts)に反映してください。`src/Inputs` の共有ファイルは両製品に影響します。

## 検証範囲

NuGet のパッケージ作成と Source Link の検証には、StructuralView 配下で Git が管理するプロジェクトを使います。StructuralView の CI は Editing と Invariants の連携も検証します。これらは単独の契約テストの対象外です。
