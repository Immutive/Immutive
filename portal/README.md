# Immutive の統合サイトをローカルで検証する

P10 のプレビュー。公開元、ドメイン、Pages の設定は変更しない。Python 3.11 以降の標準ライブラリを使用し、リポジトリ直下から実行する。生成物は毎回新しいディレクトリに作成する。

| パス | 内容と責任範囲 |
|---|---|
| `/`、`/ja/` | 共通の製品選択、日英切替、品質報告へのリンク |
| `/StructuralView/` | 現行の[独立サイト](https://immutive.github.io/StructuralView/)を参照。アーカイブ指定時だけ既存の製品スクリプトで同じパスに組み立てる |
| `/Invariants/` | 生成と検証の例。詳しい手順と候補報告は StructuralView の `next` を参照 |
| `/ValueCollections/` | 値比較の例。API と公開版 1.0.2 の報告は独立リポジトリを参照 |
| `/Immutability/` | 診断の例と 0.1.0-dev.1 の過去の候補記録 |
| `/quality/` | 任意の検証済み P9 成果物。最新の取り込みと過去の候補を区別する |

## CI の最小構成

```sh
python3 -B -m unittest discover -s portal -v
python3 -B portal/site.py build --output artifacts/portal
python3 -B portal/site.py verify artifacts/portal
```

製品のビルド、認証情報、ネットワークは不要。P9 の `verify` が成功した同じ出力を取り込むときは `build` に `--quality "$quality_out"` を追加する。入力は生成済みの HTML と JSON のみ。ポータルはパッケージ検査を再実行しない。候補と正式版を混在させず、同じコミットの履歴や候補報告が変更された場合は停止する。

## 既存サイトを含めた検証

`$archive` は [StructuralView の sv-pages-archive](https://github.com/Immutive/StructuralView/tree/sv-pages-archive) を信頼できるコミットで取得した作業コピー。検証に使った版は [8c78cbcb2a14](https://github.com/Immutive/StructuralView/tree/8c78cbcb2a141e0f4ad2e3cabb6bcfa68e84597dc258b6f2ee0d55b393e679b7)。`catalog.json` と各版のファイルを製品側の [releases.py](../products/StructuralView/website/releases.py) が照合する。WASM、検索、版ごとのページ、従来の `docs/` と `ja/docs/` へのアクセスを維持する。

```sh
python3 -B portal/site.py build --sv-archive "$archive" --output artifacts/first
python3 -m http.server --bind 127.0.0.1 --directory artifacts/first 8080
```

[日本語トップ](http://127.0.0.1:8080/ja/) から製品・品質・言語切替を確認する。公開前には旧 URL のクエリとフラグメント、404、ブラウザー上での C# 実行も実環境相当で確認する。`/StructuralView/` の既存サイトが運用中のため、同一パスの所有者が競合する構成で公開しない。組織ルートを想定した試験であり、プロジェクトサイトの `/Immutive/` 配下へそのまま公開すると旧 URL は引き継がれない。

## 差分更新とロールバック

```sh
python3 -B portal/site.py build --previous artifacts/first --product ValueCollections --output artifacts/second
python3 -B portal/site.py build --previous artifacts/second --product ValueCollections --restore artifacts/first --output artifacts/third
python3 -B portal/site.py verify artifacts/third
```

- 直前の成功成果物を検証して複製し、選択した製品と共通のトップ・CSS だけを更新する。`--product` は表の製品名と同じ大文字・小文字で指定する。StructuralView の更新には `--sv-archive` も指定する。品質だけの追記は `--previous` と `--quality` を指定する。
- `--restore` は指定製品だけを戻す。別製品の追加版や品質履歴を巻き戻さない。StructuralView の正式版を消す復元や、同一正式版の SHA と対象パッケージの変更は拒否する。過去の版だけを復元するには、最新アーカイブの作業コピーで製品の `releases.py recover` を実行し、再度取り込む。
- 公開を開始する場合は、最後に成功した成果物と元コミットを保管し、統合と公開を直列化する。各実行は順番が来てから最新の成功成果物を取得する。古い共通トップも含めた全体の復旧時は、保管した成果物を再検証する。

## 検証範囲

全体で 850 MiB 以内。ファイルごとの容量と SHA-256 を `portal.json` に記録し、リンクファイル、非通常ファイル、HTML のローカル参照先（`href`、`src`、`poster`、ページ内 ID）の欠落を検出する。ステージングの検証成功後にだけ成果物が現れる。外部 HTTPS の疎通、JavaScript が動的に生成するリンク、画面表示は自動検査の対象外。マニフェストは破損検出用で、出所を保証しない。HTML やスクリプトは書き換えずに取り込むため、信頼できるジョブで生成し、出所を照合した入力だけを使用する。

## Chromium の回帰試験と画面レビュー

この検査だけは [StructuralView の固定依存](../products/StructuralView/website/requirements.txt) と Chromium を使用する。日本語表示用に環境に応じて Noto CJK フォントを用意する。

```sh
python3 -m pip install -r products/StructuralView/website/requirements.txt
python3 -m playwright install --with-deps chromium
python3 -B portal/browser.py artifacts/portal --screens artifacts/screens
```

外部リクエストを遮断し、ローカル HTTP サーバーで幅 390 px と 1280 px の日英トップと各製品の案内を確認する。品質報告の導線、言語切替、横方向のはみ出しを検査し、計16枚の PNG をサイト外に保存する。`--sv-archive` を使った出力では日英計8つの旧 URL からクエリとフラグメントが維持されることも確認する。
