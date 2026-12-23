# 旧2リポジトリの廃止に向けた検証

[作業状況 #7](https://github.com/Immutive/Immutive/issues/7) ・ [製品計画](roadmap.md) ・ [引継ぎ一覧](backlog.md) ・ [移行記録](transition.md)

対象は Immutive/StructuralView と Immutive/ValueCollections。4製品の開発と配布の準備は Immutive/Immutive で続ける。組織の方針と共通実装を管理する Immutive/.github は対象外。以下の検査は旧リポジトリの停止・削除や新しい版の発行を実行しない。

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

## 停止・削除の前に

1. 旧側が読めるうちに `eng/upstream.py`、`eng/handover.py`、`eng/cutover.py`、`portal/live.py` をそれぞれ `python3 -B` と `--legacy` で実行する。最終の案内、旧タグの注釈・参照先、配布物、試作、旧サイト保管ブランチ、コメント、未移管の変更を照合する。差異は #7 で処理する。
2. この検査用の保管物はリポジトリ全体のバックアップを兼ねない。旧タグのオブジェクト、未統合のブランチ・試作の内容、旧サイト保管ブランチ、移管一覧外の会話や必要な配布記録の退避先と復元結果を、削除前に個別に確認する。
3. 旧側にアクセスできない条件で Linux・Windows の製品検査、配布候補の照合、サイト生成と復旧を確認する。新しいタグ、公開権限と実配布は[配布手順](release-route.md)で別に判定する。既存のパッケージや検証記録を上書きしない。
4. 旧 URL からの転送は設けない。旧サイト、過去の案内リンクと配布済み DLL の旧 Source Link は削除後に取得不能になり得る。Source Link の検査が保証するのは埋め込み記録の一致まで。旧側の停止対象、未解決事項、削除の承認範囲と復元手順を #7 へ記録する。停止と削除はそれぞれ承認範囲を確認して行う。
