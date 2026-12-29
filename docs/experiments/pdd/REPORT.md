# Immutive に証明をどこまで取り入れるか

2026年12月29日調査　｜　[Immutive main 993fc1a](https://github.com/Immutive/Immutive/commit/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14)　｜　開発基盤と5製品の比較評価

**契約の変更で失われる振る舞いを、開発者が C# で再現できる形で示す。** これを製品側の第一候補とする。開発工程では、保存処理や不変性の保証など、誤りの影響が大きい変更から Proof-Driven Development（PDD）の考え方を試す。PDD Kit の一括導入、利用者への証明記法の要求、検査の自動削除は見送る。

| 今回の判断材料 | 開発上の意味 |
|---|---|
| 受否が同じ12,288組中、6,240組で合計の違反が消えた | 「同じ値を作れる」だけではエラーを直せる保証にならない |
| 仕様と実装を同じ方向に誤ると Pulse の証明は通った | 独立した境界例が仕様の誤りを検出した |
| 6変更で追加解析に4.29秒、追加検出は0件 | 小さな規則すべてに証明を追加する根拠はない |
| 32ビット範囲判定の等価式を証明。実測で高速化を確認できず | 意味の保存と速度向上を別々に判断する |

**読み方**　「証明済み」は明示した式・型・前提で検証器が条件を解いた範囲。「テスト済み」は実行した有限の入力と構成。「信頼仮定」は正しさの前提として置いたもの。「未確認」は証拠がないか判定できないもの。文中の変異は検出力を調べるための実験用変更。現行製品に存在する不具合の件数ではない。

## 01　既存研究のどこを更新するか

最新 main の先端を GitHub とローカルで照合した。対象は [#247](https://github.com/Immutive/Immutive/issues/247) の「Define meaning. Derive behavior.」と、制約を一度定義し経路ごとの不一致をなくす [#279](https://github.com/Immutive/Immutive/issues/279)、その下の [#54](https://github.com/Immutive/Immutive/issues/54)。Open・Closed の Issue と関連 PR を調べた。キーワードの PDD、Pulse では直接一致を見つけられなかったが、Dafny、契約、証明、検証省略、所有権、保存、訂正先には先行研究がある。照合時の未統合 PR 検索は0件。検索に現れない作業の有無までは断定しない。

| 既存の担当・記録 | 確認済みのこと | 今回加える証拠、または残す問い |
|---|---|---|
| [#13](https://github.com/Immutive/Immutive/issues/13)、[#12](https://github.com/Immutive/Immutive/issues/12)、[18事例の比較](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/docs/review/README.md) | 一段と二段のレビューは正順でともに11/11検出。平均27.22秒対46.80秒。逆順では見逃しの差も生じた。FsCheck 継続 | 全件の追加レビューを避け、独立例と証明を選ぶ条件、追加時間、未対応率を測る |
| [#54](https://github.com/Immutive/Immutive/issues/54)、[既存の解析](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/docs/experiments/contract-analysis/report.ja.md)、[追加試験](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/docs/experiments/contract-analysis/impact.ja.md) | Budget の受理域、上下限の含意、両方向差分、更新、C# 再生を実施済み。上限以下を未満に変えると89,440組中2,080組を失う | 受理域が**変わらない**変更を、実際の違反列、編集、確定経路まで追う |
| [PR #170](https://github.com/Immutive/Immutive/pull/170)、[#253](https://github.com/Immutive/Immutive/issues/253)、[#331](https://github.com/Immutive/Immutive/issues/331) | 注文153組中、同文言135組のうち70組の先行条件変更は補助記録でのみ判明。原因の推定を保留 | 設定では公開の対象経路から訂正先の欠落を観測できた。Quantity ではコードと経路が同じでも文言が異なる。注文での識別は引き続き未確認 |
| [#325](https://github.com/Immutive/Immutive/issues/325)、[#315](https://github.com/Immutive/Immutive/issues/315)、[#399](https://github.com/Immutive/Immutive/issues/399) | 過去の1,945入力では事前判定と乗算前の拡張で中断721→0。依存先の署名だけの再利用で7件を誤許可 | 型幅、例外、信頼宣言、実装と配布版の一致を独立に点検 |
| [#352](https://github.com/Immutive/Immutive/issues/352)、[#360](https://github.com/Immutive/Immutive/issues/360)、[#364](https://github.com/Immutive/Immutive/issues/364) | 保存の生成試験761件は後発6変異中5件を検出、非同期取消を見逃した。予約の有限履歴を Z3 と Dafny で扱い、別の5分野14契約で答えの非一意性を調査済み | 異なる実装が許される弱い仕様と、一意でも誤った仕様を同じ小例で比較。履歴の再証明は繰り返さない |
| [階層更新の比較](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/docs/experiments/validated-updates/report.ja.md)、[#309](https://github.com/Immutive/Immutive/issues/309)、[#310](https://github.com/Immutive/Immutive/issues/310)、[#311](https://github.com/Immutive/Immutive/issues/311) | 型付き更新だけでは設定の全行検査や受注の再集計をなくせなかった | 編集の一部分だけを再検証する前に、全件検証と比べる観測項目を具体化 |

以上は過去の結果の引用。以下の追試と合算しない。調査の管理には [Issue 運用](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/docs/issue-patterns.md) と [#308](https://github.com/Immutive/Immutive/issues/308) に従い、ここで既存の担当に紐付けた。新規起票・状態変更・再開の宣言・リリース提案の確定はしていない。

## 02　開発ハーネスの選択

| 選択肢 | 開発効率と保証 | 誤保証・検出の限界 | 記述・依存・保守と判断 |
|---|---|---|---|
| 現行の Roslyn、契約テスト、FsCheck、全列挙 | 宣言や経路の誤用をビルド中に検出。実アセンブリの例外、翻訳、保存を観測できる | 無警告は未検査箇所の保証を含まない。生成データの偏り、有限範囲外の見逃し | 既存 C# のまま。通常の第一選択。今回の6変更では境界テストで差4件を全検出 |
| PDD Kit を直接使う | 仕様作成、反証、証明、検証対象とのずれの検査を支援。Pulse で切り出した比較を証明 | 同時に誤った仕様と実装を許容。生成済みの利用者 DLL 全体は範囲外 | 原型の検証4工程19.252秒。Node、対応 SDK、palcs、F*、Z3、契約とバージョン固定。隔離した実験に限定 |
| PDD の考え方を既存の流れに採る | 要求の反例、許される別解、失敗後の回復、差分を実装前に明確化。適用は任意 | 手順自体には機械的な保証なし。AI が同じ前提を写す危険 | 通常の C# と既存の Issue・PR を使う。新規依存なし。高リスク変更で試行推奨 |
| Immutive 独自の開発時支援 | 型付きの宣言を再利用し、公開契約上の差を C# 入力で返せる。対応した式なら全入力の問いを扱える | 翻訳、観測漏れ、未対応式、別バイナリ。今回の狭い抽出器は6変更中3件を保留 | 利用者の追加契約0行から開始。解析側が Roslyn と Z3 の接続・版管理を負担。需要が確認できるまで内部専用 |

### 技術は問いごとに選ぶ

- **Roslyn と通常テスト**　構文、型、属性、制御フロー、生成経路、既知の副作用は既存 Analyzer を使う。小さい有限集合では直接列挙を先に試す。例外、Culture、入出力、外部キャンセルは実行で観測する。FsCheck の縮小とシードを活用し、再現例は手書きの期待値とともに残す。今回は FsCheck と CsCheck の再競争をしていない。
- **Z3**　存在、含意、差集合、更新保存、等価性の反証に向く。今回の探索器は signed 32ビット、例外条件は別に記述。モデルは最小とは限らない。小さいときは全列挙と照合する。SAT は証人候補、UNSAT はその論理式に解がないという結果。[Solver](https://github.com/Z3Prover/z3/blob/8ad6d0be96d70f30c5cbc5d810c55a744832aa7d/src/api/dotnet/Solver.cs) と [Context](https://github.com/Z3Prover/z3/blob/8ad6d0be96d70f30c5cbc5d810c55a744832aa7d/src/api/dotnet/Context.cs) の符号、桁あふれ、unknown の扱いを確認する。
- **Dafny**　帰納法、履歴、不変条件、補題、抽象データ構造が必要になったときの候補。[数学的整数とビットベクトル](https://github.com/dafny-lang/dafny/blob/1d8a8077c4ba59bbc31a88d815d41e6628e86e7c/docs/DafnyRef/Types.md) は C# の int と同じ扱いにはできない。Dafny から C# を出力できても、別の手書き C# との一致は別途検査する。
- **Pulse for C#**　契約を付けた対象 C# を palcs が Pulse に変換し、F* が検証する。小さな関数で実装と証明を近づける価値がある。[最新調査版](https://github.com/FStarLang/pal-csharp/blob/65f6c146fe2ed2028cb1097abc14072c22300900/README.md) はファイル指定で、一般的なインターフェイス、制約付きジェネリック、反復子、async 等に制限。[変換、比較器、委譲の仮定](https://github.com/FStarLang/pal-csharp/blob/65f6c146fe2ed2028cb1097abc14072c22300900/doc/limitations.rst) を、証明したい性質そのものに置かない。
- **PDD Kit**　証明器を選びエージェントの作業を支援する層。[通常フロー](https://github.com/githubnext/pdd-kit/blob/74543c6415e80b6c2c367ef8100eaeee650cc80d/README.md) は CI 追加まで想定し、[仕様品質手順](https://github.com/githubnext/pdd-kit/blob/74543c6415e80b6c2c367ef8100eaeee650cc80d/packages/core/docs/spec-quality.md) には仕様10、コード20変異等の判定がある。今回の試行はこの品質ゲートを通していない。[固定の翻訳器](https://github.com/githubnext/pdd-kit/blob/74543c6415e80b6c2c367ef8100eaeee650cc80d/packages/core/src/backends/pulse-csharp/setup.ts) は `b569258c`、最新調査版とは異なる。[trust の実装](https://github.com/githubnext/pdd-kit/blob/74543c6415e80b6c2c367ef8100eaeee650cc80d/packages/core/src/backends/pulse-csharp/trust.ts) によるビルド照合も obj 配下の生成物と最終配布物を一括保証しない。標準導入を避け、[個別の検査](https://github.com/githubnext/pdd-kit/blob/74543c6415e80b6c2c367ef8100eaeee650cc80d/docs/agent-guides/backends.md) を使った。

**前提が変わった点**　C# の比較式を変換して証明し、Release との条件分岐差を検出できた。従来の手書きモデルだけでは残る一つのリスクを下げられる。Source Generator 実行後の Compilation、対象 TFM、外部参照、例外まで扱えるようになった時点で、同じ変異群で再比較する。

## 03　証明と配布実装が食い違う三つの実験

### 要求そのものを間違えたとき

[設定仕様](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/examples/ConfigurationEditor/README.ja.md#L45) は最小稼働数と上限の一致を許す。[実コード](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/examples/ConfigurationEditor/Model.cs#L20-L33) の `Budget.Ordered` 一行を別の静的クラスへ移し、`Result == !(minimum > capacity)` を別表現の事後条件として与えた。Kit の `knowledge`・`trust`・`il` と固定版 palcs、Pulse、F*、Z3 を実行。元の Model.cs 単体の翻訳は参照を解決できず CS0246。元プロジェクトのビルド可否や、すべての参照を与えた場合の成否を示す結果ではない。

| 試行 | 変換後の F* | Kit trust | 実際の Release で (1,1) | 検証4工程 | Release ビルドと3例 |
|---|---|---|---|---:|---:|
| 原型 `≤` | 証明成功 | 通過 | true | 19.252秒 | 3.511秒 |
| 実装だけ `<` | 証明不成立 | 拒否 | false | 17.305秒 | 3.368秒 |
| 仕様と実装がともに `<` | 証明成功 | 通過 | false | 17.515秒 | 3.475秒 |
| 検証用 PAL 定義時だけ `≤` | 証明成功 | 差異を検出 | false | 16.461秒 | 3.339秒 |

**証明済み**　原型では変換後の符号付き32ビット比較が与えた事後条件を満たす。**テスト済み**　3変異のすべてを、Release に対する独立の等号例が区別した。残る2例 (1,64) と (64,1) だけでは区別できなかった。検証器の失敗だけから反例の存在を結論していない。

原型は変換1.677秒、F* 0.987秒、trust 7.617秒、il 8.971秒。各1回、ドライバ作成・導入・仕様作成を除く。実験用の専用ビルドでは PalLang 呼出しが残らず、別途作成した Release DLL には `Pal.Annotations` の参照が残った。メタデータ参照が必要時に必ずロードされるかは未確認。製品に新しい属性を配る根拠には使えない。

Dafny 4.11.0 と同梱 Z3 4.12.1 でも、数学的整数で手書きしたモデルを7条件×3回検証した。原型は成功、実装だけの変更は不成立。双方を誤った場合と、「受理したなら上限以下」という片方向契約は誤実装を許した。独立に `Ordered(64,64)` を要求するとどちらも不成立。最初に得た等号の候補 7,719 は実アプリの上限外であり、到達可能な入力へ直す必要がある。原型の起動から検証まで中央値1.311秒。異なる対象・プロセスであるため速度比にはしない。

### C# から論理式への変換を間違えたとき

[実際の Quantity](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/StructuralView/tests/InvariantsContracts/Program.cs#L379-L395) は `Range(1,3)` と `Positive(value) => value > 0` を組み合わせる。属性を実モデルのメタデータから読み、Roslyn の `IBinaryOperation` で右辺が int 定数の `>` だけを受け付けた。未知の式は拒否する。属性と本文を別経路で取り出すため、この固定フィクスチャを越えて一般化しない。

翻訳を故意に2通り壊した。`> 0` を `>= 0` とした場合は 0、符号なし比較とした場合は −1 において、変換式が予告した違反は1件、実行結果は2件。どちらも**受否に限った差は UNSAT** で、誤変換が表面化しない。規則単位の真偽を C# と再照合しなければ、受否だけの一致を根拠に誤った診断を正当化できてしまう。

### 同じパッケージ版でも生成物が異なるとき

[公開 Invariants 1.0.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.0.0) と main から pack した同一バージョンを、別のパッケージキャッシュに復元した。同じモデルとリソースを使い、キャッシュの nupkg、Generator・本体 DLL、出力先の本体 DLL を照合した。

| 対象 | nuspec のコミット | nupkg SHA-256 先頭 | 生成された Quantity | 9入力の両 Factory |
|---|---|---|---|---|
| 公開版 | [bac3e69](https://github.com/Immutive/Immutive/commit/bac3e691cc9423b15b4e4f2b981867ef9391237081d8fb17e917e9a6c19990b0) | `af53fd73c530` | 52行、`e5fc78dd9e00` | 独立期待値と一致 |
| main ローカル版 | `993fc1a` | `31ba2074dc95` | 50行、`3e909a38e290` | 独立期待値と一致 |

バイト差は検証対象が違う証拠であり、破壊的変更の証拠ではない。公開版の署名・供給網全体、全利用者の生成結果、全入力の IL 同値は未確認。完全なハッシュ、実行結果は同梱の `evidence/quantity.json` に保存した。

## 04　「冗長だから消せる」を実コードで検査する

### 設定編集では、直すべき欄が消えた

`Budget` で `1 ≤ Allocated ≤ Capacity ≤ 64` なら `Allocated ≤ 64` は含意される。実験版で Allocated の [Range 上限](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/examples/ConfigurationEditor/Model.cs#L23-L32) だけを `int.MaxValue` に置き換えた。

**証明済み**　手で写した signed Int32 の Budget 式について、両版の受否の排他的論理和は UNSAT。集計・UI・確定までを表現した式ではない。

**テスト済み**　実製品の生成器、[Settings.Evaluate](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/examples/ConfigurationEditor/Model.cs#L57-L69) と [経路変換](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/examples/ConfigurationEditor/Model.cs#L127-L152) を使い、最小値1、上限63・64・65、キー41・7の2行の枠を各1〜64とした。両版とも12,288組中3,969組を受理。手計算条件と PlainSettings との受否の不一致は0。両行への `RangeAttribute / Allocated` は6,240組から0組に減った。これは対象経路を失う入力数であり、画面で6,240回保存した件数ではない。

| 上限64、キー41に33枠、キー7に32枠 | 現行 | 比較用の変更版 |
|---|---|---|
| 設定の確定判定 | 拒否 | 拒否 |
| 設定の違反列 | RangeAttribute が2行を指し、続いて Total が上限と2行を指す | Total のみ |
| 編集時の訂正先 | 2か所。「合計 65 枠です。合計を 64 枠以下に減らしてください。」 | 0か所 |
| 無効な確定で保存コールバックに入る回数 | 0回 | 1回。そこで拒否し原本を保持 |
| 32＋32に戻す、33＋31に直して確定 | 成功 | 成功 |

[DraftRules](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/examples/ConfigurationEditor/DraftRules.cs#L18-L25) は合計が64を超えると上限を引き上げても直せないため、相対条件の Total を表示しない。残るはずの絶対上限の違反を消すと、修正案内も消える。別途 Z3 が生成した36＋39でも設定の違反列の差を再現した。実編集セッションの保存は拒否を模したコールバック1例で、ブラウザー操作、永続化、同時更新は未実施。

**既存の検出力**　現行 [Checks](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/examples/ConfigurationEditor/Checks.cs) は117検査を通過し、変更版を `Distinct paths for two range errors at 65` で既に検出した。追加の価値は、受否を変えずにどの訂正先と呼出しが変わるかを説明できたこと。[#54](https://github.com/Immutive/Immutive/issues/54) の再評価材料になるが、異なる業務でも有用という条件は満たしていない。

### Quantity では、違反のコードも対象も同じだった

0 で `TryCreate` は false と null、`Create` は `InvariantException`。双方の違反は2件とも `RangeAttribute`、`Members = [Value]`。それでも最初は「個数は1～3です。」、次は「単位は {個} です。」と異なる。`Positive` を消すと2件目が失われ、順序を逆にするとコードと対象の列だけでは差を検出できない。[既存のテスト](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/StructuralView/tests/InvariantsContracts/Program.cs#L162-L167) でもこの文言を確認している。

- Z3 4.15.4 で14問、初回 SAT 7、UNSAT 7、UNKNOWN 0。充足例を先に確認し、`x ≤ 0` を追加すると矛盾、Range から Positive が成立し、削除による受否差なし。上限を3未満に変えると3で旧版だけが受理。更新 `x+1` は3で失敗し、旧契約に `x < 3` を加えれば保存する。7件の SAT 入力は全件を対応する C# の観測、または更新前後の Factory 再生で確認した。同じ値を返す複数の問いを含む。
- 抽出と自動生成は一部に限る。探索の問い、マスク条件、違反が出る条件、期待文言と更新は人が読める形で別に設定した。Z3 が C# の違反列を直接証明したという意味ではない。範囲・コード・対象は実宣言に照合した。

| 非同値な既知変異6件 | 成否・例外種別 | 値・コード・対象列も照合 | さらに日英の文言を照合 |
|---|---:|---:|---:|
| 2例（0、2） | 0/6 | 2/6 | 3/6 |
| 8境界例（int 両端、−1、0〜4） | 2/6 | 4/6 | 5/6 |
| 境界＋解いた例（計9入力） | 3/6 | 5/6 | 6/6 |

既知変異は規則削除、逆順、対象誤り、上限厳格化、checked の減算、下位16ビットによる誤通過。最後の変異を意識して書いた式から 1,073,741,825 が得られた。追加検出1件は**既知の故障を狙った実験**で、汎用の検出率ではない。2つの同値対照に有限照合で差はなかった。

**追加変異**　入力と式を固定した後に別担当が提案した3件では、境界のみ、9入力とも全文照合で2/3。下限の誤りと表示用上限の更新漏れを検出した。`unchecked(x * (x - 4)) >= 0` で範囲外を表す変異は両方が見逃した。独立例 65,536 では積が −262,144 に回り込み、実際に誤受理した。独立例を追加して3/3、追加の同値対照では差なし。提案者は既存入力を読んでおり盲検ではない。

### コード最適化の判断

`lo ≤ hi` の全 signed Int32 の組について、`x < lo || x > hi` と `unchecked((uint)(x - lo)) > unchecked((uint)(hi - lo))` の差は Z3 で UNSAT。これは比較述語の等価性。`int?` の null、別型、評価順、副作用、checked における例外を自動で覆わない。実際に `checked(int.MinValue - 1)` に相当する変異は例外になった。

生成された実コードを複製し、[範囲判定](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/StructuralView/src/Immutive.Invariants.Generator/Factory.cs#L98-L153) だけを上の式に置き換えた。各12回の中央値、1回12万操作、順序交替、ウォームアップ2回、CPU 固定、.NET 11.0.1、階層コンパイル無効。Factory と結果消費を含み、翻訳処理は含まない。

| TryCreate の入力 | 現行 ns/回 | 書き換え ns/回 | 割当 B/回 |
|---|---:|---:|---:|
| 1、2、3、2 | 22.82 | 23.41 | ともに24 |
| 1、4、2、0 | 303.37 | 303.72 | ともに約460 |

速度の改善は確認できなかった。単一環境で、JIT が同じ命令列を生成したかも未確認。**この置換も検証削除も採用しない。** [毎回の規則評価](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/StructuralView/tests/InvariantsContracts/Program.cs#L30-L59) と全違反を保ち、変更していない検証済みの子を再検査しない[既存の仕組み](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/StructuralView/tests/InvariantsContracts/Program.cs#L210-L244) は活用する。親、兄弟、締切に依存する規則は残す。

## 05　手戻りと維持費を分けて測る

### 6つの変更を毎回ビルドし直した結果

同じ main のパッケージ、同じ元モデルから、毎回一つだけ変更した。独立期待値で両 Factory の境界8例を実行し、別の手段として、狭い抽出器と Z3 で受否の差を問い合わせた。実験では順序を交互に変えて逐次実行した。仕様変更を意図した場合も含め、ここでは**旧契約との差**を判定対象とした。

| 変更 | C# の境界テスト | 解析結果 | 追加時間 |
|---|---|---|---:|
| 仮引数だけ改名 | 差なし | 受否差なしを証明 | 737 ms |
| `> 0` を等価な `>= 1` へ | 差なし | 対象外 | 709 ms |
| `> 1` へ厳格化 | 1 で差 | 1 を生成して再現 | 781 ms |
| Range 上限を4へ | 4で受否、範囲外で文言も変化 | 4 を生成して再現 | 784 ms |
| 2 だけを除外 | 2 で差 | 対象外 | 640 ms |
| `>= 0` へ緩和 | 0 で違反1件減 | 対象外 | 639 ms |

- ビルド計27.979秒、境界テスト計0.689秒、追加解析計4.290秒。合計28.667秒から32.957秒へ約15.0%増加。追加時間は前後処理と SAT 再生を含み、中央値0.723秒。各変更1回の別ビルドで、IDE の常駐解析時間ではない。
- 境界テストは差4/4を検出し、同値2件の誤検出0。解析器単独で差を示せたのは2/4、差なしを証明したのは1件、未対応3/6。未対応を成功にすると2件を誤保証する。対応を広げるには少なくとも `>=` と、論理積・不等号への対応と変換試験が要る。通常テストへの追加検出は0件。この標本で防げた追加の修正回数は確認できない。
- 別の14問の測定では main の Roslyn 等による抽出中央値721 ms、Z3 式の作成1.33 ms、作成を含む全14問125 ms、うち一般範囲判定の求解99 ms。抽出は別プロセス内の対象処理、Z3 は同一 Python プロセス内で各5回。生成した9入力を再生するだけなら13実装分で中央値158 ms、境界8件だけなら150 ms。いずれも起動・両 Factory・照合込み。決まった反例を通常テストへ移すと再探索を省ける。
- `Quantity` のユーザー記述は0行追加。研究側は C# 110行、算定・比較を含む Python 221行、ほかにプロジェクト定義や追加試験が必要。Pulse は切り出した比較に事後条件1行と別の型・参照・実行手順が必要だった。これらは規模の指標で、工数への換算はしていない。

### 投資を回収する条件

時間の純減を「防げた手戻りの時間 − 初期作業 − 各変更の仕様調整・証明修正・人の確認・直列待ち」と置く。たとえば10変更、初期30分、維持2分/変更、1件30分の修正を仮定する。今回の追加処理の平均0.715秒をすべて待つと負担は約50.12分。1件防いでも20.12分増え、2件なら9.88分減る。Pulse の原型1回分を毎回足す仮定では負担は約53.21分。対象の異なる実験なので、同一案件の速度比較ではない。

<!--CALC-->

**実際の人時削減は未確認。** 早い反例だけで手戻りを防げたとは数えない。人件費・AI 利用料・ツール取得費・待ち時間が重なる分は別集計にする。[既存の測定手順](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/docs/cycle.md#L31-L43) に合わせ、同じ製品・リスク・変更種類・試験範囲の要求を前後各10件以上で比較する。複数 PR でも1要求として、レビュー後の作り直し回数・実働分、初回検出工程、統合までの中央値と P90、流出・誤警告、未対応、証明修正行、再現率を既存 PR から取る。追加要求、必要な設計判断、CI 待ちを切り分け、欠測は0と扱わない。十分な比較可能例がない段階では適用義務を増やさない。

## 06　5製品で利用者に返せる価値

### Invariants　契約変更の前に、失う入力と訂正先を示す

[現在の属性とファクトリ](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/StructuralView/src/Immutive.Invariants/README.ja.md) をそのまま入力にする。C# で最小稼働数と上限を定義した開発者が、`<=` を `<` に変えた直後に「最小1、上限1、割当1は新しい条件で拒否されます」と読める状態を目指す。受否に変化がないときも「合計65で、キー41・7の枠数を直す案内がなくなります」と区別する。既存の INV001〜003 は宣言・規則・生成経路の検査に残す。

| 調べること | 検索する条件 | 結果をどう使うか |
|---|---|---|
| 矛盾 | 全規則 I に充足例があるか | UNSAT なら衝突する規則を絞り、後続の含意を空虚な成功にしない |
| 冗長性・含意 | 他規則の連言 ∧ 対象規則の否定 | UNSAT は受否への冗長性に限定。規則を一つずつ調べ、相互に含意する2規則を一括削除しない |
| 更新保存 | I(s) ∧ 事前条件 ∧ 更新(s,t) ∧ ¬I(t) | 更新前と変更内容を示す。更新不能、例外、失敗時の原本不変は別に調べる |
| 仕様差分 | 旧 ∧ ¬新、逆向き、両版拒否時の観測差 | 受入縮小・拡大を分け、違反の多重度、順、経路、翻訳、訂正後の成功も比較 |

### Immutability　保証した値と信頼している境界を分ける

[形式的な定義](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/Immutability/README.ja.md#L89-L114) に従い、構築直後 s₀ から許された操作で到達する全状態 s で、値 V(x,s) が V(x,s₀) と等しいことを目標にする。閉じた sealed 型・値型、書換え不能な格納先、検査済みの要素に限り、許可した各操作が各フィールドの値を保つことを示せば、操作列について帰納できる。循環・共有、初期化途中の参照流出、別名からの更新、外部実装が入る場合は追加の根拠が要る。

**今回の実行**　配列で IMM001、IReadOnlyList で IMM002 が出た。同じオブジェクトでも外部変数を読む計算プロパティの値は7→9に変化した。`[AssumeImmutable]` を付けた参照先の配列は別名から変更できた。どちらも格納状態の解析範囲と信頼宣言の境界を示す。Analyzer 全体の健全性を証明した例ではない。未知・探索上限・抑制と信頼宣言を利用者に示し、[#256](https://github.com/Immutive/Immutive/issues/256) の別名分析と [#327](https://github.com/Immutive/Immutive/issues/327) の修正例を優先する。健全性評価では「許可したグラフで変更できた例」を探し、誤警告・判定保留とは別に数える。

### Purity　副作用、例外、計算結果を個別に答える

[既存の検査](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/Purity/README.ja.md#L44-L53) で可変な静的入力には PURE001、`checked((long)(p*q))` には PURE002 を確認した。`p=q=46,341` で乗算前の拡張は 2,147,488,281、unchecked の int 積は −2,147,479,015、乗算後の拡張は OverflowException。副作用がないことから数学的な積の一致を導くことはできない。

通常の C# の早期 return や比較を事前条件候補とし、既存の期待例や別の参照計算を事後条件候補にする。引数域の充足、正常終了時の結果、例外の有無と種類、同一入力の決定性を分ける。外部呼出しの PURE004/005、時間・乱数、終了性、同時性は別に扱う。`decimal` の桁・丸め・例外順は [#319](https://github.com/Immutive/Immutive/issues/319)、実コードの診断負担は [#399](https://github.com/Immutive/Immutive/issues/399) へ。入力から期待値を推測するだけでは業務上の正答を確定できない。

### ValueCollections　等しい値から省いてよい操作を特定する

[型別の等価性](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/ValueCollections/docs/ja/api.md#L34-L43) は、Comparer の参照同一性と法則、要素の安定性が前提。反射性・対称性・推移性、`Equals ⇒ 同一プロセスで同じハッシュ`、更新前の値の保持、異なるキーの更新の可換性、未登録キー追加後の削除を検査候補にする。逆向きのハッシュ含意は使わない。Ordered の挿入順、重複時の例外、PriorityQueue の比較方針を別に記述する。

**今回の実行**　同じ OrdinalIgnoreCase の辞書で BASE と base は等価でハッシュも一致したが、`IImmutableDictionary.TryGetKey` で返る表記は異なった。異なるキーの更新交換と新規キーの追加・削除は試した例で成立した。これを全実装の証明とは扱わない。[#326](https://github.com/Immutive/Immutive/issues/326) でキャッシュ対象の出力が等価類上で一定かを調べ、表示・保存・列挙・例外が変わる最適化を除外する。

### StructuralView　差分と編集で守る観測をそろえる

[行の照合と値の比較](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/StructuralView/website/content/comparison.ja.md#L73-L84) を分離する。全データが対象でキーが一意・安定している条件から始め、「差分なし」と選択された値の等価性の両方向を検査する。除外・非表示・並べ替え・重複キーを別ケースにする。適用可能な差分に限り、元に適用すると対象と等価かを参照実装で調べる。

[編集の変換](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/products/StructuralView/website/content/editing.ja.md#L101-L119) は損失のない定義域で往復則を検査する。1,501 ms を 1.5 s と表示した場合は、別項目の保存で元の1,501 ms を保つことを優先する。未変換の「-」、丸め、null、カルチャ、スキーマ変更では状態保持と訂正方法を調べる。`TryBuild` 成功と保存可能は別。今回実行した編集セッションの拒否・原本保持・修正確定を基準に、警告確認の失効、取消、保存失敗時の下書き保持へ広げる。差分の一般的な可逆性は未証明。

## 07　提案する API と AI ハーネス

### 利用者が書くもの

次は既存の記法で書く配置枠の例。専用の検証言語、証明属性、ソルバーの知識を求めない。

```csharp
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

[GenerateInvariantFactory]
public sealed partial class Slots
{
    [Range(1, 64)] public int Capacity { get; }
    [Range(1, 64)] public int Allocated { get; }

    [Invariant(nameof(Allocated), nameof(Capacity), Code = "Total")]
    private static bool Fits(int allocated, int capacity) => allocated <= capacity;
}
```

**開発時の表示案**　Fits を `<` に変更したとき、差分の場所に「上限1、割当1が新しく拒否されます。以前は上限まで割り当てられました」と表示し、`Slots.TryCreate(1, 1, out _, out var errors)` の再現例と該当規則へ移動できるようにする。「意図した変更として期待例を更新」「比較を戻す」の選択は保持し、AI が仕様を弱めて自動承認しない。この C# 例は main のパッケージで両版をビルドし、(1,1) が受理から Total 違反に変わることを実行確認した。診断の表示・操作は提案で、製品機能としては未実装。

- **自動で得るもの**　Range、Invariant の対応引数、型幅、null 許容、明示的な checked 範囲、生成器の検査順、既存の PURE・IMM 診断、生成時に特定できる依存プロパティ。新規の型や属性を利用者に二重記述させない。
- **条件付きで得るもの**　C# のガードから入口の条件、論理式から充足例、前後差、実行可能なテストの入力候補。既存の編集キーで入力元をたどれる場合は欄まで結ぶ。規則のコードだけを一意な識別子に使わない。
- **宣言だけでは決められないもの**　上限ちょうどを受け付けるべきか、未記載の業務ルール、どちらの項目を直せる権限があるか、失敗後に呼んでよい外部処理、丸め方。既存契約・独立した利用例・手書き参照関数を根拠にする。決まらなければ対立する具体例だけを相談する。

### 開発者と AI が行う作業

[共通方針の実行水準](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/policy/development.md#L79-L89) に合わせ、難易度、誤った場合の影響、要求や技術の不確実性のうち最も厳しい条件から選ぶ。難しさが条件の未決に由来するときは、証明より先に要求を検査する。

| 水準・状況 | まず使うもの | エスカレーションと打ち切り |
|---|---|---|
| 通常。局所的で仕様が明確、容易に戻せる | 現行テスト、型、Analyzer、失敗例1つ | 十分なら終了。仕様が複数読める、未確認の別名がある、入力が広い場合は強化 |
| 強化。複数モデル、API、性能改善、少数の仕様変更 | 独立な参照値、境界、FsCheck、有限全列挙、旧新の差分実行 | 有限範囲が小さければ列挙で完了。幅のある整数や複数条件の含意に限り Z3 を追加 |
| 重点。保存、所有権、安全性、検証の省略、誤保証の影響が大きい | 期待値を固定した独立レビュー、変異・反例、実配布経路の確認 | 局所の C# なら Pulse、状態列なら Dafny と Z3 を検討。未知・不一致なら省略や強い保証を撤回し既存の検査を維持 |

1. **要求分析**　AI が既存 Issue・利用ガイド・変更前の API から「成功、失敗、回復、外から見える値」を抽出する。別担当が実装案を見る前に正常例と反例を作る。前提が変わる重要な判断だけ人へ戻す。
2. **形式化**　既存の [Roslyn 抽出](https://github.com/Immutive/Immutive/blob/993fc1ae7cb51ac8238a57b1bd44b2684f59b5137b7e978b95384fa297d1ce14/docs/experiments/contract-analysis/IntegerSource.cs) を起点に、生成後の記号、演算、評価順、型、入力元を含む小さな中間表現にする。未対応箇所を true に置換しない。通常の Analyzer は速い局所診断のままにし、重い処理は明示起動する開発ツール側で行う。
3. **仕様の妥当性**　正常と拒否の両方が到達できるか、事前条件が狭すぎないか、同じ入力で異なる結果を許していないかを調べる。片方向の含意、等号抜け、例外を忘れた仕様を試す。一意性と業務上の妥当性は別に判定する。
4. **実装の検証**　AI が証明条件と補題を提案し、対象を固定した検証器が判定する。証明を通すために `assume`、`admit`、対象除外、条件強化を加えた場合は変更を独立に点検する。短絡、checked、null、例外、外部副作用がモデルに入らないときは結論を狭める。
5. **反例と回帰**　SAT の値を C# へ戻し、旧版、新版、独立期待の3者を比較する。値、順序付きの違反、例外型、原本、外部呼出しまで観測する。可能なら反例を縮小し、再現した期待例だけ既存のテスト形式に追加する。生成した期待値は独立な根拠がなければ現行動作の記録に留める。
6. **失効**　仕様、参照先、生成器、生成ソース、コンパイラー・定義シンボル・TFM・checked、nupkg と DLL、リソース、ソルバー、信頼宣言を結果と関連付ける。依存関係が不明なら再計算。ハッシュ一致だけでは意味の正しさを認定しない。変更時の再利用費用も [#361](https://github.com/Immutive/Immutive/issues/361) と照合する。

**失敗時の扱い**　矛盾した前提、未対応、UNKNOWN、時間切れ、翻訳エラー、反例の再生不一致、古い証明をそれぞれ区別する。既存の実行時検査を維持し、追加の証明に依存する変換だけを止める。今回の単体の Z3 実験の上限は1問5秒（翻訳対照は2秒）。UNKNOWN とタイムアウトの実発生は今回の14問では観測していない。IDE 内でブロックしたり管理用 CI を新設したりしない。

## 08　導入順と判断条件

以下は優先順位の提案。公開版・マイルストーン・Issue 状態を変更する決定ではない。

| 順番・担当 | 追加で試す最小範囲 | 続ける条件・やめる条件 |
|---|---|---|
| 1　開発基盤 [#13](https://github.com/Immutive/Immutive/issues/13) | 重点案件で独立例を先に1つ固定。必要な案件だけ証明条件を作成。既存 PR の試験結果に範囲と不明点を追記 | 前後各10件以上で確認。重大な見逃し・誤保証があれば即座に当該用途を止める。差が再現できなければ手順を増やさない |
| 2　Invariants [#54](https://github.com/Immutive/Immutive/issues/54)、[#253](https://github.com/Immutive/Immutive/issues/253)、[#331](https://github.com/Immutive/Immutive/issues/331) | 設定の2行を具体例に、次は別業務の同一 SKU や複数訂正先を確認。既存の経路と生成後の実行結果を照合する内部試作 | 2分野で訂正先が利用者の操作に対応し、手作業より余分な調査が減るか、通常検査にない重要な差を再現できれば任意機能の候補へ。コードや経路が一意でない場合は特定不能と返す |
| 3　Immutability・Purity [#256](https://github.com/Immutive/Immutive/issues/256)、[#327](https://github.com/Immutive/Immutive/issues/327)、[#399](https://github.com/Immutive/Immutive/issues/399)、[#319](https://github.com/Immutive/Immutive/issues/319) | 既存の信頼宣言・未知を根拠として表示し、算術や別名の失敗例を提示 | 信頼を外す・依存先を差し替える負例で誤った許可を出さず、対応外が見分けられる場合だけ広げる |
| 4　ValueCollections・StructuralView [#326](https://github.com/Immutive/Immutive/issues/326)、[#309](https://github.com/Immutive/Immutive/issues/309)→[#310](https://github.com/Immutive/Immutive/issues/310)→[#311](https://github.com/Immutive/Immutive/issues/311) | 全件検証を基準に、更新・削除・行順変更・比較器差・未変換入力の観測差を評価 | 全件と差があれば再利用しない。依存追跡・失効・再証明を含めた総費用が下がる用途に絞る |
| 5　証明からの生成 [#395](https://github.com/Immutive/Immutive/issues/395)、再利用 [#361](https://github.com/Immutive/Immutive/issues/361) | 小さく閉じた遷移表や算術を対象に、生成・手書き・既存 JIT と比較 | 同一の型・範囲・例外・観測とビルド対象を確かめ、複数環境で再現性のある便益が出るまで配布コードへ適用しない |

### 保証範囲の最終確認

| 区分 | 今回の到達点 |
|---|---|
| 証明済み | 明記した Z3 の式、Dafny の手書きモデル、Pulse に変換した単一比較の成功条件。いずれも指定した領域と仮定に限定 |
| テスト済み | main の Invariants 契約を net10.0 と net11.0 で実行。実編集セッション、両パッケージの Quantity、比較の Release、5製品に関する限定例、意図的な翻訳誤りと実装変異 |
| 信頼仮定 | 業務要求の根拠、測定用の手書き判定、対応付けと翻訳、コンパイラー、検証器、実行環境、宣言した外部契約。異なる道具にも共通の Z3 依存がある |
| 未確認 | 5製品全体の健全性、任意の C# や利用者生成物の同値性、UI と実保存、全 TFM・OS・JIT、長期的な人時削減、AI 課金、PDD Kit 標準フロー全体の費用 |

### 再現資料

別添の実験一式には `README.ja.md`、`summary.py`、`evidence/`、`quantity/`、`paths/`、`cross/`、`pulse/`、`dafny/` を収録。実験は Linux x64、.NET SDK 11.0.101 と 10.0.405 で実施。本文の参照は main の固定コミットに向けた。Immutive の管理対象ファイル、既存 CI、製品パッケージ、公開 API、GitHub 上の記録に変更はない。

**次の判断は、通常の C# から得た反例が、既存のテストだけでは分かりにくい修正箇所を短時間で示せるかどうか。** 今回の設定例はその可能性を示した。検証処理を削る権限や、利用者に「証明済み」と表示する根拠は、別に確立する必要がある。
