# 共通開発方針

[開発方針](development.md)・[開発手順](../.agents/skills/immutive-development/SKILL.md)・[品質検査](../assurance/README.ja.md)・[製品別の公開手順](../docs/release-route.md) は対象コミットのものを使う。製品の仕様と固有の検査は各製品に置く。

共通方針・手順・品質実装の改訂では、AI が[PR テンプレート](../.github/pull_request_template.md)の5項目と各製品への影響・理由を記す。CI で記入漏れ、正本の参照、品質コードの整合性と回帰を検査し、レビューで内容の妥当性を確かめる。最終 head と統合後の結果は[引継ぎ手順](../docs/pr-patterns.md#更新と引継ぎ)に従う。

旧版は[方針第8版](https://github.com/Immutive/.github/blob/8a6dad871b409c01add1b67a99db435c5291da6f/policy/development.md)、[手順](https://github.com/Immutive/.github/blob/e6b5eef7a5764f783cb2fbc76afe87ca61092541/.agents/skills/immutive-development/SKILL.md)、[検証記録と復帰手順](../docs/organization-consolidation.md)からたどれる。
