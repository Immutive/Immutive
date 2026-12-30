# GitHub Pages で6つのサンプルアプリを確認する

[#487](https://github.com/Immutive/Immutive/issues/487) ・ [#493](https://github.com/Immutive/Immutive/pull/493) ・ [公開したコミット](https://github.com/Immutive/Immutive/commit/be8d0a1b4f4b281a90431ec89b5875f7fa5abe0f539d2e6903fcf08eb4c37d1f) ・ [配信と確認](https://github.com/Immutive/Immutive/actions/runs/52737591113)

## 対象と方法

2026-12-30 UTC。[日本語の一覧](https://immutive.github.io/Immutive/ja/#examples) と [英語の一覧](https://immutive.github.io/Immutive/#examples) の両方で、各アプリのカードと検索結果をそれぞれクリックする。URL・表示言語・起動時の値を確認し、アプリから元の言語の一覧に戻る。検索から開いたときに下表の操作も試す。すべて Chromium の一時プロファイルで行い、合成データだけを使う。

| アプリ | 判別する入力と期待結果 |
|---|---|
| 設定エディター | 割当8枠で上限7は保存できず、8に直せば保存できる。保存の履歴から10、8を順に復元できる。 |
| 注文と在庫 | 在庫40個に41個を入力しても保存されない。1個を保存すると、再読込後も在庫39個、更新番号1、明細1個。 |
| 工場シミュレーター | 初期48,000本。速度120で52,800本をプレビュー。0で保留後、120に訂正して52,800本を確定。 |
| 装置制御 | 安全扉が開いていれば拒否。応答を失うと装置の位置12、確定位置0。照合後は実行1回のまま位置12を確定。 |
| データ処理 | 不正行を含む入力を一括拒否。訂正後の累計と上限超過時の原本保持を確認。リセット後の10万行で合計9,900,000。 |
| レポーティング | 母集団が異なる場合と重なりが不確定な場合は発行拒否。確定可能な6件を発行し、同じ版の再発行を拒否。 |

## 追試

この調査ブランチをチェックアウトし、リポジトリ直下から実行する。Python 3、Playwright 1.62.0、Chromium 156 を使用した。Playwright 付属の Chromium を使う場合は実行ファイルの指定を外す。

```sh
export CHROMIUM_EXECUTABLE_PATH=/usr/bin/chromium
commit=be8d0a1b4f4b281a90431ec89b5875f7fa5abe0f539d2e6903fcf08eb4c37d1f
python3 -B docs/experiments/workflow-lab/check_files.py --commit "$commit"
python3 -B -u docs/experiments/workflow-lab/check_apps.py --published --commit "$commit" --lang ja
python3 -B -u docs/experiments/workflow-lab/check_apps.py --published --commit "$commit" --lang en
```

[配信物の照合](check_files.py) は公開中の `portal.json` のコミットを確認し、日英の一覧と検索カタログ、4つの WebAssembly アプリの起動ファイルと共通資産、追加の CSS を取得して計17ファイルのバイト数と SHA-256 を照合する。新規3例は1つの実行環境を共用する。[ブラウザー検査](check_apps.py) は[リポジトリの既存手順](../../../portal/workflow_browser.py)を使い、新規3例のCSVの内容とファイル名、言語を切り替えたときの状態、390・768・1280・1920 px の表示も確認する。

公開版が変わるとコミットの照合で停止する。別の版を検査するときはその配信のコミットを指定し、結果を別に記録する。ブラウザー内の動作が検査対象であり、実機、業務データ、外部への発行は対象外。

## 実測結果

- 公開台帳の SHA-256 は `7454506b6cc301523da4b2edc8f689d1a8ee184baa0ebb5f19397ca1ea0368d7`。17ファイルの配信内容と日英の6リンクずつの照合に成功した。
- 日本語12入口、英語12入口の全てで起動と一覧への復帰に成功。検索から開いた各6アプリで上記の判別例が通った。新規3例では保存した CSV の内容も一致した。
- [GitHub Actions の公開後検査](https://github.com/Immutive/Immutive/actions/runs/52737591113/job/163227236819) は配信物229件、2つの404応答、日英・4画面幅の操作、Playground の再計算に成功した。

この検査は上記の配信時点が対象。旧版の端末キャッシュ、Chromium 以外のブラウザー、外部装置との通信は検査していない。
