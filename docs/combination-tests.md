# 選択・比較・表示を組み合わせて検証する

[小規模な入力の全列挙](../tests/SelectionContracts/CombinationCases.cs)では、同じ入力から期待値を直接計算し、生成・手書き・Reflection の結果をそれぞれ照合します。たとえば金額が 1 から 0 に変わった商品を「金額が 1」で検索すると、変更後だけを読むときは対象外です。比較では変更前が一致するため、同じ商品の金額の変更として残ります。

## どこまで全列挙するか

商品 ID は 1 と 2 で重複はありません。各商品の金額は null、0、1 のいずれかです。一覧自体が null の場合と空の場合が各 1 通り、商品が一つなら 6 通り、二つなら並び順を含めて 18 通りあります。合計 26 通りを変更前と変更後の両方に使い、同じ入力同士も含めて 676 組を作ります。

| 選択 | 参照結果の求め方 |
|---|---|
| 全商品 | 入力順に全件を残す |
| ID が 1 | 見つからなければ欠損として 1 件返す |
| ID が 2、次に 1 | 要求順に値を返し、ツリーと画面では入力順に並べる |
| 金額が 1 | 左右どちらかの金額が 1 の商品を残す |
| 表示が「00」 | 2 桁の整数書式で「00」になる金額 0 の商品を、左右のどちらかで一致すれば残す |

一覧自体が null の場合はどの指定でも親に到達した時点で `NullAncestor` になります。存在しない ID は `Missing`、存在する商品の金額が null なら `Present` です。欠損が同じ親の位置を指す場合も `SelectionIndex` で要求を区別します。

一つの定義方法につき 676 組 × 5 種類で **3,380 組** です。各組で `Compare` と `CompareTrees` を調べます。期待する追加・削除・金額の変更は入力から ID で引き当て、並べ替えは左右に残った商品の相対順で判定します。追加・削除の添字は抽出前の位置です。比較相手を変えながら同じツリーを使い、単独で読んだ結果が比較の前後で変わらないことも確認します。

- 保存可能な指定では、生成した型付き指定と定義から作った動的指定の保存内容を照合し、各定義で復元します。関数による二つの条件は保存せず組み立てます。
- 比較結果の画面は左を 2 桁、右を 3 桁で表示します。元の値・位置、左右の対応、表示順、変更と表示行からの定義の逆引きを調べます。
- [計算モデルの共有](../tests/SelectionContracts/CombinationLifetime.cs)では、変換に失敗する入力を 24 回の並行処理で読み、値の取得・表示・比較を通じて同じ例外を受け取ることを確認します。同じ入力をもう一度 `Read` すると変換をやり直します。正常な別入力の結果を使った再比較では、一つの入力に対する変換を二つの項目で共有します。

## 関連する検査

| 対象 | 実行する検査 |
|---|---|
| 共有する定義、再帰、計算項目、再入、キーの重複と例外 | [追加先](../tests/ExtensionScopes/Program.cs)、[並行取得](../tests/ExtensionScopes/ScopeRegressions.cs)、[入力変換の区別](../tests/TypedPricing/TypedViews.cs) |
| 辞書・集合の照合規則、辞書キーの単独選択、多次元配列、位置照合 | [実際のキーと比較器](../tests/StructuralView.ViewKeys/CollectionKeys.cs)、[キーと座標](../tests/StructuralView.ViewKeys/MapAndCoordinate.cs)、[位置からの再検索](../tests/ChangeReuse/TreeNavigation.cs) |
| 複数の欠損、定義が変わった後の復元、表示名が同じ項目の逆引き | [選び直す項目の特定](../tests/SelectionContracts/SelectionScreen.cs)、[追加した列の識別](../tests/SelectionContracts/StoredColumns.cs) |
| 同じ表示になる異なる値、左右別の投影、非表示、出力の再利用 | [価格の状態](../tests/TypedPricing/PriceRecovery.cs)、[変更と表示の対応](../tests/DisplayContracts/DisplayChanges.cs)、[比較表の出力](../tests/RenderContracts/ComparisonLayout.cs) |
| 条件判定の失敗、異なる相手との再比較、比較関数の失敗 | [ツリーの再利用](../tests/ChangeReuse/ReuseBoundaries.cs)、[エンジンの回帰検査](../tests/StructuralView.EngineRegression/Program.cs) |
| デバッガ用のプレビュー | [表示属性の検査](../tests/StructuralView.EngineRegression/DebuggerPreview.cs)では内部型の表示属性が参照するプロパティを読み、遅延評価、利用者の書式・翻訳・文字列化・比較を実行せず、長い文字列や経路を短縮することを確認します。IDE の操作は含みません。 |

## 再現手順

[検証環境](verification.md)を用意し、リポジトリのルートで実行します。Windows と Linux の通常の .NET では、各バージョンで 3 経路の合計 **10,140 組** を確認します。デバッガ用の検査も両方で実行します。

```sh
dotnet run --project tests/SelectionContracts -c Release -f net10.0
dotnet run --project tests/SelectionContracts -c Release -f net11.0
dotnet run --project tests/StructuralView.EngineRegression -c Release -f net10.0
dotnet run --project tests/StructuralView.EngineRegression -c Release -f net11.0
```

全列挙の比較で失敗すると、定義方法、選択の種類、変更前と変更後の入力番号を表示します。番号は `CombinationCases.Inputs()` の 0 始まりの列挙順です。乱数は使いません。

Linux x64 の Native AOT では [AotSmoke](../tests/StructuralView.AotSmoke/Program.cs) から同じ検査を実行します。生成と手書きで計 **6,760 組** を調べます。Reflection で定義を作る処理と、デバッガの表示属性を取得する処理は通常の .NET で確認します。

```sh
python3 eng/verify.py --aot
```

[CI の実行環境](../.github/workflows/verify.yml)では Windows・Linux の通常検査に `python eng/verify.py` を使います。関連するプロジェクトは実行形式なので、`dotnet test` だけでは起動しません。
