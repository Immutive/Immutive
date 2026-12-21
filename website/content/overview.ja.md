# どのパッケージを使うか

StructuralView は、不変の .NET モデルの**構造と項目の識別方法を一度定義し、複数の処理で共有する**ライブラリです。例えば、一覧で行を並べ替えても、同じ ID の値を取り出し、比較し、別の言語の表に出せます。

## やりたいことから選ぶ {#choose}

- **読む・比べる・出力する** → [Core](../core/)。スキーマの生成、計算項目、型付きの選択、差分、ツリー、表、多言語の出力が使えます。
<!-- invariants -->
- **不正なインスタンスの生成を防ぐ** → [Invariants](../invariants/)。スキーマを定義せずに、検証付きのファクトリを生成して[違反の文言を翻訳](../invariants/#messages)できます。
<!-- /invariants -->
<!-- validation -->
- **取り込んだデータを検査する** → [Validation](../validation/)。単項目や項目間の規則を実行し、問題のある項目を特定できます。編集セッションは不要です。
<!-- /validation -->
<!-- editing -->
- **原本を保って訂正する** → [Editing](../editing/)。未変換の入力も下書きに保持し、検証、やり直し、保存時の確認ができます。自作の UI やコマンドラインから使えます。
<!-- /editing -->
<!-- ui -->
- **編集画面を組み立てる** → [UI の選び方と実際の画面](../ui/)。対象のフレームワークに合うものを 1 つ選びます。
<!-- /ui -->

## パッケージの依存関係 {#dependencies}

矢印は「参照する側 → 直接必要なパッケージ」です。名前を選ぶと、そのパッケージのコードと結果を確認できます。

{{diagram}}

NuGet では、使うパッケージを直接参照すると、その依存先も順に復元されます。これが**推移的依存**です。図は この版に含まれるパッケージの関係を示します。外部への直接依存も下の一覧で確認できます。

{{packages}}

<!-- editing -->
例えば Editing は Core と Validation の**両方に直接**依存します。Validation は Invariants にも依存します。Editing を参照すれば、これらの依存先がそろいます。
<!-- /editing -->
<!-- blazor -->
Blazor から見れば Editing が直接の依存先で、Validation、Core、Invariants は推移的に届きます。WPF や WinForms は不要です。
<!-- /blazor -->

## プロジェクトを分けている場合 {#projects}

**モデルを宣言する側で生成し、画面から利用します。** 同じ製品バージョンで両方を再ビルドしてください。

| プロジェクト | 必要な参照 |
|---|---|
| モデル DLL | 構造だけなら Core。NuGet に付属する生成器が `StructureSchema` と `StructureFields` を生成 |
<!-- invariants -->
| 生成時の検証 | `[GenerateInvariantFactory]` を宣言するモデル側に Invariants。Core は任意 |
<!-- /invariants -->
<!-- validation -->
| 項目間の規則 | `[StructureRule]` を付けるモデル側と、検査を実行する側に Validation |
<!-- /validation -->
<!-- editing -->
| 下書きを扱う層 | `[GenerateStructureEdits]` を宣言するモデルと、`BeginEdit` を呼ぶ側に Editing |
<!-- /editing -->
<!-- ui -->
| 画面 | 使う UI のパッケージだけ。モデル側には不要 |
<!-- /ui -->

<!-- blazor -->
例えば規則と編集を含むモデル DLL には Editing、Web 画面には Blazor を追加します。DLL に Web の依存は入りません。
<!-- /blazor -->

1 プロジェクトなら必要な機能を含む最小の参照で始めます。生成器を使えない場合は[手動定義や Reflection](../concepts/#sources)も選べます。

<!-- next -->
**開発版を試すとき**　図はこのコミットの構成です。配布済みの Core で試せる範囲と、開発版のプロジェクト参照・生成器の設定は[導入と実行](../guide/#packages)で確認してください。
<!-- /next -->
<!-- stable -->
[導入と実行](../guide/#packages)のコマンドでこの版のパッケージを追加できます。
<!-- /stable -->

[自前の実装との比較](../adoption/#manual) · [性能とメモリ](../performance/) · [目的別の実行例](../examples/)
