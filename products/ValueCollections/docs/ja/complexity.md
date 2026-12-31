# 計算量とメモリ特性

[English](../en/complexity.md)

この文書は、現在の実装の漸近的なコストを定義します。格納方式はリンク先のソースコードで確認できる事実で、計算量はそのアルゴリズムから導出したものです。ベンチマークの実測値ではありません。このページでは、スループット、割り当てバイト数、実装間の性能が逆転する要素数を規定していません。実測方法と結果の解釈は[ベンチマークガイド](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/benchmarks/README.ja.md)を参照してください。

## 計算モデル

- `n` は現在の `Count` です。MultiMap ではキー数を表します。
- `m` は構築・一括操作に渡す入力数です。重複も数えます。
- `p` は MultiMap の `PairCount`、`g` は対象キーに属する値集合の要素数です。
- `b` は PriorityQueue の異なる優先度の数、`q` は対象優先度の FIFO キューの長さです。
- `u` はネイティブ Builder がスナップショットを確定するときに訪問する未凍結ノード数です。上限は現在の木のサイズです。`d` は MultiMap の編集対象グループ数です。
- `c` は確保済みバッファ容量です。表では `c = O(n)` とします。Builder や HashSet は削除後も大きな容量を保持できます。疎なハッシュテーブルの列挙・コピーが確保済みスロットを走査する場合、その部分の `n` は `c` に読み替えます。
- 空コレクションを含む式の `log n` は `log(n + 1)` と読みます。

等価比較、順序比較、ハッシュ計算、述語、通常の入力列挙を定数時間とします。文字列、入れ子のコレクション、独自 Comparer、低速な入力列挙やインデクサーには、それ自体のコストを加算してください。要素は値または参照としてコピーし、参照先オブジェクトを複製しません。メモリ量はコレクションの格納領域と一時バッファを対象とし、要素自身のメモリや GC の処理は含めません。

ハッシュテーブルの**期待計算量**は、ハッシュが十分に分散することを前提とします。衝突が集中すると単一検索は `O(n)` になります。任意の `m` 入力からのテーブル再構築には、衝突時の保守的な上界として `O(m²)` を用います。同じ Comparer のテーブルを直接コピーする経路は、これより高速になり得ます。永続ハッシュ木の検索・更新コストを `H(n)` と表し、期待 `O(log n)`、最悪 `O(n)` とします。外側の木が平衡でも、衝突バケット内の走査は必要です。

以下の更新欄は実際に内容が変わる場合です。既存要素の追加、存在しない要素の削除、等価な値への置換は、検索後に元のスナップショットを返すことがあります。`Count`、提供される型の `IsEmpty`、`Clear()` による空スナップショット取得は `O(1)` です。以前のスナップショットを保持している間は、その格納領域も残ります。格納領域欄は完成したスナップショットと更新時の追加領域を表し、初期構築では別途 `O(m)` の入力バッファを使う場合があります。

## シーケンス

| 実装とソース | `m` 要素からの構築 | 参照・検索 | 単一更新 | 格納領域と共有 |
| --- | --- | --- | --- | --- |
| [ValueArray](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueArray.cs) | `O(m)` | インデックス `O(1)`、値の検索 `O(n)` | 追加・挿入・置換・削除 `O(n)` | 連続領域 `O(n)`。変更時に `O(n)` 要素をコピー |
| [ValueList](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueList.cs) | 入力のインデックス参照・列挙が定数時間なら `O(m)` | インデックス `O(log n)`、値の検索 `O(n)` | 追加・挿入・置換・削除 `O(log n)` | 木のノード `O(n)`。変更経路の新規ノード `O(log n)` |
| [ValueStack](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueStack.cs) | `O(m)`。互換の Stack を渡すコンストラクターは `O(1)` で共有 | Peek `O(1)`、値の検索 `O(n)` | Push・Pop `O(1)` | 連結ノード `O(n)`。Push は 1 ノード追加、Pop は既存の末尾を返す |
| [ValueQueue](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueQueue.cs) | `O(m)` | Peek `O(1)`、値の検索 `O(n)` | Enqueue `O(1)`。Dequeue は単一の更新経路で償却 `O(1)`、最悪 `O(n)` | 2 本の永続 Stack。Enqueue の追加領域 `O(1)`、後方 Stack 反転時は最大 `O(n)` ノード追加 |
| [ValueDeque](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedCollections.cs) | 入力のインデックス参照・列挙が定数時間なら `O(m)` | 両端の Peek `O(log n)`、値の検索 `O(n)` | 両端への追加・削除 `O(log n)` | ImmutableList の木。変更経路の新規ノード `O(log n)` |

全件列挙は、この計算モデルでは `O(n)` です。Array と Stack の列挙状態は定数領域、木の列挙状態は最大 `O(log n)` 領域です。Queue の列挙は後方 Stack の反転キャッシュを初期化し、`O(n)` ノードを追加する場合があります。PriorityQueue 内の FIFO キューにも同じ性質があります。

Queue の償却計算量は、1 つのバージョンを順次更新する場合の評価です。過去のスナップショットから分岐すると、共有された後方 Stack を別々の Queue インスタンスで再度反転する場合があります。任意のバージョン木全体に対し、各更新の総コストが定数時間になる保証ではありません。同じ Queue インスタンスには、BCL が反転結果をキャッシュできます。[Queue 実装](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueQueue.cs)と末尾の BCL 資料を参照してください。

`ToValue*` は互換の既存インスタンスを `O(1)` で返す場合があります。すべてのコンストラクターや Comparer 明示指定の変換に同じ最適化があるとは限りません。対象オーバーロードは [ValueCollectionExtensions](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueCollectionExtensions.cs) と [SpecializedExtensions](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedBuilders.cs) にあります。

## Set

| 実装とソース | `m` 要素からの構築 | `Contains` | 単一追加・削除 | 格納領域と共有 |
| --- | --- | --- | --- | --- |
| [ValueSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSet.cs) | 期待 `O(m log m)`、衝突時上界 `O(m²)` | `H(n)` | `H(n)` | 永続ハッシュ木 `O(n)`。変更時の新規の木・バケット経路は `O(log n)` ノード |
| [ValueHashSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueHashSet.cs) | 期待 `O(m)`、衝突時上界 `O(m²)` | 期待 `O(1)`、最悪 `O(n)` | コピーで期待 `O(n)`。ハッシュ再構築・容量の条件を適用 | 非公開のハッシュテーブル。変更時にコピー。容量は生存要素数を上回る場合あり |
| [ValueSortedSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSortedSet.cs) | `O(m log m)` | `O(log n)` | `O(log n)` | ソート済み木 `O(n)`。変更経路の新規ノード `O(log n)` |
| [ValueFrozenSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueFrozenSet.cs) | 期待 `O(m)`、衝突時上界 `O(m²)` | 期待 `O(1)`、最悪 `O(n)` | 再構築で期待 `O(n)`、衝突時上界 `O(n²)` | Frozen 領域 `O(n)` と構築用バッファ。変更時に再構築 |

Frozen は参照を重視した格納方式です。実行時に選択する内部形式と構築処理は、要素型・Comparer・データに依存します。検索の漸近計算量だけでは、通常のハッシュ形式より高速だとは判断できません。

集合演算 `Union`・`Intersect`・`Except`・`SymmetricExcept` は入力列を消費します。永続ハッシュ・ソート済み出力の期待時間の安全な上界は `O((n + m) log(n + m))` です。衝突が集中するハッシュ処理は `O((n + m)²)` に達する場合があります。Hash/Frozen 出力は期待 `O(n + m)` のテーブル処理と `O(n + m)` の一時・出力領域を使い、同じ衝突時の条件が適用されます。

`ValueSortedSet` の `IsSubsetOf` などの関係判定は、保存した等価 Comparer で一時的な `HashSet<T>` を構築します。そのため、通常の要素検索が木を使っていても、関係判定は期待 `O(n + m)` 時間、最大 `O(n + m)` の一時領域を使います。一括操作の Builder も、一部の操作で入力や既存要素を配列に保存します。後述の値等価性 `Equals(IValueSet<T>)` とは別のアルゴリズムです。

既定の順序・等価比較を使う一部の組み込み型では、空でない集合の `SetEquals` は配列、標準の `List<T>`、遅延列を先頭から照合します。同じ順序で一致すると、木の列挙に必要な領域だけで済みます。既出の要素は最大32回まで木の位置から識別します。順序違いや多数の重複がある場合にも入力の列挙をやり直さず、照合した部分を元の木から補って一時ハッシュ表で判定します。この2種類以外の `ICollection<T>` や独自の比較規則では、最初からハッシュ表を使います。期待時間は `O(n + m)` です。既定の比較で木の順序と等価性の一致が分かる型は、`Add` で同じ木を二度探索する必要もありません。

一定の大きさ以上の集合で、整数や文字列などの既定の比較規則を使う場合、`ValueSortedSet.Overlaps` は最初の少数の候補を木で調べます。この範囲で候補が尽きるか一致すれば、消費した `k` 件に対して `O(k log n)` 時間で済み、集合全体をコピーしません。さらに候補が続く場合や独自の比較規則を使う場合は、一時ハッシュ表を使い、期待時間は `O(n + m)`、追加領域は `O(n)` です。入力は最大1回列挙し、最初の一致で止まります。

`ValueSet.IsProperSupersetOf`と`PersistentHash`のBuilderの同操作は、`ElementComparer`に従って入力の重複を遅延除去します。この操作で消費した`m`入力の一意な要素数を`r`とすると、ハッシュが十分に分散する場合は期待`O(m + r log n)`時間、`O(r)`の一時領域です。衝突時の保守的な時間上界は`O(mr + rn)`です。入力は最大1回列挙し、呼出し先の`n`要素全体はコピーしません。集合に含まれない要素を見つけた場合は途中で判定を終了できます。他のSet実装の関係判定は前述のアルゴリズムを使用します。

## Dictionary

| 実装とソース | `m` 件からの構築 | キー検索・位置参照 | 単一追加・置換・削除 | 格納領域と共有 |
| --- | --- | --- | --- | --- |
| [ValueDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueDictionary.cs) | 期待 `O(m log m)`、衝突時上界 `O(m²)` | `H(n)` | `H(n)` | 永続ハッシュ木 `O(n)`。変更経路の新規ノード `O(log n)` |
| [ValueHashDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueHashDictionary.cs) | 期待 `O(m)`、衝突時上界 `O(m²)` | 期待 `O(1)`、最悪 `O(n)` | コピーで期待 `O(n)`。直接コピー経路では再ハッシュを省略可能 | 非公開ハッシュテーブル。変更時の新規領域 `O(n)` |
| [ValueSortedDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSortedDictionary.cs) | `O(m log m)` | `O(log n)` | `O(log n)` | ソート済み木 `O(n)`。変更経路の新規ノード `O(log n)` |
| [ValueSortedArrayDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSortedArrayDictionary.cs) | 期待 `O(m log m)`。重複排除のハッシュ衝突時上界 `O(m²)` | キー `O(log n)`、`GetAt` `O(1)` | 上界 `O(n log n)` | キーと値のソート済み配列。変更時の新規領域 `O(n)` |
| [ValueFrozenDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueFrozenDictionary.cs) | 期待 `O(m)`、衝突時上界 `O(m²)` | 期待 `O(1)`、最悪 `O(n)` | 再構築で期待 `O(n)`、衝突時上界 `O(n²)` | Frozen テーブル。構築・更新時は一時ハッシュテーブルも使用 |
| [ValueOrderedDictionary](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueOrderedDictionary.cs) | 期待 `O(m)`、衝突時上界 `O(m²)` | キーは期待 `O(1)`、最悪 `O(n)`。`GetAt` は `O(1)` | コピーで期待 `O(n)`。挿入・削除は位置移動も実施 | 順序付きエントリ領域とハッシュ索引。変更時の新規領域 `O(n)` |

`ValueSortedArrayDictionary.Clone()` は `SortedList(IDictionary, IComparer)` を呼び、キーをコピーして再度ソートします。要素の位置移動自体が線形でも、内容が変わる単一更新の上界は `O(n log n)` です。コンストラクターはハッシュテーブルで重複排除した後、1 回ソートし、順に末尾追加します。[実装](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueSortedArrayDictionary.cs)と末尾の BCL コンストラクター資料が根拠です。

[ValueCollectionExtensions](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueCollectionExtensions.cs) の辞書一括操作は、組み込み実装に対してネイティブの永続操作または 1 つの Builder を使います。Hash/Frozen は各入力ごとのスナップショット全体コピーを避け、期待 `O(n + m)` のテーブル処理後に 1 回構築します。永続ハッシュは `O(m H(n + m))` に凍結処理を加えた上界、ソート済み木は `O(m log(n + m))` に凍結処理を加えた上界です。SortedArray 出力には最後の `O((n + m) log(n + m))` の構築が加わります。ハッシュ衝突時の条件と、`RemoveRange` の入力キー用バッファも適用されます。外部の `IValueDictionary` 実装には単一操作を反復するため、その更新コストに依存します。

整数や文字列などで既定の比較規則を使う場合、`ValueSortedDictionary` と `ValueSortedSet` は構築や追加の前に同じ木を探索する手間を省きます。`ValueSortedDictionary` と `ValueDictionaryBuilder` の5形式では、`TryGetValue` で値を取得する前の存在確認も省きます。ソート済みの文字列には序数順を使います。独自のキーや比較器を使う場合は、従来どおり比較の整合性を検査します。

同じ条件で、`SortedArray` の Builder は木が保証するキーの一意性を利用し、`Build()` 時に重複検査用のハッシュ表を作りません。出力配列は引き続き必要です。`ValueHashDictionary` の `SetItems` と `AddRange` は、空でない辞書の件数と比較器の参照が変わらなければ、内部で編集したコピーを結果に使います。元の辞書のコピーと入力のバッファは必要で、期待計算量は `O(n + m)` のままです。キーが増えた場合は確定時にもう一度コピーし、余分な容量を保持しないようにします。利用者が作った Builder の `Build()` は引き続き後続の編集から結果を隔離します。

`ValueOrderedDictionary.AddRange` と `SetItems` は、呼び出しごとに 1 回コピーしてから編集します。期待時間は `O(n + m)`、結果の格納領域は最大 `O(n + m)` です。既存キーの位置を保ち、新規キーを入力順で末尾に追加します。`RemoveRange` もコピーは 1 回ですが、削除に成功するたびに後続エントリを移動します。実際に削除したキーを `r <= min(n, m)` 件とすると、期待時間の上界は `O(n + m + rn)`、出力領域は `O(n)` です。継承した標準インターフェースも、組み込み型ではこれらの一括操作を呼びます。外部実装は、一括操作とその計算量を自身で定義します。挿入順付きと順序を持たない辞書の値等価性は別のドメインです。

順序付きストレージは、エントリのListと、キーから位置を求めるハッシュ索引を持ちます。途中への挿入・削除ではエントリを移動し、影響する位置を更新します。Builderの操作は期待`O(n)`で、キーのハッシュがすべて衝突する場合は`O(n²)`になり得ます。構築・コピーも衝突時の上界は`O(n²)`です。公開するstruct列挙子は追加領域`O(1)`でエントリを走査し、インターフェース経由の列挙ではboxingが発生する場合があります。

`ValueOrderedDictionary` と Builder は、列挙せずに取得できる入力件数を使って初期容量を確保します。選択した比較方針でキーと値が等しい重複ペアは受け入れて 1 件にまとめるため、最終的な `n` が `m` より大幅に少なくても、バッファ容量 `c = O(m)` を保持する場合があります。件数を取得できない入力は容量 0 から開始し、異なるキーの数に応じて拡張します。`ValueOrderedDictionaryBuilder.Build()` は現在の `Count` に基づいて容量を確保し、現在のエントリを独立したスナップショットにコピーします。Builder 自体の容量は維持されます。[容量選択の実装](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/OrderedMap.cs)を参照してください。 スナップショットの複製時にはエントリのリストと位置索引をそれぞれコピーします。単一挿入時には 1 件分の追加容量を確保します。

## MultiSet

入力件数を `m`、種類数を `d`、3回以上現れる種類数を `r` とすると、[ValueMultiSet](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueMultiSet.cs) は `O(d)` 件を保持します。`Create` と `ToValueMultiSet` は入力を1回だけ読みます。各種類の2回目までを木で数え、3回目以降は `O(r)` の一時ハッシュ表に集計して最後に種類ごとに1回だけ木へ反映します。ちょうど3回現れる種類が多いと、一時領域の負担が増えます。構築時間は期待 `O(m + d log(d + 1))`、衝突時の保守的な上界は `O(m²)` です。比較器が同じ具体型のスナップショットは `O(1)` で再利用します。

`Count` と `DistinctCount` は `O(1)` です。所属と出現回数の検索、単一更新、Builder への1件の追加は `H(d)` です。再利用可能な Builder は毎回木を更新するため、列挙が失敗しても追加済みの要素が残ります。

## MultiMap と PriorityQueue

どちらも [SpecializedCollections](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedCollections.cs) に実装しています。

| 実装 | 構築 | 参照 | 単一更新 | メモリ |
| --- | --- | --- | --- | --- |
| `ValueMultiMap<TKey,TValue>` | 期待上界 `O(m log m)`、衝突時上界 `O(m²)` | キー検索 `H(n)`、キーと値の組の検索 `H(n) + H(g)` | 組の追加・削除 `H(n) + H(g)`、キー全体の削除 `H(n)` | 外側・内側の永続木で `O(n + p)`。未変更グループと経路を共有 |
| `ValuePriorityQueue<TElement,TPriority>` | `O(m log(b + 1))`。互換の具体型は `O(1)` で共有可能 | Peek `O(log(b + 1))`、全件列挙 `O(n + b)` | Enqueue `O(log(b + 1))`。Dequeue は単一路径で償却 `O(log(b + 1))`、最悪 `O(log(b + 1) + q)` | 優先度のソート済み木と FIFO ノードで `O(n + b)`。外側の変更経路と対象キューの更新・反転領域を追加 |

MultiMap のコンストラクターは平坦な入力ペアをグループ化し、値集合を作ってから外側の辞書を凍結します。`Count` と `PairCount` は保存値または直接取得できる値で、参照は `O(1)` です。キー全体の削除では、そのキーの値を列挙しません。具体型への変更のない `ToValueMultiMap()` は `O(1)` で元のインスタンスを返し、Comparer を変更する場合は `p` ペアを平坦化して再構築します。

グループ化された`IValueMultiMap`の入力は、複数キーでイミュータブルな値集合を共有できます。`PairCount`はキーと値の組ごとに数えるため、論理的なペア数は物理的に保持する値ノード数より大幅に大きくなる場合があります。Builderとそのスナップショットは未変更のグループの共有を保持し、件数の上限は論理的なペア数で判定します。

PriorityQueue の内部構造は、優先度をキーにしたソート済み辞書と FIFO キューです。最小優先度の取得には木の列挙開始を使います。同じ優先度の要素は FIFO 順を保ちます。各バケットのキュー反転には `ValueQueue` と同じ、単一更新経路と分岐の条件が適用されます。

## Builder とスナップショット構築

実装: [Builders.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/Builders.cs)、[SpecializedBuilders.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedBuilders.cs)。

ネイティブの木構造 Builder は、互換の不変ルートから作成するときにそのルートを共有します。未凍結の専有ノードは直接編集でき、過去のスナップショットと共有する経路はコピーします。`Build()` は未凍結領域を `O(u + 1)` 時間で確定し、空でない木全体が変更済みなら最大 `O(n)` です。その後、編集せずに再度 Build すると凍結済みルートを `O(1)` で再利用できますが、ValueCollection のラッパーは新規になる場合があります。編集後のすべての Build が定数時間という意味ではありません。

履歴を64回の編集ごとに残す場合は、`ValueListStorage.Persistent` の `ValueListBuilder<T>` を1つ使い、インデックスで各要素を書き換えて保存時に `ToValueList()` を呼びます。その後の編集は保存済みの版に影響しません。小さなバッファを時々保存する場合は、保存時に配列をコピーする方が割当が少ないこともあります。実際の保存間隔で比較してください。

| Builder・格納方式 | 同じ形式のスナップショットからの作成 | 可変操作 | `Build()` |
| --- | --- | --- | --- |
| `ValueListBuilder` / `Persistent` | `ValueList` から `O(1)` | インデックス・単一編集 `O(log n)`、値検索 `O(n)` | ネイティブ凍結 `O(u + 1)` |
| `ValueListBuilder` / `Array` | コピー `O(n)` | インデックス・置換 `O(1)`、末尾追加は償却 `O(1)`、途中挿入・削除 `O(n)` | 毎回コピー `O(n)` |
| `ValueSetBuilder` / `PersistentHash` | Comparer が同一なら `O(1)` | 検索・追加・削除 `H(n)` | ネイティブ凍結 `O(u + 1)` |
| `ValueSetBuilder` / `Sorted` | 方針が一致すれば `O(1)` | 検索・追加・削除 `O(log n)` | ネイティブ凍結 `O(u + 1)` |
| `ValueSetBuilder` / `Hash`・`Frozen` | 期待 `O(n)` | 検索・追加・削除は期待 `O(1)`。拡張・衝突で線形になる場合あり | ハッシュコピーまたは Frozen 再構築。毎回期待 `O(n)` |
| `ValueDictionaryBuilder` / `PersistentHash`・`Sorted` | 形式・方針が一致すれば `O(1)` | キー操作 `H(n)` / `O(log n)` | ネイティブ凍結 `O(u + 1)` |
| `ValueDictionaryBuilder` / `Hash`・`Frozen` | コピー・構築で期待 `O(n)` | キー操作は期待 `O(1)`。拡張・衝突で線形になる場合あり | ハッシュコピーまたは Frozen 再構築。毎回期待 `O(n)` |
| `ValueDictionaryBuilder` / `SortedArray` | SortedArray から `O(n log n)` | 編集用にはソート済み木を使用。キー操作 `O(log n)` | 木を順に列挙し、再ソートせず末尾に追加。既知の比較規則なら `O(n log n)`。他の規則ではキーの等価性も検査し、期待 `O(n log n)`、ハッシュ衝突時の上界 `O(n²)` |
| `ValueOrderedDictionaryBuilder` | 期待 `O(n)` | キー検索・追加・置換は期待 `O(1)`。途中挿入・削除 `O(n)` | 全体構築で期待 `O(n)` |
| `ValueStackBuilder` | バッファ・反転処理 `O(n)` | Peek・Pop `O(1)`。Push は償却 `O(1)`、容量拡張時 `O(n)` | **`O(n)`**。一時配列にコピーし、永続 Stack のノードを構築 |
| `ValueQueueBuilder` | コピー `O(n)` | Peek・Dequeue `O(1)`。Enqueue は償却 `O(1)`、容量拡張時 `O(n)` | 永続 Queue の構築 `O(n)` |
| `ValueDequeBuilder` | `ValueDeque` から `O(1)` | 両端への挿入・削除 `O(log n)` | ネイティブ凍結 `O(u + 1)` |
| `ValueMultiMapBuilder` | `ValueMultiMap` から `O(1)` | グループの初回編集は外側の検索を追加。内側操作 `H(g)`。編集グループを記録 | 編集グループを凍結して外側を更新。下記参照 |
| `ValuePriorityQueueBuilder` | `ValuePriorityQueue` から `O(1)` | 外側操作 `O(log(b + 1))`。FIFO の Dequeue は `q` ノード反転の場合あり | 外側の木を凍結。既存 FIFO スナップショットは再利用 |

別の形式・Comparer から Builder を作る場合は、入力の列挙と再構築が必要になることがあります。Hash/Frozen/Ordered の行には、各コンストラクターと同じハッシュ衝突時の条件が適用されます。可変バッファは削除後も容量を保持できます。Build は Builder を無効にせず、後続の編集も以前のスナップショットを変更しません。

ListのArray Builderは`ImmutableArray<T>.Builder`を使い、列挙せずに取得できる入力件数で容量を確保します。`ValueArray<T>`からは1回のコピーで作成します。`Build()`と`ToValueArray()`は有効な要素を独立した配列へコピーします。Array Builderの`RemoveAll`は有効な要素を1回走査して前方へ詰め、時間`O(n)`、一時領域`O(1)`を使用します。範囲削除と述語による削除では、空いたスロットの参照を消去し、容量は保持します。Hash/FrozenのSet Builderは、同じComparerの`ValueHashSet<T>`をネイティブのテーブルコピーで作成し、その経路では要素ごとの挿入を省略します。

List Builderの `AddRange`／`InsertRange`、Dictionary Builderの `AddRange`／`SetItems`／`RemoveRange`、Set Builderの4種類の破壊的集合演算は、有限の入力を編集前にバッファーへ保存します。Builder自身や自身の遅延入力を使っても、列挙中に入力元を変えないためです。各呼び出しには、内部表現に応じた編集コストに加えて、入力処理の時間と一時領域 `O(m)` が必要です。Sorted Setの積集合・差集合では、さらに所属判定用の集合や現在要素のバッファーを確保する場合があります。これらのBuilderを使うイミュータブルな一括操作にも、同じ入力バッファーのコストがかかります。

`ValueMultiMapBuilder` の Build は、編集した `d` グループの内側の凍結、約 `d` 回の外側更新、外側の凍結を含みます。旧グループと新グループの要素数が同じ場合には、置換時に値集合の等価比較も呼ぶ場合があります。したがって `O(1 + u + d H(n + d))` **にそのグループ等価比較のコストを加えた評価**になり、単純な `O(d)` や追加ペア数だけでは評価できません。存在しない値の削除で作成した空グループも、次の Build までは編集テーブルに残る場合があります。

## 所有権の移管

`ValueArray<T>`、`ValueHashSet<T>`、`ValueHashDictionary<TKey,TValue>`の`UnsafeMoveFrom(ref source)`は、**時間・追加領域ともO(1)**です。既存の配列・テーブルを保持し、Valueラッパーと必要な空の置換先を確保して、入力変数を置き換えます。要素の列挙・hash計算・等価比較・容量縮小・コピーはしません。移管先は元の容量`c`全体を保持するため、有効件数より大きな領域が残る場合があります。疎なhashテーブルの列挙・コピーは削除済みのスロットも走査することがあるため、現在の件数だけで`O(n)`とせず、`O(c)`の上界を使います。[入力ストレージを独占して所有すること](api.md#外部ストレージの所有権を移管する)が前提です。

List/Set/Dictionary Builderの`MoveToImmutable()`は、選択した実装のスナップショットを返し、Builderを同じComparerの空の状態にします。

| Builderのストレージ | 時間と追加領域 | 結果のストレージ |
|---|---|---|
| List `Array`、件数と容量が一致 | 移管・ラッパーで`O(1)` | 既存の正確な長さのバッファー |
| List `Array`、余剰容量あり | コピー・新規配列で`O(n)` | 有効件数分の配列。Builderは旧バッファーを解放 |
| Set / Dictionary `Hash` | 移管・ラッパー・空の置換先で`O(1)` | 余剰容量も含む既存テーブル |
| 永続hash木 / List木 / Sorted木 | `Build()`の費用と、ルート消去`O(1)` | 凍結した木と共有領域 |
| Dictionary `SortedArray` | `Build()`の費用と、編集用の木の消去`O(1)` | 新規のソート済み配列 |
| Set / Dictionary `Frozen` | `Build()`の費用と、最大`O(c)`の可変テーブル消去 | 新規のFrozenストレージ |

ListのArray経路はBCLの`DrainToImmutable()`を使用するため、余剰容量がある場合はコピーし、容量不一致の例外にはしません。要素オブジェクトのディープコピーはしません。以前に構築したスナップショットは保持され、後続の編集は空に戻ったBuilderの独立したストレージを使います。外部の配列・テーブルやBuilder自体の構築費用は別に必要です。構築全体を比較するときは、それらも含めて測定します。

## 標準インターフェースと List の共通実装

標準インターフェースへの接続は [Interfaces.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/Interfaces.cs)、[ImmutableLookupOperations.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ImmutableLookupOperations.cs)、[ImmutableListOperations.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ImmutableListOperations.cs) にあります。

| API | 現在のアルゴリズムと計算量 |
| --- | --- |
| 標準 Set の `TryGetValue` | 保存された代表要素を返すため線形走査。Hash/Frozen を含め `O(n)` |
| 標準 Dictionary の `TryGetKey` | 保存された代表キーを返すため線形走査。Hash/Frozen・挿入順付き Dictionary を含め `O(n)` |
| ValueSequence の `Contains`、ValueList の 1 引数 `IndexOf` | 保存した `ElementComparer` で線形検索。`O(n)` |
| 範囲・Comparer 指定の標準 List `IndexOf` / `LastIndexOf` | 先頭から対象範囲まで列挙。最悪 `O(n)`。末尾付近の狭い範囲でも `O(count)` とは限らない |
| 標準 List `Remove(value, comparer)` / `Replace` | 線形検索と、格納方式に応じた 1 回の削除・置換 |
| 標準 List `RemoveAll` | 残す要素をバッファに保存し、変更時は再構築。組み込み List では時間・一時領域とも `O(n)` |
| 標準 List `RemoveRange(items, comparer)` | `List<T>` にコピーし、各入力につき 1 件検索・削除して再構築。時間 `O(nm + n)`、一時領域 `O(n)` |

ValueSequence の便利操作で使う保存 Comparer は、標準 List 操作の契約を変更しません。標準操作の Comparer に `null` を渡す場合は `EqualityComparer<T>.Default` を使います。

`AddRange`・`InsertRange`・インデックス指定 `RemoveRange` は、`ValueArray` と `ValueList` ではネイティブ操作へ委譲します。Array は一括でコピーするため、`m` 要素の追加・挿入は `O(n + m)`、範囲削除は `O(n)` です。木の追加・挿入は範囲用の部分木を構築して再平衡化し、入力インデックス参照が定数時間なら、保守的な上界は `O((m + 1) log(n + m + 1))` です。`m` 要素のインデックス範囲削除はネイティブ削除の反復で、上界 `O(m log n)` です。未変更の木の領域は共有します。外部の `IValueList` では単一操作を入力・削除要素ごとに反復するため、時間とメモリ割り当てはその実装に依存します。

## 等価比較とハッシュ

アルゴリズム: [ValueEquality.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/ValueEquality.cs)、[HashCache.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/HashCache.cs)、[SpecializedCollections.cs](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/src/Immutive.ValueCollections/SpecializedCollections.cs)。

Comparer の参照同一性と意味上のコレクション種別は定数時間で確認します。要素数や比較方針の不一致なら、その時点で不一致にできます。一部の実装には参照・内部格納領域の同一性を使う省略経路があります。一般の異なるスナップショット同士には次のコストがかかります。

| 等価比較の対象 | メタデータ確認後のコスト |
| --- | --- |
| List/Array、Stack、Queue、Deque | 順序付き比較 `O(n)`。Stack は共通の末尾で終了可能 |
| 順序を持たない Set | 左側を列挙し、**右側**の `Contains` を呼ぶ。`O(n L_right(n))` |
| 順序を持たない Dictionary | 左側を列挙し、**右側**の `TryGetValue` を呼ぶ。`O(n L_right(n))` と値比較 |
| 挿入順を持つ Dictionary | 順序に沿うペア比較 `O(n)` |
| MultiMap | 右側のキー検索と対応する値集合の比較。組み込み永続形式では期待上界 `O(n log n + p log p)`、衝突時上界 `O(n² + p²)` |
| PriorityQueue | 順序に沿う要素・優先度比較 `O(n + b)` |

`L_right` は右側の実装の検索コストです。同じ Set/Dictionary の内容でも、右側が Hash/Frozen なら期待 `O(n)`、永続ハッシュ木・ソート済み形式なら `O(n log n)` になる場合があります。同じソート済み具象型かつ OrderingComparer のインスタンスが同一の場合は、ソート順に要素を比較するため `O(n)` です。OrderingComparer またはストレージ形式が異なる場合は検索による比較を使用します。衝突が集中するハッシュ検索では二次時間になる場合があります。等価性の真偽は対称ですが、実行コストは対称とは限りません。外部のインターフェース実装には、その列挙・検索コストを適用します。

インスタンスの最初の `GetHashCode()` は、通常のコレクションで `O(n)`、MultiMap で `O(n + p)`、PriorityQueue で `O(n + b)` です。内容を列挙し、MultiMap は内側の集合で計算済みのハッシュを再利用できます。計算完了後はスナップショットごとにキャッシュし、後続呼び出しは `O(1)` です。複数スレッドによる初回呼び出しでは計算が重複する場合があります。Queue の反転キャッシュを初期化する場合もあるため、初回ハッシュが常に割り当てなしとは限りません。新しいスナップショットのハッシュを差分更新する保証はありません。

公開ヘルパー `ValueEquality.*Hash` は呼び出しごとに再計算します。ハッシュのキャッシュによって、一般の等価比較が定数時間になるわけではありません。ハッシュはプロセス内の値であり、要素・Comparer の安定した動作を必要とします。永続識別子には使用できません。

## 測定対象の選び方

以下は計算モデルから導いた判断材料であり、実測による順位や要素数のしきい値ではありません。

| 利用パターン | 有用な比較 |
| --- | --- |
| 1 回構築し、主に参照する | 直接構築と入力付き Builder、Array・Hash・Frozen の検索と定常時の格納量を比較します。Frozen の参照向けの構造にも構築コストがあります。 |
| 多数の編集後に 1 つのスナップショットを作る | Builder の作成・編集・Build 全体と単一更新反復を比較します。コピー型テーブルの Builder は編集ごとの全体コピーを省けますが、入力が既にある場合は直接構築のほうが低コストの場合もあります。 |
| 頻繁にスナップショットを作る、過去の版を保持する | 永続木と配列・テーブルのコピーを比較し、実際に参照を保持する版のメモリを測ります。毎回 Build する場合は、木でも過去の版と共有する編集経路をコピーします。 |
| 等価比較を繰り返す、コレクションを辞書キーにする | 独立した等しいスナップショットの比較と、実際の初回／キャッシュ済みインスタンスハッシュを分けて測ります。ハッシュのキャッシュは一般の等価比較をキャッシュしません。 |

おおむね一定の正の要素数 `n` で、内容の変わった `k` 個のスナップショットを保持するとします。経路コピーを行う永続木の格納量は `O(n + k log n)` に抑えられますが、配列・テーブルを全体コピーする形式では、前述の容量条件のもとで `O(kn)` を要する場合があります。これは到達可能な格納領域であり、編集中の総割り当て量やピークメモリではありません。要素自身のオブジェクトは、アプリケーションで置き換えない限り参照を共有します。[保持メモリの測定](https://github.com/Immutive/Immutive/blob/main/products/ValueCollections/benchmarks/README.ja.md#初回処理とメモリ)では、マネージドヒープの推定値と BenchmarkDotNet の操作当たり割り当て量を分けて報告します。

## 委譲先 BCL の根拠

次の短い原文は、委譲先の動作を確認するためのものです。上記の計算量は、これらとリポジトリ内の実装を合わせて導出しています。

- [ImmutableQueue のソース](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableQueue_1.cs.html): `_backwardsReversed ??= _backwards.Reverse();`。インスタンスごとの反転キャッシュです。[列挙子](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableQueue_1.Enumerator.cs.html)も `BackwardsReversed` にアクセスします。
- [SortedList コンストラクターの資料](https://learn.microsoft.com/en-us/dotnet/api/system.collections.generic.sortedlist-2.-ctor?view=net-10.0): キーについて “sorted once”、処理量について “O(`n` log `n`) operation” と記載しています。
- [ImmutableHashSet のバケット実装](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableHashSet_1.HashBucket.cs.html): `_additionalElements.IndexOf(value, valueComparer)` を使用します。[ImmutableDictionary のバケット実装](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableDictionary_2.HashBucket.cs.html)も衝突した要素を検索します。
- [ImmutableList のソース](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableList_1.cs.html): インデックス範囲の削除は `result = result.RemoveAt(index);` をループ内で呼びます。[ノード実装](https://source.dot.net/System.Collections.Immutable/System/Collections/Immutable/ImmutableList_1.Node.cs.html)が平衡な範囲構築と凍結処理を提供します。
