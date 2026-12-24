# Immutability Alpha の診断比較

検証スクリプトはチェックアウトした製品の版を参照する。Alpha の結果を追試するには [配布タグ](https://github.com/Immutive/Immutive/tree/immutability/v1.0.0-alpha.1) を使用する。現行の追試例では型とメンバーの識別子を同じ長さの業務用語に置き換えた。型の構造、正解ラベルと診断位置を維持し、以下の集計は当時の記録として残す。

[製品化 #16](https://github.com/Immutive/Immutive/issues/16) の P0・P2。確認したいのは、人員計画を保存した後に元の配列が書き換わるリスクを、計画を扱う側で把握できるかどうかである。

## 人員計画の例

[実務を想定したモデル](Models.cs)の `Result` はチームの一覧を `ImmutableArray<Team>` に格納する。チームの `Capacity` が `double[]` なら、曜日別の稼働可能時間を入れた配列を再利用したときに保存済みの結果も変化する。[実行例](Witness.cs)では元の配列の値を 1 から 2 に更新すると、計画と勤務表の値も 2 に変わった。`ImmutableArray.CreateRange` で要素をコピーした結果は 1 を保持した。

現在の例では親の型から次の経路をたどれる。

```text
IMM001 Result contains mutable state at Result.Teams<T>.Capacity (array double[])
```

`<T>` はコンテナーの型引数を表す。`FrozenResult` ではチーム別の稼働可能時間も `ImmutableArray<double>` に変更した。こちらは3製品とも無警告だった。

## 比較方法

2026-12-24 に Linux x64、C# 14、SDK 10.0.405 と 11.0.101 で各製品の実 nupkg を別々のプロジェクトに復元した。すべての製品で同じ型に `[Immutable]` を付け、宣言を参照するための using だけを切り替えた。製品ごとの既定の診断設定を使用し、追加の信頼宣言は行っていない。2 SDK で各型の診断 ID と件数は一致した。以下は SDK ごとに共通の値である。

- [Immutive.Immutability 1.0.0-alpha.1](../../README.ja.md) は開発候補。IMM001 は既知の可変状態、IMM002 は不変性を確認できない状態を表す。
- [Apex.Analyzers.Immutable 1.2.7](https://www.nuget.org/packages/Apex.Analyzers.Immutable/1.2.7) は [公式説明](https://github.com/dbolin/Apex.Analyzers#immutable-types) に “Provides an `ImmutableAttribute` type which can be applied to classes, structs, and interfaces.” とある。フィールドとプロパティの検査に加え、コンストラクターでの `this` の扱いも検査する。record の扱いによる影響は下記の対照で確認した。
- [Protomorphine.ImmutableAnalyzer 1.0.1](https://www.nuget.org/packages/Protomorphine.ImmutableAnalyzer/1.0.1) の説明は “based on the types of it's properties and their accessor list.”。今回の実行ではプロパティの型・setter と位置指定 record の引数に対する診断を確認した。

主集計は新規に作成した32型と、[既存テスト](../../tests/Contracts/Program.cs)が使う受注・出荷・在庫の5ファイルから抽出した16型。後者では表示用コードの切り離し、StructuralView 固有の属性の除去、対象型の公開とマーカーの追加を行った。これらは業務に近いサンプルで、顧客の本番コードは含まない。

型に対する警告またはエラーがあれば1件とした。同じ型に複数箇所の指摘があっても1件。親と子は別の判定対象であり、独立した欠陥の数を示すものではない。

| 区分 | 対象型数 | Immutive | Apex | Protomorphine |
|---|---:|---:|---:|---:|
| M 変更を再現できた型への指摘 | 13 | 13 | 6 | 6 |
| S 不変と期待する型への指摘 | 26 | 0 | 0 | 1 |
| U 宣言から確定できない型への指摘 | 5 | 5 | 1 | 2 |
| X 各製品の保証範囲が異なる例への指摘 | 4 | 2 | 3 | 0 |

M は新規12型と既存の `Stock`。別プロジェクトでアナライザーを使わず、実行時の変更を再現した。S は変更後の12型と既存の14型で、保持する値の構成から期待を決めた。すべての操作を実行して不変性を証明したものではない。既存の `Stock` では Protomorphine が可変コレクション3箇所すべてを指摘した。Immutive の表示は最初の1箇所だった。S での唯一の指摘は Protomorphine が `DeliveryOptions` の `int?` に出した IM0003 である。

U と X は誤検出・見逃しの集計対象から除外した。U に含む `IReadOnlyList<T>` は、同じ宣言でも実体が配列や List なら別の参照から変更でき、要素をコピーしたスナップショットなら元データの更新が反映されないことを実行確認した。U に対する Immutive の診断はすべて IMM002。他製品の診断の意味は一律に「未確認」と解釈できない。

## 表現による違いと限界

新規の可変な通常クラス6型については、Immutive と Apex がそれぞれ6型、Protomorphine が3型を指摘した。残りの新規の可変な record 6型は [型を維持して取得専用プロパティを明示したクラス](ClassControls.cs) とも比較した。対照の12型は主集計から除外した。

| 同じ6組の比較 | Immutive | Apex | Protomorphine |
|---|---:|---:|---:|
| 可変な位置指定 record への指摘 | 6 | 0 | 2 |
| 可変な通常クラスへの指摘 | 6 | 5 | 2 |
| 修正後の通常クラスへの指摘 | 0 | 0 | 0 |

通常クラスでは Apex も `Team.Capacity` を指摘した。`Result` での指摘がなくても子の修正にはつながる。主集計の差にはモデル表現の違いが強く影響するため、異なるプロジェクトにそのまま一般化できない。

境界例 X は次の4型である。

- `Publication` のコンストラクターで外部に `this` を渡す箇所は Apex だけが警告した。Immutive はオブジェクトの公開タイミングを検査しない。
- `Memo` の内部キャッシュと `OwnedHours` の防御的コピーは Immutive と Apex がともに指摘した。論理値が一定でも可変な内部表現を保持すると警告され得る。
- `LiveClock` は時刻を getter から直接返す。3製品とも無警告だった。観測値が一定とは限らない。

Apex と Immutive の IMM001 と IMM002 は意味が異なる。例えば setter 付きの `Limits.Allowance` に対し、Apex は IMM002、Immutive は IMM001 だった。診断 ID を使った重大度設定を製品間で区別できないため、同一プロジェクトでの併用を避ける。IDE、Code Fix、速度、実案件全体の誤検出率は今回の評価対象外とした。

## 再実行

製品ディレクトリで実行する。SDK 2版と Python 3、curl が必要。検証済みの候補を使う場合は pack の代わりに同名 nupkg を一時フォルダーに置く。比較用のパッケージは通常の製品ビルドと CI に追加しない。

```sh
set -eu
feed="$(mktemp -d)"
dotnet pack src/Immutive.Immutability -c Release -o "$feed"
for spec in apex.analyzers.immutable/1.2.7 apex.analyzers.immutable.attributes/1.0.1 protomorphine.immutableanalyzer/1.0.1
do
  file="${spec%/*}.${spec#*/}.nupkg"
  curl -fsSL "https://api.nuget.org/v3-flatcontainer/$spec/$file" -o "$feed/$file"
done
python3 -B experiments/alpha/compare.py "$feed"
```

[比較スクリプト](compare.py) は競合3ファイルの SHA-256 を検査し、候補を含む全ファイルの SHA-256 を表示する。候補の対応コミットとハッシュは [#16 の検証記録](https://github.com/Immutive/Immutive/issues/16) と照合する。出力には型別の診断 ID、代表的な診断文、区分別の件数が含まれる。意図したエラーでコンパイルが失敗した場合も SARIF を照合し、予期しない診断や SDK 間の不一致があれば停止する。
