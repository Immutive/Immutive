# 在庫表示の再計算をどこまで省けるか

[English](README.md)

備考だけを変えると在庫と最初の不足位置を再利用し、上限だけを変えると不足・超過の位置だけを調べ直します。数量の変更で行を特定できないときは全件から再構築します。

## 試す

.NET 10 SDK を使います。ローカル試用版の ZIP には必要なパッケージが feed にあります。ソースから試す場合は先に下記の手順で feed を作ってください。

```sh
dotnet run --project Demo -c Release
dotnet run --project Demo -c Release -- note=check 1=-3 limit=9
```

入庫8、出庫9、入庫5の3件です。最終在庫が4でも、位置1の出庫直後は−1です。備考を直すと reuse と表示されます。位置1を出庫3に直すと rebuild になり、最終在庫10、違反なし（−1）に変わります。上限を9に下げると query になり、位置2で初めて超過します。位置は0始まりです。

引数なしの実行には入力保留と一括編集も含みます。`0=?` の後で別の数量を直しても、最初の入力を訂正するまで pending が続きます。訂正時は再構築します。

## 何が自動か

[利用例](Demo/Program.cs) で各項目のスロットと ID を対応付け、編集を記録するのは StructuralView です。結果を利用する側が、以前の結果に対応する目印を `CaptureCheckpoint()` で取得し、次の編集後に `GetSingleChangedFieldId(before)` で項目を確認します。表では1列を特定できます。行番号は含まれません。目印が別の下書き、変換失敗、一括操作、複数回の編集などでは null に戻ります。

何が備考や上限に依存するかは、この例の C# で明示しています。PrefixSums は符号付き整数の固定列について途中和の最小・最大を使い、最初の範囲外位置を求めます。例の最後の全件計算は正解との照合用です。3件なら通常の走査が安く、アプリの高速化例には使えません。表示専用の規則で、保存許可や外部状態の不変性を証明しません。

## ソースから追試する場合

[ローカル作成スクリプト](pack.py) の3版を含む Git リポジトリ、Python 3.12、.NET 11.0.101 SDK と .NET 10 の参照・実行環境が必要です。スクリプトは Git から一時領域に取り出し、ローカル版の番号でビルドします。出力先は未作成のものを指定します。

```sh
python3 pack.py feed
python3 pack.py --baseline feed-before
dotnet run --project Demo -c Release -p:Baseline=true -p:RestoreSources="$PWD/feed-before"
dotnet run --project Demo -c Release
```

パッケージの公開、ソースの自動変換、アプリへの自動導入は行いません。

## 確認結果

[変更前](https://github.com/Immutive/Immutive/tree/b1f99f7b62787fefa2632f263b2070beb9ee56fdfd35d028c27b6536f8b6a267) と [変更後](https://github.com/Immutive/Immutive/tree/034cd6aa5b1e0d0c7f07ac19a2b9d601ef8f23dec679713a5f5e3b62a72d5e1e) を別々の空のパッケージキャッシュで試した。Linux x64、.NET SDK 11.0.101、.NET 10.0.16、Release。計算に [PrefixSums の検証版](https://github.com/Immutive/Immutive/tree/b24451ed9a78403365fe7386be5df3423e405460938efaa0bcce6355a0b8d9a9/docs/experiments/prefix-index) を利用した。

- 同じ備考欄の取得済みハンドルに対し、既存の2文字列を交互に代入した。8,192回準備後の8,192回のスレッド割り当て平均は、変更前 1,000.01 B、変更後は目印なし・ありとも 0.00 B。#560 の経路再利用を含む。初回入力、欄や文字列の作成、通知先、表示処理、時間はこの計測の対象外。目印だけを追加した中間版 #553 では旧版と変わらなかった。
- 目印だけを残して GC を実行し、モデルと編集セッションの弱参照が両方切れた。全7操作のうち表示できた5操作で、最初の違反位置と最終在庫を独立した全件走査と照合した。残る2操作は保留。入力の訂正時、一括変更時ともに全件を再構築した。
