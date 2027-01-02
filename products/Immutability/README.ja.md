# Immutive.Immutability

[English](README.md)

**データ構造の不変性をビルドの合格条件にできます。**

`[Immutable]` を付けた型に配列を追加すると、既定では警告が出ます。メッセージから、どのメンバーを経由して配列を参照しているかが分かります。[警告をエラーに設定](#不変性のルールをビルドで強制する)すれば、可変な状態がある場合も、不変性を確認できない場合もビルドが失敗します。

## 新しいプロジェクトで試す

Immutive.Immutability 1.1.0 は単独で使えます。実行時 DLL や他の Immutive パッケージは不要です。[この版の検査と制約](https://github.com/Immutive/Immutive/blob/main/products/Immutability/quality/README.ja.md#v110)

- [GitHub Release 1.1.0](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.1.0) の `.nupkg` を取得し、掲載された SHA-256 と照合します。
- ソースから試す場合は、この版の `products/Immutability/` で .NET SDK 11.0.101 を使い、`dotnet pack src/Immutive.Immutability -c Release -o ./bin/feed` を実行します。

新しい属性は専用の名前空間にあります。既定の検査を有効にする前に [1.0.1 と試用版からの移行手順](#101-から更新する)を確認してください。

[公開済みの Alpha 版](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0-alpha.1) を利用する場合は、[Alpha 版の手順](https://immutive.github.io/Immutive/Immutability/v/1.0.0-alpha.1/ja/) を参照してください。

空の作業フォルダーの `local-feed/` に `Immutive.Immutability.1.1.0.nupkg` をコピーします。

`local-feed/` と同じ階層に次の2ファイルを作ります。SDK 10.0.405 では `net10.0`、SDK 11.0.101 では `net11.0` を指定します。

**Demo.csproj**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <LangVersion>14.0</LangVersion>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Immutive.Immutability" Version="1.1.0" PrivateAssets="all" />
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

| 型 | 診断とメッセージ |
|---|---|
| `OptedIn` | **IMM001** `OptedIn contains mutable state at OptedIn.Items (array int[])` |
| `View` | **IMM002** `View contains state whose immutability is unknown at View.Items (unverified type IReadOnlyList<int>)` |
| `Snapshot` | どちらの警告も出ません。 |

`at` の後に原因までの経路、括弧内に判定理由が表示されます。`OptedIn.Items` は要素を書き換えられる配列です。`View.Items` の宣言型からは実装の不変性を確認できません。

`OptedIn` と `View` のメンバーを `ImmutableArray<int>` に変更し、もう一度ビルドすると両方の警告が消えます。要素も検査するため、`ImmutableArray<byte>` は無警告ですが、`ImmutableArray<byte[]>` には IMM001 が出ます。

**ネストした型を直す例**　`[Immutable]` を付けた2つのレコード `Job` と `Team` があり、`Job.Teams` が `ImmutableArray<Team>`、`Team.Targets` が `double[]` だとします。`Job` の警告にある `Job.Teams<T>.Targets` の `<T>` は、コレクションの要素型 `Team` を指します。`Targets` を `ImmutableArray<double>` に変更し、週ごとの目標値を入れた配列 `targets` から `ImmutableArray.CreateRange(targets)` でコピーを作ります。元の配列が再利用されても、保存した目標値は変わりません。

既存のプロジェクトでは上記の `PackageReference` を追加し、既存の復元元にローカルフォルダーを追加してください。例の `--source` は、このプロジェクトの復元元を1か所に限定します。

### 設定の履歴を保ったまま入力配列を再利用する

`Models.cs` を `int[]` と `IReadOnlyList<int>` を使った最初の例に戻し、次の `Program.cs` を追加します。設定の読み込みで枠数 7 を保存してから入力を再利用します。どの型で 7 が残るかを確認してください。

```csharp
using System;
using System.Collections.Immutable;
using System.Linq;
using Immutive.Immutability;

[Immutable] sealed record ShallowRows(ImmutableArray<int[]> Rows); // IMM001
[Immutable] sealed record SavedRows(ImmutableArray<ImmutableArray<int>> Rows); // OK

static class Program
{
    static void Main()
    {
        int[] slots = [7];
        var direct = new OptedIn(slots);
        var view = new View(Array.AsReadOnly(slots));
        var saved = new Snapshot(ImmutableArray.CreateRange(slots));

        int[][] rows = [slots];
        var shallow = new ShallowRows(ImmutableArray.CreateRange(rows));
        var deep = new SavedRows(rows.Select(row => ImmutableArray.CreateRange(row)).ToImmutableArray());

        rows[0] = [21];
        slots[0] = 13;
        Console.WriteLine($"{direct.Items[0]} {view.Items[0]} {saved.Items[0]}");
        Console.WriteLine($"{shallow.Rows[0][0]} {deep.Rows[0][0]}");
    }
}
```

```sh
dotnet run --project Demo.csproj --no-restore -p:OutputType=Exe
```

```text
13 13 7
13 7
```

1行目では、配列とその読み取り専用の窓口の両方から変更後の値が見えます。読み込み時に `ImmutableArray.CreateRange` で一度コピーすると、その後の履歴では同じスナップショットを共有できます。

2行目では、行を `[21]` に差し替えても、保存した2つのコレクションに影響しません。ただし `ShallowRows.Rows<T>` は元の行を参照しているため、`slots` 経由で 13 を書き込むと値が変わります。行が可変なら、各行と外側のコレクションの両方を不変にします。次の例に進む前に `Program.cs` を削除してください。

### 不変性のルールをビルドで強制する

`Models.cs` を最初の例に戻し、`Demo.csproj` と同じフォルダーの `.editorconfig` に次の設定を追加します。

```ini
[*.cs]
dotnet_diagnostic.IMM001.severity = error
dotnet_diagnostic.IMM002.severity = error
```

他の Analyzer と併用する場合は、診断 ID の重複を確認してください。同じ `IMM001` や `IMM002` を使う規則にも、この設定が適用されます。

元の例では `OptedIn` と `View` がエラーになり、ビルドが失敗します。両方の `Items` を `ImmutableArray<int>` に直すと成功します。

検査の範囲は[静的な判定基準](#静的な判定基準)に従います。`[AssumeImmutable]` で信頼した型の内部は検査しません。

## 不変性の定義

**不変**とは、構築後にインスタンスが表す値が変わらないことです。`readonly` でフィールドの再代入を防いでも、参照先の配列は書き換えられます。こうした浅い保護を超えて、要素や参照先まで含めた深い不変性を検査します。

### 形式的な定義

型 `T` の契約に基づき、何を値として観測するかを先に固定します。例えばリストの値は、順序を含む要素の値の列です。各要素が配列なら、その内容も含みます。内部キャッシュのように値に影響しない実装の詳細は含めません。

| 記号 | 意味 |
|---|---|
| `Init(T)` | 正しく構築を終えた直後のインスタンスと状態の組すべて。インターフェイスでは契約に従うすべての実装を含みます。 |
| `Reach(x, s₀)` | 同じ `x` が生存する間に、`s₀` から許された操作を有限回行って到達できる全状態。別の参照や別スレッドからの契約内の操作も含みます。 |
| `V_T(x, s)` | 状態 `s` において `x` が表す論理値。等号は `Equals` の実装にかかわらず、この値の同一性を表します。 |

型の不変性を次のように定めます。これは各インスタンスの生成時から、すべての到達可能な状態で成り立つ条件です。変数に別の値を再代入しても、元の `x` 自体を変更したことにはなりません。

```text
Immutable(T) ⇔ ∀ (x, s₀) ∈ Init(T), ∀ s ∈ Reach(x, s₀),
                 V_T(x, s) = V_T(x, s₀)
```

**反例**　リストに配列 `a = [1]` を格納してから、呼び出し側が `a[0] = 2` を実行すると、同じリストの論理値が `[[1]]` から `[[2]]` に変わります。一方、`IImmutableList<int>.Add(2)` が新しいリストを返しても、元のリストの値は変わりません。

## 静的な判定基準

解析器はすべての実行経路を証明できません。代わりに宣言型とフィールドから、以下の規則で判定します。無警告は契約と前提のもとでの検査結果であり、上の式の証明ではありません。

`[Immutable]` または[アセンブリの既定指定](#新しい型を既定で検査する)で選択した型ごとに、次の表の上から順に判定します。警告は型名に付き、1型につき最大1件です。可変と未確認が混在すれば IMM001 を優先します。メッセージは原因を1つ示すので、修正後に再ビルドして他の原因が残っていないか確認してください。型名の展開が大きくなる場合は、経路と理由を残して型名を省略します。

| 判定 | 条件 |
|---|---|
| **IMM001** 可変 | 書き換え可能なインスタンスフィールド、`set` 付き自動プロパティ、フィールド形式のインスタンスイベント、書き込み可能な `ref`、配列、既知の可変コレクション。 |
| **IMM002** 未確認 | 未認識の型、未確定の型引数、継承可能なクラス、`object` 以外を継承するクラス、`readonly ref readonly` フィールド、探索上限。 |
| 無警告 | 検査対象がすべて規則または明示した前提を満たした場合。 |

結果を `OK < IMM002 < IMM001` の順に並べます。`[Immutable]` では**型自身の判定**と各インスタンスフィールドの判定の最大値を取ります。型自身は構造体か、`object` を直接継承する `sealed` クラスなら `OK`、それ以外は `IMM002` です。フィールドがなくても継承可能なクラスは未確認です。再束縛できる `ref readonly` フィールドは書き換え可能なので `IMM001` になります。

認識したコンテナーや、検査対象外で明示的に信頼した型では、内部フィールドを調べずに、外側の型を含むすべての型引数の判定の最大値を取ります。型引数がなければ `OK` です。

探索上限内での型 `T` の判定を `D(T)` と書きます。

```text
D(IImmutableDictionary<K, V>) = max(D(K), D(V))
D(IImmutableDictionary<int, byte[]>) = max(OK, IMM001) = IMM001
```

`[Immutable]` を付けた構造体とクラスでは、非公開のインスタンスフィールドもたどります。判定は保守的で、インスタンスが表す値に影響しないキャッシュも、書き換え可能なら警告します。深さ64に達した経路や、起点・コンテナー・明示的に信頼した型を含む異なる検査対象4,096件の上限を超える探索は未確認になります。

同じ検査で同じ型を同じ深さ以下ですでに訪れていれば、その結果を共有し、再帰を止めます。静的状態、任意の getter の動作、所有権、危険な操作、スレッド安全性、参照の循環の有無は検査しません。

## 認識する型

次のスカラー型と列挙型を認識します。`Nullable<T>` は `T` を検査します。

`bool`, `char`, `sbyte`, `byte`, `short`, `ushort`, `int`, `uint`, `long`, `ulong`, `float`, `double`, `decimal`, `string`, `Guid`, `DateOnly`, `TimeOnly`, `DateTime`, `DateTimeOffset`, `TimeSpan`

### スナップショット

下表の型ではコレクション自体の不変性を契約として受け入れ、**すべての型引数**を再帰的に検査します。要素だけでなく、辞書のキーと値、優先度付きキューの優先度も含みます。例えば `IImmutableList<int>` は無警告、`IImmutableList<int[]>` は IMM001 です。

| System.Collections.Immutable | 型 |
|---|---|
| 具象型 | `ImmutableArray<T>`, `ImmutableList<T>`, `ImmutableStack<T>`, `ImmutableQueue<T>`, `ImmutableHashSet<T>`, `ImmutableSortedSet<T>`, `ImmutableDictionary<TKey, TValue>`, `ImmutableSortedDictionary<TKey, TValue>` |
| インターフェイス | `IImmutableList<T>`, `IImmutableStack<T>`, `IImmutableQueue<T>`, `IImmutableSet<T>`, `IImmutableDictionary<TKey, TValue>` |

| Immutive.ValueCollections 1.x | 具象型 | インターフェイス |
|---|---|---|
| 共通 | — | `IValueCollection<T>`, `IValueSequence<T>` |
| リスト | `ValueArray<T>`, `ValueList<T>` | `IValueList<T>` |
| スタックとキュー | `ValueStack<T>`, `ValueQueue<T>`, `ValueDeque<T>` | `IValueStack<T>`, `IValueQueue<T>`, `IValueDeque<T>` |
| 集合 | `ValueSet<T>`, `ValueHashSet<T>`, `ValueFrozenSet<T>`, `ValueSortedSet<T>` | `IValueSet<T>`, `IValueSortedSet<T>` |
| 辞書 | `ValueDictionary<TKey, TValue>`, `ValueHashDictionary<TKey, TValue>`, `ValueFrozenDictionary<TKey, TValue>`, `ValueSortedDictionary<TKey, TValue>`, `ValueSortedArrayDictionary<TKey, TValue>`, `ValueOrderedDictionary<TKey, TValue>` | `IValueDictionary<TKey, TValue>`, `IValueSortedDictionary<TKey, TValue>`, `IValueOrderedDictionary<TKey, TValue>` |
| 出現数 | `ValueMultiSet<T>` | `IValueMultiSet<T>` |
| キー別の列 | `ValueLookup<TKey, T>` | `IValueLookup<TKey, T>` |
| 複数値 | `ValueMultiMap<TKey, TValue>` | `IValueMultiMap<TKey, TValue>` |
| 優先度付きキュー | `ValuePriorityQueue<TElement, TPriority>` | `IValuePriorityQueue<TElement, TPriority>` |

判定には宣言型を使います。たとえば `IImmutableList<T>` として受け取る場合は、実装が契約を守り、比較器の結果も安定していることが前提です。独自の実装型を直接宣言した場合は、インターフェイスを実装していても自動的に信頼しません。型名に `Immutable` が含まれるだけでも同様です。

### 可変コレクション

次の型は型引数にかかわらず IMM001 になります。ビルダーを保持する代わりに、構築後のスナップショットを保存してください。

| 名前空間 | 型 |
|---|---|
| `System.Collections.Generic` | `List<T>`, `Dictionary<TKey, TValue>`, `HashSet<T>`, `Queue<T>`, `Stack<T>` |
| `System.Collections.Immutable` | `ImmutableArray<T>.Builder`, `ImmutableList<T>.Builder`, `ImmutableHashSet<T>.Builder`, `ImmutableSortedSet<T>.Builder`, `ImmutableDictionary<TKey, TValue>.Builder`, `ImmutableSortedDictionary<TKey, TValue>.Builder` |
| `Immutive.ValueCollections` 1.x | `ValueListBuilder<T>`, `ValueSetBuilder<T>`, `ValueDictionaryBuilder<TKey, TValue>`, `ValueOrderedDictionaryBuilder<TKey, TValue>`, `ValueStackBuilder<T>`, `ValueQueueBuilder<T>`, `ValueDequeBuilder<T>`, `ValueMultiMapBuilder<TKey, TValue>`, `ValuePriorityQueueBuilder<TElement, TPriority>` |
| `Immutive.ValueCollections` 1.1.0 | `ValueLookupBuilder<TKey, T>`, `ValueMultiSetBuilder<T>` |

ValueLookup と ValueMultiSet には ValueCollections 1.1.0 と Immutability 1.0.1 以降を組み合わせます。Immutability 1.0.0 は両型を認識しません。標準の `ILookup<TKey, T>` は引き続き未確認です。

## 自分で確認した型を指定する

**誤った宣言は可変状態を見逃す原因になります。** `[AssumeImmutable]` は型の内部の検査を省きます。値を凍結したり、実行時に検証したりする機能はありません。自分で実装を検査できる型には、まず `[Immutable]` を使ってください。

- クラス・構造体・インターフェイスの宣言に `[AssumeImmutable]` を付けます。インターフェイスなら、渡されるすべての実装が契約を守ることを引き受けます。
- 外部型には利用側で `[assembly: AssumeImmutable(typeof(ExternalType))]` を指定します。`typeof(Box<int>)` はその型だけ、`typeof(Box<>)` はすべての型引数の組み合わせに適用されます。

前提は現在のコンパイルに限られ、派生型や実装型には継承されません。`[Immutable]` があればそちらが優先されます。型引数は引き続き検査し、配列や既知の可変型の判定は上書きできません。

### 型引数の違いを試す

上の `Models.cs` を次の内容に置き換えて再ビルドします。`Version` と `PartId`、および `KeyValuePair` 自体を信頼した場合でも、値が配列なら警告が出ます。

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

`Catalog` と `Entry` は無警告です。`BufferEntry` の配列と `Draft` のビルダーは書き換えられるため IMM001 になります。`OpenCatalog` はリスト自体が後から変わらないかを確認できないため IMM002 になります。

## 新しい型を既定で検査する

上の `Models.cs` を次の内容に置き換えてビルドします。モデルを追加するたびに `[Immutable]` を付けなくても、編集用の値を履歴に保存する誤りを検出できます。

```csharp
using System.Collections.Immutable;
using Model = Immutive.Immutability.ModelContracts;

[assembly: Model.ByDefault]

sealed record Line(int[] Quantities);                     // IMM001
[Model.Mutable] sealed record Draft(int[] Quantities);     // skipped
sealed record History(Draft Editor);                      // IMM001
sealed record Snapshot(ImmutableArray<int> Quantities);   // OK
sealed record Saved(Snapshot Value);                      // OK
```

`Line.Quantities` と `History.Editor` に至る経路が IMM001 で表示されます。`[Model.Mutable]` は編集用の型自体を検査対象から外します。その型を保持すると、`[AssumeImmutable]` を併記しても IMM001 が出ます。`[Immutable, Model.Mutable]` は矛盾するため型に IMM001 が出ます。履歴には編集時点の数量を `ImmutableArray.CreateRange(draft.Quantities)` でコピーして `Snapshot` を保存します。

- 対象はこのコンパイルのクラス・構造体・レコードです。入れ子の型は個別に判定します。partial の各部分を合わせて検査します。静的クラス、インターフェイス、列挙型、デリゲート、自動生成部分だけの型は既定の検査の起点になりません。
- 対象の型を他の型から参照する場合も中身を検査します。`[AssumeImmutable]` を付けてもこの検査は省略しません。外部アセンブリの型には既定指定を適用しません。別 DLL で `[Model.Mutable]` が付いた型を保持すると、利用側が信頼を宣言しても IMM001 が出ます。別 DLL の `[Immutable]` だけでは利用側の信頼の根拠になりません。
- アセンブリ属性を外すと、従来どおり `[Immutable]` を付けた型から検査します。警告をエラーにする設定は同じです。計算が時計などを読むかは Immutive.Purity で別に検査します。

## 導入時の注意

### 1.0.1 から更新する

1. `1.1.0` に更新し、既存コードをそのまま再ビルドします。既定指定を加えるまでは従来どおり `[Immutable]` から検査します。従来の名前空間に生成するのは `ImmutableAttribute` と `AssumeImmutableAttribute` です。利用側の同名の `Mutable` や `ImmutableByDefault` は新しい検査を指定しません。
2. 新しい検査を試すときは上の例のように新しい名前空間に別名を付けます。`Model` は任意です。別名が既に使われている場合は別の名前を選ぶか、`[assembly: global::Immutive.Immutability.ModelContracts.ByDefault]` と `[global::Immutive.Immutability.ModelContracts.Mutable]` を使います。`Line` と `History` だけに IMM001 が出ることを確認します。
3. 試用版 `1.1.0-alpha.1` から移行する場合は、Immutive の `[assembly: ImmutableByDefault]` を `[assembly: Model.ByDefault]` に、`[Mutable]` を `[Model.Mutable]` に変更します。別の同名属性があると古い表記でもビルドに成功することがあります。参照先を持つ構成では先に利用側の解析器を更新し、Purity と併用する場合は `1.0.0-beta.7` 以降を使ってください。1.0.1 に戻すときは両指定と別名を外します。

**複数プロジェクトの更新順**　最初に外部型の `AssumeImmutable` を確認し、変更できる値はコピーして保存します。旧 DLL に可変宣言がなく信頼を明示している場合、利用側だけを更新しても直接保持の警告は出ません。Purity を併用する場合は先に beta.7 以降へ更新します。次に DLL を参照する利用側で Immutability を 1.1.0 へ更新し、最後に依存 DLL を更新します。1.1.0-beta.1 の別名はそのまま使えます。旧解析器は新しい除外指定を認識できず、明示的に信頼した型の変更を見逃す場合があります。更新後は下書きを直接保存して IMM001 が出ること、コピーした値を保存すると消えることを確かめます。元に戻すときは逆順にします。

### 旧属性から移行する

生成器は利用側の `Immutive.Immutability` 名前空間に各属性を `internal` で定義します。旧試作のグローバル属性を残すと、`using Immutive.Immutability;` を追加しても `[Immutable]` が旧属性を指し、配列を見逃すことがあります。

1. 上の `OptedIn` の属性を `[global::Immutive.Immutability.ImmutableAttribute]` と書き、配列に IMM001 が出ることを確認します。
2. 旧属性の宣言を削除し、短い表記の `[Immutable]` に戻しても同じ診断が出ることを確認します。
3. `Items` を `ImmutableArray<int>` に変更すると警告が消えます。

### 他の Analyzer と併用する

同名の属性がスコープに入ると CS0104 が出ることがあります。その場合は完全修飾名を使います。Apex.Analyzers.Immutable 1.2.7 は同じ IMM001・IMM002 を別の意味で使うため、同一プロジェクトでの併用を避けてください。完全修飾名でも、同じファイルの両製品に同じ重大度設定が適用されます。`none` を指定すると両方の診断が消えます。

### ビルド環境を確認する

確認済みの対象は Linux と Windows での C# 14 のコマンドラインビルドです。.NET SDK 10.0.405（net10.0）と 11.0.101（net11.0）で検査しています。別途、C# 13 の例で Roslyn 4.14.0 は読み込みに成功し、4.13.0 は CS9057 で失敗しました。

C# 13 のサンプルを Visual Studio 2022 17.14（Windows、net8.0）と VS Code 1.151.1（Linux、C# 拡張 11.10.7、net10.0）で編集しました。保存前に配列へ変更すると IMM001、`IReadOnlyList<int>` に変更すると IMM002 が表示され、`ImmutableArray<int>` に戻すと消えました。他の IDE や拡張の組み合わせでは結果が異なる場合があります。

### v1 の契約と移行

1.0.1 からの指定は有効です。下の最後の 2 行は 1.1.0 から使えます。

| 生成される属性 | 有効な指定 | 効果 |
|---|---|---|
| `ImmutableAttribute()` | クラス、構造体（record を含む） | 宣言した型のフィールドを検査します。 |
| `AssumeImmutableAttribute()` | クラス、構造体、インターフェイス | 内部の状態について利用者が責任を持ちます。 |
| `AssumeImmutableAttribute(Type)` | アセンブリ | 指定した型をこのコンパイル内で信頼します。 |
| `ModelContracts.ByDefaultAttribute()` | アセンブリ | 対象の型を既定で検査します。 |
| `ModelContracts.MutableAttribute()` | クラス、構造体（record を含む） | 型自身の検査を除外します。保持先の検査は残ります。 |

上記の組み合わせを使ってください。例えばアセンブリに引数なしで指定しても信頼は付与されません。生成器と解析器のクラスは Roslyn が読み込みます。利用コードから直接呼び出す必要はありません。

1.0.0 の Alpha・Beta からはパッケージの版を更新して再ビルドします。4,096 個の型を数えた後で同じ型を短い経路から再訪しても、上限超過にはなりません。標準コレクションと同じ名前の未署名アセンブリは未確認になります。参照するライブラリの出所は別途確認してください。特に ValueCollections はアセンブリ名、メジャー版、型名で識別します。

遅延計算を使うときは `Lazy<T>` が保持する処理と外部状態を確認してください。たとえば構築後に変わる為替レートを読み込む場合、同じデータから常に同じ値を得られるとは限りません。値が確定した時点でスナップショットを保存する方が安全です。自動生成コードだけの宣言、診断を無効にしたビルド、任意の getter の動作は保証対象外です。partial 型では診断が表示されるように、手書きの宣言に `[Immutable]` を付けてください。
