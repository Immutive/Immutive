# 保存が止まったら何を確認するか

[受注](../../../examples/BusinessDataManagement/Checks.cs)の明細の数量と[設定](../../../examples/ConfigurationEditor/Checks.cs)のキューの枠数に同じ入力を与え、保存先を呼ばずに止まる場合と明示的に拒否された場合を区別した。[#324](https://github.com/Immutive/Immutive/issues/324) の比較用に、各アプリの公開された Draft と生成済みの編集操作を使う。

## 再現

基準は [04fa386d](https://github.com/Immutive/Immutive/commit/04fa386d639f9b5998819a66f13957fee519a915565b69593ce8b74a7acf1180)。このブランチのルートで SDK 11.0.101、.NET 10.0.16 を使う。初回は既存アプリの復元元が必要。画面や外部サービスへの接続は不要。

```sh
dotnet run -c Release --project docs/experiments/save-recovery
dotnet run -c Release --project examples/BusinessDataManagement --no-build -- --check
dotnet run -c Release --project examples/ConfigurationEditor --no-build -- --check
```

[Program.cs](Program.cs) の2件はそれぞれ同じキー1の値を5から7に変える。検査の待ち時間は完了通知で制御し、経過時間で判定しない。保存関数は最初の呼び出しを未書込みと確定して拒否し、次の呼び出しで受理する。Linux で各10段階を確認。既存の受注1,566件と設定128件も合格した。

| 操作後の状態 | 累計保存呼出し | 原本と入力 | 次の操作 |
|---|---:|---|---|
| 変更なし | 0 | 原本5、入力なし | 保存しない |
| 変換不能 | 0 | 原本5、入力 `7x`、型付きの値5 | 入力を7に訂正 |
| 検査中 | 0 | 原本5、下書き7 | 同じ検査の完了を待つ |
| 外部更新 | 0 | 原本5、下書き7、外部6 | 同じキーの3値と他の変更を比較 |
| 新しい原本へ反映 | 0 | 原本6、下書き7 | 変更後の候補を再検査 |
| 保存先が明示的に拒否 | 1 | 原本6、下書き7、取消可能 | 拒否理由と再送条件を確認 |
| 再試行成功 | 2 | 原本7、未確定の入力なし | 最新版を表示 |
| さらに外部の値を通知 | 2 | 未確定の入力なし、外部更新あり | 外部の版を確認 |

## 判定と限界

- `HasChanges` が false でも未変換の文字列は残る。`Attempt` の最初の状態判定に `if (!edit.HasChanges) return "unchanged";` を入れると、受注の `correct input` で失敗した。`HasInvalidInput` と `ExternalUpdate` をそれぞれ確認する。後者は `HasPendingChanges` が false でも存在し得る。
- `ReloadExternal()` は下書きと履歴を破棄する。例では3値を比較し、7の採用を明示的に選んだときだけ、新しい原本でキー1を取り直して7を再適用する。更新された顧客名と容量はそれぞれ維持される。実アプリでは対象行の存在、再適用の可否、版の新旧を別途確認する。
- 今回の5場面は同じ関数で区別できた。保存を試みるたびに、保存関数を呼んだかどうかを呼出側で記録する必要がある。前回の呼出しと混同しない。警告、複数の同時エラー、取消、例外の分類はこの比較の範囲外。通常は [検証と保存の手順](../../../products/StructuralView/website/content/editing.ja.md#commit) に従って Problems と検査状態を確認する。
- 保存先の拒否理由、外部の更新と自分の下書きの統合、応答を失ったときの再送可否はアプリに残る。[#192](https://github.com/Immutive/Immutive/issues/192) のように結果不明なら未書込みとは判断できない。今回の模擬保存は SQLite や JSON の障害を再現するものではない。実際の再試行の対照は上記の RebalanceLines と Reallocate を使った。
- この範囲では新しい戻り値型の追加を見送る。複数のアプリで同じ理由を再構成するために呼出側が検証規則まで重複実装する例が出たら再評価する。
