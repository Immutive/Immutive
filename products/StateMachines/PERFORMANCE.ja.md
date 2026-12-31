# 何に時間がかかるか

[English](PERFORMANCE.md) · [導入](README.ja.md)

単純な数値更新100万件では構造体の規則が手書きの中央値に近づきました。永続化が必要な仕事では、保存回数を減らす効果が最大でした。どちらも処理内容に依存します。

## イベント処理とコマンドの費用

1.0.0-rc.1 の `Handle` に100万件を1スレッドで渡しました。手書き側も排他、再入禁止、遷移元と遷移先の制約、版、拒否理由と不変配列を使います。8入力中4件受理、2件は明示的に拒否し、2件は提案後に制約で拒否します。時間は5プロセス各16組の中央値です。比は組ごとに求めた中央値です。割当は初期化込みの100万件あたりの最大値です。

| 各提案の件数 | 手書き ns/入力 | Handle ns/入力 | 比 | 手書き B | Handle B |
|---|---:|---:|---:|---:|---:|
| 0 | 47.48 | 76.35 | 1.61 | 80 | 112 |
| 1 | 56.14 | 83.88 | 1.50 | 24,000,080 | 24,000,112 |

[生データ](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/rc1/samples.csv) と [集計](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/rc1/costs.csv) は下記の `--measure` で採取する2ケースです。提案ごとに1件の値型コマンドを入れると、75万回の配列生成に双方とも24 MBを使います。初期化後の0件では入力ごとの割当がありません。汎用の判断と結果を介する差は約28～29 ns/入力でした。呼び出し側に列を安全に渡すため不変配列を選びました。競合時の待ち、外部実行、永続化を含みません。

[測定した実装](https://github.com/Immutive/Immutive/tree/00a52d09fcbcc83e0ad3217f896444485f18dc5ee38d9c2b0f68e90b15835049/products/StateMachines) の配布設定で作ったパッケージを使い、`verify.py` の `measure` を実行しました。100万件の平均処理時間を80回分並べた p95（小さい順に76番目）は、0件で手書き 55.618 ns、Handle 90.070 ns、1件で 66.018 ns と 88.905 ns でした。個々のイベントの待ち時間は測っていません。

状態管理をアプリが引き受ける場合も測りました。受理と拒否を混ぜた数値更新では、手書き 5.92 ns、デリゲートでの `Step` 23.10 ns、構造体の規則 6.18 ns でした（手書きはデリゲートとの組での中央値）。いずれも割当はありません。通常は読みやすい遷移を使い、排他や版を必要とせず計測でここが律速となる場合に構造体を選べます。

## 以前の測定について

以下の測定対象は [β版の実装](https://github.com/Immutive/Immutive/tree/6635ccfe3e7297115f2c8b2afdc795281831e8cda590b5bad53a58455d0d24fd/products/StateMachines) です。その後、保存時に照合記録の大きさを調べる分岐を追加しました。大きな記録では追加の直列化が発生します。

## メモリ上の遷移

[ストリームの比較](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/CostProfile/README.ja.md) では100万件の増減を100回処理します。各方式で元の状態、入力、算術オーバーフロー、更新先を検査し、毎回の状態・エラー・受理判定が一致することを確認します。[実測値](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/profile.csv) は準備済み入力を1回すべて処理する時間です。ファイルの読込や数値変換は含みません。

| 方式 | p50 ms | p95 ms | p99 ms | p50 時点の百万件/秒 | 1回の割当バイト数の中央値 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 手書き | 3.228 | 5.175 | 6.752 | 309.8 | 0 |
| デリゲート | 17.297 | 29.624 | 35.215 | 57.8 | 0 |
| 構造体の規則 | 3.128 | 6.313 | 12.584 | 319.7 | 0 |

デリゲートの手書きに対する時間比の中央値は5.35倍です。負担が問題になるまでは単純なデリゲートを使い、必要な場合に生成器なしで型に特化できる構造体を選べます。構造体でも p99 は手書きより長く、任意の規則で同等の効率を保証できません。

[各80組の比較](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/costs.csv) は同じ検査・応答履歴・模擬受信側を使う別の手書き実装と比較します。定義と所有者の新規作成は API 259 ns、手書き131 ns。同期の依頼は448対686 ns、即時完了する非同期は329対374 ns、応答消失からの復旧は492対510 ns でした。内部の保存表現は異なります。受付や履歴管理を含み、永続化、実際の待機やネットワークは含みません。

## 履歴と入出力

- 10万件の受付とメモリ上のログを保持すると GC 後に約39.8 MB でした。保持済みログからの索引再構築は追加6.52 MB、26.19 ms で、1万件では2.26 ms でした。記録サイズが一定なら全履歴の再生と保持は件数に比例します。辞書検索は平均定数時間です。
- [単一ファイル](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/disk-cost.csv) では5回の中央値で1依頼0.94 ms、128件からの再開2.64 ms でした。全記録を読みます。完全な古い版への復元は検出できません。
- [索引版](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/indexed-cost-summary.csv) は別に保護した記録と照合します。同じ SQLite 実装を使い順序を入れ替えた8組で、正常時は1件11.50 ms、手書き12.01 ms、割当はともに約9.45 KB でした。応答消失と再送では12.95対12.61 ms でした。保存の上に載る実行処理の比較です。単一ファイルとは保証が異なります。
- [到着済み32件](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/group-cost-summary.csv) の個別実行と一括実行でコミット数は64回から2回、総時間の中央値は348.77から15.30 ms、処理量は毎秒92件から2,093件になりました。一括時の依頼別待ち時間 p50/p95 は15.30/20.51 ms です。8件の末尾だけ50 ms 待つと先頭の応答は一括61.94 ms、4件ずつなら10.67 ms でした。遅延を予測できないときは所有者を分けます。[測定方法](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/GroupCost/README.ja.md) と[停止の影響の比較](https://github.com/Immutive/Immutive/issues/459)を参照してください。

[200万件の履歴](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/evidence/indexed-summary.csv) に未解決1件を加え、別プロセスで再開しました。索引版の初回は357 ms、同じプロセスで開き直した7回の中央値は0.320 ms、全履歴を読むファイル版は1回27.38秒でした。索引版は最新の2行879バイトを取得し、全走査は0回でした。過去の応答は必要なときに索引から読みます。データの準備、未完了の SQLite トランザクションの復旧、外部処理の照合時間は含みません。初回は JIT などの費用を含み、ディスクキャッシュは消去していません。再開後の照合と次の依頼、古い ID の照会も検査しました。

## 再現方法

次のコマンドは[ソースツリー](https://github.com/Immutive/Immutive/tree/main/products/StateMachines)の `products/StateMachines` で実行します。検証用のプロジェクトとスクリプトはソースツリーにあります。

Linux x64、CPU 上限4、Xeon Platinum 8573C、ローカルの overlay ファイルシステム、.NET SDK 10.0.405、ランタイム10.0.16、SQLite 3.46.1 で測定しました。ほかの負荷が少ない環境で、大規模検査用に4 GB 以上の空きを確保します。外部サービスは使いません。専用の測定では階層型コンパイルを無効にしています。キャッシュと仮想環境のスケジューリングで変動します。割当はネイティブメモリを除きます。復旧時間は履歴の準備時間を含みません。

```sh
python3 -B verify.py --measure artifacts/measurements --output packages
dotnet build tests/IndexedScale -c Release
python3 -B tests/IndexedScale/measure.py tests/IndexedScale/bin/Release/net10.0/IndexedScale.dll artifacts/large
```

クリーンなソースからのパッケージ作成は復元込みで6.09秒、業務例のビルドは4.29秒でした。732バイトの C# 回帰試験の初回生成は5.07 ms、利用側の復元込みビルドは4.05秒でした。各1回の観測で、ビルドにはツール起動も含みます。製品はビルド時の生成器を同梱しません。IDE 編集時の費用は未測定です。
