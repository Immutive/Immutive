# Immutive の統合サイトをローカルで検証する

[ブランドと共通部品](../design/README.md) ・ [生成と公開の境界](../docs/pages-route.md)

## /Immutive/ の本番構成

[Pages の切替と復旧](../docs/pages-route.md) に従う。日英の製品案内と StructuralView だけを同じディレクトリに組み立てる。製品単体の生成には .NET 10・11 SDK、Python 3.12 と [製品の依存](../products/StructuralView/website/requirements.txt) を使う。作業ツリーを対象のコミットと一致させ、次をリポジトリ直下で実行する。

```sh
sha=$(git rev-parse HEAD)
python3 -m pip install -r products/StructuralView/website/requirements.txt
python3 -m playwright install chromium
python3 -B eng/website_ci.py --project --output artifacts/structuralview
python3 -B portal/production.py build artifacts/project --product artifacts/structuralview --commit "$sha"
python3 -B portal/browser.py artifacts/project --with-product
python3 -B portal/production.py verify artifacts/project --commit "$sha"
```

最初の生成器はサンプル、API、ソース ZIP、版別の HTML と WebAssembly を検査する。次の生成器は、その出力と制限された案内の8ファイルだけを受け入れ、全ファイルのサイズと SHA-256 を台帳に記録する。正式版は公開時に保管方法を確定し、現行の `next` 限定検査を拡張する。既存の正式版を失う配信は事前検査で拒否する。`portal/site.py build --project` は製品を同梱せず、同じ配信先にリンクする案内だけを検査する。本番構成の代わりには配信しない。

公開後は配信した実行の `verified-project` を取得し（保存期間30日）、そのディレクトリを `artifacts/expected`、配信コミットを `sha` として照合する。WASM のハッシュが再ビルドで変わり得るため、比較元には配信した成果物を使う。

```sh
python3 -B portal/production.py hosted artifacts/expected --commit "$sha"
python3 -B portal/browser.py artifacts/expected --with-product --published
python3 -B portal/hosted_sv.py --with-product
```

## 組織ルート向けの統合プレビュー

以下は組織ルートを想定した P10 のプレビュー。ローカル検証は公開元、ドメイン、Pages の設定を変更しない。Python 3.11 以降の標準ライブラリを使用し、リポジトリ直下から実行する。生成物は毎回新しいディレクトリに作成する。

| パス | 内容と責任範囲 |
|---|---|
| `/`、`/ja/` | 共通の製品選択、日英切替、品質報告へのリンク |
| `/StructuralView/` | [製品サイト](https://immutive.github.io/Immutive/StructuralView/)を参照。アーカイブ指定時だけ既存の製品スクリプトで同じパスに組み立てる |
| `/Invariants/` | 生成と検証の例。詳しい手順は StructuralView の `next`、検証方法は同梱の報告またはリポジトリを参照 |
| `/ValueCollections/` | 値比較の例。開発版の API 契約と旧版 1.0.2 の報告を日英で表示。原文にもリンク |
| `/Immutability/` | 診断の例と 0.1.0-dev.1 の過去の候補記録 |
| `/quality/` | 任意の検証済み P9 成果物。最新の取り込みと過去の候補を区別する |

## CI の最小構成

```sh
python3 -B -m unittest discover -s portal -v
python3 -B portal/site.py build --output artifacts/portal
python3 -B portal/site.py verify artifacts/portal
```

製品のビルド、認証情報、ネットワークは不要。P9 の `verify` が成功した同じ出力を取り込むときは `build` に `--quality "$quality_out"` を追加する。入力は生成済みの HTML と JSON のみ。ポータルはパッケージ検査を再実行しない。候補と正式版を混在させず、同じコミットの履歴や候補報告が変更された場合は停止する。

## 掲載する C# の確認

日英のトップは [landing.py](landing.py)、製品のプレビューは [views.py](views.py) の同じコードを使う。先に比較の観点や制約を示し、型の定義と使用例をファイル名付きで縦に並べる。トップレベル文と型宣言をこの順で同一ファイルに連結しない。変更時に、表示した各ブロックを対応するファイルに保存し、対象製品の参照を加えた .NET 10 のプロジェクトで確認する。

- Order は同じ並びで `True`、明細を変えると `False`。リスト単体の比較は `True`。
- Window は逆順で `False`、同じ値で `True`。Invariants の生成器も参照する。
- Immutability は `IMM001` と `IMM002` が各1件。型を修正後の例に置き換えると両方消える。

## 製品サイトを含めた検証

モノレポから検査済みのプレビュー用アーカイブを作る。製品のビルド要件は本番構成と同じ。`catalog.json` と各版のファイルを製品側の [releases.py](../products/StructuralView/website/releases.py) が照合する。

```sh
archive=artifacts/preview-archive
python3 -B eng/website_ci.py --preview-archive --output "$archive"
python3 -B portal/site.py build --sv-archive "$archive" --output artifacts/first
python3 -m http.server --bind 127.0.0.1 --directory artifacts/first 8080
```

[日本語トップ](http://127.0.0.1:8080/ja/) から製品・品質・言語切替を確認する。製品内の転送でクエリとフラグメントが残ること、404、ブラウザー上での C# 実行も確認する。組織ルートを想定したプレビューは配信しない。

### 統合 CI の実行と再試行

[統合ワークフロー](../.github/workflows/integration.yml)では、製品サイト生成と9パッケージの検証を別のランナーで開始する。両方で同じ差分を判定し、両方が文書のみの変更と判定した場合に限ってプレビューを省略する。差分が取得できなければ再生成する。

- `--preview-archive` は開発版の API 解析と一時ディレクトリに展開したサンプルのビルドを並行する。サンプル内で中間ファイルを共有するビルドは順番に実行する。両方の成功後に描画、サイトの検査、アーカイブ作成を行う。
- 統合時は同じ実行の成果物 ID、ハッシュ、コミットを照合する。サイトの組み立てと復元試験の間に Chromium を準備し、統合サイトと製品案内を別々のブラウザーで検査する。どちらかが失敗したら画面記録を確認する。再試行時に元の成果物が期限切れなら全ジョブを再実行する。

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

既定では外部リクエストを遮断し、ローカル HTTP サーバーで幅 390、768、1280、1920 px の日英トップと各製品の案内を確認する。品質報告の導線、言語切替、横方向のはみ出しを検査し、日英のトップ・製品・検索・API・品質の PNG をサイト外に保存する。`--sv-archive` を使った出力では製品内の日英計8つの案内 URL からクエリとフラグメントが維持されることも確認する。

## 製品を横断して探す

ヘッダーの検索ボタンまたは `/` キーで検索を開き、「差分」「TryCreate」「IMM002」やパッケージ名を入力する。複数語は空白で区切って絞り込む。英語は `/`、日本語は `/ja/` を使う。検索は NFKC 正規化と大文字小文字の統一を行い、タイトルに一致する項目を先に表示する。検索語や閲覧履歴は送信・保存しない。JavaScript や検索索引の読み込みに失敗したときも課題別の製品一覧と版一覧を使える。

- 「旧版（非推奨）」には ValueCollections 1.0.2 の品質報告を分けて表示する。
- 「公開版」はアーカイブに存在する StructuralView 正式版を表示する。StructuralView の版は `/StructuralView/v/{版}/` で指定。正式版が存在しない製品に既存版を仮定しない。
- 「開発版」は開発中のガイドと API。StructuralView は `/StructuralView/next/` に固定して、既定版の更新に依存しない。アーカイブがない場合は既存の製品サイトにリンクする。
- 「品質評価の候補」は P9 の候補だけが対象。パッケージ・版・コミットの3点で行き先を特定する。既存の公開版と同じ版番号でも公開版の検索結果には含めない。
- サイトをローカル HTTP サーバーで開く。検索索引はブラウザーで同一ホストから取得する。GitHub Pages の組織ルートに置く `404.html` には日英トップへのリンクを置く。実ホストの 404、独自ドメイン、旧プロジェクトのルーティングは別途確認する。

`python3 -B -m unittest discover -s portal -v` で版の混入、検索対象の欠損、URL の逸脱を検査する。アーカイブの検索索引からガイドと API の URL とフラグメントを取り込み、各ビルドで実ファイルと照合する。`portal/browser.py` では幅ごとに全角検索、絞り込み、候補と公開版の分離、ガイド遷移、検索結果の追加表示、404 応答からの復帰を確認する。

## 現行サイトと併用する場合

組織ルート向けの案内だけを検査する。公開操作は行わない。

```sh
python3 -B portal/site.py build --companion --output artifacts/companion
python3 -B portal/site.py verify --companion artifacts/companion
python3 -B portal/browser.py artifacts/companion --screens artifacts/companion-screens
```

日英トップ、検索、404 の8ファイルだけを生成する。各言語から現行の StructuralView、Invariants、Playground、モノレポの ValueCollections ガイド・API・旧版 1.0.2 の品質報告に案内する。検索ではガイドと旧版を分け、これら6件だけを許可する。未承認の候補版、統合プレビューの品質情報、開発用の参照先、StructuralView 本体は出力しない。ブラウザーでは外部サイトへの通信をブロックし、既存サイトの URL、日英切替、検索、404 を検査する。

`verify --companion` は通常の統合プレビュー、出力先の混入、承認対象外 URL を拒否する。直前の出力、製品別の差し替え、アーカイブ、品質情報との混在を禁止し、毎回新しい出力で確認する。本番の URL 所有権、実ホストの 404、CDN キャッシュ、検索エンジンへの許可設定は切替承認時に別途確認する。

### 公開中の URL の疎通確認

`python3 -B portal/live.py` は公開中の Pages に GET する。資格情報の指定は不要。`/Immutive/StructuralView/` 配下の案内 URL 日英8つと転送先のステータス、言語、見出しを照合する。旧ホストの確認は廃止前に `--legacy` を明示した場合に限る。組織ルートと `/Immutive/` の HTTP ステータスは別に記録し、そこでの 404 は既存製品の障害に含めない。通信失敗は未確認として終了コード1。ローカルのブラウザー試験で JavaScript の転送、クエリとフラグメント、Playground 動作を補う。
