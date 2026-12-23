# Immutive.Immutability

`[Immutable]` を付けた C# の型に、生成後も変更できる状態が残っていないかをビルド時に調べます。**一般試用向けプレビュー**です。診断規則や対応環境は今後変わる可能性があります。

This preview checks C# types marked with `[Immutable]` for state that can change after construction. Diagnostic rules and supported hosts may change before the first stable version.

## 新しいプロジェクトで試す / Try it in a new project

[GitHub Releases](https://github.com/Immutive/Immutive/releases) で対象版の公開状況を確認してください。公開後、添付の `Immutive.Immutability.1.0.0-preview.1.nupkg` を空の作業フォルダー内の `local-feed/` に保存します。GitHub Packages への認証は不要です。Analyzer と属性生成器はビルド時に動き、実行時 DLL は追加されません。

Check [GitHub Releases](https://github.com/Immutive/Immutive/releases) for availability. Once published, save the attached `.nupkg` in `local-feed/` under an empty working directory. No registry token is required. The analyzer and attribute generator run at build time without adding a runtime DLL.

同じ作業フォルダーに次の2ファイルを作ります。SDK 10.0.405 では `net10.0`、SDK 11.0.101 では `net11.0` を指定します。

Create these two files next to `local-feed/`. Use `net10.0` with SDK 10.0.405 or `net11.0` with SDK 11.0.101.

**Demo.csproj**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <LangVersion>14.0</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Immutive.Immutability" Version="1.0.0-preview.1" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

**Models.cs**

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

```sh
dotnet restore Demo.csproj --source ./local-feed
dotnet build Demo.csproj --no-restore
```

| 型 / Type | ビルド結果 / Build result |
|---|---|
| `OptedIn` | **IMM001** 可変状態があります。The array can be modified. |
| `View` | **IMM002** 不変性を確認できません。The implementation is unknown. |
| `Snapshot` | どちらの警告も出ません。Neither warning is expected. |

`OptedIn` と `View` のメンバーを `ImmutableArray<int>` に変更し、もう一度ビルドすると両方の警告が消えます。要素も検査するため、`ImmutableArray<byte>` は無警告ですが、`ImmutableArray<byte[]>` には IMM001 が出ます。

Change the two member types to `ImmutableArray<int>` and rebuild to clear both warnings. Elements matter too. An `ImmutableArray<byte>` passes, while an `ImmutableArray<byte[]>` triggers IMM001.

既存のプロジェクトでは上記の `PackageReference` を追加し、既存の復元元にローカルフォルダーを追加してください。例の `--source` は、このプロジェクトの復元元を1か所に限定します。

For an existing project, add the package reference and keep your current sources when adding the local folder. The sample’s `--source` restricts that restore to one directory.

## 検査範囲 / Diagnostic scope

- **IMM001** は、書き換え可能なインスタンスフィールド、非公開キャッシュ、set 付き自動プロパティ、フィールド形式のインスタンスイベント、配列、List、Dictionary、HashSet、Queue、Stack を検出します。書き込み可能な ref フィールドも対象です。
- **IMM002** は、未確認の外部型、未確定の型引数、継承可能なクラス、object 以外を継承するクラス、読み取り専用の参照先、探索上限（深さ64、対象の型4,096件）などを示します。可変状態も確認できれば IMM001 を優先します。
- bool、char、sbyte、byte、short、ushort、int、uint、long、ulong、float、double、decimal、string、enum、Guid、DateOnly、TimeOnly、DateTime、DateTimeOffset、TimeSpan を認識します。Nullable、ImmutableArray、ImmutableList は要素を検査します。属性付き構造体と sealed クラスは静的フィールドを除いて検査します。
- 属性を付けた型の識別子に警告を表示します。無警告でも、静的状態、任意の getter、所有権、危険な操作、スレッド安全性、インスタンスの非循環性は保証しません。

Both diagnostics are warnings on the annotated type name. **IMM001** takes precedence when a writable instance field, setter-backed property, field-like instance event, writable reference, array or known mutable collection is found. **IMM002** covers unknown types, open type parameters, inheritance, read-only references and traversal limits (depth 64 or 4,096 marked types). Recognized scalar types include bool, char, fixed-width integer types through 64 bits, float, double, decimal, string, enums, Guid, DateOnly, TimeOnly, DateTime, DateTimeOffset and TimeSpan. The analyzer follows marked structs and sealed classes and checks the elements of Nullable, ImmutableArray and ImmutableList. A clean build does not guarantee safe ownership, thread safety or acyclic objects. Static state, arbitrary getters and unsafe operations are outside the contract.

## 導入時の注意 / Adoption

- 生成器が `Immutive.Immutability.ImmutableAttribute` を利用側に internal で定義します。旧試作のグローバル属性は削除し、新しい属性を使ってください。上の `OptedIn` で IMM001 が出ることを確認します。
- 対象は C# 14 のコマンドラインビルドです。確認する組み合わせは Linux と Windows 上の .NET SDK 10.0.405（net10.0）と 11.0.101（net11.0）です。IDE のライブ診断、これより古いホスト、配布済み版との互換性は未確認です。

The generator defines an internal `Immutive.Immutability.ImmutableAttribute` in each consuming assembly. Remove the prototype's global attribute, import the new namespace and check that `OptedIn` produces IMM001. The evaluation targets C# 14 command-line builds on Linux and Windows with SDK 10.0.405 (net10.0) and 11.0.101 (net11.0). Live IDE diagnostics, earlier hosts and compatibility with published releases are unverified.
