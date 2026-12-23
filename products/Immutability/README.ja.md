# Immutive.Immutability

[English](README.md)

`[Immutable]` を付けた C# の型に、生成後も変更できる状態が残っていないかをビルド時に調べます。**一般試用向けプレビュー**です。診断規則や対応環境は今後変わる可能性があります。

## 新しいプロジェクトで試す

[GitHub Releases](https://github.com/Immutive/Immutive/releases) で対象版の公開状況を確認してください。公開後、添付の `Immutive.Immutability.1.0.0-preview.1.nupkg` を空の作業フォルダー内の `local-feed/` に保存します。GitHub Packages への認証は不要です。Analyzer と属性生成器はビルド時に動き、実行時 DLL は追加されません。

同じ作業フォルダーに次の2ファイルを作ります。SDK 10.0.405 では `net10.0`、SDK 11.0.101 では `net11.0` を指定します。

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

| 型 | ビルド結果 |
|---|---|
| `OptedIn` | **IMM001** 配列の要素を書き換えられます。 |
| `View` | **IMM002** 実装の不変性を確認できません。 |
| `Snapshot` | どちらの警告も出ません。 |

`OptedIn` と `View` のメンバーを `ImmutableArray<int>` に変更し、もう一度ビルドすると両方の警告が消えます。要素も検査するため、`ImmutableArray<byte>` は無警告ですが、`ImmutableArray<byte[]>` には IMM001 が出ます。

既存のプロジェクトでは上記の `PackageReference` を追加し、既存の復元元にローカルフォルダーを追加してください。例の `--source` は、このプロジェクトの復元元を1か所に限定します。

## 検査範囲

- **IMM001** は、書き換え可能なインスタンスフィールド、非公開キャッシュ、set 付き自動プロパティ、フィールド形式のインスタンスイベント、配列、List、Dictionary、HashSet、Queue、Stack を検出します。書き込み可能な ref フィールドも対象です。
- **IMM002** は、未確認の外部型、未確定の型引数、継承可能なクラス、object 以外を継承するクラス、読み取り専用の参照先、探索上限（深さ64、対象の型4,096件）などを示します。可変状態も確認できれば IMM001 を優先します。
- bool、char、sbyte、byte、short、ushort、int、uint、long、ulong、float、double、decimal、string、enum、Guid、DateOnly、TimeOnly、DateTime、DateTimeOffset、TimeSpan を認識します。Nullable、ImmutableArray、ImmutableList は要素を検査します。属性付き構造体と sealed クラスは静的フィールドを除いて検査します。
- 属性を付けた型の識別子に警告を表示します。無警告でも、静的状態、任意の getter、所有権、危険な操作、スレッド安全性、インスタンスの非循環性は保証しません。

## 導入時の注意

- 生成器が `Immutive.Immutability.ImmutableAttribute` を利用側に internal で定義します。旧試作のグローバル属性は削除し、新しい属性を使ってください。上の `OptedIn` で IMM001 が出ることを確認します。
- 対象は C# 14 のコマンドラインビルドです。確認する組み合わせは Linux と Windows 上の .NET SDK 10.0.405（net10.0）と 11.0.101（net11.0）です。IDE のライブ診断、これより古いホスト、配布済み版との互換性は未確認です。
