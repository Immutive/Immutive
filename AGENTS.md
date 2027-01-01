# Immutive での開発

[Immutive 共通開発方針](policy/development.md) を適用する。各製品の開発先は Immutive/Immutive。[探索と Issue 記録の条件](docs/issue-patterns.md#発想から着手まで)。指名された Issue を優先し、自律選定時は [AI Ready の検索手順](docs/development.md#作業を選ぶ) から始める。対象の受入条件・依存・関連 PR と最新 main を確認する。旧番号にはリポジトリ名を添え、検証記録を維持して追試・訂正は現行 Issue からたどれるようにする。

判断の根拠や追試に必要な技術調査・PoC・検証のブランチは、見送り・中断時も [GitHub に保存し、担当 Issue からたどれるようにする](.agents/skills/immutive-development/SKILL.md#調査と検証のブランチを残す)。

## 自律開発

本人から「自律開発を進めて」などの実行依頼を受けたら、[委譲範囲](policy/development.md#自律開発の委譲範囲)を確認し、[共通スキルの連続実行手順](.agents/skills/immutive-development/SKILL.md#承認済みの作業を連続して進める)を適用する。優先指定は順序を変え、「この Issue だけ」「調査まで」などの限定は範囲を狭める。相談、引用、手順の編集だけでは開始しない。

## 分担

- [共通開発手順](.agents/skills/immutive-development/SKILL.md)、方針、[品質報告の共通実装](assurance/v1/README.md)、製品への振り分けと統合試験をルートに置く。仕様、製品固有の検査と品質判定は各製品で管理する。
- StructuralView と Invariants は [製品手順](products/StructuralView/AGENTS.md)、ValueCollections は [製品手順](products/ValueCollections/AGENTS.md)、Immutability は [診断の契約](products/Immutability/README.ja.md)、Purity は [単独での検査手順](products/Purity/README.ja.md) に従う。StateMachines は[パッケージ検証](products/StateMachines/README.ja.md#検証と性能)を使う。RollingStatistics は[パッケージと数値の検証](products/RollingStatistics/README.ja.md#検証)を使う。各製品のコマンドは対象ディレクトリで実行する。製品配下の旧ワークフローは履歴上の入力。稼働する CI はルートの .github/workflows を確認する。
- [製品台帳](eng/products.json)にある各製品の採番は独立。0.x には旧版互換のためだけの API を追加しない。ValueCollections の 1.x は公開契約と配布済みの基準を保つ。依存する製品もテストする。検査対象をリリース対象に読み替えない。

## 汎用基盤としての API レビュー

- [汎用基盤ライブラリの設計](policy/development.md#汎用基盤ライブラリの設計)に従い、解く問題、共通の保証、利用側が選ぶ規則を既存の Issue または PR に短く記す。
- 各層の公開名・引数・戻り値がその層の責務を表し、特定の利用側だけの語や前提を持ち込んでいないか確認する。性質を失う操作とその後の誤用を検査し、既存の .NET・Immutive の契約で足りる場合はそれを使う。検証用モデルの名前や専用表現をそのまま製品仕様にしない。

## 進め方

利用者の手順や結果が変わるときは、設計時に[共通の UX・DX 観点](design/README.md#利用体験の設計とレビュー)から影響するものを選ぶ。画面の操作に加え、導入、API の利用、診断からの修正も対象。実装では客観的な条件を既存検査に加え、レビューでは利用者が同じ結果にたどり着けるかを確かめる。全項目の転記は不要。

1. 共通開発方針の「適応的なエージェント実行」と共通開発手順に従い、作業の難易度・リスク・不確実性から推論・分業・検証の水準を選ぶ。目的と結果を区別できる一例を確認し、探索では仮説が具体化した時点で、それ以外は原則先に最小の検査を用意する。既決事項は [判断記録](docs/decisions.json) とテストを確認し、共通方針の「前提・制約に基づく知見の再評価」に従って関係する条件の現時点での有効性を照合して再利用する。
2. 同じ結論に至る選択肢は AI が処理する。利用者に見える違いがあり既存の要件から決められない場合は [判断の手順](docs/understanding.md) に従う。人向けの通常依頼を1件までに絞り、保留対象だけを止める。重大事故は同時でも即時報告する。判断に必要な例外や未確認事項は省かない。
3. 失敗や手直しが判明した場合は共通開発手順の [失敗を次の保証に変える](.agents/skills/immutive-development/SKILL.md#失敗を次の保証に変える) を適用する。恒久対策・水平展開の根拠と未解決事項を既存の Issue/PR に残す。
4. 検査範囲は [変更判定](docs/routing.md) に従う。製品の変更後に `python3 eng/route.py --audit` を実行。共通変更は `python3 -B -m unittest discover -s eng` と関連する統合試験を行い、検証の詳細は PR、残件は対象 Issue に残す。
5. 共通の方針・手順・品質実装の改訂は[改訂手順](policy/README.md)に従い、各製品の影響、根拠、残件を同じ PR に記す。方針・移管履歴の監査で見つかった例外は #3、継続評価は #13、版別の品質報告は #39 に集約する。
6. 配布・権限変更・削除・本番切替は承認の範囲を個別に照合する。未回答で実行しない。技術的に検証できる作業は継続する。

## 日英のドキュメント

- 製品の紹介は、利用者が得られる結果を短い一文で伝える。次に具体例を示し、属性名・内部構造・導入手順はその後に置く。保証に設定や前提が必要なら、既定の動作と一緒に結果のすぐそばで説明する。製品一覧、ガイド、README、パッケージ説明、リリースノートで同じ価値が伝わるか日英で確認する。
- 読者向けの README は英語を `README.md`、日本語を `README.ja.md` に分け、冒頭で相互にリンクする。1ファイルに訳文を交互に並べない。利用者向けの契約、制約、診断の意味は両言語で確認する。内部メモは必要な言語で書く。
- 製品の概要、使い方と実行結果、品質評価と制約の順で読めるようにする。日英で見出しの順とコード例を揃え、ページ構造・サンプル・数値の元データは共有する。トップは製品選択を中心にし、根拠や旧版の評価は各製品の対象版から案内する。

- 共通開発方針の「使用例は上から順に読めるようにする」を適用する。最初の一文で観察点を示し、必要な型や制約を初出前に示す。実行結果や期待診断を操作の直後に置く。例を更新したら日英の表示、配布コード、実行結果を照合する。

## GitHub Releases

- [製品別の公開手順](docs/release-route.md)に従い、製品の版と日英の `releases/<タグ名>.md` を同じ PR で確認する。現在の main 先端を対象に、`main` で Product tag release を手動実行（`tag` は製品タグ名、`commit` は完全な SHA）するか、新規の製品タグを push すると、その製品・版の GitHub Release 公開承認になる。検査、下書きへの添付と照合、公開、再取得を CI が行う。
- 開発や検査のために公開ワークフローを起動したり、公開タグを作ったりしない。[Immutability](docs/immutability-release.md) を含む公開対象4製品の alpha.N、beta.N、rc.N は共通の公開手順を使う。RollingStatistics は初回 1.0.0-alpha.1、StateMachines は初回候補 1.0.0-rc.1、Purity は初回安定版 1.0.0 と 1.1.0-alpha.1、1.1.0-alpha.2、1.1.0-alpha.3 の GitHub Release のみが対象。NuGet.org と非公開 RC は別承認。製品配下の旧公開ワークフローを起動しない。

## Web サイトの変更

- [ブランドと部品の一覧](design/README.md)を先に確認し、共通の色・書体・余白・操作を `design/` から生成する。製品別の CSS 複製を作らない。生成物、保管済みの版、配布済みの検証記録は編集しない。
- `python3 -B -m unittest discover -s portal` と[日英の Chromium 検査](portal/README.ja.md)を実行する。390、768、1280、1920 px で変更前後を並べ、見出し、コード、表、フォーカス、製品の見分けやすさを確認する。製品サイトを変えたら製品側の検査も行う。
- [配信と復旧](docs/pages-route.ja.md)を保つ。`products/` 直下の製品はすべて日英の README を備え、[生成手順](portal/README.ja.md)に沿って Pages に自動掲載する。専用サイトがない製品も対象とする。公開済み Release はタグのコミット、開発版は main から生成する。main 更新、Release 公開成功後の処理、main の手動実行は検査通過後に Pages を更新する。公開前の確認には PR かローカル生成を使う。品質候補は配信しない。製品自体の新設、公開先の変更、パッケージ配布には個別の承認を確認する。
