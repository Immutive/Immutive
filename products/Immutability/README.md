# Immutive.Immutability

[Immutable] を付けた C# の型について、生成後も変更できる状態と、不変性を確認できない状態をビルド時に区別します。**初回配布に向けたローカル検証用です。** GitHub Packages と NuGet.org にはまだ登録していません。

The analyzer distinguishes mutable state from state it cannot verify in C# types marked with `[Immutable]`. This is a local evaluation build. It is not available on GitHub Packages or NuGet.org.

## 明細を外から書き換えられるか / Can a caller modify the items?

ローカルフィードに候補を用意し、検査したいプロジェクトの `ItemGroup` に追加します。Analyzer とソース生成器はビルド時に動作します。実行時 DLL は追加されません。

Add this reference to the project you want to check, using a local feed containing the candidate. The package runs an analyzer and a source generator at build time and adds no runtime DLL.

```xml
<PackageReference Include="Immutive.Immutability" Version="1.0.0-rc.1" PrivateAssets="all" />
```

配列はレコード生成後も変更できます。読み取り専用のインターフェイスからは、背後の実装が不変か判断できません。最後の例では要素も配列も不変です。

An array allows writes after construction. A read-only interface hides the implementation. The last example uses an immutable array of immutable elements.

```csharp
using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;

[Immutable] sealed record OptedIn(int[] Items);           // IMM001
[Immutable] sealed record View(IReadOnlyList<int> Items); // IMM002
[Immutable] sealed record Snapshot(ImmutableArray<int> Items); // OK
```

| 型 / Type | ビルド結果 / Build result |
|---|---|
| `OptedIn` | **IMM001** 可変状態があります。The array can be modified. |
| `View` | **IMM002** 不変性を確認できません。The implementation is unknown. |
| `Snapshot` | どちらの警告も出ません。Neither warning is expected. |

## 検査範囲 / Diagnostic scope

- **IMM001** は、書き換え可能なインスタンスフィールド、非公開キャッシュ、set 付き自動プロパティ、フィールド形式のインスタンスイベント、配列、List、Dictionary、HashSet、Queue、Stack を検出します。書き込み可能な ref フィールドも対象です。
- **IMM002** は、未確認の外部型、未確定の型引数、継承可能なクラス、object 以外を継承するクラス、読み取り専用の参照先、探索上限（深さ64、対象の型4,096件）などを示します。可変状態も確認できれば IMM001 を優先します。
- bool、int、long、decimal、double、string、enum、Guid、DateOnly、TimeOnly、DateTime、DateTimeOffset、TimeSpan を認識します。Nullable、ImmutableArray、ImmutableList は要素を検査します。属性付き構造体と sealed クラスは静的フィールドを除いて検査します。
- 属性を付けた型の識別子に警告を表示します。無警告でも、静的状態、任意の getter、所有権、危険な操作、スレッド安全性、インスタンスの非循環性は保証しません。

Both diagnostics are warnings on the annotated type name. **IMM001** takes precedence when a writable instance field, setter-backed property, field-like instance event, writable reference, array or known mutable collection is found. **IMM002** covers unknown types, open type parameters, inheritance, read-only references and traversal limits (depth 64 or 4,096 marked types). The analyzer follows marked structs and sealed classes and checks the elements of Nullable, ImmutableArray and ImmutableList. A clean build does not guarantee safe ownership, thread safety or acyclic objects. Static state, arbitrary getters and unsafe operations are outside the contract.

## 導入時の注意 / Adoption

- 生成器が `Immutive.Immutability.ImmutableAttribute` を利用側に internal で定義します。旧試作のグローバル属性は削除し、新しい属性を使ってください。上の `OptedIn` で IMM001 が出ることを確認します。
- 対象は C# 14 のコマンドラインビルドです。確認する組み合わせは Linux と Windows 上の .NET SDK 10.0.405（net10.0）と 11.0.101（net11.0）です。IDE のライブ診断、これより古いホスト、配布済み版との互換性は未確認です。

The generator defines an internal `Immutive.Immutability.ImmutableAttribute` in each consuming assembly. Remove the prototype's global attribute, import the new namespace and check that `OptedIn` produces IMM001. The evaluation targets C# 14 command-line builds on Linux and Windows with SDK 10.0.405 (net10.0) and 11.0.101 (net11.0). Live IDE diagnostics, earlier hosts and compatibility with published releases are unverified.
