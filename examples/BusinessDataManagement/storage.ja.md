# ブラウザーに保存した注文を .NET で読み戻す

10万商品の合成カタログをブラウザーに保存し、注文後にブラウザーを再起動しても引当数と注文が保たれるかを検査する。[#91](https://github.com/Immutive/Immutive/issues/91) P0 のローカル実験。検査用 Worker は直接 SQL を実行する。利用者のデータを入れたり、外部へ配信したりしない。

## 再現する

このディレクトリで、リポジトリのビルド用 SDK と .NET 10 ランタイム、Python 3、Playwright、Chromium を使う。SQLite の [公式 npm パッケージ](https://www.npmjs.com/package/@sqlite.org/sqlite-wasm) を用意する。検査は SHA-512 を照合し、一時ディレクトリ内に配布用モジュールとライセンスを展開する。ラッパーは Apache-2.0、SQLite 本体はパブリックドメイン。再配布には同梱の第三者表記も確認する。

```sh
dotnet build -c Release
dotnet bin/Release/net10.0/BusinessDataManagement.dll --check
export SQLITE_WASM_TGZ="$(mktemp)"
curl -fsSL https://registry.npmjs.org/@sqlite.org/sqlite-wasm/-/sqlite-wasm-3.55.0-build1.tgz -o "$SQLITE_WASM_TGZ"
python3 verify_storage.py
```

最終行は `PASS persistent OPFS, tab exclusion, stale writes, rollback, storage denial and .NET round trip`。起動時は Server が新しい DB を作る。ブラウザー試験中はアプリサーバーを停止し、静的ファイルだけを localhost のサブパスから配信する。実行後は一時プロファイルと DB を破棄する。既存の inventory.db は使わない。

## 確認した範囲

- [公式 Worker と OPFS](https://sqlite.org/wasm/doc/trunk/persistence.md) のうち、専用 Worker で `opfs-sahpool` を使う。COOP/COEP ヘッダーなしで動作を確認。Web Locks で所有するタブを一つに限定する。再読込時の解放を最長1.2秒待ち、競合時には別タブを閉じる案内を表示する。利用不可時にメモリへ切り替えない。
- 同じスキーマで、名前付きパラメーターによる10万行挿入と、合成 DB を初回だけ読み込む方式を比較。テンプレートに注文・DB 識別子を含めず、識別子は初回起動で生成する。両方式で SQLite の整合性検査と全行全列の比較を行う。
- 版と識別子が違う更新、存在しない行の削除、トリガー拒否、ページ数上限を検査。版番号と注文を一つの取引で更新する。Web API 不在の模擬、Chromium の保存枠を1バイトにした新規作成、既存 DB への8 MiBの書き込み失敗を区別し、起動し直して旧注文・旧版を確認する。
- 版と注文 ID は文字列で転送し、SQL には BigInt で渡す。2の53乗を超える整数と符号付き64ビット上限を照合。上限を超える加算は SQLite が実数に変換するため、その前に書き込みを拒否する。Server でも最後の保存とその後の拒否・再読込を確認する。
- Worker から取り出した DB を [Server 版](Store.cs) で開き、日本語名の注文、版33、商品1の残数37（40個から3個引当）を画面で照合する。

## 判断と制約

[ブラウザー版](README.ja.md)は初回だけ合成 DB を読み込む。実測値と比較条件は [#91](https://github.com/Immutive/Immutive/issues/91) に記録する。更新時間は既存注文の同一内容を30回置き換えるメッセージ往復で、UI 全体の応答時間や .NET からの相互運用費を含まない。計測値は速度保証に使わない。

この検査で扱うのは保存境界まで。実アプリ用の Worker には負荷注入・DB 取出しの操作を含めない。タブ間の同時編集、複数端末間の同期、既存データの移行、電源断からの復旧、Chromium 以外のブラウザーは未確認。

## 画面を操作した比較

[README の手順](README.ja.md)で両版をビルドし、保存用ファイルを配置してから実行する。各検査が一時配信先を作成する。

```sh
python3 verify.py
python3 verify_browser.py
python3 measure_hosts.py
```

両版で検索と集計、商品10万件の末尾、同じ商品の複数行、在庫超過の拒否、保存・削除と履歴を検査する。Server は別接続の競合も検査。ブラウザー版は別タブ拒否、起動失敗後の再試行、書き込み拒否の注入、オフラインでの再試行と再起動を追加。削除応答の保留中に届いた入力は拒否し、失敗時は注文と版を維持する。

Linux 共有環境、SDK 10.0.405、.NET 10.0.16、Chromium 156、ループバック、静的ファイルは非圧縮。初回・再読込は新規プロファイルごとに各1回で10万件の表示まで。操作は各2回準備後20回、期待する DOM への反映までを小さい順に10番目と19番目を集計。保存は商品1の数量1・2を交互に確定し、版・金額・残数と操作可能状態を照合した。

| 画面幅と方式 | 初回 / 再読込（秒） | カテゴリ抽出 p50 / p95（ms） | 価格順 p50 / p95（ms） | 保存 p50 / p95（ms） |
|---|---:|---:|---:|---:|
| 1280 Server | 0.79 / 0.11 | 4.8 / 9.1 | 6.7 / 12.6 | 8.6 / 12.0 |
| 1280 Browser | 2.86 / 2.89 | 9.5 / 18.1 | 22.4 / 39.0 | 39.0 / 54.4 |
| 390 Server | 0.77 / 0.10 | 4.6 / 6.6 | 6.4 / 9.3 | 8.4 / 29.6 |
| 390 Browser | 3.65 / 3.06 | 7.5 / 20.5 | 19.0 / 36.2 | 31.5 / 40.7 |

1280px で保存から描画2フレームまでの p95 は Server 33.4 ms、Browser 66.7 ms。初回の Resource Timing 転送量は 84,643 / 15,361,043 B、別に WebSocket 受信が22,288 / 0 B。操作一式の WebSocket 受信は1,545,733 / 0 B。Browser は再読込の転送が3,300 B に減っても起動時間は縮まらなかった。次は商品復元と索引作成の寄与を切り分ける。

1280px の再読込後に Chromium のプロセスを固定し、操作中100 ms 間隔で取得した RSS（開始 / 最大）は Server 502 / 564 MiB、Browser 638 / 734 MiB。Server は別途 .NET が131 / 154 MiB。共有ページの重複があり起動中のピークや専有量を示さない。390px は同一 PC の画面幅。通信遅延のある環境や実端末には一般化できない。

画面、モデル、カタログ、履歴、JSON を共有し、追加する依存は Blazor WebAssembly と SQLite WASM。ストレージの実装は [Server](Store.cs) と [Browser](Browser/Store.cs) に分け、両方が [同じ制約と履歴](Ledger.cs) を通る。低遅延の複数接続なら Server を選び、サーバーの運用を避けて1タブで試す場合は Browser を使う。
