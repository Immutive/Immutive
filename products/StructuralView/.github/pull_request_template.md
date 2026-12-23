<!-- Use one reference per line, with the actual issue and its acceptance IDs. See eng/github-operations.md.
1 行に 1 件。例は Refs #240 GOV1 GOV2。継続する場合は Refs。全条件を満たし自動終了してよい場合だけ Closes。
https://github.com/Immutive/StructuralView/blob/main/eng/github-operations.ja.md -->

Refs <!-- #number ID ... -->

Evidence <!-- test and result or link / 検査名と結果またはリンク -->

Remaining <!-- follow-up or none / 残件と追跡先。なければ「なし」 -->

<!-- If closed without merging, add Decision and the reason on one line.
未統合で閉じる場合は Decision とその理由・後続を 1 行で追記。 -->

## 変更する利用場面

関連する Issue、[利用場面](https://github.com/Immutive/StructuralView/blob/main/docs/use-cases.ja.md)の番号と、利用者の操作で何が変わるかを記載してください。

## 確認結果

<!-- 方針改訂時は [反映手順](https://github.com/Immutive/.github/blob/main/docs/operations.md) に従う -->

[Immutive 共通開発方針 第8版](https://github.com/Immutive/.github/blob/8a6dad871b409c01add1b67a99db435c5291da6f/policy/development.md) ・ [StructuralView と Invariants の版別方針](https://github.com/Immutive/StructuralView/blob/main/AGENTS.md)

- [ ] 概念設計、宣言型・共有定義・配置の違い、対応する定義方法を確認した
- [ ] 変更に関係する利用場面と実行できる例を照合し、見落としたケースを回帰テストに加えた
- [ ] v0 では旧 API・DLL・パッケージの維持を採点せず、互換目的だけの実装・検査を除外し、業務要件と保存の意味を確認した（v1 安定版以降は版別方針に従う）
- [ ] 公開 API・生成結果・比較・保存への影響を確認し、公開済みの版に影響する場合は変更点を説明した

該当する場合は、次の情報をここか関連 Issue に残してください。

- 誤りを直した場合は、元の入力と操作、期待と実際、修正前の失敗と修正後の成功を再現するコマンド。自動で判定できない部分は理由と次の確認方法
- 反復する手作業があった場合は、再利用・追加した[開発コマンド](https://github.com/Immutive/StructuralView/blob/main/eng/README.ja.md)と検査範囲

実行した検証と結果、性能を比較した条件、未確認の範囲や保留事項を記載してください。

<!-- 振る舞いを変える場合は、既存の受入条件に根拠（決定の出典／上位の条件からの導出）と
解釈で結果が分かれる例を記載。仮定・未決事項を明示し、判断待ちの Issue には Refs を使う。
仕様の訂正では旧版と後継の判断、影響する検査・日英の説明の確認結果を示す。 -->
<!-- 契約に影響する場合は、受入条件ごとに「期待する動作 → テスト名 → 結果・未確認範囲」を記載。既存の Issue や CI へのリンクで代用可。
保存など影響の大きい変更では、違反例を検出できたかも記載する。再試行時は対象コミットを明記する。 -->
