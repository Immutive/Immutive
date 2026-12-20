# Immutive.Invariants の独立性と編集の検証（#252）

このディレクトリは試作専用。製品ソリューション・配布対象に含めない。
リポジトリの SDK と Python 3 で次を実行する。

```sh
python spikes/Invariants/verify.py
# このディレクトリだけを別の場所にコピーした場合は、その中で実行
# python verify.py --standalone
```

一時ディレクトリで Runtime と Generator を単一のローカル NuGet にし、Domain がそれだけを参照して構築する。StructuralView の DLL が出力されると失敗する。スキーマ統合は同じ DeliveryWindow の定義に属性を追加し、一時コピーの StructuralView で検証する。手元の src は変更しない。パッケージ復元には NuGet への接続が必要。

## 公開契約の候補

- sealed partial class に GenerateInvariantFactory を指定する。生成されるコンストラクタは private、すべての状態は get-only。Create は違反時に InvariantException、TryCreate は false と null、Validate は先頭の違反のコードと対象メンバーを返す。引数名はプロパティ名、順序は単一宣言内の順序。正式版では順序固定と複数違反を検討する。
- 不変条件は属性で指定した静的な純粋関数と整数 Range に限定する。外部状態・警告は構築の条件にしない。型内の手書き new は Analyzer、外からの new と状態変更は言語機能で拒否する。診断抑制、別生成器、Reflection や unsafe による迂回を防ぐセキュリティ境界ではない。
- INV001 は対象形状、INV002 は規則、INV003 は型内で private コンストラクタを直接使う経路を診断する。型は単一宣言の Int32 自動プロパティに限定。record、struct、任意の属性、コレクション、任意の識別子衝突や複数ファイルは未対応。

## 検証する境界

1. DeliveryWindow で 64 通り、MeasurementRange で 36 通りの境界値を確認する。失敗時は元モデルや失敗候補を渡さない。
2. StructuralView.Validation が Invariant のコードと引数を既存の規則評価に変換する。Editing の生成器はマーカーから Create を名前付き引数で呼ぶ。別の生成器が出力したコンストラクタの発見に依存しない。TryBuild は InvariantException だけを追加で処理する。
3. (10,20) から (30,20) の変更を両項目に表示し、保存を拒否する。(30,40) への修正後は一度だけ保存し、元モデルを保持する。単項目規則と既存 ValidationContracts も検査する。
4. init、set、別コンストラクタ、配列、未対応の検証属性、存在しないメンバー、型内の2種の new、外部の new と with 更新をそれぞれコンパイルし、期待する診断の有無を確認する。

統合は verify.py の integrate に隔離した実験。適用先が変わると停止する。既定規則とファクトリでの再評価、翻訳、AOT、複数の入力型、名前変更やフィールドの選択、非同期、全 UI、実際の配布と性能は別途検証する。製品化時は独立側で公開するメタデータと UI 側の責務を固定し、一時コピーの置換処理は廃止する。
