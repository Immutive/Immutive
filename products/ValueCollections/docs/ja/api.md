# API契約

[English](../en/api.md) · [README](../../README.ja.md) · [計算量](complexity.md)

## .NET標準のイミュータブルインターフェース

| 値コレクションの契約 | 標準の契約 | 等価性を定義する単位 |
|---|---|---|
| `IValueList<T>` | `IImmutableList<T>` | 順序付きの要素 |
| `IValueSet<T>` | `IImmutableSet<T>`。.NET 10のアセットでは`IReadOnlySet<T>`も実装 | 順序に依存しない、重複のない要素 |
| `IValueSortedSet<T>` | `IValueSet<T>` を介して `IImmutableSet<T>` | Setと同じ等価性。ソート順で列挙 |
| `IValueDictionary<TKey,TValue>` | `IImmutableDictionary<TKey,TValue>` | 順序に依存しないキーと値の対応 |
| `IValueSortedDictionary<TKey,TValue>` | `IValueDictionary<TKey,TValue>` を介して `IImmutableDictionary<TKey,TValue>` | Dictionaryと同じ等価性。キーのソート順で列挙 |
| `IValueOrderedDictionary<TKey,TValue>` | `IImmutableDictionary<TKey,TValue>` | 挿入順を含むキーと値の対応 |
| `IValueStack<T>` | `IImmutableStack<T>` | 先頭から末尾に並ぶスタック要素 |
| `IValueQueue<T>` | `IImmutableQueue<T>` | 取り出し順のキュー要素 |

等価性を定義する単位ごとに `IEquatable<IValue...>` を提供し、Sortedインターフェースは基底のSet／Dictionaryの等価性契約を継承します。値インターフェースの更新メソッドは値インターフェースを返します。標準インターフェース経由では標準の型を返しますが、実体は同じ値コレクションです。

値インターフェースと標準インターフェースの操作は具象クラスが実装し、戻り値の型が異なる部分では明示的インターフェース実装を使います。標準操作を一通り使う場合は`IValueList<T>`や`IImmutableList<T>`などの型で保持してください。具象クラスにすべての操作が公開インスタンスメソッドとして存在するとは限りません。インターフェースは既定実装を持たないため、外部実装は比較方針や一括操作を含む値側・標準側の必須メンバーを提供します。[ターゲットごとの互換性](compatibility.md)も参照してください。

Listと順序を持たないDictionaryの一括操作は、具象クラスに対応するインスタンスメソッドがない場合にも使えるよう、拡張メソッドを提供します。インターフェースのメソッドと拡張メソッドは、同じ操作契約に従います。OrderedDictionaryの一括操作は、具象型と値インターフェースの両方から呼び出せます。

`IValueCollection<T>` はコレクション共通のマーカーであり、`IValueSequence<T>` はさらに要素の比較方針を公開します。どちらも異なる種類のコレクション同士の等価性を定義しません。組み込みのスナップショットはすべて参照型です。`default` はnull、`Empty` はnullではない空の値です。

## Sortedの契約

ソート順での列挙が必要な集合には `IValueSortedSet<T> : IValueSet<T>`、キーのソート順での列挙が必要な辞書には `IValueSortedDictionary<TKey,TValue> : IValueDictionary<TKey,TValue>` を使います。前者は `ValueSortedSet`、後者は `ValueSortedDictionary` と `ValueSortedArrayDictionary` が実装します。[各操作の計算量](complexity.md)は内部表現によって異なります。

`OrderingComparer` に従う昇順で列挙します。Comparerを逆順にすれば、自然順に対しては降順になります。辞書のペア、`Keys`、`Values` は同じキー順で列挙します。Sortedインターフェースで宣言した更新メンバーは、対応するSortedインターフェースを返し、順序Comparerと等価Comparerのインスタンスを保持します。基底の値インターフェースや標準インターフェース経由では、その基底型を返しますが、結果の実体はSortedの契約を保持します。汎用の辞書拡張 `Update`／`GetOrAdd` も `IValueDictionary` を返し、実体の内部表現を保持します。

`IValueSortedList` は提供しません。`IValueList` の任意位置への `Insert`、`SetItem`、末尾への追加は、ソート順を維持する挿入とは異なる操作契約です。.NETの [`SortedList<TKey,TValue>`](https://learn.microsoft.com/dotnet/api/system.collections.generic.sortedlist-2) は辞書です。配列によるコンパクトなソート済み辞書には、`IValueSortedDictionary` の実装である `ValueSortedArrayDictionary` を選択します。

## 等価性とハッシュ

- 等価性を比較する対象は、同じ型引数を持つ同じ意味のコレクションです。配列型とツリー型のList、各種のSet、各種のDictionaryは内部表現をまたいで比較できます。
- 等価な値は、等価Comparerのインスタンスが同一である必要があります。`ReferenceEquals` で判定し、辞書ではキーと値のComparerを個別に比較します。比較規則が同じに見えても、異なるComparerインスタンスは別の等価性の単位です。
- List、Stack、Queue、Deque、OrderedDictionaryは順序を含めて比較します。Setと通常のDictionaryでは順序を比較しません。
- Sorted Set／Dictionaryの順序Comparerは、内部表現と列挙順を決めます。等価性には含めません。SortedとHashは、内容が等価で等価Comparerのインスタンスが同一なら、値が等価となりハッシュ値も一致します。PriorityQueueでは取り出し動作を決めるため、順序Comparerの参照同一性も等価性に含めます。
- 契約を満たす実装では `object.Equals`、型付き `Equals`、`GetHashCode` が整合します。
- ハッシュ値はキャッシュされ、プロセス内で使用する値です。永続化や暗号学的ダイジェストには使用しません。
- 格納した要素・キー・Comparerの等価性とハッシュ値は安定している必要があります。構築時に要素オブジェクトを深くコピーしません。Comparerはイミュータブルかつスレッドセーフで、等価性とハッシュの規則を満たし、nullはnullとのみ等価、nullのハッシュは0とする必要があります。

インターフェース型の値には `Equals` を使います。同じ具象型の `==` 演算子は値を比較します。インターフェース、object、ジェネリック制約を通した組み込みの参照比較では、この演算子が呼ばれない場合があります。VC001は参照変換とboxingをたどり、外部のstructコレクションやそのNullable型を含め、静的に識別できるケースを検出します。

タプルの `==`／`!=` は要素ごとに演算子を選択するため、インターフェース型のコレクション要素では参照比較になる場合があります。VC001はネストしたタプルやNullableタプルを含めて、この比較も検出します。タプル全体をcastした場合も、標準変換で保持される要素の由来をたどります。タプル全体の値等価性には `object.Equals(leftTuple, rightTuple)` を使います。参照同一性を意図する場合は、コレクション要素を明示的に `ReferenceEquals` で比較します。

nullとの比較、明示的な `Equals`／`ReferenceEquals` 呼出し、ユーザー定義の等価演算子は許可します。ユーザー定義変換によってコレクション以外の値へ変わった場合は追跡を終了します。型情報を失ったobject変数やdynamicの中から、値の由来を復元する機能はありません。

## Comparerの選択

`ToValue*` は、対応する値コレクションからComparerのインスタンスを引き継ぎます。一部のComparerだけを明示した場合、指定したものだけを変更し、残りは引き継ぎます。省略可能でnull許容のComparer引数では、明示的なnullも省略と同じ意味です。引き継いだ比較規則を既定値へ変更する場合は、`EqualityComparer<T>.Default` を明示します。null不可の必須Comparer引数へnullを渡すと `ArgumentNullException` になり、null許容参照型の解析を有効にしたコードではコンパイラーの警告も出ます。等価性を変えると要素・キーが統合される場合があります。辞書で統合先の値が競合すると例外になります。

Sortedへの変換では、順序Comparerを明示しなければ、対応する `IValueSortedSet<T>`／`IValueSortedDictionary<TKey,TValue>` の `OrderingComparer` を引き継ぎます。外部実装も対象です。

コンストラクターの既定動作は次のとおりです。

| コンストラクター | Comparer省略時 | 明示的なnull |
|---|---|---|
| List、Array、Stack、Queue、Deque | 入力が `IValueSequence<T>` なら等価Comparerを引き継ぎ、それ以外は既定値 | 省略と同じ |
| Set、HashSet、FrozenSet | 既定の等価Comparer | 必須Comparerはnullを拒否 |
| Dictionary、HashDictionary、FrozenDictionary、OrderedDictionary | キーと値の既定等価Comparer | 必須のキーComparerはnullを拒否。省略可能な値Comparerは既定値 |
| SortedSet、SortedDictionary、SortedArrayDictionary | 既定の順序Comparerと等価Comparer | 必須の順序Comparerはnullを拒否。省略可能な等価Comparerは既定値 |
| MultiMapのフラットなキーと値の入力 | キーと値の既定等価Comparer | 省略と同じ |
| PriorityQueue | 入力が対応するPriorityQueueなら各Comparerを引き継ぎ、それ以外は既定値 | 省略と同じ |

内部表現を変え、Comparerを保持する用途には変換メソッドを使います。等価性を明示して構築する用途には、コンストラクターのComparer引数を使います。

Builderの省略可能なComparer引数も、nullを省略と同じように扱います。Sequence系Builderは `IValueSequence<T>`、SetのBuilderは `IValueSet<T>`、DictionaryのBuilderは `IValueDictionary<TKey,TValue>`、OrderedDictionaryのBuilderは `IValueOrderedDictionary<TKey,TValue>` から引き継ぎます。対応しない入力では既定値を使います。Sorted系Builderは、`IValueSortedSet<T>`／`IValueSortedDictionary<TKey,TValue>` の入力から順序Comparerも引き継ぎます。特殊なコレクションのスナップショットを受け取るBuilderは、入力のComparerを保持します。入力を持たないBuilderでは、省略可能な等価Comparerに既定値を使います。

Sorted系では安定した全順序が必要で、`Compare(x,y) == 0` と等価性の判定が一致しなければなりません。文字列の既定順序はOrdinalです。比較結果が0なのに等価ではない衝突を検出した場合は例外になりますが、任意のComparerのコードを網羅的に検証するわけではありません。既定以外の等価性を選ぶ場合は、整合する順序Comparerを明示してください。

### 浮動小数点の比較

`FloatingPointComparers`は、浮動小数点データ用の型付き等価Comparerを提供します。

| プロパティ | 要素型 |
|---|---|
| `Double` | `double` |
| `Single` | `float` |
| `NullableDouble` | `double?` |
| `NullableSingle` | `float?` |

各プロパティは同じComparerインスタンスを返します。NaNは符号やpayloadによらず等価となり、ハッシュ値も一致します。正負のゼロも等価です。それ以外の値はランタイムの数値等価性とハッシュに従います。Nullable用のComparerでは、nullは数値と区別し、ハッシュ値を0とします。比較と要素単位のハッシュ計算はO(1)です。ハッシュ値はコレクションのハッシュと同様に、プロセス内で使います。

コンストラクターの既定値は上の比較方針の表に従います。専用Comparerは`EqualityComparer<T>.Default`とは別のインスタンスなので、等価比較するコレクションには同じComparerを使ってください。object、タプル、アプリケーション独自型の内部に浮動小数点値を含む場合は、その型全体について契約を満たすComparerを指定します。

.NET Frameworkの標準ハッシュでは、数値の等価性が同じとみなすNaNのpayloadから異なるハッシュ値が得られる場合があります。このデータを扱う場合は、最初の構築時から専用Comparerを選択します。不整合な比較方針で構築済みのハッシュテーブルは、適合するComparerで再構築してから所有権を移管してください。

実行可能な[浮動小数点のサンプル](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/examples/Recipes/Recipes.cs)を参照してください。

所有権移管の前提条件も適用されます。実行環境の検証範囲は[対応環境](compatibility.md)を参照してください。

## Setの関係判定

集合の関係判定では、呼出し先の`ElementComparer`に従って入力を集合として扱い、等価な重複要素をまとめます。例えば`0, 1, 2`を含む集合は、列`0, 0, 1`の真の上位集合です。この契約はイミュータブル集合、標準インターフェース経由の呼出し、Set Builderに共通です。判定に必要な一時領域は[計算量とメモリ](complexity.md)を参照してください。

## Listの検索と削除

値コレクションの拡張メソッドが選ばれる静的型では、`list.Contains(item)`、`list.IndexOf(item)`、`list.Remove(item)` は保存された `ElementComparer` を使います。`ValueCollectionExtensions.Contains(list, item)` と明示して呼ぶこともできます。Builderの `Contains`、`IndexOf`、`Remove` も保存されたComparerを使います。

`equalityComparer` を受け取る標準操作では、nullは `EqualityComparer<T>.Default` を意味します。`IndexOf`、`LastIndexOf`、`Remove`、`Replace`、要素を指定する `RemoveRange` が対象です。保存されたComparerを使う場合は `list.ElementComparer` を渡します。`IEnumerable<T>` 経由ではLINQの既定比較が選ばれることがあるため、静的型とオーバーロードを確認してください。

検索に使うComparerを変えても、戻り値のスナップショットが保持する等価性は変わりません。`Replace` は対象がない場合に例外を送出します。要素を指定する `RemoveRange` は、入力の各要素について最初の一致を1件ずつ削除します。

## 検索失敗と例外

入力が未設定の場合と、明示的に空にした場合を区別できます。`default(ImmutableArray<int>)` を `ValueArray<int>` のコンストラクターや `ToValueArray()` に渡すと、比較器の指定にかかわらず構築時に `InvalidOperationException` が発生します。省略を許す場合は変換前に `IsDefault` を確認してください。`ImmutableArray<int>.Empty.ToValueArray()` は要素数0の値を返します。

- 標準Setの `TryGetValue` とDictionaryの `TryGetKey` は、格納されている代表値を返します。失敗時のout値は、標準契約どおり入力の代表値です。現在の共通実装はO(n)で走査します。
- Dictionaryの `TryGetValue` は、失敗時にfalseとnull/defaultになり得る値を返します。辞書のキーと優先度はnull不可です。
- 空コレクションの `Peek`、`Pop`、`Dequeue`、Dequeの削除は `InvalidOperationException` を送出します。Try拡張はfalseを返し、残りのコレクションとして元のスナップショットを返します。
- PriorityQueueのTry操作は `TryDequeue(out element, out priority, out remainder)` です。失敗時の要素・優先度はnull/defaultになり得ます。Booleanを確認してから使います。
- 一括操作の拡張メソッドは、空の入力でもnullのレシーバー・入力を検証します。
- Dictionaryの `Add` は、同じキーに等価な値がある場合は変更せず、競合する値の場合は例外を送出します。`SetItem` は追加または置換します。

通常の辞書で `ValueComparer` に `StringComparer.OrdinalIgnoreCase` を使うと、値 `"A"` と `"a"` は等価です。`"A"` を格納したキーに `SetItem`、`SetItems`、Builderのいずれかで `"a"` を代入しても、等価性だけではどちらの表記が残るかを判断できません。表示や出力で大文字と小文字を区別する場合は、値の比較に `StringComparer.Ordinal` を使うか、表示用の表記を別に保持してください。

## 特殊なコレクション

| 種類 | 契約 |
|---|---|
| Deque | 先頭から末尾の順序と両端の更新。List／Stack／Queueとは別の等価性 |
| OrderedDictionary | キーと値の対応に加えて挿入位置も値の一部 |
| MultiMap | 値が集合となる辞書。空のグループを保持せず、重複ペアを統合。`Count` はキー数、`PairCount` は重複を除いたペア数 |
| PriorityQueue | 最小優先度から取り出し、同じ優先度はFIFO。重複を保持し、取り出し順で列挙 |

OrderedDictionaryは `IImmutableDictionary<TKey,TValue>` を直接実装し、順序を含む独自の等価性契約を保持します。順序に依存しない `IValueDictionary<TKey,TValue>` は実装しません。`Add` と `AddRange` は新しいキーを入力順に末尾へ追加し、既存キーに等価な値がある場合は代表値と位置を保持します。`SetItem` と `SetItems` は既存キーの位置を保持し、新しいキーを末尾へ追加します。同じキーに複数の値を指定すると、値Comparerが等価と判定する場合を除き、後の値で更新します。`Remove` と `RemoveRange` は残存する要素の相対順序を保持します。標準操作の `Contains(pair)` はキーと値の両方のComparerを使い、`TryGetKey` は格納済みの代表キーを返します。

Deque、MultiMap、PriorityQueueには対応する.NET標準のイミュータブルインターフェースがないため、固有のイミュータブル操作と読み取り専用コレクションの契約を提供します。MultiMapの列挙はグループ化された `IValueSet<TValue>` を返しますが、構築時の入力はフラットなキーと値です。各グループは空ではなく、MultiMapと同一の `ValueComparer` インスタンスを使います。専用の `IValueMultiMap` 変換は、元の値型と両方のComparerを保持します。

`ValueMultiMapBuilder.Add`と`ValuePriorityQueueBuilder.Enqueue`は、件数が`Int32.MaxValue`を超える場合、内容を変更する前に`OverflowException`を送出します。MultiMapへの既存ペアの追加は、この上限でも内容を変えず正常に終了します。

等価な優先度は同じFIFOバケットに格納します。最初の優先度をバケットが空になるまで代表値として保持し、最初の要素を取り出した後も変更しません。コンストラクター、イミュータブル操作、一括操作、Builderで同じ規則を使います。`Peek` と列挙ではこの代表優先度を返すため、各入力の表記そのものとは異なる場合があります。バケットを新しく作る場合は、そのときの優先度を新しい代表値にします。

## グループの順序と出現数

キーごとに重複と順序を保持する場合は Lookup、重複を除く場合は MultiMap、キーを付けずに出現数を比較する場合は MultiSet を使います。

```csharp
string[] items = ["A1", "B2", "A1"];
var groups = items.ToValueLookup(x => x[0]);
ReadOnlySpan<string> group = groups['A'].AsSpan(); // ["A1", "A1"]
IValueMultiSet<string> bag = items.ToValueMultiSet();
int copies = bag.CountOf("A1"); // 2
```

- `IValueLookup<TKey,T>` は `ILookup<TKey,T>` を実装します。キーの列挙順は未規定で、等価性には影響しません。null キーにも対応し、欠損時は空のリストを返します。Remove は最初の一致を削除し、空になったグループを取り除きます。RemoveKey はグループ全体を削除します。
- `ValueLookup` の具象インデクサーは `ValueArray<T>` を返します。`AsSpan()` はコピーせずに現在のスナップショットを参照します。要素自体は深くコピーしません。更新時に対象グループをコピーします。
- 続けて追記する場合は `ValueLookupBuilder` を使います。最初の `Build()` では全グループをコピーし、その後の最初の追記で変更を記録する領域を確保します。2回目以降の `Build()` では変更したグループだけをコピーし、残りは前回のスナップショットと共有します。
- `IValueMultiSet<T>` の Count は総数、DistinctCount は種類数です。列挙順は未規定で、最初の代表値を出現数分繰り返します。Remove は1件だけ削除します。総数が Int32.MaxValue を超える追加は OverflowException になります。
- 両型とも比較器の参照同一性を等価性に含めます。キーは最初の表記を維持し、要素を射影する場合は既定で射影先の標準比較器を使います。外部実装は同一の比較器を指定した組み込み型にハッシュ計算を委譲できます。

## 同期・非同期の参照と一括処理

```csharp
ValueArray<int> samples = [2, 3, 5];
IValueList<int> list = samples;
if (list.TryGetSpan(out var view))
    Console.WriteLine(view[0]); // 2
ReadOnlyMemory<int> memory = samples.UnsafeAsMemory();
var squares = list.SelectToValueArray(x => x * x); // [4, 9, 25]
```

TryGetSpan は空を含む ValueArray で成功します。木構造の ValueList や外部実装では列挙せず false と空の Span を返します。await の前後で AsSpan を再取得するか、信頼できる読み取り専用の相手に限って UnsafeAsMemory の結果を渡せます。どちらもコピーしません。**MemoryMarshal などで内部配列を書き換えると、共有中の値、キャッシュ済みハッシュ、辞書の検索が壊れるおそれがあります。** 相手が書き換える可能性があれば ToArray でコピーしてください。

SelectToValueArray は入力順に一度だけ射影し、結果型の既定または指定した比較器を使います。ValueArray 入力では結果の長さを先に確定します。Lookup と MultiSet の Builder の AddRange は途中で列挙が失敗した場合も追加済みの要素を残します。

## JSON の往復（.NET 10）

```csharp
var options = new System.Text.Json.JsonSerializerOptions()
    .AddValueLists<int>()
    .AddValueMultiSets<int>()
    .AddValueLookups<string, int>();
IValueLookup<string, int> lookup = new[] { 1, 1, 2 }.ToValueLookup(_ => "A");
string json = System.Text.Json.JsonSerializer.Serialize(lookup, options);
var copy = System.Text.Json.JsonSerializer.Deserialize<IValueLookup<string, int>>(json, options);
Console.WriteLine(lookup.Equals(copy)); // True
```

型ごとに使用前に一度登録します。リストと MultiSet は配列、Lookup は `[["A",[1,1,2]]]` のようにグループ単位で保存します。空グループや重複キーは拒否します。IValueList は ValueArray に復元します。登録した型の比較器と異なるインスタンスでの書き込みは JsonException になります。比較器は保存されないため、読み手側も同じ規則で登録してください。異なる設定を常に検出できるわけではありません。キーや要素自体が JSON 往復後に等価であることも必要です。たとえば既定の byte[] は別インスタンスになるため等価にはなりません。

## 列挙

ジェネリック版と非ジェネリック版の列挙は、同じイミュータブルスナップショットを参照します。Sequence系は各コレクションで定めた順序、OrderedDictionaryは挿入順、Sorted系は順序Comparerに従います。順序を持たないSet／Dictionaryでは、内部表現をまたぐ共通の列挙順を保証しません。別々に取得した列挙子は、同じスナップショットを独立して列挙できます。

公開される列挙子の型は内部表現によって異なります。`MoveNext` がtrueを返した後に `Current` を読み、対応する列挙子は使用後に破棄してください。`Reset` や有効な位置の外での動作は、基になる列挙子に従います。Builderの列挙子は可変バッファーを参照し、更新によって無効になる場合があります。Builderを更新しながら安定した内容を列挙する場合は、先にスナップショットを構築します。

順序付き辞書とそのBuilderは、独自のstruct列挙子を公開します。最初の`MoveNext`が成功する前と列挙終了後は、ジェネリック版の`Current`が既定のペアを返し、非ジェネリック版の`Current`は`InvalidOperationException`になります。`IEnumerator.Reset`は開始前の位置へ戻します。既存値の置換を含むBuilderの編集後は、取得済み列挙子の`MoveNext`と`Reset`が無効になります。イミュータブルスナップショットの列挙子は、その後のBuilder編集から独立しています。

## Builderと外部実装

List、Set、Dictionary、OrderedDictionary、Stack、Queue、Deque、MultiMap、PriorityQueueの9種類にBuilderを提供します。List／Set／DictionaryのBuilderはストレージ列挙型で内部表現を選択できます。構築済みスナップショットは、その後のBuilder操作で変化しません。Builder自体は単一スレッド内で使用します。[Buildとメモリの計算量](complexity.md)を参照してください。

Listの `AddRange`／`InsertRange`、Dictionaryの `AddRange`／`SetItems`／`RemoveRange`、Setの `UnionWith`／`IntersectWith`／`ExceptWith`／`SymmetricExceptWith` は、有限の入力を編集前に確定します。Builder自身や、そのBuilderから作った有限のLINQの遅延入力も使用できます。入力の処理には `O(m)` の一時領域を使用します。列挙子や比較コールバックからBuilderを再入的に変更しないでください。バッファー内の入力を適用中にエラーが起きた場合、処理済みの変更すべてを取り消す保証はありません。

Sortedインターフェースの `ToBuilder()` は、外部実装を含めて `Sorted` ストレージを選択します。組み込みの `ValueSortedArrayDictionary` では `SortedArray` を保持します。

| Builder | `Build()` の戻り値の型 |
|---|---|
| ストレージを選択するList／Set／Dictionary | `IValueList<T>`／`IValueSet<T>`／`IValueDictionary<TKey,TValue>` |
| OrderedDictionary | `ValueOrderedDictionary<TKey,TValue>` |
| Stack／Queue／Deque | `ValueStack<T>`／`ValueQueue<T>`／`ValueDeque<T>` |
| MultiMap | `ValueMultiMap<TKey,TValue>` |
| PriorityQueue | `ValuePriorityQueue<TElement,TPriority>` |

`Build()` は内容とComparerを保持しますが、毎回異なるオブジェクトを返すことや、要素のディープコピーは保証しません。結果の比較には値の等価性を使います。ListのBuilderでは、具象型が必要な場合に `ToValueList()` と `ToValueArray()` も利用できます。

`ValueListBuilder`、`ValueSetBuilder`、`ValueDictionaryBuilder` は `MoveToImmutable()` も提供します。`Build()` と同じインターフェース型・選択した実装のスナップショットを返し、Builderを同じComparerの空の状態にします。Builderは直ちに再利用できます。その後の編集で、以前に構築したスナップショットと移管したスナップショットは変化しません。移管前に取得したビューや列挙子は使わず、空に戻ったBuilderから取得し直してください。

HashストレージはBuilderが所有するテーブルをコピーせずに移管します。ArrayストレージはImmutableArrayのBuilderを使い、件数と容量が一致する場合はバッファーを移管し、余剰容量がある場合は有効な要素をコピーします。それ以外のストレージは `Build()` と同様に凍結または再構築してからBuilderを空にします。実装によって費用が異なるため、[移管の計算量](complexity.md#所有権の移管)を確認してください。

外部実装は1つの等価性の単位を実装し、`object.Equals` と `GetHashCode` をオーバーライドして、同じ契約を満たす他実装とも比較できる必要があります。更新時もComparerの参照同一性とスナップショットを保持します。`ValueEquality` の順序付き比較ヘルパーでは、呼び出し側がコレクションの意味の一致を確認します。MultiMapとPriorityQueueは、同じ比較方針の組み込みスナップショットへ比較・ハッシュを委譲できます。マーカーインターフェースだけで、これらの規則が強制されるわけではありません。

## 外部ストレージの所有権を移管する

次のファクトリーメソッドは、標準の可変コレクションを要素・エントリーのコピーなしで、O(1)で取り込みます。

| ファクトリー | 入力型 | 比較方針 |
|---|---|---|
| `ValueArray<T>.UnsafeMoveFrom(ref source, comparer)` | `T[]` | 指定した要素Comparer。省略・nullの場合は既定値 |
| `ValueHashSet<T>.UnsafeMoveFrom(ref source)` | `HashSet<T>` | `source.Comparer`を保持 |
| `ValueHashDictionary<TKey,TValue>.UnsafeMoveFrom(ref source, valueComparer)` | `Dictionary<TKey,TValue>` | キーは`source.Comparer`を保持。値Comparerは指定値、省略・nullの場合は既定値 |

成功すると入力変数は空のインスタンスへ置き換わります。HashSet／Dictionaryの空インスタンスも元のComparerを保持します。入力がnullの場合は、引数名`source`の`ArgumentNullException`を送出します。移管先は元のテーブル容量も保持し、要素のディープコピーはしません。`List<T>`を直接移管するファクトリーはなく、通常の変換で独立したスナップショットを構築します。

実行可能な[外部ストレージ移管のサンプル](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/examples/Recipes/Recipes.cs)を参照してください。

**移管するストレージを、呼び出し側が独占して所有していることが前提です。** 移管後は、同じストレージを変更できる別の参照・Span・Memoryビューを使用せず、移管した配列をプールに返却しないでください。外部から変更するとスナップショットの不変性が壊れ、キャッシュ済みのハッシュや、他のコレクションのキーとしての利用も不整合になります。`ref`で1変数を空にしても、別の参照が存在しないことは保証されず、C#やVC001もすべての参照を検証しません。この前提を保証できない場合は、コピーするコンストラクターを使用します。ライブラリのBuilderの`MoveToImmutable()`では、この所有権を内部で管理します。
