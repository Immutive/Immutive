# StructuralView の開発を始めるとき

1. まず [概念設計](docs/design.md) を読み、変更対象が定義、選択、評価、比較、表示、出力のどこに属するか確認する。**論理スキーマはツリーであり、行・列は表を出力するときに決める。**
2. 対象の設計に対応するテストと[利用例](README.md)を確認する。作業の再開時は、対象ブランチの差分と関連する Issue・PR を照合し、採用済みの仕様と検討中の案を区別する。
3. [検証手順](docs/verification.md)から変更に関係する例とテストを実行する。

## 重要な設計を変更するとき

- 採用した原則、理由、利用例で守る振る舞いを [docs/design.md](docs/design.md) の該当節に反映し、対応するテストや実行例へのリンクを添える。実装やテストと同じ PR に含める。
- 使い方や互換性への影響は該当する利用ガイドに書く。検討案、採否の経緯、未解決事項は Issue・PR に、進捗は [Issues](https://github.com/Immutive/StructuralView/issues) と [Milestones](https://github.com/Immutive/StructuralView/milestones) に残す。
- 会話の履歴がなくても、チェックアウトした版から現在の設計とその根拠をたどれることを確認する。
