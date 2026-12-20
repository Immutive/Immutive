# 技術ドキュメントの調査と設計への反映

最初の体験では、設定の変更を見つける作業と、その判定に使う C# を同じ場所に置く。読者が試す最初の問いは「タイムアウトだけを延ばす申請で、ほかに何が変わったか」。操作後に、比較した範囲と画面で隠した項目を説明できるかで評価する。

## 調査方法

2026-12-20、Playwright から Chromium 156 で以下の英語ページを開いた。1366 × 860 で最初に見える内容と Tab による最初のフォーカスを調べ、390 × 844 に変更して表示とナビゲーションを確認した。スクリーンショット、アクセシビリティツリー、操作後の画面・URL を照合した。比較する対象は各リンク先で体験した動線に限る。実機のタッチ操作、スクリーンリーダーの読み上げ、検索結果の網羅性、初見の人の理解度はこの調査から判定できない。

## 入口、操作、採否

| 参照ページ | 最初に見える内容と実際の操作 | StructuralView での判断 |
|---|---|---|
| [Stripe Docs](https://docs.stripe.com/) | 目的別リンクと、操作・コマンド・応答を並べた Try it out が見える。APIs & SDKs で API と各 SDK の入口を展開し、Get started から [Common use cases](https://docs.stripe.com/get-started/use-cases) に移動した。 | 「申請案を絞る」など作業からコードに入る。結果を API の値まで掘り下げられるようにする。製品別の大きな分類は単一ライブラリを選ぶ読者の手順を増やすため省く。 |
| [Tailwind CSS](https://tailwindcss.com/docs/installation/using-vite) | 冒頭に動作原理と導入経路。版を開くと v4.3 から v0.7.4 までの代表版が並ぶ。Using PostCSS で [URL](https://tailwindcss.com/docs/installation/using-postcss) とインストールコマンド、設定ファイルが切り替わった。 | 版を URL とコマンドに反映する。小さな API 差でも再現性に関わるため、過去のパッチ版の指定も可能にする。狭幅で後ろの選択肢が見切れる横長タブに版選択を委ねない。 |
| [React Quick Start](https://react.dev/learn) | 最初に学ぶ内容を要約。Show more で App.js とプレビューを並べ、ボタン名を変えると結果にも反映された。Ctrl+K で `useState` を検索すると、[API](https://react.dev/reference/react/useState) に加え、使い方・トラブル対策・教材の該当節が候補になった。 | コードと結果の近接、検索から API と目的別解説への移動を採用する。任意編集は C# の生成器や参照の準備が重く、最初の差分確認に不要。まず検証済みの選択式を切り替える。 |
| [TanStack Query](https://tanstack.com/query/latest/docs/framework/react/overview) | Overview から動機の説明へ進む。Guides、API、Examples が並ぶ。v5 Latest から v4 を選ぶと React と [同じ Overview](https://tanstack.com/query/v4/docs/framework/react/overview) を維持。[API](https://tanstack.com/query/latest/docs/framework/react/reference/index) では関数一覧に変わった。 | 切替時は言語とページを保ち、欠落時には移動理由を示す。Core に入る前のフレームワーク選択は不要。UI 関連パッケージは組み込み段階で選べるようにする。 |
| [FluentValidation](https://docs.fluentvalidation.net/en/latest/) | 最初の数段落に用途、対応 .NET、旧ランタイム、移行先がある。[最初のバリデーター](https://docs.fluentvalidation.net/en/latest/start.html) を押すとモデル、規則、Validate、IsValid と Errors の読み方が続いた。 | ランタイム制約をインストール前に置く。モデルから戻り値までを一つの例にまとめる。旧版の事情をすべて冒頭に載せると、今回の比較を再現するまでに読む量が増える。 |
| [Mapperly](https://mapperly.riok.app/docs/getting-started/installation/) | 必要な .NET、C#、Roslyn とパッケージを先に示す。.NET CLI を選ぶとコマンドに変わり、版メニューは stable と next を提示。[生成例](https://mapperly.riok.app/docs/getting-started/generated-mapper-example/) では手書き・生成を分け、[API](https://mapperly.riok.app/docs/category/api/) では型を選べた。`MapperAttribute` を検索すると型とコンストラクターが並んだ。 | 生成されたメンバーと自分で書くコードを区別する。チャネルと必要な依存関係を明示し、公開前の版を安定版として案内しない。型の全列挙はリファレンスに限定する。 |
| [Entity Framework Core](https://learn.microsoft.com/en-us/ef/core/) | モデル、クエリ、保存に共通の C# 題材を使う。狭幅でページ内目次の [EF O/RM considerations](https://learn.microsoft.com/en-us/ef/core/#ef-orm-considerations) を選ぶと性能・運用などの注意に直接移動できた。 | 同じ Service を読み取り、比較、再確認まで使う。採用リスクを直接参照できるようにする。短い実演の前に長い目次を挟むと、モバイルでコードが遠くなる。 |
| [AG Grid Quick Start](https://www.ag-grid.com/react-data-grid/getting-started/) | 版、対象技術、依存、段階別のコードが続く。実例の Make 列をクリックして `aria-sort` が昇順になった。Ctrl+K と `rowData` で設定、イベント、API の候補が出た。 | 並べ替えはキーで同じルートを追う実演に使う。列の状態は色に加えて名前や状態で伝える。外部エディターへの移動を最初の操作の前提にしない。 |
| [Material UI Button](https://mui.com/material-ui/react-button/) | 項目別の目次、用途、実際のボタンが見える。Expand code で短い JSX から import を含むコードに切り替え、ラベルを書き換えるとボタンの表示も変わった。コピーとリセットの操作が近い。 | 抜粋、モデル、取得できるプロジェクトを同じ例にひも付ける。外部エディターや共有先を多数並べると、入力を変える主操作が埋もれる。 |

## モバイルとキーボード

- 390 px 幅で React、Tailwind、TanStack、Mapperly、AG Grid、Material UI のメニューを開いた。TanStack では開いた先でも現在の版と API が分かり、Mapperly では長い型名が途中で折り返された。長いメンバー名のあるページはヘッダーに幅を奪われやすい。本文の横はみ出しとコード領域内のスクロールを分けて検査する。
- FluentValidation では画面右下の版表示が本文に重なり、Stripe の狭幅トップでは最初の画面に Try it out が見えなかった。版と検索にはヘッダーから到達できるようにし、変更する式とその件数は狭幅でも続けて読めるようにする。
- 最初の Tab で本文スキップが現れたのは TanStack、Mapperly、EF Core、Material UI。React、Tailwind、FluentValidation、AG Grid ではロゴ、Stripe では Get started に移った。StructuralView では本文への移動、検索の起動・終了、操作後のフォーカスと変更の通知を検査する。Tab の観察だけで各サイトの適合性を判定しない。

## 設計仮説と評価方法

| 参照した考え方 | 反映する判断 | 確認する課題 |
|---|---|---|
| [Diátaxis](https://diataxis.fr/) | 最初の再現手順、作業別の例、判断の根拠、API の契約で書き方を分ける。同じ題材を複製せず相互に結ぶ。 | 初回の実行と、利用中の API の確認にそれぞれ直接入れるか。 |
| [Jobs to Be Done](https://www.christenseninstitute.org/theory/jobs-to-be-done/) | 開発者が本番設定の想定外の変更を見つける場面から始める。製品用語を知らずに例を選べるようにする。 | 「申請は時間だけ」と伝えたとき、試行回数の変更を自力で発見できるか。 |
| [認知負荷理論のレビュー](https://education.nsw.gov.au/about-us/education-data-and-research/cese/publications/literature-reviews/cognitive-load-theory) | 最初は正しく動く少数行の例を見せ、同じ入力のまま一度に一つの条件を変える。 | 選択式を変える前に予想した件数と、操作後に説明した理由を記録する。 |
| [Progressive Disclosure](https://www.nngroup.com/articles/progressive-disclosure/) | 生成の詳細や戻り値の構造は必要なときに開く。対象範囲・総件数・非表示件数・閲覧版は判断に必須なので隠さない。 | 画面に見える変更が 0 件で非表示が 1 件のときに「変更なし」と誤認しないか。 |

これは設計上の仮説。初見の人が自力で完了したか、助言を受けて完了したかは [#168](https://github.com/Immutive/StructuralView/issues/168) と [#239](https://github.com/Immutive/StructuralView/issues/239) で別に記録する。
