# StructuralView 公式サイトの設計と執筆

[English](README.md) · [運用と復旧](operations.ja.md) · [外部サイトでの調査](research.ja.md) · [API 生成](reference/README.ja.md) · [設計課題 #242](https://github.com/Immutive/StructuralView/issues/242)

## 使用例の順序

まず目的と型を示し、明示した `Main` に入力、操作、出力を順に置きます。抜粋には必要な前提と実行例へのリンクを添えます。日英のガイドとダウンロードには同じ `website/quickstart/Program.cs` を載せ、表示順のままビルドして結果を照合します。

## 読者の問いから設計する

最初に ID と座標だけの一覧を使う。スカラー（`Id`、`X`、`Y`）、グループ（`Position`）、繰り返し（`Items`）の 3 種類を、C# の宣言とツリーで対応させる。選択、読み取り、比較にも同じ点の一覧を使う。

主な入口は 3 つ。「チュートリアル」はトップの `#demo`、「ガイド」は[パッケージの選び方](content/overview.ja.md)を開く。「API」では型やメンバーを直接調べられる。トップの比較を終えた人は[スキーマとデータ](content/concepts.ja.md)の続きを読める。

[配布検査の依存定義](../eng/package_set.py)と[案内の順序](package_guides.py)から、その版の図と章を作る。利用目的から最小の参照へ、既知のパッケージから具体的なコードへ進めるようにする。[導入と実行](content/guide.ja.md)の次は Core の定義、選択と読み取り、[比較](content/comparison.ja.md)、表示と出力。検証だけ、画面なしの編集、各 UI を独立して読めるようにする。実行例、性能、採用判断、移行を別に参照できる。応用例のサービス設定は `/examples/#service` と `/playground/` で扱う。

[使い分けと操作例](reference/guidance.tsv)には、同じ判断で選べる API をまとめる。ガイドの節と API の相互リンク、版別の `api/coverage/` と `api-coverage.json` は生成する。説明の対応、静的参照、実行した行を区別し、意味の妥当性は人が判断する。新しい署名や機能の追加は [API 生成の手順](reference/README.ja.md)を参照。

画面例は [Windows のプロジェクト](ui/Desktop/)と [Blazor のホスト](../eng/BlazorModes/)から抜粋する。Windows では `dotnet run --project website/ui/Desktop -c Release -- --capture artifacts/screens` または Verify の desktop-screens を使う。Blazor は `python eng/verify_blazor.py --capture artifacts/screens` で[ブラウザー検査](../eng/verify_blazor.py)のホストから日英の画面を撮る。表示に影響する変更では結果と代替テキストを照合し、[画像](assets/)を更新する。

調査の出発点は [製品設計](../docs/design.ja.md)、[利用場面](../docs/use-cases.ja.md)、[互換性](../docs/compatibility.ja.md)と [#239](https://github.com/Immutive/StructuralView/issues/239)。過去の例と実務例は回帰検査・不足調査用に残す。

| 読者が判断したいこと | 入口と確認方法 |
|---|---|
| 手元のモデルで何を書くか | スキーマ → 入力 → 比較。V01 定義、V07 生成、V03 型付き選択を区別する。Core だけで動く入門の Program.cs をそのまま試せるようにする。 |
| 同じ値を追っているか | A と B を並べ替えても点 A の X 座標を取得する。存在しない点 C も指定し、V03 のキーと位置、欠損を区別する。 |
| 見えていない変更があるか | V04 の対象外、非表示、全体の件数を別々に読む。比較後の表示切替で元の比較を再利用する。 |
| 訂正で原本が変わるか | 採用した版の Editing だけで V02 の 0 入力、検証、保存拒否、やり直し、訂正版の再比較を試す。 |
| 画面が増えたら何を共有できるか | V05 のリソースによる翻訳、V06 の変更表と Markdown 出力で ID と値を照合する。 |
| 採用が割に合うか | 自前の C#、他ライブラリ、導入コストと制約。V08 の測定条件、時間と割り当てを確認して自分の入力で再測定する。 |
| 次に何を実装するか | 機能別ガイドから実行例と関連 API をたどる。アプリが保証する範囲を明示する。 |

論理スキーマはツリーで、入力全体は不変かつ非循環とする。表の列・行は出力時に選ぶ。応用例では `Service` をルートとし環境と改訂をアプリの文脈に置く。申請 A は 2 件、訂正版 B は本番に対し 1 件、A と B の間は 1 件。B の再保存で値を変更できる。再読込時には URL の架空の値だけを使う。権限、承認、監査記録、永続化、本番反映はアプリ側で用意する。非表示の値も API の結果には残る。

## トップの 3 手順でコードと結果を対応させる

トップがチュートリアルを兼ねる。各手順に短い説明を添え、左に C#、右にそのコードに対応する内容を置く。狭い画面では縦に並べる。ガイドの各章から該当する手順を直接開けるようにする。

| 手順 | C# の抜粋 | その手順で確認するもの |
|---|---|---|
| 1. スキーマ | `basicModel` | データを渡す前の構造ツリー。生成された項目の種類と階層 |
| 2. 入力 | `basicBefore` と、選択に応じて `basicAfter` または `basicKeep` | 変更前と変更後の一覧。変わらない座標を含む実際の値 |
| 3. 比較 | `basicBoth`、`basicA`、`basicB` のいずれか | 選んだ範囲の差分と一覧全体の変更件数 |

「B は変更しない」は「入力」と「比較」で操作できる。範囲の指定は「比較」だけに置く。「一覧全体」「A のみ」「B のみ」を切り替えると、比較のコードと結果が一緒に変わる。自前のループは一覧全体で X が変わった件数を数えるため、A や B に絞った結果とは対応しない。[採用を判断するページ](content/adoption.ja.md)で前提と限界を示す。Playground ではコード、比較範囲、結果のタブを独立に選べる。

## 情報の提示方法の比較

初期の HTML 試作を Chromium で操作した。表内は試作でのクリック前のコードと結果の下端を CSS px で示す。現行の 3 手順の寸法、製品の性能、人の理解度を示す指標には使わない。

| 試作 | 1366 × 768 | 390 × 844 | 判断 |
|---|---|---|---|
| SDK とプロジェクト → 詳細を開く | 両方未表示 | 両方未表示 | 環境準備には有効。導入ガイドで提供 |
| 差分 → C# を開く | 非表示 / 392 | 非表示 / 388 | 業務の確認には短い。実装の手掛かりが隠れる |
| 同じ 2 項目の C# と差分を隣接 | 457 / 472 | 436 / 610 | コードと結果を隣り合わせにする配置を 3 手順それぞれに採用 |

[#250](https://github.com/Immutive/StructuralView/issues/250) ではトップへの到着時点も比較した。スキーマから始めるだけでは結果を見るまで操作が必要になる。独立した紹介ページを設けると、モデルや入力の確認にページ遷移が増える。そこで冒頭に同じ題材の実行例と前提を置き、その下にチュートリアルを統合する。冒頭は初期入力の `basicBoth` と対応する C# の記録で固定し、操作中の結果は各手順の中に表示する。狭い画面でもコードと結果を両方見せる。パッケージ別の入口はその版で選べるものに絞る。

## 技術選定

| 候補・参照 | この製品で増える作業、または減る作業 |
|---|---|
| [既存の生成処理](../site/build.py) | 旧 URL と入力番号の検証には有効。ガイドの分類・登録と公開中の版の前提を引き継ぐため新サイトの入口には使わない。v0 のテストは隔離して維持 |
| [Docusaurus](https://docusaurus.io/docs/versioning) | React の埋め込み、版別ナビ、翻訳に強い。標準の版管理は原稿の複製が前提で、過去の WASM を保存する仕組みも別に要る |
| [VitePress](https://vitepress.dev/guide/i18n) | Markdown、ローカル検索、Vue 構成が小さい。版管理、NuGet の API、C# 抜粋は別処理で、二つのビルド系統が残る |
| [Astro Starlight](https://starlight.astro.build/guides/site-search/) | 静的 HTML、Pagefind、多言語と段階的な UI 追加に適合。ビルドごとに API と C# を先に生成し、検索単位をメンバーごとに調整する必要がある。大規模化時に再評価 |
| [DocFX](https://dotnet.github.io/docfx/docs/dotnet-api-docs.html) | .NET API のメタデータとリンクに強い。日英の要約、モデル別の生成入口、用途別のナビと表示を共通化する独自変換が必要 |
| Python + Markdown + Jinja + Roslyn | 採用。既存 CI の Python と SDK で同じ版のプロジェクト、静的 HTML、検索、C# 実行資産を束ねる。クライアントのルーターは不要。検索順位、a11y、版の管理は本リポジトリで維持する |

いずれも GitHub Pages のプロジェクト配下に Blazor WebAssembly を置ける。差が出るのは、ページ遷移時のアプリの寿命、配布版の DLL と説明の照合、リリースごとの資産と検索の分離である。1 版の出力内でリンクを相対化し、ブラウザーの通常の遷移で版・言語ごとに実行環境を入れ替える。検索は同版同言語の見出し、本文、型、個々のシグネチャを開く時に取得する。索引サイズと検索時間を見て専用エンジンを再検討する。

### 実行方式

- トップはサイトのビルド時に[入門の C#](sample/Basic.cs) を実行する。比較範囲 3 通りと B を変更するかどうかの 2 通りを組み合わせた全 6 通りの結果を記録し、JavaScript が操作に合う結果を即座に表示する。トップでは WebAssembly を読み込まない。選択肢を増やすと、生成して検査する組み合わせも増える。
- Playground は利用者が入力した設定値をその場で評価する。Editing を含む版では下書きの操作も扱う。HTML を先に表示し、入場時に .NET WebAssembly を読み込む。JSExport を通じてコンソールと同じ[アプリの C#](sample/Review.cs) を実行する。JavaScript の役割は操作、描画、URL、コピー。比較、検証、翻訳、出力は C# が担う。
- ブラウザー内 Roslyn は任意編集ができる一方、コンパイラー、参照、生成器とリソースが追加で必要。長時間実行の中断、メモリ上限、エラー表示も必要になる。サーバーでの任意コード実行は隔離や費用を伴い Pages 単独では完結しない。任意編集には取得できるプロジェクトを使う。
- WebAssembly の実測の一例は Linux のローカル Chromium で CJK データ込み約 7.04 MiB、初回約 1.37 秒、後続平均約 15 ms。ネットワークや端末で変わる。デモはリソースを使用。Reflection で表示名を取得する場合は、トリミング時にプロバイダーの公開メソッドを保持し、発行したアプリで表示を確認する。

## 更新するとき

「スキーマとデータ」に `basicModel`、`basicBefore`、`basicAfter`、「比較」に `basicBoth` と `basicA` を置く。最初の 4 つから [sample_build.py](sample_build.py) が ZIP の `website/quickstart/Program.cs` を組み立て、Core だけで実行する。「導入と実行」にはコード全体と実行コマンドを載せる。返り値が学習対象なら型を明示する。スキーマの属性と編集のための追加属性は分ける。入力の変換は「入力」に一度だけ載せる。

1. 読者の問いと誤解しやすい反例を決める。機能を増やすたびに項目や分類を追加せず、既存の例で表せるか判断する。モデルや操作は [sample](sample/) に書き、`Program.cs` で期待値を検査する。C# の抜粋は `// <snippet name>` と `// </snippet>` で囲む。
2. [原稿](content/)の同名の日英ペアに `{{code:name}}` を置く。見出し末尾は同じ `{#id}`。パッケージへの依存があれば `<!-- editing -->` と `<!-- /editing -->` 等で囲む。導入情報は `{{install}}` と `{{diagram}}`, `{{packages}}`, `{{references}}` を使い、最新版を本文に転記しない。生成時に必要なパッケージは配布物に合わせる。
3. [API 更新手順](reference/README.ja.md)と [生成と版管理](operations.ja.md)に従って `python eng/dev.py check quick` と `python eng/dev.py check website` を実行する。トップは「B のみ」で「B は変更しない」を選んだ場合も含め、全 6 通りの結果を C# と照合する。Playground は WASM とコンソールの結果を照合する。リンク、言語、検索、実際の表示を確認する。版をまたぐ変更は訂正・復旧を試す。
4. 採用範囲は [#16](https://github.com/Immutive/StructuralView/issues/16)、編集は [#171](https://github.com/Immutive/StructuralView/issues/171)、実機は [#191](https://github.com/Immutive/StructuralView/issues/191) で確認する。開発版での検証だけでは安定化の根拠にしない。

### 共通デザインと単独ビルド

[共通デザイン](https://github.com/Immutive/Immutive/tree/main/design) はリポジトリ直下、製品のソース ZIP では展開先の `design/` にある。いずれも製品単位のコマンドで生成でき、ポータルのビルドや外部フォントの取得は不要。

ナビゲーション、色、書体、文書レイアウト、画面幅の規則は共通側を更新する。製品ロゴ、キャッチコピー、実行例と API 特有の表示は `website/` で管理する。新しい版を生成するときに共通の CSS とスクリプトを製品用と連結してからハッシュを計算する。保管済みの版は当時の CSS、スクリプト、フォントを維持する。Invariants の品質報告はサイト用の複製にだけ共通の表示を適用し、元の検証記録を維持する。

### 検索・状態・読者課題の回帰検査

- 追加する検索語の目的、該当パッケージと期待する節を先に [search_queries.tsv](search_queries.tsv) に記す。API の完全一致は先頭、目的は 3 位以内を [search_test.py](search_test.py) で確認する。結果の URL とフラグメントを比較し、オーバーロードの署名ハッシュだけを可変にする。版・言語ごとに検索を開いたときだけ索引を取得する。
- [search_index.py](search_index.py) の語は既存の節か API に対応させる。目的を直接表す語と、関連性だけがある語を区別する。例えば「取消」との関連だけで `Undo` と `Revert` を同義にしない。容量と順位の変化を日英で確認する。
- [playground_test.py](playground_test.py) は読み込みを止め、初期入力に一致する実行記録と結果待ちを区別する。制御するのは応答の順番と失敗条件。数値は実際の C# による。選択・履歴の変更後に古い応答を描画しない。
- [reader_test.py](reader_test.py) は掲載版の読者課題に対応する節と用語を検査する。`python website/reader_test.py --site artifacts/website` で指定節の初期表示の文字数とコード行数を別々に記録する。重複する節もあり、実際に読む量や理解の正しさは別途点検する。独立評価では [#250 の課題](https://github.com/Immutive/StructuralView/issues/250)の質問だけを渡し、操作と回答を記録した後で判定条件と照合する。

### 初見評価

[#168](https://github.com/Immutive/StructuralView/issues/168) と [#239 R5](https://github.com/Immutive/StructuralView/issues/239) は[初見の読者に渡す課題文と記録用紙](READERS.ja.md)を使う。実際の読者、AI による点検、ブラウザーの自動検査の結果は別々に扱う。
