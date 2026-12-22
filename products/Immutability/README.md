# Immutive.Immutability

C# の型に [Immutable] を付けて、インスタンスフィールドに到達可能な可変状態と未確認の型をビルド時に区別します。開発候補です。NuGet.org では公開していません。

```xml
<PackageReference Include="Immutive.Immutability" Version="0.1.0-dev.1" PrivateAssets="all" />
```

```csharp
using Immutive.Immutability;
using System.Collections.Generic;

[Immutable] public sealed record Order(long Id, string Name);
[Immutable] public sealed record Mutable(byte[] Payload);          // IMM001
[Immutable] public sealed record External(IReadOnlyList<int> Data); // IMM002
```

Analyzer とソース生成器を同梱します。属性は利用側のアセンブリ内に internal で生成されます。属性の定義は不要です。従来の試作のグローバル属性とは別の型です。意図的に検査対象にしたい型にのみ属性を付けてください。ランタイム DLL は追加しません。

- IMM001 は書き換え可能なフィールド（非公開キャッシュ、set 付き自動プロパティを含む）、配列、List、Dictionary、HashSet、Queue、Stack を検出します。
- IMM002 は未確認の外部型、型引数、継承可能なクラス、object 以外を継承するクラス、探索の上限（深さ64、対象の型4,096件）などを示します。確認できた可変状態が同時にあれば IMM001 を優先します。
- bool、int、long、decimal、double、string、enum、Guid、DateOnly、TimeOnly、DateTime、DateTimeOffset、TimeSpan を認識します。Nullable、ImmutableArray、ImmutableList は要素を検査します。属性付き構造体と sealed クラスは静的フィールドを除いて検査します。同じ型が再び現れた場合は既に同じ深さか浅い位置で検査した結果を使います。書き込み可能な ref フィールドは IMM001、読み取り専用の参照先は IMM002 とします。
- 静的状態、任意の getter、参照先の所有権、危険な操作、スレッド安全性、インスタンスの非循環性は保証しません。無警告は検査範囲内の結果です。
- 試験環境は Linux、.NET SDK 10.0.405 / 11.0.101。最小ホスト、IDE、Windows、公開版互換性と外部配布は未検証です。
