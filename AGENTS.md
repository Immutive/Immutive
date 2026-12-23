# Immutive での開発

[Immutive 共通開発方針 第8版](https://github.com/Immutive/.github/blob/8a6dad871b409c01add1b67a99db435c5291da6f/policy/development.md) を適用する。4製品の開発と新規 Issue・PR の正本は Immutive/Immutive の main。[製品計画](docs/roadmap.md) と各移管先 Issue で進捗を管理し、旧番号には必ずリポジトリ名を添える。過去の検証記録を変更せず、追試や訂正は新番号に記録する。作業ごとに [未完了一覧](docs/backlog.md)、対象製品の現行 Issue、PR、実装の差分を確認する。未統合と確定済みを区別する。

## 分担

- 組織の方針と品質報告の共通実装は [Immutive/.github](https://github.com/Immutive/.github) で改訂する。リポジトリ直下は方針の適用、製品への振り分け、統合試験とサイトの組み立てを担当する。製品固有の仕様、実装と品質の判定は各製品に置く。
- StructuralView と Invariants は [製品手順](products/StructuralView/AGENTS.md)、ValueCollections は [製品手順](products/ValueCollections/AGENTS.md)、Immutability は [診断の契約](products/Immutability/README.ja.md) に従う。各製品のコマンドは対象ディレクトリで実行する。製品配下の旧ワークフローは履歴上の入力。稼働する CI はルートの .github/workflows を確認する。
- [製品台帳](eng/products.json)にある4製品の採番は独立。0.x には旧版互換のためだけの API を追加しない。ValueCollections の 1.x は公開契約と配布済みの基準を保つ。依存する製品もテストする。検査対象をリリース対象に読み替えない。

## 進め方

1. 目的と結果を区別できる一例を確認し、最小の検査を先に用意する。既決事項は [判断記録](docs/decisions.json) とテストを確認して再利用する。
2. 同じ結論に至る選択肢は AI が処理する。利用者に見える違いがあり既存の要件から決められない場合は [判断の手順](docs/understanding.md) に従う。人向けの通常依頼を1件までに絞り、保留対象だけを止める。重大事故は同時でも即時報告する。判断に必要な例外や未確認事項は省かない。
3. 検査範囲は [変更判定](docs/routing.md) に従う。製品の変更後に `python3 eng/route.py --audit` を実行。共通変更は `python3 -B -m unittest discover -s eng` と関連する統合試験を行い、証拠と残作業を同じ Issue にまとめる。
4. 方針改訂は変更の影響を4製品ごとに確認し、同一 PR で採用版、製品ガイド、テンプレート、[適用記録](eng/provenance.json) と必要な検査を更新する。共通方針の週次差分と移管履歴の検査で見つかった未解決事項は #3 に集約。共通側の対象は [反映先の設定](https://github.com/Immutive/.github/blob/main/policy/target.txt) で確認する。旧2製品への新規同期は行わない。
5. 配布・権限変更・削除・本番切替は承認の範囲を個別に照合する。未回答で実行しない。技術的に検証できる作業は継続する。

## 日英のドキュメント

- 読者向けの README は英語を `README.md`、日本語を `README.ja.md` に分け、冒頭で相互にリンクする。1ファイルに訳文を交互に並べない。利用者向けの契約、制約、診断の意味は両言語で確認する。内部メモは必要な言語で書く。
- 製品の概要、使い方と実行結果、品質評価と制約の順で読めるようにする。日英で見出しの順とコード例を揃え、ページ構造・サンプル・数値の元データは共有する。トップは製品選択を中心にし、根拠や旧版の評価は各製品の対象版から案内する。

- 第8版の「使用例は上から順に読めるようにする」を適用する。最初の一文で観察点を示し、必要な型や制約を初出前に示す。実行結果や期待診断を操作の直後に置く。例を更新したら日英の表示、配布コード、実行結果を照合する。

## GitHub Releases

- [製品別の公開手順](docs/release-route.md)に従い、製品の版と日英の `releases/<タグ名>.md` を同じ PR で確認する。現在の main 先端への製品タグの push がその製品・版の GitHub Release 公開承認になる。検査、下書きへの添付と照合、公開、再取得を CI が行う。
- 開発や検査のために公開タグを作らない。[Immutability の初回タグ](docs/immutability-release.md)は公開の明示承認を待つ。NuGet.org と非公開 RC は別承認。製品配下の旧公開ワークフローを起動しない。

## Web サイトの変更

- [ブランドと部品の一覧](design/README.md)を先に確認し、共通の色・書体・余白・操作を `design/` から生成する。製品別の CSS 複製を作らない。生成物、保管済みの版、配布済みの検証記録は編集しない。
- `python3 -B -m unittest discover -s portal` と[日英の Chromium 検査](portal/README.ja.md)を実行する。390、768、1280、1920 px で変更前後を並べ、見出し、コード、表、フォーカス、製品の見分けやすさを確認する。製品サイトを変えたら製品側の検査も行う。
- [配信と復旧](docs/pages-route.ja.md)を保つ。4製品とも公開済み Release はタグのコミット、開発版は main から生成する。main 更新、Release 公開成功後の処理、main の手動実行は検査通過後に Pages を更新する。公開前の確認には PR かローカル生成を使う。品質候補は配信しない。新製品の追加、公開先の変更、パッケージ配布には個別の承認を確認する。
