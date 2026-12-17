# 公開型と利用場面

[English](public-types.md) ・ [ガイド一覧](README.ja.md)

型名でこのページを検索し、表の番号から[利用場面と実行例](use-cases.ja.md)を参照してください。例えば、`StructureDisplayComparison` を使っている場合、表示位置から変更を調べるには [30 の表示ツリー](../tests/DisplayContracts/DisplayTree.cs)、並べ替えた明細の一部だけが見えるときは [43 の表示順](../tests/DisplayContracts/DisplayOrder.cs) を確認します。

目的から探す場合は、[項目の選択](selection.ja.md)、[選択の保存と復元](restart.ja.md)、[表示と検索](display.ja.md)、[表の出力](rendering.ja.md) も参照してください。

表は `Immutive.StructuralView` の公開型を主な操作ごとに一度ずつ掲載します。`<>` と `<,>` は型引数が一つと二つの型を区別します。生成器がモデル側に追加する型・診断は[別アセンブリの利用と互換性の検査](compatibility.ja.md)で扱います。

| 操作 | 利用場面 | 公開型 |
|---|---|---|
| 定義 | 01・39 | `GenerateStructureSchemaAttribute`、`StructureFlags`、`StructureGrid<,>` |
| 定義 | 01・06 | `StructureSchemaIgnoreAttribute`、`StructureSchemaKeyAttribute`、`StructureSchemaMemberIdAttribute`、`StructureSchemaScalarAttribute`、`StructureSchemaStructureAttribute` |
| 定義 | 02・07 | `StructureRules`、`StructureTypeRules<>`、`StructureMemberRules<,>`、`StructureElementRules<,>` |
| 定義 | 13・15・39 | `StructureSchema`、`StructureSchema<>`、`StructureBuilder<>` |
| 定義 | 13・14・15 | `StructureDeclaration<>`、`StructureAddedField<>`、`StructureAddedField<,>`、`StructureScalarBuilder<>`、`StructureViewFields<,>` |
| 定義 | 12・16・41 | `StructureFieldInfo`、`StructureFieldKind`、`StructureRepeatKind` |
| 定義 | 12・26・27 | `StructureFieldContract`、`StructureDefinitionField`、`StructureDefinitionSnapshot`、`StructureDefinitionChangeKind`、`StructureDefinitionDifference` |
| 選択 | 16・17・18・19 | `StructureField<,>`、`StructureGroup<,>`、`StructureRepeat<,>`、`StructureSelection<>`、`StructureElementSelection<,>`、`StructureElementSelector` |
| 選択 | 23・24 | `StructureSelectionElement`、`StructureSelectionField`、`StructureSelectionKey`、`StructureSelectionKind`、`StructureSelectionParts` |
| 選択 | 25 | `StructureSelectionError`、`StructureSelectionRestoreException` |
| 評価 | 08・20 | `StructureValue`、`StructureValueStatus` |
| 評価 | 21・22 | `StructureReportValue<>`、`StructureReportValue<>.Error`、`StructureReportValue<>.Text`、`StructureReportValue<>.Unavailable`、`StructureReportValue<>.Value` |
| 評価 | 08・09・40・41 | `StructureTree`、`StructureNode`、`StructureNodeKind`、`StructureGroupKind` |
| 評価 | 09・10・11 | `StructurePath`、`StructurePathSegment`、`StructurePathSegmentKind` |
| 比較 | 03・05・09・42 | `StructureComparison`、`StructureChange`、`StructureChangeKind`、`StructureCollectionPolicyChange` |
| 比較 | 04・38・42 | `IStructureChangeVisitor`、`IStructureValueVisitor`、`StructureVisitPath` |
| 表示 | 11・28 | `StructureDisplayAttribute`、`StructureDisplayNameAttribute`、`StructureDisplayOrderAttribute`、`StructureDisplayKey`、`StructureCollectionDisplay` |
| 表示 | 28・33 | `StructureDisplayResourceAttribute`、`StructureDisplayResourceKeyAttribute`、`StructureResourceKey` |
| 表示 | 29・32・34 | `StructureStyle`、`StructureItemStyle`、`StructureSide` |
| 表示 | 29・30・31・43 | `StructureDisplayTree`、`StructureDisplayNode`、`StructureDisplayRole`、`StructureDisplayComparison`、`StructureDisplayChange`、`StructureChangeVisibility` |
| 出力 | 35・36・44 | `StructureLayout`、`StructureLayout.Flat`、`StructureLayout.Grouped`、`StructureLayout.Tree`、`StructureTableShape` |
| 出力 | 36・37・44・45 | `StructureComparisonOrder`、`StructureLabels` |

[通常の検証](verification.ja.md)では今回のパッケージを参照するアプリから `GetExportedTypes()` を呼び、型の追加、削除、重複と、対応する利用場面の抜けを検出します。一つの行で扱う型は、記載した利用場面のいずれかに関係します。表と実行記録だけでは個別のメソッドやすべての入力条件に対する検査の妥当性までは判定できません。
