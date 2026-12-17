# Immutive.ValueCollections

値の等価性を持ち、用途に応じて内部表現を選べる.NETのイミュータブルコレクションです。

[English](README.md) · [API契約](docs/ja/api.md) · [計算量とメモリ](docs/ja/complexity.md) · [ベンチマーク・競合比較](docs/ja/benchmarks.md) · [開発](docs/ja/development.md)

## クイックスタート

ルート名前空間は `Immutive.ValueCollections` です。パッケージには `netstandard2.0` と `net10.0` のアセットを含めます。CIでは.NET 10とnet48向けの利用コードを実行し、.NET Framework 4.7.2向けにもコンパイルします。net48の実行にはWindowsランナーにインストールされているFrameworkを使います。実行環境・コンパイラー・Analyzerの要件は[対応環境](docs/ja/compatibility.md)を参照してください。以下はC#のコレクション式を使う例です。古いコンパイラーではコンストラクターと配列を使います。

```csharp
using Immutive.ValueCollections;

// Compare contents across different list representations.
// 異なる内部表現のListを内容で比較する。
IValueList<int> a = [1, 2, 3];
IValueList<int> b = new ValueList<int>([1, 2, 3]);
if (!a.Equals(b) || a.GetHashCode() != b.GetHashCode())
    throw new InvalidOperationException("List equality failed.");

// Keep the key comparison policy across snapshots.
// スナップショット間でキーの比較規則を維持する。
var builder = new ValueDictionaryBuilder<string, int>(
    keyComparer: StringComparer.OrdinalIgnoreCase);
builder.Add("Peak", 120);
// Build preserves the builder for subsequent edits.
// Build後もBuilderを再編集できる。
var before = builder.Build();
builder["peak"] = 135;
var after = builder.Build();
if (before["peak"] != 120 || after["Peak"] != 135)
    throw new InvalidOperationException("Snapshot or comparer failed.");

Console.WriteLine("Immutive.ValueCollections quick start passed.");
```

実行できるサンプルは [examples/QuickStart](https://github.com/Immutive/ValueCollections/blob/main/examples/QuickStart/Program.cs) にあります。

追加の実行可能サンプルは[ソート順の列挙、Builderの移管、外部所有権、浮動小数点、架空のクロマトグラフィー処理](https://github.com/Immutive/ValueCollections/blob/main/examples/Recipes/Recipes.cs)です。CIではQuickStartと追加サンプルを実パッケージで実行します。

## コレクションの選択

| 用途 | インターフェース | 実装 |
|---|---|---|
| インデックスで参照する順序付きの値 | `IValueList<T>` | `ValueArray<T>`、`ValueList<T>` |
| 順序に依存しない集合 | `IValueSet<T>` | `ValueSet<T>`、`ValueHashSet<T>`、`ValueSortedSet<T>`、`ValueFrozenSet<T>` |
| ソート順で列挙する集合 | `IValueSortedSet<T>` | `ValueSortedSet<T>` |
| 順序に依存しないキーと値の対応 | `IValueDictionary<TKey,TValue>` | `ValueDictionary`、`ValueHashDictionary`、`ValueSortedDictionary`、`ValueSortedArrayDictionary`、`ValueFrozenDictionary` |
| キーのソート順で列挙する辞書 | `IValueSortedDictionary<TKey,TValue>` | `ValueSortedDictionary`、`ValueSortedArrayDictionary` |
| 挿入順序も値の一部となる辞書 | `IValueOrderedDictionary<TKey,TValue>` | `ValueOrderedDictionary<TKey,TValue>` |
| LIFO／FIFO | `IValueStack<T>`／`IValueQueue<T>` | `ValueStack<T>`／`ValueQueue<T>` |
| 両端への追加・削除 | `IValueDeque<T>` | `ValueDeque<T>` |
| キーごとに重複のない値を保持 | `IValueMultiMap<TKey,TValue>` | `ValueMultiMap<TKey,TValue>` |
| 優先度順、同じ優先度ではFIFO | `IValuePriorityQueue<TElement,TPriority>` | `ValuePriorityQueue<TElement,TPriority>` |

List、Set、Dictionary、OrderedDictionary、Stack、Queueのインターフェースは、対応する `System.Collections.Immutable.IImmutable*` を継承します。両方の辞書が `IImmutableDictionary` に対応し、順序付き辞書の値等価性には位置も含まれます。値の等価性には、コレクションの意味、内容、等価Comparerの参照同一性が含まれます。同じ内容の配列型Listとツリー型Listは等価になり得ますが、ListとQueueは別の値です。

`IValueSortedSet<T>` は `IValueSet<T>`、`IValueSortedDictionary<TKey,TValue>` は `IValueDictionary<TKey,TValue>` を継承します。`OrderingComparer` に従う昇順で列挙し、更新操作は対応するSortedインターフェースを返します。SortedとHashは、順序に依存しない同じ値等価性を使います。順序の契約と実装の選択は[Sortedの契約](docs/ja/api.md#sortedの契約)を参照してください。

インターフェース型の値は `Equals` または `object.Equals` で比較します。同梱Analyzerの **VC001** は、組み込みの `==`／`!=` が参照比較になる場合にエラーを報告します。参照同一性を比較する意図がある場合は `ReferenceEquals` を使います。**VC002** は不変更新結果の破棄、**VC003** はライブラリのメソッドによるスナップショットやBuilderの構築結果の破棄を検出します。いずれも既定でエラーです。戻り値を保持するか、意図的な破棄を明示します。[診断の詳細](docs/ja/package.md#analyzer)を参照してください。

### 利用パターンに応じた実装の選択

- 主に参照する信号配列やピーク一覧には、インデックス参照が定数時間の `ValueArray<T>` を第一候補とします。頻繁な編集や履歴の保持で配列全体のコピーが高コストになる場合は `ValueList<T>` を選びます。
- 履歴を保持するキー・値の編集には、変更していない木を共有する永続型 `ValueDictionary`／`ValueSet` が第一候補です。主に参照する単一のスナップショットでは、HashとFrozenも構築コストを含めて比較します。
- ソート順での列挙が必要な場合は、頻繁な編集にはSortedの木、位置参照が中心ならSortedArrayの辞書を検討します。挿入順そのものが値の一部になる場合はOrderedDictionaryを選びます。
- 複数の編集から1つのスナップショットを作る場合は、Builderと単一更新の繰り返しを比較します。キャッシュキーには安定した要素・Comparerの等価性が必要で、初回ハッシュは一般に全件を走査します。

これらは[計算量仕様](docs/ja/complexity.md)から導いた選択の起点であり、全条件での速度順位ではありません。代表的なデータ量、キー・Comparerのコスト、更新頻度、保持する履歴数を[ベンチマーク](docs/ja/benchmarks.md)で確認してください。

## 構築と更新

更新操作はイミュータブルなスナップショットを返すため、戻り値を保持します。Builderは繰り返しの編集に使い、構築済みスナップショットを変更しません。Builderは単一スレッド内で使用します。Comparerを保持した変換には `ToValue*` を使い、[計算量仕様](docs/ja/complexity.md)に基づいて実装を選択します。Builderによる効果は内部表現によって異なります。

List/Set/DictionaryのBuilderでは、`MoveToImmutable()`でスナップショットを返してBuilderを空にできます。hashテーブルと正確な長さの配列バッファーはコピーせずに移管します。外部で確保した配列・HashSet・Dictionaryは、[所有権を独占する契約](docs/ja/api.md#外部ストレージの所有権を移管する)を満たす場合に、明示的な`UnsafeMoveFrom(ref source)`で取り込めます。

イミュータブルなのはコレクションの構造です。格納した要素・キー・Comparerの等価性とハッシュ値は安定している必要があります。

NaNを含むデータを.NET Frameworkで扱う場合は、外部ハッシュテーブルを含め、最初の構築時から[専用の浮動小数点Comparer](docs/ja/api.md#浮動小数点の比較)を指定します。

## AIエージェント向けサポート

NuGetパッケージに `skills/immutive-valuecollections/SKILL.md` と参照資料を含めます。検出・導入方法は[パッケージとエージェントの利用](docs/ja/package.md)を参照してください。NuGetのrestoreだけで、すべてのエージェントにスキルが導入されるわけではありません。

## 開発

`python3 eng/validate.py` を実行します。対象を絞った検証とパッケージ検証は[開発手順](docs/ja/development.md)、開発方針は [AGENTS.md](https://github.com/Immutive/ValueCollections/blob/main/AGENTS.md) に記載しています。判断の経緯と残作業は [Issue #7](https://github.com/Immutive/ValueCollections/issues/7) で管理します。

## ライセンスと配布

[Apache-2.0](LICENSE)で提供し、著作権表示は[NOTICE](NOTICE)に記載しています。正式版は[NuGet.org](https://www.nuget.org/packages/Immutive.ValueCollections)から導入できます（`dotnet add package Immutive.ValueCollections`）。検証済みのバージョン付きアーカイブは[GitHub Releases](https://github.com/Immutive/ValueCollections/releases)でも配布します。両方式の[導入手順](docs/ja/package.md)を参照してください。開発用パッケージはCIのartifactから取得できます。
