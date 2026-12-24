# 版別サイトを検査・運用する

[English](operations.md) · [生成と復旧](releases.py) · [プロジェクトの検査](https://github.com/Immutive/Immutive/blob/main/portal/README.ja.md) · [公開と復旧](https://github.com/Immutive/Immutive/blob/main/docs/pages-route.ja.md)

## 現在のビルドを検査する

`Immutive/Immutive` のルートで Python 3.12 と .NET 10・11 SDK を使う。出力先は空にしておく。対象ファイルの変更時には [StructuralView website](https://github.com/Immutive/Immutive/blob/main/.github/workflows/structuralview-website.yml) が一連の検査を実行する。

```sh
python3 -m pip install -r products/StructuralView/website/requirements.txt
python3 -m playwright install --with-deps chromium
python3 -B eng/website_ci.py
```

統合 CI は生成物の ID でサイトを取得し、台帳のハッシュと対象コミットを確認する。`--check-snapshot artifacts/snapshot/next` で同じサイトを再利用し、Core 単体の使用例を検査する。手動の単体実行ではソースからサイトを作る。API の生成と並行して配布サンプル全体、Core 単体の順に検査する。

どちらの CI も `--install-browser` で Chromium の準備を並行して進める。準備が済んだら模擬リリースを検査し、前提の検査がすべて通ってから日英のページと仮想版のコピーを別々のブラウザーで並行して検証する。

Core 単体の使用例だけを検査する場合は、同じディレクトリで次のコマンドを実行する。`next` の配布用 ZIP を一時ディレクトリに展開し、作業ツリーの Core とそのジェネレーターだけを使って入門例と比較例をビルドする。2 点の座標の変化、入力と比較範囲の全 6 通り、コンソールの実行結果を照合する。正式版の ZIP は引き続き指定したパッケージ版に固定する。

```sh
python3 -B products/StructuralView/website/sample_build.py --verify-core
```

全体の検査では日英ガイド、検索、API、ダウンロード、WebAssembly も確認する。一時ディレクトリに仮想版を作り、版順、訂正・復旧、ページの欠落、容量超過、入力の破損を検査する。言語や版を切り替えたときに正しい実行資産を読み、選択を引き継ぐことを Chromium で確かめる。版切替試験で手元の Chromium を使うときは `CHROMIUM_EXECUTABLE_PATH` に実行ファイルを指定する。

## 製品サイト単体を確認する

モノレポのルートから、本番と同じパスに製品サイトを組み立てる。このコマンドは生成ファイルを検査し、公開はプロジェクトのワークフローに委ねる。

```sh
python3 -B eng/website_ci.py --project --output artifacts/public/Immutive/StructuralView
python3 -m http.server --bind 127.0.0.1 --directory artifacts/public 3000
```

[ローカルのガイド](http://127.0.0.1:3000/Immutive/StructuralView/ja/) を開く。現在の既定版は `next/ja/`。製品間の移動、プロジェクト共通の 404、日英の案内は[統合プレビュー](https://github.com/Immutive/Immutive/blob/main/portal/README.ja.md)で確認する。

版の組み立て処理は単独実行時に仮の URL `https://preview.invalid/StructuralView/` を使う。`--project` は組み立て時に `--url https://immutive.github.io/Immutive/StructuralView/` を指定し、正規 URL と製品用 404 の復帰先に反映する。

## 入口と保管場所

| URL の末尾 | 表示 |
|---|---|
| `/`、`/ja/` | 英語、日本語の入口。最新の安定版、最新の公開プレビュー、開発版の順で選ぶ |
| `/next/`、`/next/ja/` | 現在の作業ツリーで生成した開発版 |
| `/v/1.2.3/guide/`、`/v/1.2.3/ja/guide/` | 安定版を指定した入門ガイドの例 |

共有時には転送後の URL を使う。言語を変えても版は変わらない。版を切り替えると可能な限り言語、ページ、クエリ、フラグメントを引き継ぐ。移動先がなければ同じ言語のトップで理由を説明する。安定版を優先し、同じバージョン番号の公開プレビューは rc、従来の preview、beta、alpha の順に、各段階の連番は降順に表示する。公開版が 5 件を超えたら安定版はマイナー版ごとに、公開プレビューは一つにまとめる。サイトマップに含めるのは最新安定版だけ。

保管版を使ったローカル検査では、製品サイトの生成コマンドに `--archive PATH` を追加する。`catalog.json` と版別ディレクトリを含む検証済みのスナップショットを使う。各版の記録には製品と文書のコミット、パッケージ ID、サイズ、内容のハッシュが入る。組み立て時には各版を検証して一時領域に複製し、`next` を置き換える。展開後に 850 MiB を超える出力は拒否する。入力の保管版は変更しない。

## 公開・訂正・復旧

- [統合 CI](https://github.com/Immutive/Immutive/blob/main/.github/workflows/integration.yml) は main 更新時と GitHub Release 公開時に4製品を検査し、成功後に自動配信する。開発版は main、版別ページは対応するタグのコミットから生成する。下書き、非公開 RC、検証中の品質報告は含めない。
- 安定版を追加するときは検証済みの `structuralview/vX.Y.Z` と、依存先の最小版 `invariants/vA.B.C` を使用する。各パッケージの版とコミットを記録し、導入例、サンプル、API、品質報告で同じ依存版を使う。Invariants 単独の公開では保管済みサイトを変更しない。
- 説明を訂正するときは `website/content/` の日英原稿と `website/reference/` の翻訳、補足、案内の表を確認する。公開時のソース、パッケージ、`surface.json` は固定し、文書の改訂コミットを別に記録する。訂正版を検査し、それより新しい版の保持を確認する。一版だけの復旧試験には作業用アーカイブと検証済みのスナップショットを使い、`releases.py recover` を実行する。
- 公開後は同じ配信で使った `verified-project-{attempt}` 成果物と照合する。WebAssembly のハッシュは再ビルドで変わる場合がある。検査に失敗したら追加配信を止め、[プロジェクトの復旧手順](https://github.com/Immutive/Immutive/blob/main/docs/pages-route.ja.md)に従う。最後に正常だった内容を PR で復元し、新しい main コミットの検査と自動配信を確認する。[過去の記録](https://github.com/Immutive/Immutive/blob/main/docs/retirement.md)は配信用の入力から分離する。
