# 注文と在庫の管理

[English](README.md) · [Configuration Editor](../ConfigurationEditor/README.ja.md) · [測定結果と制約](results.ja.md)

**注文の全明細を一度に保存し、在庫を引き当てます。** 合成データ10万件から商品を探し、明細追加、変更確認、引当の取り消しを試せます。Blazor Server 版と単独で動く WebAssembly 版は、4製品の公開 API を使った同じ編集画面を共有します。

## 試す

[ブラウザーで注文を開く](https://immutive.github.io/Immutive/examples/business-data-management/?lang=ja)と、インストールせずに試せます。初回は商品 #1 を追加し、数量を 41 に変えて入力欄を離れます。在庫は 40 個なので保存できません。1 に直し、入力欄を離れて保存すると、残りは 39 個です。注文はブラウザーに残ります。サンプルデータだけを使い、1 タブで開いてください。

## ローカルで実行する

リポジトリ全体、SDK 11.0.101、ASP.NET Core 10 を用意し、このフォルダーで実行します。

```sh
dotnet run -c Release --urls http://127.0.0.1:5263
```

[ローカル画面](http://127.0.0.1:5263/?lang=ja) を開きます。初回はこのフォルダーに `inventory.db` を作ります。別データで試す場合は環境変数 `InventoryPath` に書き込み可能な新規ファイルのパスを指定します。専用のファイルと信頼できるローカル環境を使ってください。認証や利用者単位の分離はありません。

Server 版、ブラウザー版ともに `?lang=ja` で日本語、指定なしまたは `?lang=en` で英語表示です。右上のボタンで、編集中の明細、検証結果、履歴を保ったまま言語を切り替えられます。商品名と入力済みの顧客名は翻訳しません。

1. 名称の部分一致・SKU の完全一致（1 または #1）で検索し、分類・在庫で絞り込み、価格順に並べ替えたりページを指定したりできます。**在庫合計** を開くと抽出結果全体の分類別小計が見えます。金額は米ドル表示で内部はセント単位です。
2. 新規のデータベースで SKU 1 を2行追加し、数量を13と28にします。合計41個で在庫40個を超えるため保存できません。28を27に変え、**変更確認** で差分を確認します。編集画面に戻って **保存** を押すと残りは0個です。
3. 保存済みの注文か **新規注文** を選びます。51件以上なら **古い注文**、**新しい注文**、注文ページ番号で移動します。別ページに移っても開いている注文は選択したままです。他の注文に引き当てた分は使えません。編集中の注文が持つ旧引当分は検証中だけ戻して計算します。行の削除、保存、注文削除、**保存を元に戻す** と **保存をやり直す** を試せます。切り替える前に下書きを保存するかリセットします。
4. 他のタブで変更があった場合は古い版からの保存を拒否し、下書きを残します。**在庫を再読込** で最新の在庫に対して下書きを再検証できます。保存履歴は消えますが下書きの Undo・Redo は保持します。同じ注文に変更や削除があれば下書きの適用を拒否します。編集値を控えてからブラウザーを再読込し、最新の内容を確認して再入力します。

## 各ライブラリの役割

[Model.cs](Model.cs) に型と制約を定義します。Immutability の警告はビルドエラーです。Invariants が `Allocation.TryCreate` を生成し、アプリは行キー・範囲を確認して同一商品の数量を合算します。ValueCollections が保存済み明細の順序を含む値等価性を担います。[Workspace.razor](Workspace.razor) は StructuralView のフォーム、行キー付き明細、SKU 専用セル、検証、下書き履歴、差分表示を使います。[Ledger.cs](Ledger.cs) で確定前に再検証し、[Store.cs](Store.cs) で版の照合と注文の保存を1つの SQLite トランザクションで行います。

[Configuration Editor](../ConfigurationEditor/README.ja.md) は階層設定、ファイル移行、変更に応じた再計算を扱います。こちらは複数の注文をまたぐ制約、競合処理、大量データが対象です。共有の読取専用商品一覧をホストで検索し、1ページ20行を画面に渡します。編集セッションは選択した注文の最大100行です。保存履歴は接続ごとに20変更までで、再読込すると消えます。接続ごとに DB の識別子と版を確認します。最初の読込時に全注文を検証し、同じ版を読む接続で共有します。保存時は SQLite の確定後に新しい不変スナップショットを共有します。既存 DB を開くと識別用の1行の表 `database_id` を追加します。小規模なローカル利用が対象です。認証、商品マスターの更新、外部からの直接書込は扱いません。ファイルを複製・復元する場合は全アプリを停止してください。複製には同じ識別子が残ります。

## 検証

```sh
dotnet run -c Release -- --check
dotnet run -c Release -- --compare
dotnet run -c Release -- --compare snapshots  # 行の再構築と確定値への変換を比較
dotnet run -c Release -- --compare collections  # 保存済み明細を SKU 別にまとめ、明細行数を集計
python3 verify.py
python3 sessions.py  # Linux、ブラウザー6接続
```

[設定と注文の行の再構築](../ConfigurationEditor/comparison.ja.md#設定と注文の行の再構築)では、変更行数ごとに確定値への変換費と未変更行の共有を確認できます。

任意のブラウザー検査には Python の Playwright と Chromium を使います。Release ビルドを一時データベースでローカル起動します。通常の C# の不変 record を対照に、[モデル処理、SQLite 保存、画面応答](results.ja.md)を分けて評価しました。専用 CI や新製品の配布は不要です。

## ブラウザーだけで注文を保存する

[ブラウザー版](Browser/)は、再起動後も注文を端末内の SQLite に保持します。上記の SDK とランタイム、Python 3、curl を用意し、このフォルダーで実行します。指定版の SQLite アーカイブを照合し、一時フォルダーで合成商品だけの新しい DB を作ります。

```sh
dotnet build -c Release
dotnet publish Browser -c Release -o Browser/bin/site
export SQLITE_WASM_TGZ="$(mktemp)"
curl -fsSL https://registry.npmjs.org/@sqlite.org/sqlite-wasm/-/sqlite-wasm-3.55.0-build1.tgz -o "$SQLITE_WASM_TGZ"
python3 publish_storage.py
python3 -m http.server 5264 --bind 127.0.0.1 --directory Browser/bin/site/wwwroot
```

Chromium で[ブラウザー版](http://127.0.0.1:5264/?lang=ja)を開き、合成データで上記の注文を試してください。再読み込み後も注文と引当数は残り、下書きと操作履歴は消えます。

HTTPS またはループバック接続、OPFS、Web Locks が必要です。同じ配信元で開けるのは1タブです。使用中と表示されたら、先に開いたタブを閉じて再読み込みします。サイトデータの消去やブラウザーの容量管理で注文が失われる場合があります。複数端末への同期は行いません。複数セッションでの編集には Server 版を使います。どちらも符号付き64ビットの版番号上限では注文の読み取りだけが可能です。

Playwright と Chromium を用意し、`python3 verify_browser.py` でサブパスからの起動、保存失敗、起動後のオフライン再試行、再起動を検査できます。[保存試験と実測](storage.ja.md)に DB の往復と比較の制約をまとめました。
