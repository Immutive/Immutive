# 旧2リポジトリの凍結と移行記録の照合

[作業状況 #7](https://github.com/Immutive/Immutive/issues/7) ・ [製品計画](roadmap.md) ・ [引継ぎ一覧](backlog.md) ・ [移行記録](transition.md)

[StructuralView](https://github.com/Immutive/StructuralView) と [ValueCollections](https://github.com/Immutive/ValueCollections) は、GitHub のアーカイブ機能で公開のまま読み取り専用にする。過去の削除方針は撤回し、履歴、タグ、リリース、Issue と PR を残す。開発・新しい課題・変更提案は [Immutive/Immutive](https://github.com/Immutive/Immutive) に統合した。組織の方針を管理する Immutive/.github は対象外。実施状況は [#7](https://github.com/Immutive/Immutive/issues/7) に記録する。

## モノレポだけで照合できるもの

| 記録 | 保管場所と照合方法 |
|---|---|
| 旧 main の履歴 | [移行記録](../eng/provenance.json) の3親マージから StructuralView 376コミット、ValueCollections 167コミットと全9タグの指すコミットをたどる。注釈付きタグのオブジェクト ID も記録。旧タグ名はモノレポに作り直さない |
| GitHub Release の原本 | [旧19資産](../evidence/legacy-assets.zip) の全パスと各ファイルの SHA-256 を移行時の [照合表](../eng/cutover.json) と比較する。StructuralView 4版のパッケージと ValueCollections 5版のパッケージ、マニフェスト、SHA256SUMS を収録。互換性試験の入力に限る |
| 移管済みの会話 | [旧2製品の原文](../evidence/legacy-transfers.json) には12件の Issue、3件の試作 PR、50コメントの本文と照合対象の属性を保管。[移管台帳](../eng/handover.json) の原文ハッシュ、未チェック32項目、コメント ID とハッシュ、未統合の試作先端を検査する。旧 URL は履歴上の識別子として扱う |
| 統合サイト | [検査手順](../portal/README.md) に従い、検査するコミットから `eng/website_ci.py --preview-archive` で一時的な版別アーカイブを生成する。製品ごとのハッシュ、日英の案内、品質候補、検索、WASM、他製品を巻き戻さない復元を検査する |

完全な履歴を取得したリポジトリのルートで実行する。最後のコマンドは新しいディレクトリに互換性基準を取り出す。

```sh
python3 -B eng/provenance.py
python3 -B eng/upstream.py
python3 -B -m unittest eng.test_retained eng.test_handover eng.test_cutover
python3 -B eng/vc_baseline.py 1.0.0 "$(mktemp -d)/release"
```

## 引き続き外部で照合するもの

- `python3 -B eng/handover.py` はモノレポの移管先13件と組織の .github #7 を読み、対応する旧記録・コメントへの参照と試作先端を照合する。進捗は移管先に記録する。
- `python3 -B eng/cutover.py` は旧19資産の照合に加え、モノレポの保護ルールとタグ名を確認する。`python3 -B portal/live.py` は [新サイト](https://immutive.github.io/Immutive/StructuralView/) の日英8経路を確認する。
- `python3 -B eng/vc_baseline.py 1.0.2 "$(mktemp -d)/release"` は非表示の旧版を NuGet.org の版別 URL から取得する。現所有者が Immutive のみであること、署名付きファイルの SHA-256、署名以外の全エントリと旧原本の一致、署名、埋め込み PDB、Source Link 記録、隔離した利用側の復元と診断を検査する。検索一覧に依存しない。所有者欄の形式が変わった場合は照合を停止する。

## 凍結の手順

1. 旧側の main、移管先、試作、タグ、配布物と旧サイトを確認する。以下の4コマンドは読み取り専用。差異があれば #7 で内容を確認する。

   ```sh
   python3 -B eng/upstream.py --legacy
   python3 -B eng/handover.py --legacy
   python3 -B eng/cutover.py --legacy
   python3 -B portal/live.py --legacy
   ```

2. [StructuralView #290](https://github.com/Immutive/StructuralView/pull/290) と [ValueCollections #108](https://github.com/Immutive/ValueCollections/pull/108) で追加した日英 README の統合案内を確認する。移行済みのコミットを保持し、概要欄の移管先やリンクはアーカイブ前に設定する。未処理の Issue・PR、進行中の配布と未移管の変更がないことを確認する。
3. 管理者が各リポジトリの Settings → General → Danger Zone で **Archive this repository** を選ぶ。旧リポジトリとその内容は削除しない。旧 Pages の停止や転送の設定、パッケージ配布はこの操作に含めない。
4. 各リポジトリの読み取り専用表示、統合案内、旧リリースへのアクセスを確認する。次の結果が両方とも `true` であることを確認し、実施日と先端コミットを #7 に記録する。

   ```sh
   gh api repos/Immutive/StructuralView --jq .archived
   gh api repos/Immutive/ValueCollections --jq .archived
   ```
