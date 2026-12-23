# Immutability の試作から引き継いだ範囲

**推奨**　新規開発は [Immutability の製品コード](../products/Immutability/src/Immutive.Immutability)に集約する。StructuralView への旧 PR の再適用は不要。比較実験の再現用に [旧実装](../products/Immutability/eng/poc-imm)を固定し、製品のバグ修正は製品側で行う。

## 照合結果

2026-12-22 JST に [StructuralView #272](https://github.com/Immutive/StructuralView/issues/272) と [Draft PR #274](https://github.com/Immutive/StructuralView/pull/274) を読み取り、[PR 先端](https://github.com/Immutive/StructuralView/commit/2c35617813f6a3bf68963600d67053f5b830326ad861384c001fc4e418889358)の追加差分 7 ファイルを[移行コミット](https://github.com/Immutive/Immutive/commit/189c04d2cd2c1894f7b1d41a808adc15fc3f82aa088549b9cbd8682380c77d03)と比較した。Issue は未完了、PR は未マージ。PR 先端自体は移行コミットの祖先に含まれない。

| 旧 PR の内容 | 移行先との一致 | 扱い |
|---|---|---|
| eng/poc-imm の 6 ファイル | 6 件とも追加差分から復元したテキストと一致。合計 163 行 | [比較実験](../eng/experiment.py)の入力として保存 |
| .github/workflows/poc-imm.yml | 22 行の旧ワークフローは移植していない | [製品 CI](../eng/product_ci.py)で製品版を検査。旧試作の性能値は別に扱う |
| 試作から読み込む実モデルの 5 ファイル | 移行時の StructuralView と 5 件ともバイト一致。上の 7 件には含まれない | Immutability 配下に固定。以後の製品間にソース参照を設けない |

[旧検証記録](https://github.com/Immutive/StructuralView/actions/runs/50808738925)の合成 15 型と実モデル由来 16 型は[現在の契約テスト](../products/Immutability/tests/Contracts/Program.cs)でも同じ期待値を保持している。IMM001 は可変、IMM002 は未確認。各ランタイムで期待する警告は前者 7 件、後者 6 件。モデルの一部はメモリ上で属性と宣言を加工するため、製品全体での誤検出率を示す値ではない。

## 仕様差と未確認事項

- 試作のグローバル属性から、[生成器](../products/Immutability/src/Immutive.Immutability/MarkerGenerator.cs)が利用側に定義する `Immutive.Immutability.ImmutableAttribute` に変わった。旧属性のままでは検査対象にならない。試作を使ったコードの移行時は自作属性を外し、新しい属性を明示したうえで可変型が IMM001 になることを確認する。
- 製品版では既知スカラー、Queue、Stack、ImmutableList、ref フィールドの扱いと、共有部分を持つ型の探索処理が追加された。[製品の適用範囲](../products/Immutability/README.ja.md)と[パッケージ利用側の検査](../products/Immutability/eng/verify_package.py)を参照する。
- [旧計測](https://github.com/Immutive/StructuralView/actions/runs/50806169720)は構築済み Compilation を使った。製品版の IDE 上の診断位置、通常ビルド時の追加時間とメモリ、外部型の信頼規則は残課題。モノレポと単独構成での pack 時間の差から Analyzer 自体の負荷は判断できない。

## 次の判断

[旧 Issue](https://github.com/Immutive/StructuralView/issues/272)には「正式実装・配布は未決。」とあり、IMM-02 と IMM-03 は完了、IMM-DECISION は未完了。開発候補の継続と製品として保証する範囲、外部配布の可否は別に扱う。正式採否を決める段階で、保証範囲と対象外、検証記録、旧属性の扱いを 1 件の判断記録にまとめる。今回の照合では旧 Issue と PR を変更していない。
