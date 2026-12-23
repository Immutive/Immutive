# Immutive.Immutability

`[Immutable]` を付けた C# の型に、生成後も変更できる状態が残っていないかをビルド時に調べます。**非公開の検証候補**です。診断規則や対応環境は今後変わる可能性があります。

This private release candidate checks C# types marked with `[Immutable]` for state that can change after construction. Diagnostic rules and supported hosts may change before the first stable version.

## 新しいプロジェクトで試す / Try it in a new project

検証用の `Immutive.Immutability.1.0.0-rc.2.nupkg` を空の作業フォルダー内の `local-feed/` に保存します。Analyzer と属性生成器はビルド時に動き、実行時 DLL は追加されません。

Save the candidate `.nupkg` in `local-feed/` under an empty working directory. The analyzer and attribute generator run at build time without adding a runtime DLL.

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
    <PackageReference Include="Immutive.Immutability" Version="1.0.0-rc.2" PrivateAssets="all" />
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

## 不変性の定義 / Definition of immutability

**不変**とは、構築後にインスタンスが表す値が変わらないことです。`readonly` でフィールドの再代入を防いでも、参照先の配列は書き換えられます。こうした浅い保護を超えて、要素や参照先まで含めた深い不変性を検査します。

**Immutable** means that the logical value of an instance stays the same after construction. A `readonly` field provides shallow protection against reassignment. Someone holding the same array can still change its contents. The analyzer checks for deep immutability by following elements and referenced objects.

### 形式的な定義 / Formal definition

型 `T` の契約に基づき、何を値として観測するかを先に固定します。例えばリストの値は、順序を含む要素の値の列です。各要素が配列なら、その内容も含みます。内部キャッシュのように値に影響しない実装の詳細は含めません。

First fix what counts as a value under the contract of type `T`. A list represents the ordered sequence of its elements’ values, including the contents of any arrays they contain. Implementation details such as a cache that cannot affect the value are excluded.

| 記号 / Symbol | 意味 / Meaning |
|---|---|
| `Init(T)` | 正しく構築を終えた直後のインスタンスと状態の組すべて。インターフェイスでは契約に従うすべての実装を含みます。All pairs of an instance and the state immediately after valid construction, covering all conforming implementations for an interface. |
| `Reach(x, s₀)` | 同じ `x` が生存する間に、`s₀` から許された操作を有限回行って到達できる全状態。別の参照や別スレッドからの契約内の操作も含みます。All states reachable from `s₀` by any finite sequence of permitted operations while the same `x` remains live, including operations through aliases and on other threads. |
| `V_T(x, s)` | 状態 `s` において `x` が表す論理値。等号はこの値の同一性を表します。The abstract value of `x` in state `s`. Equality compares these values independently of how `Equals` is implemented. |

型の不変性を次のように定めます。これは各インスタンスの生成時から、すべての到達可能な状態で成り立つ条件です。変数に別の値を再代入しても、元の `x` 自体を変更したことにはなりません。

A type is immutable exactly when the following invariant holds for every instance in every reachable state. Assigning another value to a variable does not itself mutate the original `x`.

```text
Immutable(T) ⇔ ∀ (x, s₀) ∈ Init(T), ∀ s ∈ Reach(x, s₀),
                 V_T(x, s) = V_T(x, s₀)
```

**反例**　リストに配列 `a = [1]` を格納してから、呼び出し側が `a[0] = 2` を実行すると、同じリストの論理値が `[[1]]` から `[[2]]` に変わります。一方、`IImmutableList<int>.Add(2)` が新しいリストを返しても、元のリストの値は変わりません。

**Counterexample.** Store an array `a = [1]` in a list. A caller can write `a[0] = 2` through the original reference. The same list now represents `[[2]]` instead of `[[1]]`. In contrast, returning a new list from `IImmutableList<int>.Add(2)` preserves the original list’s value.

## 静的な判定基準 / Static decision rules

解析器はすべての実行経路を証明できません。代わりに宣言型とフィールドから、以下の規則で判定します。無警告は契約と前提のもとでの検査結果であり、上の式の証明ではありません。

The analyzer approximates the invariant using declared types and fields. A clean result is conditional on the contracts and assumptions below. It does not prove the formula for all executions.

`[Immutable]` を付けた型ごとに、次の表の上から順に判定します。警告はその型名に付きます。可変と未確認が混在すれば IMM001 を優先します。

For each type marked `[Immutable]`, the first applicable row wins. A warning points to the type name. Known mutable state takes precedence over uncertainty.

| 判定 / Result | 条件 / Condition |
|---|---|
| **IMM001** 可変 / Mutable | 書き換え可能なフィールド、`set` 付き自動プロパティ、フィールド形式のインスタンスイベント、書き込み可能な `ref`、配列、既知の可変コレクション。<br>Writable fields, auto-properties with a setter, field-like instance events, writable references, arrays or known mutable collections. |
| **IMM002** 未確認 / Unknown | 未認識の型、未確定の型引数、継承可能なクラス、`object` 以外を継承するクラス、`readonly ref readonly` フィールド、探索上限。<br>Unrecognized types, unresolved type arguments, unsealed classes, classes with a base other than `object`, `readonly ref readonly` fields or traversal limits. |
| 無警告 / No warning | 検査対象がすべて規則または明示した前提を満たした場合。<br>All inspected state passes under the rules and any explicit assumptions. |

結果を `OK < IMM002 < IMM001` の順に並べます。`[Immutable]` では**型自身の判定**と各インスタンスフィールドの判定の最大値を取ります。型自身は構造体か、`object` を直接継承する `sealed` クラスなら `OK`、それ以外は `IMM002` です。フィールドがなくても継承可能なクラスは未確認です。再束縛できる `ref readonly` フィールドは書き換え可能なので `IMM001` になります。

Order the outcomes as `OK < IMM002 < IMM001`. For `[Immutable]`, take the maximum of the **type’s own result** and those of its instance fields. Structs and sealed classes deriving directly from `object` start at `OK`. Other types start at `IMM002`, including unsealed classes with no fields. A reassignable `ref readonly` field triggers `IMM001`.

認識したコンテナーや明示的に信頼した型では、内部フィールドを調べずに、外側の型を含むすべての型引数の判定の最大値を取ります。型引数がなければ `OK` です。

For recognized containers and explicitly trusted types, take the maximum over all type arguments, including those on enclosing types, in place of checking internal fields. With no type arguments the result is `OK`.

探索上限内での型 `T` の判定を `D(T)` と書きます。Let `D(T)` denote the result for type `T` within the traversal limits.

```text
D(IImmutableDictionary<K, V>) = max(D(K), D(V))
D(IImmutableDictionary<int, byte[]>) = max(OK, IMM001) = IMM001
```

`[Immutable]` を付けた構造体とクラスでは、非公開のインスタンスフィールドもたどります。判定は保守的で、インスタンスが表す値に影響しないキャッシュも、書き換え可能なら警告します。深さ64に達した経路や、起点・コンテナーを含む異なる型4,096件の上限を超える探索は未確認になります。

For structs and classes marked `[Immutable]`, the analyzer inspects private instance fields too. It conservatively flags a writable cache even if the cache never changes the logical value. A path reaching depth 64 or a traversal exceeding 4,096 distinct types, including the root and containers, yields an unknown result.

同じ検査で同じ型を同じ深さ以下ですでに訪れていれば、その結果を共有し、再帰を止めます。静的状態、任意の getter の動作、所有権、危険な操作、スレッド安全性、参照の循環の有無は検査しません。

Within one check, a type already visited at the same or a shallower depth contributes only once, stopping recursion. Static state, arbitrary getter behavior, ownership, unsafe operations, thread safety and the absence of reference cycles are outside the check.

## 認識する型 / Recognized types

次のスカラー型と列挙型を認識します。`Nullable<T>` は `T` を検査します。

The analyzer accepts enums and the following scalar types. It checks the underlying type of `Nullable<T>`.

`bool`, `char`, `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, `double`, `decimal`, `string`, `Guid`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset`, `TimeSpan`

### スナップショット / Snapshots

下表の型ではコレクション自体の不変性を契約として受け入れ、**すべての型引数**を再帰的に検査します。要素だけでなく、辞書のキーと値、優先度付きキューの優先度も含みます。例えば `IImmutableList<int>` は無警告、`IImmutableList<int[]>` は IMM001 です。

For the declared types below, the analyzer accepts the collection’s snapshot contract and recursively checks **every type argument**. This includes dictionary keys and values and queue priorities as well as elements. For example, `IImmutableList<int>` passes and `IImmutableList<int[]>` triggers IMM001.

| System.Collections.Immutable | 型 / Types |
|---|---|
| 具象型 / Concrete | `ImmutableArray<T>`, `ImmutableList<T>`, `ImmutableStack<T>`, `ImmutableQueue<T>`, `ImmutableHashSet<T>`, `ImmutableSortedSet<T>`, `ImmutableDictionary<TKey, TValue>`, `ImmutableSortedDictionary<TKey, TValue>` |
| インターフェイス / Interfaces | `IImmutableList<T>`, `IImmutableStack<T>`, `IImmutableQueue<T>`, `IImmutableSet<T>`, `IImmutableDictionary<TKey, TValue>` |

| Immutive.ValueCollections 1.x | 具象型 / Concrete | インターフェイス / Interfaces |
|---|---|---|
| 共通 / Shared | — | `IValueCollection<T>`, `IValueSequence<T>` |
| リスト / Lists | `ValueArray<T>`, `ValueList<T>` | `IValueList<T>` |
| スタックとキュー / Stacks and queues | `ValueStack<T>`, `ValueQueue<T>`, `ValueDeque<T>` | `IValueStack<T>`, `IValueQueue<T>`, `IValueDeque<T>` |
| 集合 / Sets | `ValueSet<T>`, `ValueHashSet<T>`, `ValueFrozenSet<T>`, `ValueSortedSet<T>` | `IValueSet<T>`, `IValueSortedSet<T>` |
| 辞書 / Dictionaries | `ValueDictionary<TKey, TValue>`, `ValueHashDictionary<TKey, TValue>`, `ValueFrozenDictionary<TKey, TValue>`, `ValueSortedDictionary<TKey, TValue>`, `ValueSortedArrayDictionary<TKey, TValue>`, `ValueOrderedDictionary<TKey, TValue>` | `IValueDictionary<TKey, TValue>`, `IValueSortedDictionary<TKey, TValue>`, `IValueOrderedDictionary<TKey, TValue>` |
| 複数値 / Multimaps | `ValueMultiMap<TKey, TValue>` | `IValueMultiMap<TKey, TValue>` |
| 優先度付きキュー / Priority queues | `ValuePriorityQueue<TElement, TPriority>` | `IValuePriorityQueue<TElement, TPriority>` |

判定には宣言型を使います。たとえば `IImmutableList<T>` として受け取る場合は、実装が契約を守り、比較器の結果も安定していることが前提です。独自の実装型を直接宣言した場合は、インターフェイスを実装していても自動的に信頼しません。型名に `Immutable` が含まれるだけでも同様です。

The declared type matters. For a field of type `IImmutableList<T>`, the analyzer assumes the implementation honors that contract and comparers remain stable. A custom class used as the declared type gains no automatic trust from implementing the interface or having `Immutable` in its name.

### 可変コレクション / Mutable collections

次の型は型引数にかかわらず IMM001 になります。ビルダーを保持する代わりに、構築後のスナップショットを保存してください。

The following types trigger IMM001 regardless of their type arguments. Store the snapshot after building it.

| 名前空間 / Namespace | 型 / Types |
|---|---|
| `System.Collections.Generic` | `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `Stack<T>` |
| `System.Collections.Immutable` | `ImmutableArray<T>.Builder`, `ImmutableList<T>.Builder`, `ImmutableHashSet<T>.Builder`, `ImmutableSortedSet<T>.Builder`, `ImmutableDictionary<TKey, TValue>.Builder`, `ImmutableSortedDictionary<TKey, TValue>.Builder` |
| `Immutive.ValueCollections` 1.x | `ValueListBuilder<T>`, `ValueSetBuilder<T>`, `ValueDictionaryBuilder<TKey, TValue>`, `ValueOrderedDictionaryBuilder<TKey, TValue>`, `ValueStackBuilder<T>`, `ValueQueueBuilder<T>`, `ValueDequeBuilder<T>`, `ValueMultiMapBuilder<TKey, TValue>`, `ValuePriorityQueueBuilder<TElement, TPriority>` |

## 自分で確認した型を指定する / Declaring an assumption

**誤った宣言は可変状態を見逃す原因になります。** `[AssumeImmutable]` は型の内部の検査を省きます。値を凍結したり、実行時に検証したりする機能はありません。自分で実装を検査できる型には、まず `[Immutable]` を使ってください。

**An incorrect assertion can hide mutable state.** `[AssumeImmutable]` skips inspection of a type’s internals. It never freezes or validates objects at runtime. Prefer `[Immutable]` when the analyzer can inspect your implementation.

- クラス・構造体・インターフェイスの宣言に `[AssumeImmutable]` を付けます。インターフェイスなら、渡されるすべての実装が契約を守ることを引き受けます。
- 外部型には利用側で `[assembly: AssumeImmutable(typeof(ExternalType))]` を指定します。`typeof(Box<int>)` はその型だけ、`typeof(Box<>)` はすべての型引数の組み合わせに適用されます。

Apply `[AssumeImmutable]` to a class, struct or interface. For an interface, you vouch for every implementation supplied through it. For external types, add `[assembly: AssumeImmutable(typeof(ExternalType))]` in the consumer. Use `typeof(Box<int>)` for that exact type or `typeof(Box<>)` for every construction of the generic type.

前提は現在のコンパイルに限られ、派生型や実装型には継承されません。`[Immutable]` があればそちらが優先されます。型引数は引き続き検査し、配列や既知の可変型の判定は上書きできません。

Assumptions apply only in the current compilation. Derived types and implementing classes do not inherit them. `[Immutable]` takes precedence. Type arguments still undergo inspection, and assumptions cannot override arrays or recognized mutable types.

### 型引数の違いを試す / Try a different type argument

上の `Models.cs` を次の内容に置き換えて再ビルドします。`Version` と `PartId`、および `KeyValuePair` 自体を信頼した場合でも、値が配列なら警告が出ます。

Replace `Models.cs` with this file and rebuild. Even when you trust `Version`, `PartId` and the pair itself, the analyzer still catches an array in the value slot.

```csharp
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Immutive.Immutability;

[assembly: AssumeImmutable(typeof(Version))]
[assembly: AssumeImmutable(typeof(KeyValuePair<,>))]

[AssumeImmutable] sealed record PartId(string Text);

[Immutable] sealed record Catalog(IImmutableList<PartId> Parts, Version Revision); // OK
[Immutable] sealed record Entry(KeyValuePair<PartId, int> Pair); // OK
[Immutable] sealed record BufferEntry(KeyValuePair<PartId, byte[]> Pair); // IMM001
[Immutable] sealed record OpenCatalog(IReadOnlyList<PartId> Parts); // IMM002
[Immutable] sealed record Draft(ImmutableList<PartId>.Builder Parts); // IMM001
```

`BufferEntry` の配列と `Draft` のビルダーは可変です。`OpenCatalog` は、リスト自体が後から変わらないかを確認できません。

The array in `BufferEntry` and the builder in `Draft` are mutable. In `OpenCatalog`, the list could change through another reference.

## 導入時の注意 / Adoption

- 生成器は利用側の `Immutive.Immutability` 名前空間に `ImmutableAttribute` と `AssumeImmutableAttribute` を `internal` で定義します。旧試作のグローバル属性は削除し、新しい属性を使ってください。上の `OptedIn` で IMM001 が出ることを確認します。
- 対象は C# 14 のコマンドラインビルドです。確認する組み合わせは Linux と Windows 上の .NET SDK 10.0.405（net10.0）と 11.0.101（net11.0）です。IDE のライブ診断、これより古いホスト、配布済み版との互換性は未確認です。

The generator defines `ImmutableAttribute` and `AssumeImmutableAttribute` as internal types in the `Immutive.Immutability` namespace of each consuming assembly. Remove the prototype's global attribute, import the new namespace and check that `OptedIn` produces IMM001. The evaluation targets C# 14 command-line builds on Linux and Windows with SDK 10.0.405 (net10.0) and 11.0.101 (net11.0). Live IDE diagnostics, earlier hosts and compatibility with published releases are unverified.
