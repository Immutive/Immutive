# 版別サイトを検査・運用する

[English](operations.md) · [生成と復旧](releases.py) · [配布物との照合](publish.py) · [Versioned Pages](../.github/workflows/website.yml)

## 公開前の確認

リポジトリのルートで Python 3.12、`global.json` の SDK、.NET 10 SDK を使う。出力先は空のディレクトリを指定する。

```sh
python -m pip install -r website/requirements.txt
python -m playwright install --with-deps chromium
python eng/dev.py check website
python website/releases.py put --archive artifacts/archive --site artifacts/website --version next --sha "$(git rev-parse HEAD)"
python website/releases.py assemble --archive artifacts/archive --output artifacts/public/StructuralView
python -m http.server --bind 127.0.0.1 --directory artifacts/public 3000
```

`http://127.0.0.1:3000/StructuralView/ja/` を開く。最初は `next/ja/` に移動する。例外的にシステムの Chromium を使うときは、版切替試験の環境変数 `CHROMIUM_EXECUTABLE_PATH` に実行ファイルのパスを指定する。

[Verify](../.github/workflows/verify.yml) は PR と main で日英の単一ビルドと複数版の試験を行う。仮想版は一時ディレクトリにだけ作る。同じ開発版を 3 つのパスに配置し、実際に C# を実行して版ごとの WebAssembly の取得先と、選択・言語の引き継ぎも確認する。ブラウザーで英語のガイドから旧版、日本語、最新版、開発版へ移動し、移動先にない編集ページの案内を確かめる。版順、訂正・復旧、新版の保持、破損、容量超過、配布物の不足を別途検査する。`--verify-core` は公開済み 0.4.0 の比較コードを検査する。v0 のページは作らない。旧 `?case=` と `?workflow=` から開くと新旧の題材の違いを明記する。移植しないパスには Pages の日英 404 画面で入口を案内する。過去資料は [タグ](https://github.com/Immutive/StructuralView/tags) に残る。

## 入口と保管場所

| URL の末尾 | 表示 |
|---|---|
| `/`、`/ja/` | 最新安定版の英語、日本語。正式版がなければ開発版。各ページの既定版への短い URL も同じ規則 |
| `/v/1.2.3/guide/`、`/v/1.2.3/ja/guide/` | その製品版で検査した入門。例の版番号は URL 形式の説明用 |
| `/next/`、`/next/ja/` | main で検査した開発版 |

共有時にはリダイレクト後の URL を使う。言語切替は版を保つ。版の切替は言語とページ、同じページならクエリとフラグメントも保つ。移動先にページがない場合は、移動先言語のトップで理由を案内する。パッチでも修正の内容や依存先を区別できるよう、全正式版を数値順に表示する。正式版が 5 件を超えたらマイナー版ごとにまとめる。

`sv-pages-archive` はソースから独立した静的成果物のブランチ。各ディレクトリには言語別ガイド、移行情報、API、Examples、Playground、検索索引、実行資産、サンプル、製品 SHA とパッケージ一覧がある。`catalog.json` は製品 SHA、説明の改訂 SHA、パッケージ、容量、内容のダイジェストを保持する。配備時にハッシュを照合し、各版のページ一覧と共通の `versions.json` を生成する。過去版の原稿コピーや一括再コンパイルは不要。更新していない版からも新しい版を選べる。

## 本番を切り替えると決めた後だけ行う操作

1. 既存の公開処理が完了したことを確認する。Pages の公開元を GitHub Actions に設定し、`github-pages` 環境の承認規則と `sv-pages-archive` への Actions の書き込み権限を確認する。アーカイブを保護し、強制更新と削除を許可しない。
2. リポジトリ変数 `SV_VERSIONED_PAGES` を `true` にする。既定では従来の [Publish Pages](../.github/workflows/pages.yml) だけが本番を更新できる。変数を切り替えると有効なワークフローが入れ替わる。
3. main の Verify 成功後、Versioned Pages を main で `refresh`、初回のみ `initialize=true` で実行する。アーカイブ消失時は初期化せず、バックアップを復旧する。
4. サマリーのアーカイブ SHA を記録し、公開先の両言語、既定版、旧版から最新版へのリンク、検索、ダウンロード、Playground を確認する。配備は製品の公開や機能の採否を決定しない。

以後は main の Verify または NuGet.org ワークフロー成功時に同期する。GitHub の公開済み v1 以降の正式タグを列挙し、未保管版だけを追加する。タグの main への統合、Verify、リリースのハッシュ、製品 SHA、既知の依存関係、NuGet.org の署名と所有者、署名を除く配布物の一致を確認する。該当タグの生成コードを使い、明示した公開パッケージでビルドしてブラウザーでも検査する。公開セットは配布済みファイルで決まり、開発ツリーにある候補は自動追加しない。インデックス反映待ちなら反映後に `verify-published` または `refresh` を再実行する。

## 訂正と障害対応

- **訂正**　該当タグの作業ツリーで `website/content/` の日英原稿または API 説明の `website/reference/translations.tsv`、`website/reference/supplement.tsv` を修正し、タグからの差分を `git diff -- website/content website/reference` で作る。main の `website/errata/<製品版>.patch` に累積差分を置いてレビューする。共通する訂正は main の原稿にも反映する。統合後、Versioned Pages の `correct` で `version` に v を除いた製品版を指定する。対象版だけタグにパッチを適用して再検査する。製品 SHA とパッケージを固定し、説明の改訂 SHA を main に更新する。実行コード変更はこの操作の対象外。
- **配備に失敗**　保管コミットの有無を確認する。保管済みなら `refresh` で再配備できる。新しい main や保管ブランチと競合した場合も最新の main から再実行する。ワークフローは直列化し、書き込み直前に main と保管元を再確認して、早送りだけを許可する。待機実行が入れ替わっても、未収録の正式版を次回に再走査する。手動の訂正・復旧がキャンセルされた場合は再指定する。
- **一版だけ戻す**　Versioned Pages の `recover` を選び、`version` に対象版または `next`、`snapshot` に動作を確認した保管ブランチの完全な SHA を入力する。過去の成果物を再検証して追加コミットする。他の版は残る。開発版は次回同期で現在の main に戻るため、原因を main でも直す。
- **容量とキャッシュ**　Actions の一時ファイルはジョブ間の受け渡し用。保管ブランチと履歴を定期的にバックアップする。Pages の [1 GB 上限](https://docs.github.com/pages/getting-started-with-github-pages/github-pages-limits) に余裕を持たせ、展開後 850 MiB で停止する。実行資産も含む実測値から残り版数を見積もり、超過前に共通資産のハッシュ単位での集約または配信先の変更を検討する。旧版を自動削除しない。実行資産は版ごとにハッシュ付きのパスを持つ。版一覧とページ一覧は毎回再取得し、既定版へのリダイレクト、開発版、旧版には `noindex` を付ける。
