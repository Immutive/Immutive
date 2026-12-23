# 共通開発方針

[開発方針](development.md)・[開発手順](../.agents/skills/immutive-development/SKILL.md)・[品質検査](../assurance/README.ja.md)・[製品別の公開手順](../docs/release-route.md) は対象コミットのものを使う。製品の仕様と固有の検査は各製品に置く。

共通方針・手順・品質実装を変えるときは、[PR テンプレート](../.github/pull_request_template.md)の記載例に沿って設計・実装・試験・根拠・残件と4製品の影響を同じ PR に記す。AI が既存の要求、実装、試験を調べて記入する。影響の有無と理由をレビューし、最終コミットの CI と統合後の結果を既存の Issue へ記録する。CI は記入漏れ、正本の参照、品質コードの整合性と回帰を検査する。記述内容の妥当性はレビューで判断する。

旧版は[方針第8版](https://github.com/Immutive/.github/blob/8a6dad871b409c01add1b67a99db435c5291da6f/policy/development.md)、[手順](https://github.com/Immutive/.github/blob/e6b5eef7a5764f783cb2fbc76afe87ca61092541/.agents/skills/immutive-development/SKILL.md)、[検証記録と復帰手順](../docs/organization-consolidation.md)からたどれる。
