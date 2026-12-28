# Immutive デザインガイド

## 利用体験の設計とレビュー

**初めて使う人が迷わず、慣れた人が速く、間違えても安全に戻れる。** 画面を操作する人の体験（UX）と、製品を選び、コードを書き、問題を直す開発者の体験（DX）に共通する目標です。例えば「在庫を超える数量を入力してしまった」とき、画面では入力した行を保って訂正でき、ライブラリでは呼び出し元が違反した項目を特定できるようにします。

### 変更に応じて選ぶ

利用者が達成したいことを一つ挙げ、変更によって迷う、誤る、待つ可能性がある箇所に絞ります。影響が重なるときは、実際に使う順に通して確認します。内部整理で利用者の結果や手順が変わらないときは通常の回帰検査で足ります。全項目の採点や新しい記入欄は不要です。

| 変わるもの | 優先する観点 | 既存の検査で確かめる例 |
|---|---|---|
| 製品選択、導入、README、ガイド | 価値の理解、発見可能性、一貫性、認知負荷 | 日英で同じ製品・版を選べるか。示されたパッケージとコードで、記載の結果を再現できるか |
| 検索、ナビゲーション、一覧 | 発見可能性、操作効率、アクセシビリティ | 結果がない状態から条件を変えられるか。キーボードで追加表示した直後に続きから読めるか |
| アプリ、Playground、UI 部品の既定表示 | 視覚的安定性、比較容易性、フィードバック、回復可能性 | 追加の CSS や設定なしでも使えるか。編集前、無効な入力、訂正、確定で対象の行、元の値とフォーカスを追えるか |
| 公開 API、既定値、オーバーロード、生成コード | 予測可能性、発見可能性、エラー防止、一貫性 | 利用側の短いコードで、型推論、名前付き引数、未指定と明示指定、誤用時の結果を確認。更新前の値や比較規則が契約どおりか |
| 検証規則、例外、Analyzer の診断 | エラー防止、フィードバック、回復可能性 | 違反と判定不能を区別し、修正できる場所と理由を示すか。該当箇所を直すとその診断だけ消えるか |

### レビューの問い

| 観点 | 利用者の立場から確かめること |
|---|---|
| 価値の理解 | 最初の一文や画面で、どの課題を解決でき、何を試せば結果が分かるか |
| 発見可能性 | 初見でも次の操作を見つけられるか。API は目的の型から補完候補と説明で選べるか |
| 予測可能性 | 操作名やシグネチャから、対象、戻り値、変更の有無、所有権、既定の動作を予測できるか |
| 視覚的安定性 | 選択や入力で狙った欄や次に押すボタンが動かず、拡大時にも読めるか |
| 認知負荷 | 前提、型、操作、結果を上から順に読めるか。基本操作に不要な判断を後回しにできるか |
| 比較容易性 | 同じ対象を追え、変更前後、追加、削除、未設定と値のない状態の違いが分かるか |
| フィードバック | 処理中、結果なし、未保存、成功、失敗、判定不能を区別し、次の一手が分かるか |
| エラー防止 | 不正な組み合わせを型や選択肢で防げるか。取り消せない操作は影響を実行前に判断できるか |
| 回復可能性 | 拒否時に確定済みの状態は守られ、入力や作業位置を失わず訂正・再試行・取消ができるか |
| 一貫性 | .NET の慣習、関連 API、UI、日英の説明、配布物で用語、版、保証範囲が一致するか |
| 操作効率 | 繰り返し使う人が同じ入力や移動を省けるか。実際の件数と操作の流れで待ち時間が妥当か |
| アクセシビリティ | キーボード、タッチ、読み上げで対象・状態・操作順が分かるか。色以外でも区別できるか |

### どこまで自動化するか

再現できる失敗は、それを最も早く検出できる既存のテストに加えます。例えば [導入先の検査](../eng/test_readmes.py) で日英のリンク先とリリースノートを照合し、実際の導入可否は製品のパッケージ試験で確認します。[編集時の診断](../products/Immutability/tests/Contracts/EditingContracts.cs) は位置や原因経路まで、[検索と表の操作](../portal/browser.py) は操作直後のフォーカスや位置まで確認します。件数や最終画面だけでは途中の失敗を見逃します。

説明の自然さ、操作の見つけやすさ、エラーから自力で直せるかは、レビュー担当が利用者に渡す情報だけで試します。独立レビューでは実装者の想定と異なる使い方も一つ試します。確認できた条件と残る不確かさは既存のテストや PR の根拠を使い、実機や読み上げで未確認のことは区別します。

参考にした指針は [Nielsen のユーザビリティ原則](https://www.nngroup.com/articles/ten-usability-heuristics/)、[WCAG 2.2](https://www.w3.org/TR/WCAG22/)、[.NET の設計ガイドライン](https://learn.microsoft.com/dotnet/standard/design-guidelines/) です。

## Web デザイン

初めて訪れた人は課題から製品を選ぶ。利用中の人は検索とバージョン選択から必要な仕様へ戻る。両方の人が同じブランドの中で現在の製品・版・言語を識別できるようにする。

[サイト生成](https://github.com/Immutive/Immutive/blob/main/portal/README.ja.md) ・ [公開と復旧](https://github.com/Immutive/Immutive/blob/main/docs/pages-route.ja.md) ・ [製品サイト](https://github.com/Immutive/Immutive/blob/main/products/StructuralView/website/README.ja.md) ・ [設計と画面の確認 #23](https://github.com/Immutive/Immutive/issues/23)

## 見た目を決める場所

- 配色、書体、ウェイト、行間、寸法、境界、角丸、影は [tokens.css](tokens.css)。白地、見出し `--ink` #101a32、本文 `--body` #34425b、主操作 `--blue` #2156df、コード背景 `--dark` #111d35。淡色の面は選択状態や表の見出しに使う。長い本文リンクは下線を付け、状態は文字でも示す。
- 欧文は Inter、コードは JetBrains Mono。日本語は OS のゴシック体へフォールバックする。フォントと OFL は [fonts/](fonts/)。日本語本文は 1.85 行、見出しは意味の区切りで改行し、型名はコード、英文を直訳して長くなったボタンは短い動詞にする。
- 幅は通常 1160 px、文書全体 1370 px、記事 760 px を上限とする。CSS の `@media (--at-mobile)` と JS の `matchMedia('(--at-sidebar)')` は [brand.py](brand.py) の `BREAKPOINTS` で生成時に解決する。メニューは 920 px、サイドバーは 820 px、縦積みは 700 px 以下。値を変えるときは前後の幅で確認する。
- [Immutive のマーク](immutive.png) は [組織のプロフィール画像](https://github.com/Immutive.png?size=96) を無加工で使用する。色を変えたり、製品ロゴに置き換えたりしない。StructuralView は積層マークと「Define once. View anywhere.」を維持する。
- ホバーは色または下線、フォーカスは輪郭、現在位置は `aria-current="page"`、押下選択は `aria-pressed`、操作できない選択肢には `disabled` を使う。タブ状のボタンは操作後の状態を更新する。装飾のアニメーションは追加しない。

## 部品と使用例

共通の HTML は [brand.py](brand.py)、挙動は [navigation.js](navigation.js)、表示は [components.css](components.css)。入口の組み立ては [shell.py](https://github.com/Immutive/Immutive/blob/main/portal/shell.py)、検索の対象・順位と版選択の URL は各生成器が管理する。

| 目的 | 呼び出し・クラス | 適用例 |
|---|---|---|
| 入口・製品ロゴ | `brand.logo(home)`、製品側は `a.brand` と固有マーク | トップ、製品ドキュメント |
| ナビ・製品切替・言語・モバイル | `brand.header`、`brand.switcher(lang, links)`、`#locale-switch` | Esc で製品一覧とメニューを順に閉じる |
| 検索・版 | `#search-open`、`dialog#search`、任意の `select#version` | 入口は全製品を検索、製品では選択した版だけを検索 |
| フッター・復帰 | `brand.footer_brand(home, product)`、`brand.not_found(en_url, ja_url)` | 404 は配信元に合わせた絶対パスを渡す |
| 行動・リンク・カード | `a.button.primary`、`a.button`、`.start-links`、`.card` | 主操作は一つ。比較は列をそろえた一覧、単独で完結する情報だけを囲む |
| コードと結果 | `figure.preview`、`pre > code`、`.copyable`、`.tabs button[aria-pressed]` | トップの実例、Playground の入力・比較切替 |
| 長文 | `.docs .reading` に `.sidebar`、`.prose`、`.toc` | 技術文書、API 契約、現在の章とページ内見出し |
| 表・数値 | `.table-scroll`、`th[scope]`、[reports.css](reports.css) の `.report` | 版と単位を明記。幅の狭い API 表は行ごとに列見出しを再掲 |
| 補足・注意・警告 | `.notice`、`.notice.warning`、`.notice.danger` | 未測定事項や制限は本文の近くに置く |
| 公開状態 | `.badge`、`.badge.stable` | 開発版、公開版と版番号。候補の結果を公開版へ転用しない |

```html
<figure class="preview">
  <figcaption>C# · ValueCollections</figcaption>
  <pre tabindex="0"><code>Console.WriteLine(a.Equals(b));</code></pre>
</figure>
<div class="notice warning" role="note">この版の性能は未測定です。</div>
```

## 新しい製品を追加する

1. [開発ダッシュボード](https://immutive.github.io/Immutive/status/ja/#purposes)から対象の Issue を開き、製品の目的と既存の公開範囲を照合する。プレビューの `portal/views.py` に製品、日英の課題、説明、C# 例と確認した出力を、`portal/catalog.py` に検索語を、`portal/landing.py` に課題のアイコンを追加する。製品別のリンクと版・品質の根拠を指定し、案内と検索が同じ版を指すことを検査する。製品の登録だけでは公開を許可しない。
2. 製品単独の生成器からも同じ入力を読む。下の例はリポジトリ直下を import の起点とする。内容をエスケープし、組み立て後の CSS と JS に対して検証用ハッシュを作る。ビルド済みの他製品への参照は不要。
3. `portal/assemble.py` が製品ごとの公開済み Release と開発版をまとめ、`portal/production.py` が[配信対象](../docs/pages-route.ja.md)を検査する。新製品は製品台帳、生成・検査対象、日英のブラウザー検査に追加する。`brand.stylesheet()` はフォント・ライセンス・ロゴを同梱する。版別の生成器は `fonts="assets"` とし、`brand.FONTS` を生成先に複製する。ソース ZIP にも同じリビジョンの `design/` を含める。共通変更は次のビルドで反映し、保管済みの版と報告書は当時の表示を保つ。

```python
from design import brand

styles = brand.stylesheet() + brand.css("reports.css")
script = brand.script()
nav = brand.switcher("ja", {"Immutive": home, "ValueCollections": release})
bar = brand.header("ja", brand.logo(home), nav, alternate)
```

`header` を使うページは `main#main`、検索ダイアログと検索処理も用意する。検索を持たない単体の報告書は `brand.logo` と本文だけでよい。製品固有の差分表示には [product-tokens.css](product-tokens.css) を読み込む。新しい色が必要なら先に既存の意味と重複しないか確認する。

## 変更を確かめる

### 操作中の表示を設計する

- サンプルには「どの値を入れ、何が起こり、どう直せば保存できるか」を最初に示す。変更確認で項目の変更と行の追加・削除・移動を同じ列で比較し、該当行がない側も言葉で示す。識別子と格納位置を区別し、非表示の情報を見出しやダウンロードに出さない。
- 編集画面では、未操作 → 選択 → 入力 → 確定 → エラー → 訂正の各状態を先に並べる。後から現れる選択件数や復元操作の場所を決め、編集中の欄と次に押す欄を動かさない。長い文字や拡大で必要な折り返し、明示した詳細の展開、フォーカスを見せるためのスクロールは許容する。
- [既存のブラウザー検査](../portal/browser.py) の `check_touch_edit` のように、最初のタップだけでフォーカスが入るかを確認してから入力する。`fill()` は自動でフォーカスを移すため、単独ではタップの失敗を見逃す。表示幅が同じときは対象と隣の入力欄の位置・寸法を比べる。スクリーンショットでは色以外の手掛かりと、エラーからの戻り方も確認する。

### ページ全体を確認する

[検査手順](https://github.com/Immutive/Immutive/blob/main/portal/README.ja.md)に従う。`test_design.py` は色の直接指定、生成した案内のインラインスタイル、未解決の変数、通常テキストのコントラスト比 4.5 未満を検出する。SV の `website/check.py` は表の配置と図の位置など、データから決まる値に限定してインライン指定を許可する。

CI では既存の Chromium ジョブを再利用し、4幅の日英表示、実際の色・書体・折返し・横溢れ、Tab・Enter・Esc、言語、検索、リンク、404、製品の版切替と実行結果を検査する。フォント環境の微差を理由に全面のピクセル一致を必須にしない。変更前後の同一条件の PNG をサイト外で並べ、製品を選べるか、見出しとコードが読めるか、数字の列と状態を見分けられるか、元の案内へ戻れるかを人が確認する。幅を変更してサイドバーの開閉も確認する。
