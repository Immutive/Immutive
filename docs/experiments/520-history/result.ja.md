# 判定を包まず、3アプリの編集履歴を共通化する

[#520](https://github.com/Immutive/Immutive/issues/520) · [PR #523](https://github.com/Immutive/Immutive/pull/523) · [比較基準](https://github.com/Immutive/Immutive/tree/f29bc331be91b3ae9111fe5ab8b65f1356b0a7705e4d85396596041a31ab3fa9) · [検査したソース](https://github.com/Immutive/Immutive/tree/2e07ab357d15f64492321f55bb173a05de98b511ee507cf88417ca63566fdccf) · [同じ実装の開発コミット](https://github.com/Immutive/Immutive/commit/dfcb9874247ebf63cd2872e0fd8a68008030ff34854c38acc0a590abf14e2099)

## 何を減らせたか

[設定編集](https://github.com/Immutive/Immutive/blob/66746011248873d4498870c267e254fb260bc8afa94557d20e06bac2f33952ab/examples/ConfigurationEditor/step-study.ja.md)、[受注](https://github.com/Immutive/Immutive/blob/041615384452f1ff8e73ed6115f74a64f6d4a4a2e2d4c0f41dc90573d545851c/examples/BusinessDataManagement/step-study.ja.md)、[工場](https://github.com/Immutive/Immutive/blob/dfb07d56b9ed7dac665fbb7b8c1fc323861e0e294484bf42f8731f4f044e4880/examples/FactorySimulator/step-study.ja.md) の前回の試作は、単一の判断を `Step` に移している。検査済みの結果からもう一度 `Decision` を作っても入力欄の診断や復元の処理は減らない。

今回の [History.cs](../../../products/StateMachines/src/Immutive.StateMachines/History.cs) は、受け入れた値から編集履歴の候補を作る。アプリは候補を採用する時点を決める。どの例にもリストの添字や2つのスタックを操作するコードが要らなくなった。単純な検査にはそのまま C# を使う。現在値と入力の組で許可する操作が決まるなら引き続き `Step` も使える。StateMachines にフォーム、独自の検査規則、汎用のデータベース処理を追加する必要はなかった。

| アプリ実装 | 前回の Step 試作 | 今回の履歴 | 今回の空行・行コメントを除く行数の差 | C#・Razor の文字数の差 | 参照設定も含む文字数の差 |
|---|---:|---:|---:|---:|---:|
| [設定](../../../examples/ConfigurationEditor/Documents.cs) | +12 | −5 | −6 | −17 | +214 |
| [受注](../../../examples/BusinessDataManagement/Ledger.cs) | +5 | −8 | −8 | −208 | +23 |
| [工場](../../../examples/FactorySimulator/Editor.cs) | +7 | −9 | −10 | −96 | +138 |
| 合計 | +24 | −22 | −24 | −321 | +375 |

[計測結果](size.csv)。前回と今回の差は46行。すべて同じ基準から比較した。実装の行数はテスト専用の `Checks.cs` を除く C#、Razor、各2ホストのプロジェクト参照の差分。文字数は空白と行頭 `//` のコメントを除く。参照はソースツリー内の長いパス6件で計696文字。導入が短くなるとまでは言えない。ライブラリの実装は62行増え、検査、説明と既存の調査用プロジェクト2件の参照も別途増えている。この3例だけでリポジトリ全体が短くなったという意味ではない。

[初回案](https://github.com/Immutive/Immutive/commit/7c000608787aabe2c36864730acca8458e08e6768b4f46369abe56b119475cb0) は工場の更新・復元の両経路で診断を扱い、参照込みで1行増えた。[中間案](https://github.com/Immutive/Immutive/commit/eee1960f8e716babdc37114490a00693e769d36bcd53c791a56f64e713ad020b) では計算済みの診断を引数に渡した。採用案では編集直前の有効値をスナップショットに持たせて、現在の入力に問題があるときだけその値を使う。80回分の診断を保持せず、復元時に計算する。保持件数は個々の参照先の総量を制限しない。最古の編集がさらに古い有効値を参照する場合がある。

## 採否を分ける例

- 設定を A → B → A と取り消しても読込開始時の A と版は異なる。同値保存で `Record` を呼ぶと B をやり直せなくなる。アプリで同値を判定する。キュー名を変えただけなら配分計算を再実行しない。移動先がないときは編集画面を開き直さない。
- 注文 A の操作後に注文 B を削除する。取り消しには今の履歴が示す B、やり直しには移動先が示す B のキーが必要。別の接続から保存された行を確認する。SQLite への書込をトリガーで拒否し、履歴・選択・版・台帳の参照を維持したまま再試行できることも確認した。元の引当8と他の引当10、在庫40で、1〜40の置換候補のうち30まで受け入れる。31以上は元の台帳を保持する。
- 工場で充填速度を120、包装速度を不正な文字列にする。正常時の52,800本を保ったまま機械名を81回変更し、80回戻し、やり直してから包装を115に直す。新しいプレビューは55,200本で古い枝には進めない。対象外の入力エラーが残る部分適用も維持した。
- 拒否を同値の確定と同一視しない。履歴はメモリ上のスナップショットを共有し、元の履歴も利用できる。別の分岐では同じ版番号になり得る。単独所有での確定、参照先の不変性、保存先の版照合が必要。外部作用を巻き戻す保証やクラッシュ後の履歴復旧はない。StructuralView が管理する下書きの操作と保存済みの履歴も別に扱う。

## 実装の選択

[手順と入力](Cost/method.ja.md) · [初回の不変リスト](https://github.com/Immutive/Immutive/blob/2c427829c9c9166d14e2f6187ffea23c46cfb568469fa7c83b5e56b1efe8ec3b/products/StateMachines/src/Immutive.StateMachines/History.cs) · [初回の測定](Cost/tree.csv) · [最終測定](Cost/array.csv)

1操作あたりの中央値。参照型、Linux x64、Xeon Platinum 8573C の共有環境で CPU 0 に固定。各実装を順序を変えて予熱後12回測定した。入力は記録・取り消し・候補の破棄・やり直し・取り消し・分岐と末尾の連続取り消し。初回と最終は別の実行なので対照の手書き版も両方の回で測り直した。

| 保持上限 | 初回の不変リスト | 初回の手書き配列 | 最終の History | 最終の手書き配列 | 最終の単独所有 List |
|---|---:|---:|---:|---:|---:|
| 20 | 596.91 ns | 53.48 ns | 52.71 ns | 54.88 ns | 6.07 ns |
| 80 | 790.26 ns | 100.89 ns | 106.48 ns | 106.15 ns | 10.72 ns |

不変リストは同じ回の配列版との時間比の中央値で11.523倍と7.918倍。最終版は1.005倍と1.004倍で、最終版の割当量はともに約136 B と376 B。両方とも記録時に残す値だけコピーし、移動時には非公開の配列を共有する。最終比較は同じアルゴリズムをジェネリックな API で使う費用を見ている。正しさは別の2スタックで確認する。微小な差から速度の優劣は判断しない。単独所有の可変リストは以前の履歴と候補を同時に保持できないが、最も短時間で、初期化後の割当もほぼない。

記録は残す要素数に比例し、移動は一定時間。短い履歴で多くの要素が参照型という使い方を採った。大きな値型や長期保存、大量の枝を同時に残す運用、高頻度のデータ取込み向けとはいえない。大きな上限でコピーが支配的になれば表現を再検討する。業務処理やブラウザーを含む全体の速度差、各操作の応答時間の分布、長期保持メモリはこの表から導けない。

## 追試

Linux x64、.NET SDK 10.0.405、ランタイム10.0.16、Python 3、SQLite、Chromium と Playwright を使う。リポジトリのルートから実行する。比較には上の前回3ブランチの履歴が必要。64桁のコミット ID を使うこの環境ではソース管理連携を無効にした。

```sh
set -e
git fetch origin spike/487-configuration-step spike/487-order-step spike/487-factory-step
python3 -B docs/experiments/520-history/compare.py
flags="-c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false"
for app in ConfigurationEditor BusinessDataManagement; do
    (cd "examples/$app" && dotnet run $flags -- --check)
done
(cd examples/FactorySimulator && dotnet run --project Checks $flags)
for app in ConfigurationEditor BusinessDataManagement FactorySimulator WorkflowLab; do
    (cd "examples/$app" && dotnet publish Browser $flags -p:CompressionEnabled=false -o Browser/bin/site)
done
export SQLITE_WASM_TGZ="$(mktemp)"
curl -fsSL https://registry.npmjs.org/@sqlite.org/sqlite-wasm/-/sqlite-wasm-3.55.0-build1.tgz -o "$SQLITE_WASM_TGZ"
(cd examples/BusinessDataManagement && python3 -B publish_storage.py)
python3 -B -u docs/experiments/520-history/check_browser.py
(cd products/StateMachines && python3 -B verify.py --z3 z3 --repo ../..)
python3 -B eng/route.py --audit
python3 -B -m unittest discover -s eng
python3 -B -m unittest discover -s portal
```

上の `publish_storage.py` は [固定の SQLite アーカイブ](../../../examples/BusinessDataManagement/storage.ja.md) を検査する。手元では `SQLITE_WASM_TGZ` に同じアーカイブを指定した。既存の比較実験は別のコピーにして `docs/experiments/validated-updates` で SDK を10.0.405、Config と Run のターゲットを net10.0 に絞った。`python3 -B fixtures.py` のあと `dotnet build Run -m:2 $flags -p:NuGetAudit=false`、`dotnet Run/bin/Release/net10.0/Run.dll` を実行した。net11.0 の比較実験は未実施。

## 検査した範囲

- [契約試験](../../../products/StateMachines/tests/Contracts/HistoryChecks.cs) は上限0〜3で値0・1の記録と前後1件の移動を深さ8までたどった。2つのスタックから独立に求めた25,018件の途中状態と一致した。別途、無効な移動、null、負の上限、同値で別オブジェクトの記録と分岐後の参照を確認した。全入力・任意の深さの証明はしていない。
- 設定128、受注1,566、工場367＋203＋118、計2,382件。比較プロジェクトは同じ設定・受注に加えて2,458件。共通検査は eng 207件、portal 75件。検査数には基準版からあるものも含む。
- [初回の検査](https://github.com/Immutive/Immutive/actions/runs/52748226859) と [ブラウザー検査](https://github.com/Immutive/Immutive/actions/runs/52748226878) は不変リスト版。アプリ側のコードはその後も同一。最終の配列版は [パッケージ検査](https://github.com/Immutive/Immutive/actions/runs/52750209156) と [画面の統合試験](https://github.com/Immutive/Immutive/actions/runs/52750209194) を別に実行する。実施結果・統合先は [#520](https://github.com/Immutive/Immutive/issues/520) で追跡する。
