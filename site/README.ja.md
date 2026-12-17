# ドキュメントと Playground を手元で動かす

[English](README.md) ・ [ガイド一覧](../docs/README.ja.md) ・ [Playground を開く](https://immutive.github.io/StructuralView/ja/playground/)

## 注文を編集して試す

[OrderReview のモデル](../tests/OrderExample/Order.cs)で不変な注文を 2 つ比較します。数値を編集して入力欄を離れると、編集中の注文を新しいスナップショットに置き換えます。入力した値はブラウザー内に留まります。

1. 明細 7 は単価が 100 から 50 になり、数量が倍になっています。小計は 100 のままです。最初に選択した項目のうち、単価と送料だけが変わります。
2. 単価を 75 にして Tab キーを押すと、小計が 150 になります。数量も選ぶと変更は 4 件です。
3. 「新規保存」で明細 7 の設定を保存し、「全明細」に変えてもう一度保存します。保存した設定の一覧から 1 件ずつ復元、削除できます。注文の編集結果はそのままです。
4. 「初期値に戻す」を押し、変更後と変更前に 1 件ずつ明細を追加します。どちらも ID は 9 です。片方で 9 を削除して追加すると、その側だけ 10 になります。
5. 「表示」でツリー、一覧、グループ別を切り替え、送料を隠してみてください。Markdown、HTML、JSON、XML は表示した内容を使います。比較は増えず、変更件数には送料も含まれます。
6. 別の[単価の遅延評価の例](../examples/ViewComposition/PricedLine.cs)も試せます。先頭明細の数量だけなら単価の取得は 0 回です。単価・小計・税額を加えると、1 回の取得結果を共有します。

[ビルドできる 2 つの C# 実装](OrderSample/Program.cs) ・ [選択のコード](Playground.Core/Picker.cs) ・ [回帰テスト](Playground.Tests/Program.cs)

[保存する設定](Playground.Core/Editor.cs)は、このタブの `sessionStorage` に名前と選択条件だけを記録します。初期化や再読み込み後も残ります。保存領域を使えない場合はページを離れるまで有効です。キー指定と全明細はライブラリの選択保存も試せます。注文全体と単価の絞り込みは Playground 内だけで復元します。出力タブの JSON は表示用レポートです。

## 利用場面ごとに試す

[利用場面の表](../docs/use-cases.ja.md)の番号から起動するか、Playground の「利用例」で番号・API 名を検索します。数値を変えて実行結果を確かめ、同じ画面でソースと手元での実行コマンドを確認できます。[複数の操作を組み合わせる例](../docs/workflows.ja.md)もあります。

## ローカルで実行する

[global.json](../global.json) が指定する SDK、.NET 10 SDK、Python 3.12 の仮想環境を用意し、リポジトリのルートで次を実行します。初回のインストールとビルドにはネットワーク接続が必要です。両言語の操作例を収録する場合は、Chromium で日本語を表示できるフォントも用意してください。

```sh
python -m pip install -r site/requirements.txt
python -m pip install -r site/browser-requirements.txt
python -m playwright install --with-deps chromium
python site/build.py
python site/smoke.py
python -m http.server 8000 --bind 127.0.0.1 --directory artifacts/pages
```

[手元のサイト](http://127.0.0.1:8000/ja/)を開きます。サブディレクトリにも配置できます。ブラウザー検査では専用のローカルサーバーを起動し、`/StructuralView/` 以下を確認します。初回の変更件数が見えるまでの時間と実行環境の転送サイズを記録します。回線、キャッシュ、端末によって値は変わります。既存の Chromium を使う場合は、ダウンロードを省いて `CHROMIUM_PATH` に実行ファイルを指定できます。

README の操作例を更新する場合のみ、ビルド後に FFmpeg を用意し、次のコマンドで両言語の GIF を収録します。再ビルドすると生成サイトにも反映されます。

```sh
python site/record.py
```

## 更新と公開

- [ガイド](../docs/README.ja.md)は英語・日本語の両方を編集し、[navigation.py](navigation.py) に両言語の項目名を加えます。リポジトリの Markdown を変換して内部リンクを解決し、言語別の検索データを作ります。Ctrl/Cmd+K で検索を開けます。WebAssembly を読み込むのは Playground だけです。[公開メンバーの索引](../eng/ApiUsage/README.ja.md)は同じビルドの静的な参照から作ります。利用場面を追加する場合は、両言語の表、[Samples.cs](Scenarios/Samples.cs)、対応する C# ファイルを更新します。先頭のコメント 2 行には日英を併記します。
- [Verify](../.github/workflows/verify.yml) で C# の実行例を検査し、実際の生成器でアプリをビルドしてトリミングします。対訳とリンクの検査後、Chromium で操作を確認します。PR では公開しません。`main` への push 時に検証したサイトを 30 日間保存します。
- **Settings → Pages → Source** を **GitHub Actions** に設定します。最新の `main` への push がすべての検証に通ると、[Publish Pages](../.github/workflows/pages.yml) がその成果物を公開します。公開直前にもコミットと検証結果を照合します。再公開する場合は保管期間内に `main` で Publish Pages を実行します。期限切れの場合は新しい push と検証が必要です。手動の Verify では公開用の成果物を作りません。
- サイトは開発版に追随します。配布版のリンクは v0.3.0 です。サイトのビルドや公開で NuGet パッケージは発行されません。フォントの [Inter](assets/inter-LICENSE.txt) は SIL Open Font License に基づきサイト内で配信します。
