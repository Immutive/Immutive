# 版別サイトを検査・運用する

[English](operations.md) · [生成と復旧](releases.py) · [プロジェクトの検査](https://github.com/Immutive/Immutive/blob/main/portal/README.md) · [公開と復旧](https://github.com/Immutive/Immutive/blob/main/docs/pages-route.md)

## 現在のビルドを検査する

`Immutive/Immutive` のルートで Python 3.12 と .NET 10・11 SDK を使う。出力先は空にしておく。対象ファイルの変更時には [StructuralView website](https://github.com/Immutive/Immutive/blob/main/.github/workflows/structuralview-website.yml) が一連の検査を実行する。

```sh
python3 -m pip install -r products/StructuralView/website/requirements.txt
python3 -m playwright install --with-deps chromium
python3 -B eng/website_ci.py
```

CI では `python3 -B eng/website_ci.py --install-browser` を使い、サイトの生成中に Chromium を準備する。API の生成と並行して、配布サンプル全体と隔離した Core 単体例を順番に検査する。検査済みサイトと仮想版用のコピーを別々のブラウザーで検証し、日英の確認も独立した Chromium で並行する。すべての検査に合格してから組み立てる。本番用の Pages は独立してビルドする。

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

[ローカルのガイド](http://127.0.0.1:3000/Immutive/StructuralView/ja/) を開く。現在の既定版は `next/ja/`。製品間の移動、プロジェクト共通の 404、日英の案内は[統合プレビュー](https://github.com/Immutive/Immutive/blob/main/portal/README.md)で確認する。

版の組み立て処理は単独実行時に仮の URL `https://preview.invalid/StructuralView/` を使う。`--project` は組み立て時に `--url https://immutive.github.io/Immutive/StructuralView/` を指定し、正規 URL と製品用 404 の復帰先に反映する。

## 入口と保管場所

| URL の末尾 | 表示 |
|---|---|
| `/`、`/ja/` | 英語、日本語の入口。短い URL は最新安定版、正式版がなければ開発版を開く |
| `/next/`、`/next/ja/` | 現在の作業ツリーで生成した開発版 |
| `/v/1.2.3/guide/`、`/v/1.2.3/ja/guide/` | 安定版を指定した入門ガイドの例 |

共有時には転送後の URL を使う。言語を変えても版は変わらない。版を切り替えると可能な限り言語、ページ、クエリ、フラグメントを引き継ぐ。移動先がなければ同じ言語のトップで理由を説明する。パッチは数値順に表示し、正式版が 5 件を超えたらマイナー版でまとめる。サイトマップに含めるのは最新安定版だけ。

保管版を使ったローカル検査では、製品サイトの生成コマンドに `--archive PATH` を追加する。`catalog.json` と版別ディレクトリを含む検証済みのスナップショットを使う。各版の記録には製品と文書のコミット、パッケージ ID、サイズ、内容のハッシュが入る。組み立て時には各版を検証して一時領域に複製し、`next` を置き換える。展開後に 850 MiB を超える出力は拒否する。入力の保管版は変更しない。

## 公開・訂正・復旧

- [Immutive の公開ワークフロー](https://github.com/Immutive/Immutive/blob/main/.github/workflows/pages-route.yml)は、対象の main コミットの承認後に日英の製品案内と StructuralView を一緒に公開する。現在の本番検査は `next` だけを受け入れる。安定版を追加する前に保管元を確定し、本番検査を拡張する。統合プレビューと配布候補の品質記録は Pages に送信しない。
- 安定版を追加するときは検証済みの `structuralview/vX.Y.Z` と、依存先の最小版 `invariants/vA.B.C` を使用する。各パッケージの版とコミットを記録し、導入例、サンプル、API、品質報告で同じ依存版を使う。Invariants 単独の公開では保管済みサイトを変更しない。
- 説明を訂正するときは `website/content/` の日英原稿と `website/reference/` の翻訳、補足、案内の表を確認する。公開時のソース、パッケージ、`surface.json` は固定し、文書の改訂コミットを別に記録する。訂正版を検査し、それより新しい版の保持を確認する。一版だけの復旧試験には作業用アーカイブと検証済みのスナップショットを使い、`releases.py recover` を実行する。
- 公開後は同じ配信で使った `verified-project` 成果物と照合する。WebAssembly のハッシュは再ビルドで変わる場合がある。検査に失敗したら追加配信を止め、[プロジェクトの復旧手順](https://github.com/Immutive/Immutive/blob/main/docs/pages-route.md)に従う。最後に正常だった内容を PR で復元し、新しい main コミットを再承認して公開する。[過去の記録](https://github.com/Immutive/Immutive/blob/main/docs/retirement.md)は配信用の入力から分離する。
