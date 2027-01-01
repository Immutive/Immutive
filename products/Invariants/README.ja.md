# Immutive.Invariants

[English](README.md)

Invariants は条件を満たすデータだけでモデルを作ります。たとえば、終了時刻が開始時刻より前の配達時間帯を拒否できます。

[GitHub Release 1.8.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.8.0) から `.nupkg` をダウンロードします。[導入手順と使用例](../StructuralView/src/Immutive.Invariants/README.ja.md)に沿って、生成された `Create` と `TryCreate` を試せます。StructuralView は不要です。

1.1.0 では、同じ `TryCreate` の規則で[希望に最も近い受注可能な数量を探せます](../StructuralView/src/Immutive.Invariants/README.ja.md#希望に最も近い受注可能な数量を探す)。希望が 41 個なら、4 件の判定で 39 個を提案できます。上限を 3 件にすると、受注できる数量があるかはまだ分かりません。テスト用に作った入力で変更前後の規則を比較する機能も試せます。

1.2.0 では[変更した項目に関係する規則を調べる](../StructuralView/src/Immutive.Invariants/README.ja.md#変更した項目に関係する規則を調べる)ことができます。確定時は全規則を検査してモデルと違反一覧を取得します。

1.3.0 では[入力途中で判定できる規則を調べる](../StructuralView/src/Immutive.Invariants/README.ja.md#入力途中で判定できる規則を調べる)ことができ、違反した範囲の両端も取得できます。全項目がそろい、規則を満たすとモデルを取得できます。

1.4.0 ではビルド時に[同時に満たせない規則を調べる](../StructuralView/src/Immutive.Invariants/README.ja.md#同時に満たせない規則を調べる)ことができます。整数比較の組合せが矛盾すると INV005 が関係する規則を示します。

1.5.0 では、在庫の変更で受けられなくなる注文を[指定範囲の解析](../StructuralView/src/Immutive.Invariants/README.ja.md#成立範囲と変更の影響を調べる)で特定できます。任意ツールが信頼済みのビルドのファクトリを呼び、成立例と拒否理由を表示します。

1.6.0 では、広い整数範囲から[成立例か矛盾する規則を探す](../StructuralView/src/Immutive.Invariants/README.ja.md#成立例か矛盾する規則を探す)ことができます。たとえば在庫がすべて予約済みなら、最低注文数と在庫の制約が両立しないと分かります。未対応の式や探索の打ち切りは未確定として扱います。

1.7.0 では、標準探索が途中で止まるときも、[2倉庫の出荷数を Z3 で調べる](../StructuralView/src/Immutive.Invariants/README.ja.md#2倉庫の出荷数を-z3-で調べる)ことができます。任意ツールで別途導入した Z3 を明示したときだけ起動します。本体や通常ビルドの依存は変わりません。

1.8.0 では [金額と承認条件から受注できる入力を探す](../StructuralView/src/Immutive.Invariants/README.ja.md#金額と承認条件から受注できる入力を探す)ことができます。`--solve` に `--finite` を追加し、全項目の範囲や値を指定します。金額の丸めや支払方法による分岐には、既存の C# 規則を使います。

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
