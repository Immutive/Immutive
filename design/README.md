# Immutive Web デザインガイド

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

1. [製品計画](https://github.com/Immutive/Immutive/blob/main/docs/roadmap.md)と既存の公開範囲を照合する。プレビューの `portal/views.py` に製品、日英の課題、説明、C# 例と確認した出力を、`portal/catalog.py` に検索語を、`portal/landing.py` に課題のアイコンを追加する。製品別のリンクと版・品質の根拠を指定し、案内と検索が同じ版を指すことを検査する。製品の登録だけでは公開を許可しない。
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
