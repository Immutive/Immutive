# v1 候補の比較実験

「保存した人員計画や履歴を元データの更新から守れるか」を、[Alpha の48型と表現の対照12型](comparison.ja.md)に[設定・履歴の12型](Operations.cs)を加えて比較する。主集計は60型。Linux x64、C# 14、SDK 10.0.405 と 11.0.101 で、各製品の実パッケージを別プロジェクトに導入し、既定の重大度を使う。候補ごとの SHA-256、再実行結果、時間は [#16](https://github.com/Immutive/Immutive/issues/16) で管理する。以下は Beta で手順を検証した際の基準値。現行の人員計画・タスク管理の例は、当時の型構造、診断位置、正解ラベルを維持した再現用の入力である。

## 採用と修正のしやすさ

対象は一般の C# モデルの保持状態を検査する Roslyn アナライザー。従来の2製品に、属性を使わず既存コード全体を検査できる [StrictAnalyzers 1.3.0](https://www.nuget.org/packages/StrictAnalyzers/1.3.0) を追加した。[loach.PureSharp 1.0.1](https://www.nuget.org/packages/loach.PureSharp/1.0.1) は純粋関数やローカル変数の検査、[EricksonLopez.ValueObjects.Analyzers 2.0.0](https://www.nuget.org/packages/EricksonLopez.ValueObjects.Analyzers/2.0.0) は専用の値オブジェクト規約が中心のため対象外とした。

| 製品 | 導入と維持 | 今回の診断と修正 |
|---|---|---|
| Immutive.Immutability | 1パッケージ、対象型に属性。既知の可変と未確認を別々にエラー化できる | 既定は警告。親型名に1件、原因への経路を表示。複数原因を一度に列挙しないため順次修正する |
| Apex.Analyzers.Immutable 1.2.7 | 属性依存パッケージ 1.0.1 も必要。IMM001 と IMM002 は Immutive と同じ ID で意味が違うため併用を避ける | setter のあるプロパティ名をエラーにする。構築中の this の流出も検出。可変な位置指定 record 6型への指摘は0、同等のクラスなら5 |
| Protomorphine.ImmutableAnalyzer 1.0.1 | 1パッケージ、対象型に属性。既存の nullable 値型の扱いを確認する | setter や record 引数の型を直接エラーにする。Stock の3箇所を同時に修正できる |
| StrictAnalyzers 1.3.0 | 1パッケージ、属性の追加不要。規約違反など他の診断の適用範囲も決める必要がある | 可変コレクションの宣言などに警告。Stock の3箇所を指摘。子の配列・リストを発見できても、今回の親型から原因をたどる診断はない |

Strict は属性を同じ幅の空白に換え、STAR_IMMUTABLE_CLASSES、STAR_IMMUTABLE_RECORDS、STAR_NO_MUTABLE_COLLECTIONS のみを集計。他の規約も実行時間には含む。全製品とも対象型の外にあるサンプルの補助コードを集計から除く。導入・修正は観察した作業内容で比較した。利用者による所要時間や IDE の自動修正は未測定。

## 結果の読み方

警告・エラーが1つ以上ある型の数。M は変更を[実行](Witness.cs)で再現した型、S は保持する値の構成から不変を期待する型。親と子はそれぞれ1型で、独立な欠陥数ではない。診断なしを実行時の不変性の証明とは扱わない。

| ケース | 型数 | Immutive | Apex | Protomorphine | Strict |
|---|---:|---:|---:|---:|---:|
| M 人員計画・タスク管理 | 8 | 8 | 4 | 3 | 6 |
| M 在庫・イベント・既存の受注関連 | 5 | 5 | 2 | 3 | 4 |
| M 設定 | 3 | 3 | 1 | 1 | 2 |
| M 履歴 | 3 | 3 | 1 | 2 | 2 |
| M 合計 | 19 | 19 | 8 | 9 | 14 |
| S 修正済み・既存の不変想定 | 32 | 0 | 0 | 1 | 1 |
| U 宣言から確定できない | 5 | 5 | 1 | 2 | 0 |
| X 保証範囲が異なる | 4 | 2 | 3 | 0 | 2 |
| 別集計の対照 M 通常クラス | 6 | 6 | 5 | 2 | 3 |
| 別集計の対照 S 修正した通常クラス | 6 | 0 | 0 | 0 | 0 |

人員計画への変更後に、1.0.0 のソースをローカルでパックし、同じ SDK 2 版で `compare.py` の `--extended` を実行した。変更を再現した19型への指摘は表の製品順に19・8・9・14型、うち人員計画・タスク管理の8型では8・4・3・6型だった。S の32型には0・0・1・1型。両 SDK で型ごとの診断 ID と件数が一致した。今回は診断の比較に限定し、公開済みのパッケージと計測記録は変更していない。

S への指摘は Protomorphine が DeliveryOptions の int?、Strict が Parcel の const フィールド。U に対し Immutive はすべて IMM002 で、他製品では意味が異なる。X は内部キャッシュ、防御的コピー、時刻を返す getter、構築中の this の流出。U と X を正誤の集計から除く。位置指定 record の採用率で比較結果は変わる。実案件全体に外挿しない。

[設定・履歴の実行確認](OperationsWitness.cs)では、設定確定後のホスト配列書き換えと、履歴保存後のタグ消去が既存スナップショットにも反映された。配列やリストを不変コレクションにコピーすると初期値を保持した。外側の辞書やスタックだけを不変にしても防げない。この差を親型で表示できるか、次の3経路を SARIF で検査する。

- 人員計画で `Result.Teams<T>.Capacity`
- 地域別設定で `Deployment.Regions<TValue>.Hosts`
- 履歴で `History.Undo<T>.Tags`

## 再現

製品ディレクトリから実行する。候補と同じ版のソースをチェックアウトし、検証対象の nupkg を指定する。比較用の依存は通常 CI に追加しない。Apex と Strict のパッケージは MIT ライセンスを明示している。Protomorphine はパッケージ記載の[ソースコミットの MIT ライセンス](https://github.com/protomorphine/ImmutableAnalyzer/blob/4589ff2ceefd69c96f119e03e9e13e50993a3313/LICENSE)を確認した。

```sh
set -eu
feed="$(mktemp -d)"
cp "$CANDIDATE_NUPKG" "$feed/"
for spec in apex.analyzers.immutable/1.2.7 apex.analyzers.immutable.attributes/1.0.1 protomorphine.immutableanalyzer/1.0.1 strictanalyzers/1.3.0
do
  file="${spec%/*}.${spec#*/}.nupkg"
  curl -fsSL "https://api.nuget.org/v3-flatcontainer/$spec/$file" -o "$feed/$file"
done
python3 -Bu experiments/alpha/compare.py "$feed" --extended --repeat 4
```

[スクリプト](compare.py)で競合4ファイルの SHA-256 を照合し、空の一時キャッシュにローカル復元する。アナライザーなしで挙動を確認してから、製品ごとに初回ビルドし、診断 ID、重大度、位置、文面を出力する。Immutive の M・S・U の予想、型名の位置、既定の警告、代表経路、両 SDK の型別診断 ID と件数の一致を検査する。

`timing` 行は SDK、製品、反復番号、再ビルド実時間、コンパイラが ReportAnalyzer で出す対象アセンブリの時間（解析、該当すれば生成）の順で、単位は秒。復元と初回ビルドを除き、順序を交互に反転し、共有コンパイラを無効にして毎回診断も照合する。実時間にはプロセス起動や詳細ログ出力も含む。解析時間は並列処理分を含み、実時間と加算できない。エラーで出力工程を省く製品もあり、速度の順位付けには使わない。製品自身の回帰は[負荷別の測定](../performance/README.ja.md)で判定する。
