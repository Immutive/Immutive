# 整数の規則が真、偽、例外になる入力

[使用例](README.ja.md) ・ [型初期化](initialization.ja.md) ・ [終了性](termination.ja.md) ・ [#626](https://github.com/Immutive/Immutive/issues/626)

**検査値を増やさずに、ID と端点の規則を long 全域で比較できる。** [Invariants の検査用モデル](https://github.com/Immutive/Immutive/blob/36614a70c9ca0e0238ad51bc8ab241a1ee4e396e5dc70493027ff9d81045d516/products/StructuralView/tests/InvariantsContracts/finite.py#L7-L51)から 6 メソッドを選んだ。C# の意味情報と Debug、Release の各実装 IL を別々に解析した結果は次のとおり。

| 規則 | 真になる入力 | 真の個数 | 偽の個数 | 桁あふれ例外の個数 |
| --- | --- | ---: | ---: | ---: |
| `Quote.Registered(long)` | 1 から long.MaxValue | 9,223,372,036,854,775,807 | 9,223,372,036,854,775,809 | 0 |
| `Meter.Edge(long)` | long.MinValue と long.MaxValue | 2 | 18,446,744,073,709,551,614 | 0 |

`Quote.Credit` は異種 4 引数、`Meter.Precision` は decimal、`Access.Valid` は基底が ulong の列挙型、`OptionalLimit.Valid` は long?。全経路でこの 4 件は未確認。型を省略した指定で実際にメソッドを選び、署名検査で止まることを確認した。同じビット数でも列挙型を整数として黙認しない。

[検査コード](checks/PredicateValidation.cs)は固定した 2 個の文字列から C# のモデル全体を読み、属性 3 種の宣言のみ補う。Python、生成器、対象 DLL は実行しない。属性が契約を保証するという仮定も置かない。[#640](https://github.com/Immutive/Immutive/issues/640) の製品検査では、有限の例で生成されたファクトリーと複数の規則をまとめて確かめられる。本検査の対象は個々の本体である。全域での受理条件から検査例の不足を調べられる一方、引数の配線、生成物、実行時の属性処理は別途検証が必要になる。

## どの入力集合を保証するか

[公開 API](src/AnalysisSession.cs) は単項の静的な bool メソッドを扱う。引数は値渡しの int、uint、long、ulong。通常の C# と IL で共通の整数演算・分岐を [WordInterpreter](src/WordInterpreter.cs) に変換し、[判定の実装](src/PredicateSummary.cs)で次の条件を確認する。

1. 既存の[整数解析](words.ja.md)と同じ前提で短絡評価や checked の例外を含む出口を列挙する。逆向きの分岐、呼出し、未対応の演算や例外処理があれば、対象範囲を超える。真偽の本体だけは 64 ビット引数でも戻る式を I4 とする。この中間表現を整数の要約として利用者に渡さない。
2. 出口 i の経路条件を Gᵢ とする。入力全域で各 Gᵢ が互いに素であり、和集合が全体であることを決定図で確認する。正常出口では Gᵢ の下で戻り値の各上位ビット 1〜31 がすべて零であると示せた場合に限り、最下位ビット bᵢ が真偽を表す。
3. 真の集合は正常出口の Gᵢ ∧ bᵢ の和集合、偽の集合は同じく Gᵢ ∧ ¬bᵢ の和集合。残る桁あふれ出口は Gᵢ をそのまま使う。入力の幅を w とすると、この 3 集合は 2^w 個の値を分割する。例えば `checked(x + 1) > 1 && x != int.MaxValue` では最大値で例外になる。左右を交換すると最大値では加算に到達せず偽になる。
4. [決定図](decisions.ja.md)の未検査ビットの自由度を数え、UInt128 で合計を再確認する。各条件を固定長整数のビットでたどれる判定木として読み出せる。同じ部分は共有する。経路を一つ選び、自由なビットを零にすれば具体例になる。非空ならその事象が起こり得る。全域を占めれば、入口の前提の下ですべての入力がその事象に至る。予算超過や未対応時には分類、個数、条件を一切返さない。

この説明は変換と整数演算の正しさを仮定する。[C# §8.3.9](https://github.com/dotnet/csharpstandard/blob/4071193271c836b3d2038a755f973795c4f223db/standard/types.md#L397-L401) の二値と、[ECMA-335 第6版](https://ecma-international.org/wp-content/uploads/ECMA-335_6th_edition_june_2012.pdf#page=319)の格納表現、[短い整数の格納と拡張](https://ecma-international.org/wp-content/uploads/ECMA-335_6th_edition_june_2012.pdf#page=100)を区別する。例えば I4 の 256 を非零として受理すると、1 バイトへの切り詰めで結論が変わり得る。[.NET の非正規 bool に関する注意](https://github.com/dotnet/docs/blob/2090bc3bcd15bfc5be7c54351d68e47468af4a55/docs/standard/unsafe-code/best-practices.md#L928-L948)も踏まえ、到達可能な ret 直前の I4 を検査する。途中のすべての bool ローカルの正規性を保証する検査ではない。[共通の前提](src/WordSummary.cs)には正しいコンパイラ出力、型のロード可能性、干渉なし、十分な資源を含む。

## 実装の更新と前提

ソースの識別には引数の型と真偽の戻り値を含め、キャッシュで整数の解析・終了性・真偽を区別する。通常の `AnalyzePredicate` は型初期化子を検出した時点で未確認とする。`AnalyzePredicateAfterInitialization` は IL 単独で、宣言型の初期化が同一ランタイム型で既に成功したという外部の仮定を置く。これにより本体の条件が求まっても初期化成功や入口への到達は証明されない。

初期化の前提は `RequiredInitialization` として結果と空集合を含む全条件に残る。条件から数値だけを取り出して渡す場合にも、アセンブリの識別、宣言型、実装画像の版を一緒に渡す。`Dependencies` に実装と初期化仮定を別に記録する。この問い合わせはキャッシュを共有しない。テストでは同名 DLL の checked 設定変更、初期化子の除去と再追加、引数・戻り値の変更を含めた。

## SDK の実装での精度と費用

[7 個の通常 IL 画像](corpus/WordScope.cs)の 95,601 メソッドから、入れ子でなく非総称の型にある通常の静的メソッドで、署名が一致する 15 件を抽出した。公開・非公開の両方を含み、同じ実装が DLL ごとに現れる。候補全体や実用コード一般での検出率と混同しない。以下の参照先は [SDK の対応表](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/source-manifest.json#L41-L43)で特定した Roslyn の版。判定した対象は dotnet-format 付属の DLL である。

| 入口 | 本体 | 真となる条件 | 真の個数 | 導出の作業量 |
| --- | --- | --- | ---: | ---: |
| 通常 | [CompilationOptions.IsValidFileAlignment](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/Core/Portable/Compilation/CompilationOptions.cs#L361-L375) | 512〜8192 の 2 の冪 | 5 | 5,162 |
| 通常 | [ShouldGenerateHashTableSwitch](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/Core/Portable/CodeGen/SwitchStringJumpTableEmitter.cs#L219-L227) | x ≥ 7 | 2,147,483,641 | 986 |
| 通常 | [IsCSharpKind](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/CSharp/Portable/CSharpExtensions.cs#L177-L184) | x < 2 または x > 8192 | 4,294,959,105 | 1,798 |
| 通常 | [HasAtMostOneBitSet](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/CSharp/Portable/Symbols/SymbolCompletionState.cs#L115-L118) | 0 または 1 ビットだけが立つ値。int.MinValue も含む | 33 | 1,733 |
| 初期化成功を仮定 | [IsValidComInterfaceType](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/Core/Portable/MetadataReader/PEModule.cs#L1934-L1947) | 0〜3 | 4 | 1,162 |
| 初期化成功を仮定 | [IsArrayNull](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/Core/Portable/MetadataReader/PEModule.cs#L2329-L2340) | uint.MaxValue | 1 | 1,099 |
| 初期化成功を仮定 | [EmitOptions.IsValidFileAlignment](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/Core/Portable/Emit/EmitOptions.cs#L386-L400) | 512〜8192 の 2 の冪 | 5 | 5,162 |
| 初期化成功を仮定 | [MatchesProductionForXmlChar](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/CSharp/Portable/Parser/Lexer.cs#L3103-L3114) | 9、10、13 と 16 進の 20〜D7FF、E000〜FFFD、10000〜10FFFF | 1,112,033 | 10,620 |

全 8 件で桁あふれ例外の集合は空。例えば `IsCSharpKind` の減算は 32 ビットで周回し、その後の比較は符号なしで行う。したがって除外されるのは 2 から 8192 までの連続した 8,191 個で、入力が負でも真となる。実際の構文種別として有効かどうかは別の問いである。

時間制限を設けずに作業量の上限を 2,000 とした場合、通常 3 件と条件付き 2 件が完了した。50,000 では通常 4 件と条件付き 4 件が完了。両方で完了したものは前提、個数、条件の全ノードまで一致した。表は `Work` で、問い合わせの管理や束縛は含まない。未確認の 0 は計測値として扱わない。通常入口での未確認は 11 件。型初期化を仮定しても残る 7 件は、別の規則を呼ぶ 3 件、浮動小数点変換を含む 3 件、文字列を伴う明示的な例外を含む 1 件。

## 独立検証と再現

- [36 メソッド](checks/PredicateChecks.cs)を C#、Debug IL、Release IL で、通常、桁あふれ検査あり、通常に戻す順に問い合わせた。再利用を含む 324 件の 972 条件について、最上位ビットの各側で両端以外の答えが一定であることを使い、各経路で両極と必要な内部点を比較した。不正な戻り値をとる IL、署名や型の取り違え、無効化、作業量と時間の制限も検査する。
- [Z3 による検査](checks/check_predicates.py)は Invariants の 2 件×3 経路と上表の 8 件を対象とする。出力した 42 集合をビット検査の条件式に戻し、独立に書いた定数集合・範囲との排他的論理和が全件 unsat。非空 28 集合の例はすべて sat。個数と前提の有無も確認した。この検査は出力と仕様式の対応を対象とし、コンパイラや変換器全体の機械証明には至っていない。
- 作業コピーでは通常判定に関する単一変異 21 件、型初期化に関する 8 件を検出。JSONL の枝、個数、例、前提、行の欠落など 13 種の破損も検出した。別の独立検査では短絡やシフトを含む 96 規則を作り、依存する 5 ビットの組合せを列挙して 288 解析と照合した。観測した範囲で誤分類はなかった。有限の対照実験から一般の誤保証率は推定しない。
- 次に、同一引数上の規則を合成する際の左から右の評価と例外、条件付きの初期化義務を引き継げるかを調べる。SDK の 3 件は複数引数の補助メソッドへの呼出しがあり、引数束縛も必要になる。列挙型と nullable の追加には表現だけでなく許す入力の定義が要る。decimal の Scale、丸めと演算時の例外のモデルは別途検証する。既存製品の実装や配布条件は変更しない。

このディレクトリから Linux x64、SDK 10.0.405、Python 3、libz3.so.4（4.13.3）で実行した。検査用モデルを含むコミットを取得済みの作業コピーを使う。対象のソースは検査用プロジェクトに参照として追加しない。

```sh
set -eu
sdk="$(dirname "$(readlink -f "$(command -v dotnet)")")/sdk/10.0.405"
out="$(mktemp -d)"
git show 36614a70c9ca0e0238ad51bc8ab241a1ee4e396e5dc70493027ff9d81045d516:products/StructuralView/tests/InvariantsContracts/finite.py > "$out/finite.py"
dotnet run -c Release --project checks
dotnet run -c Release --project checks --no-build -- --predicates "$out/finite.py" "$sdk" > "$out/results.jsonl"
python3 -B checks/check_predicates.py "$out/results.jsonl"
dotnet build -c Release corpus
dotnet run -c Release --project corpus --no-build -- "$sdk" --predicates > "$out/predicates.tsv"
```
