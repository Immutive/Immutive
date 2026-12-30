# 同一メソッドに対する検証範囲

通常メソッド全件のうち、注目した条件ごとの集計。instance はインスタンスメソッド、generic-owner はジェネリック型内のメソッド、generic-method はそれ自身が型引数を取るメソッド。条件は重なる。旧版の理由は、beta.8 の先頭の診断で対象を固定した。

| 条件 | 総数 | 版 | 診断なし | 例外の可能性 | 副作用検出 | 未確認 |
| --- | ---: | --- | ---: | ---: | ---: | ---: |
| 全件 | 1969 | beta.8 | 13 | 16 | 0 | 1940 |
| 全件 | 1969 | beta.9 | 13 | 17 | 0 | 1939 |
| instance | 1441 | beta.8 | 8 | 2 | 0 | 1431 |
| instance | 1441 | beta.9 | 8 | 3 | 0 | 1430 |
| generic-owner | 1013 | beta.8 | 3 | 2 | 0 | 1008 |
| generic-owner | 1013 | beta.9 | 3 | 2 | 0 | 1008 |
| generic-method | 481 | beta.8 | 1 | 0 | 0 | 480 |
| generic-method | 481 | beta.9 | 1 | 0 | 0 | 480 |
| 旧版の理由 / parameter | 900 | beta.8 | 0 | 0 | 0 | 900 |
| 旧版の理由 / parameter | 900 | beta.9 | 0 | 0 | 0 | 900 |
| 旧版の理由 / generic method constraints or shape | 256 | beta.8 | 0 | 0 | 0 | 256 |
| 旧版の理由 / generic method constraints or shape | 256 | beta.9 | 0 | 0 | 0 | 256 |
| 旧版の理由 / receiver is not a verified read-only input | 273 | beta.8 | 0 | 0 | 0 | 273 |
| 旧版の理由 / receiver is not a verified read-only input | 273 | beta.9 | 0 | 1 | 0 | 272 |
| 旧版の理由 / 型初期化 | 470 | beta.8 | 0 | 0 | 0 | 470 |
| 旧版の理由 / 型初期化 | 470 | beta.9 | 0 | 0 | 0 | 470 |

## 診断の変化

- PURE003 → PURE002 は 1 件
- 未確認のまま理由の分類が変わったものは 20 件

## beta.9 で残った主な理由

- parameter が 905 件
- type initialization may have effects が 454 件
- receiver is not a verified read-only input が 276 件
- generic method constraints or shape が 261 件
- virtual or abstract member が 13 件
- by-reference parameter が 11 件
- result is not a verified value が 10 件
- unsupported Invocation が 3 件
- unsupported Throw が 2 件
- unsupported VariableDeclarator が 1 件
- by-reference result が 1 件
- external implementation unavailable in this compilation が 1 件

判定には各メソッドの主診断を使う。未確認から例外の可能性に変わったケースを、診断なしには含めない。副作用を検出したものは純粋と判定した数に含めない。

## 未確認が集中したファイル

対象ファイルの最初の理由を集計した。ファイル内の全件が一つの実装変更で解決するとは限らない。

### parameter

- 59 件　`products/ValueCollections/src/Immutive.ValueCollections/ValueCollectionExtensions.cs`
- 58 件　`products/StructuralView/src/StructuralView/Engine/CatalogPlan.cs`
- 42 件　`products/ValueCollections/src/Immutive.ValueCollections/Builders.cs`
- 37 件　`products/StructuralView/src/StructuralView/Engine/Runtime/StructureNode.cs`
- 32 件　`products/StructuralView/src/StructuralView/Definitions.Selection.cs`

### receiver is not a verified read-only input

- 35 件　`products/ValueCollections/src/Immutive.ValueCollections/Builders.cs`
- 18 件　`products/StructuralView/src/StructuralView/Engine/TypedElements.cs`
- 13 件　`products/StructuralView/src/StructuralView/Engine/Runtime/PresentationConfiguration.cs`
- 13 件　`products/StructuralView/src/StructuralView/Engine/Runtime/ProjectionConfiguration.cs`
- 11 件　`products/StructuralView/src/StructuralView/Engine/Runtime/StructureNode.cs`

### generic method constraints or shape

- 23 件　`products/StructuralView/src/StructuralView/Definitions.Selection.cs`
- 20 件　`products/StructuralView/src/StructuralView/Engine/FieldSchema.cs`
- 10 件　`products/StructuralView/src/StructuralView/Definitions.Rules.cs`
- 10 件　`products/StructuralView/src/StructuralView/Definitions.Sequences.cs`
- 10 件　`products/StructuralView/src/StructuralView/Definitions.cs`

### type initialization may have effects

- 39 件　`products/ValueCollections/src/Immutive.ValueCollections/SpecializedCollections.cs`
- 23 件　`products/ValueCollections/src/Immutive.ValueCollections/ValueSortedSet.cs`
- 22 件　`products/ValueCollections/src/Immutive.ValueCollections/ValueHashSet.cs`
- 22 件　`products/ValueCollections/src/Immutive.ValueCollections/ValueOrderedDictionary.cs`
- 22 件　`products/ValueCollections/src/Immutive.ValueCollections/ValueSet.cs`
