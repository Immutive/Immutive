# Public types by use case

[日本語](public-types.md) · [All guides](README.en.md)

Search for a type name on this page and look up its numbers in the [use case index](use-cases.en.md). For example, if you are using `StructureDisplayComparison`, see [case 30](../tests/DisplayContracts/DisplayTree.cs) to find the change behind a display location, or [case 43](../tests/DisplayContracts/DisplayOrder.cs) when only some of the reordered lines are visible.

For task-based instructions, see [selecting fields](selection.en.md), [saving and restoring selections](restart.en.md), [display and lookup](display.en.md) and [rendering tables](rendering.en.md).

Each public type in `Immutive.StructuralView` appears once, grouped by its primary operation. `<>` indicates one type parameter and `<,>` indicates two. See the [compatibility checks](compatibility.en.md) for types that the generator adds to the model assembly and for generator diagnostics.

| Operation | Cases | Public types |
|---|---|---|
| Definition | 01, 39 | `GenerateStructureSchemaAttribute`, `StructureFlags`, `StructureGrid<,>` |
| Definition | 01, 06 | `StructureSchemaIgnoreAttribute`, `StructureSchemaKeyAttribute`, `StructureSchemaMemberIdAttribute`, `StructureSchemaScalarAttribute`, `StructureSchemaStructureAttribute` |
| Definition | 02, 07 | `StructureRules`, `StructureTypeRules<>`, `StructureMemberRules<,>`, `StructureElementRules<,>` |
| Definition | 13, 15, 39 | `StructureSchema`, `StructureSchema<>`, `StructureBuilder<>` |
| Definition | 13, 14, 15 | `StructureDeclaration<>`, `StructureAddedField<>`, `StructureAddedField<,>`, `StructureScalarBuilder<>`, `StructureViewFields<,>` |
| Definition | 12, 16, 41 | `StructureFieldInfo`, `StructureFieldKind`, `StructureRepeatKind` |
| Definition | 12, 26, 27 | `StructureFieldContract`, `StructureDefinitionField`, `StructureDefinitionSnapshot`, `StructureDefinitionChangeKind`, `StructureDefinitionDifference` |
| Selection | 16, 17, 18, 19 | `StructureField<,>`, `StructureGroup<,>`, `StructureRepeat<,>`, `StructureSelection<>`, `StructureElementSelection<,>`, `StructureElementSelector` |
| Selection | 23, 24 | `StructureSelectionElement`, `StructureSelectionField`, `StructureSelectionKey`, `StructureSelectionKind`, `StructureSelectionParts` |
| Selection | 25 | `StructureSelectionError`, `StructureSelectionRestoreException` |
| Evaluation | 08, 20 | `StructureValue`, `StructureValueStatus` |
| Evaluation | 21, 22 | `StructureReportValue<>`, `StructureReportValue<>.Error`, `StructureReportValue<>.Text`, `StructureReportValue<>.Unavailable`, `StructureReportValue<>.Value` |
| Evaluation | 08, 09, 40, 41 | `StructureTree`, `StructureNode`, `StructureNodeKind`, `StructureGroupKind` |
| Evaluation | 09, 10, 11 | `StructurePath`, `StructurePathSegment`, `StructurePathSegmentKind` |
| Comparison | 03, 05, 09, 42 | `StructureComparison`, `StructureChange`, `StructureChangeKind`, `StructureCollectionPolicyChange` |
| Comparison | 04, 38, 42 | `IStructureChangeVisitor`, `IStructureValueVisitor`, `StructureVisitPath` |
| Display | 11, 28 | `StructureDisplayAttribute`, `StructureDisplayNameAttribute`, `StructureDisplayOrderAttribute`, `StructureDisplayKey`, `StructureCollectionDisplay` |
| Display | 28, 33 | `StructureDisplayResourceAttribute`, `StructureDisplayResourceKeyAttribute`, `StructureResourceKey` |
| Display | 29, 32, 34 | `StructureStyle`, `StructureItemStyle`, `StructureSide` |
| Display | 29, 30, 31, 43 | `StructureDisplayTree`, `StructureDisplayNode`, `StructureDisplayRole`, `StructureDisplayComparison`, `StructureDisplayChange`, `StructureChangeVisibility` |
| Output | 35, 36, 44 | `StructureLayout`, `StructureLayout.Flat`, `StructureLayout.Grouped`, `StructureLayout.Tree`, `StructureTableShape` |
| Output | 36, 37, 44, 45 | `StructureComparisonOrder`, `StructureLabels` |

During [verification](verification.en.md), an application referencing the newly built package calls `GetExportedTypes()`. The check detects added, missing or duplicate types and missing use case mappings. Each type in a row relates to at least one of the listed cases. The table and execution records alone cannot establish whether tests adequately cover every method or input.
