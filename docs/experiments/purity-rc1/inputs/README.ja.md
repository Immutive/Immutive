# [#528](https://github.com/Immutive/Immutive/issues/528)　入力から取り出す値を限定する

## 対象と判定基準

beta.9 の main で通常メソッド1,969件のうち引数に関する最初の診断は905件。引数の型だけで許可せず、既存のソースを調べて次の例を選んだ。

- StructuralView の `CatalogPlan<TSource>.Qualify(FieldReference)` と `DirectMember(FieldReference)` は、別の静的ヘルパーに渡した後で get 専用のプロパティから文字列を取り出す。直接読み取る値だけを検査する規則では、前者が `NamespacePrefix(reference.CatalogId)` を呼ぶ地点で止まっていた。
- `StructureReportValue<T>` の Text、Unavailable、Error は型引数に依存しない文字列だけを返し、受け取った CultureInfo を読まない。同じ型の Value は T の表示処理に依存するため一括では認めない。
- `PathSegment.Member.Equals` は引数と自身の文字列を `StringComparer.Ordinal` で比較する。引数の getter と比較器の取得元を確認する。現在のカルチャーに依存する比較、別の getter が返す比較器、ハッシュ値の計算は保証しない。
- `TypedElements<T>.MemberComparison.MemberIndex` は読み取り専用の整数列を参照する。引数の一部を読まなくても、範囲外の添字や初期化されていない配列による例外の可能性は別に評価する。

検査結果が PURE003 のまま、最初の診断だけが変わる場合を成功に加えない。PURE002 は例外を伴う可能性があり、全入力で必ず結果を返す保証を示さない。

## 比較手順

製品の tests/Field で同じチェックアウト、同じ Roslyn、2種類のパッケージを使って2回測定した JSON を渡す。最初の引数は beta.9 の結果、次の引数は比較対象の結果。

```sh
python3 -B compare.py "$before" "$after"
```

比較ファイルでは最初の理由ごとに対象を固定して最終診断と未確認の内訳を表示し、最後に診断 ID が変わった全メソッドを出力する。複数の原因のあるメソッドで、最初に表示された理由の数と、1件の変更だけで検証できる見込みのある件数は一致しない。

## 分離検証

通常メソッドの入力を固定するために beta.9 の検証時のソースを使った。テストは `tests/Contracts/ProjectionExpansion.cs` のソースを Roslyn でコンパイルし、コンパイラエラーまたは Generator エラーがないことを先に確認する。診断は件数と ID を比較し、ヘルパー内の時計読み取り等では位置も照合する。

1. SDK 11.0.101、net10.0 の Contracts で beta.9 のパッケージから取り出した Analyzer を使うと、最初の `generic owner with an independent slot` で `Text.Display` に PURE003 が出た。新しい動作の期待値は診断なし。
2. 最初の実装では `new(...)` の対象型が明確でも Roslyn が暗黙変換のノードを挿入するため、`empty allocation and stored comparer` で PURE003 のままだった。代入先と生成型が一致し、ユーザー定義変換がない場合に限りこのノードを外した。
3. net10.0（Roslyn 4.14）で追加40件、既存 Members 63件、Receivers 50件、TypeInitialization 46件が通った。分離したテストであり、他の変更を組み込んだ全テストの結果はリリース検証を参照。

静的初期化では `ImmutableArray<T>.Empty` などの既知の空コレクション、`EqualityComparer<T>.Default` と定数を、同じ sealed 型の読み取り専用フィールドか get 専用自動プロパティに格納する場合を対象にした。暗黙の型初期化全体を調べる。インスタンス初期化子、明示的なコンストラクター連鎖、デストラクター、比較器の実行、ほかの副作用を伴う文があると未知のまま。確かめたのは初期化時の格納までで、キャッシュした参照の読み出しや比較器の呼び出しには個別の根拠が必要。

### 先行測定

[isolated.txt](isolated.txt) は beta.9 の検証対象と同じ入力に対し、引数、receiver、型初期化の初期実装に絞った分離実験。上記の対象型を省略した new の修正前で、他の改善は入っていない。Field のメソッド識別子にはプロジェクトも含め、共有ソースを別アセンブリで評価した結果を混同しない。

- 引数905件のうち診断なしに変わったのは1件、PURE002 に変わったのは2件。902件は未確認のままで、うち1件は別の診断理由が判明しただけ。
- receiver 276件は診断なしが3件、PURE002 が1件増え、272件は未確認。
- 型初期化454件にはこの時点で改善がなかった。全体の PURE003 減少は7件。Field の時計変更17件、GUID 変更17件、可変状態17件、間接呼び出し17件を検出した。

### 初期化の修正後

[measured.txt](measured.txt) は上の分離実験で対象型を省略した new の処理を直してから再測定した結果。全1,969件とすべてのソースのハッシュ、Roslyn 5.12.0.0、.NET 11.0.1 の一致を比較時に確認した。配布用パッケージでの統合検証とは別に、beta.9 にこの実験の変更を加えた Analyzer DLL だけを差し替えた。時計、GUID、可変状態、間接呼び出しの対照は各17件を検出した。

|最初の理由|beta.9 で該当|修正後も同じ理由|別の理由で未確認|PURE002|診断なし|
|---|---:|---:|---:|---:|---:|
|引数|905|901|1|2|1|
|receiver|276|272|0|1|3|
|型初期化|454|355|99|0|0|

静的初期化が最初の要因だった99件で次の要因が見えるようになった。ValueSet 22件、ValueArray 20件、ValueDictionary 18件、ValueList 16件、SpecializedCollections 14件、ValueQueue 9件。移動先は引数62件、receiver 36件、参照渡し1件で、すべて PURE003 のまま。最初に引数が原因と表示される数は、既存の一部を改善しても全体として増えうる。次の優先順位を決める際は、同じメソッドを追跡し、1件の変更で解消できる要因かを確認する。

全体の診断なしは13件から17件、PURE002 は17件から20件、PURE003 は1,939件から1,932件になった。全体の改善は7件にとどまり、型初期化を確認できた99件は含まない。

### 追加の境界例

[edges.cs.txt](edges.cs.txt) は分離環境だけで試した13件。使い捨ての検証用コピーで `ProjectionExpansion.Run` の `Console.WriteLine` 直前に差し込む。SDK 10.0.405 を選択した net10.0 で製品の40件と合わせて53件に合格。暗黙の in、明示の ref、同期を伴うヘルパー、呼び出し時の別の引数による時計読み取り、object に変換した比較、属性の付いたキャッシュなどを確認した。RC の標準テスト件数にこの13件は含めない。

### 測定コマンド

通常の比較では RC ツリーの `products/Purity` で Field と Contracts をビルドする。`beforePackage` と `afterPackage` はパッケージ、`before` と `after` は異なる JSON 出力先、`experiment` はこのディレクトリを指す絶対パスにする。採取するソースを切り替える場合は両測定とも同じチェックアウトで Field.dll を実行する。

```sh
dotnet run --project tests/Contracts -c Release -f net10.0
dotnet build tests/Field -c Release
field="$PWD/tests/Field/bin/Release/net11.0/Field.dll"
dotnet "$field" --census "$before" --package "$beforePackage"
dotnet "$field" --census "$after" --package "$afterPackage"
python3 -B "$experiment/compare.py" "$before" "$after"
```
