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

合成 DB の初回読込を次の比較対象にする。実測値と比較条件は [#91](https://github.com/Immutive/Immutive/issues/91) に記録する。更新時間は既存注文の同一内容を30回置き換えるメッセージ往復で、UI 全体の応答時間や .NET からの相互運用費を含まない。計測値は速度保証に使わない。

この検査で扱うのは保存境界まで。実アプリには [Book の検査と Ledger の履歴](Ledger.cs)、保存中の再操作対策、既存データの移行が必要。タブ間の同時編集、複数端末間の同期、ストレージ消去・電源断からの復旧、Chromium 以外のブラウザーは未確認。既存の Server 版を維持する。
