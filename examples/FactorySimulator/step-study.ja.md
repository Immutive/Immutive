# 工場シミュレーターの確定判断を StateMachines に移すと簡単になるか

[#487](https://github.com/Immutive/Immutive/issues/487) の比較試作。全体適用と部分適用で同じ `Step` を呼べたが、編集処理は短くならなかった。既存アプリへの採用は見送る。

## 比較

基準は [3013398](https://github.com/Immutive/Immutive/tree/301339822126c9a3283df3209ea01fe0b5a6032b1227c9992948782efc24de3e/examples/FactorySimulator)。[Editor.Apply](Editor.cs) で、確定済みの設定を状態、適用候補と検証結果を入力にした。エラーがあれば拒否し、成功時だけ [Factory.Build](Model.cs) で正規化した設定を履歴に反映する。検証規則・計算式・画面は共通。

正味480分に充填と包装の遅い方の速度（本/分）を掛けて期待値を求めた。初期速度は充填100、包装110。

| [判別例](Checks.cs) | 確定設定から計算した生産数（本/日） | プレビュー（本/日） |
|---|---:|---:|
| 初期値から充填速度だけを120に編集 | 48,000 | 52,800 |
| 包装速度に `bad`、続いて `-1` を入力し、その都度全体適用 | 48,000（同じ設定を保持） | 52,800（直近の正常値を保持） |
| 包装速度を115に直して全体適用 | 55,200 | 55,200 |

一律に「エラーがあれば拒否」すると、包装速度が `bad` でも充填速度だけを適用できる既存の挙動を壊す。部分適用では対象外の未確定入力を除いて候補を作り、検証し直す必要がある。対象の切り出し、セルごとの診断、プレビューと履歴の管理は引き続きエディターが担う。

両プロジェクトの参照を含めて実装は13行追加・6行削除、検査は22行追加。現状は候補とエラーの有無だけで適用可否が決まり、遷移規則は現在値を参照しない。現在の運転状態に応じて変更を禁止するなど、遷移そのものが業務規則になった場合に再検討する。

## 追試

Linux、.NET SDK 10.0.405。リポジトリ全体を取得し、`examples/FactorySimulator` で実行する。ソース管理連携は検証環境に合わせて無効にした。

```sh
dotnet run --project Checks -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet publish Browser -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false -p:CompressionEnabled=false -o Browser/bin/site
git diff --numstat 301339822126c9a3283df3209ea01fe0b5a6032b1227c9992948782efc24de3e HEAD -- '*.cs' '*.csproj' '*.razor'
```

基準版は工場277件・グリッド203件・料金表118件が成功。判別例4件を追加した基準版と試作版はともに281件・203件・118件が成功した。試作はブラウザー版のローカル発行まで確認した。画面操作、実機制御、永続化、実行速度の比較は対象外。
