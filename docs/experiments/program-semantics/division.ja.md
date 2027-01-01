# 正の 2 冪による除算と剰余

この記録は[シフト対応前の固定版](https://github.com/Immutive/Immutive/blob/7ed17f9074d5bd8b8e298bc45fbddd04bd2b43ce494f4ee623cdf233056fab52/docs/experiments/program-semantics/division.ja.md)に基づく。[シフトの検証](shifts.ja.md)も参照。

[使い方](README.ja.md) ・ [調査した DLL と未確認の理由](initialization.ja.md) ・ [研究課題 #626](https://github.com/Immutive/Immutive/issues/626)

**配列の長さを求める式は短くできるか。** Roslyn と MSBuild の実装 DLL で `ToIntArrayLength(x)` を調べた。x≤0 で 0、正なら x ビットを格納する 32 ビットの語数を切り上げて返す。正のときの実装は `(x - 1) / 32 + 1`。最大で 67,108,864 になる。

`x <= 0 ? 0 : unchecked(x + 31) / 32` に置き換えると、**int.MaxValue の側にある 31 入力で差が出る**。最初の不一致は 2,147,483,617。加算が負側に折り返し、商が負になる。検査ありの加算に変えると例外になる。置換の可否には結果の数学的な上界に加え、途中の式の幅と桁あふれの規則が必要になる。

[検査](checks/DivisionValidation.cs)では実装 IL と短い式の要約を比較し、反例を両方の要約で再生した。置換条件の合成で 4,294,967,265 入力を許容し、末尾 31 個をすべて除外した。Z3 でも両出口で、結果が一致することと x≤2,147,483,616 が同値であると確認した。

## 仕様と実装

[ECMA-335 第6版 III.3.31–32](https://ecma-international.org/wp-content/uploads/ECMA-335_6th_edition_june_2012.pdf#page=382) と [III.3.55–56](https://ecma-international.org/wp-content/uploads/ECMA-335_6th_edition_june_2012.pdf#page=407)、C# の[除算](https://github.com/dotnet/csharpstandard/blob/4071193271c836b3d2038a755f973795c4f223db/standard/expressions.md#L3998-L4017)と[剰余](https://github.com/dotnet/csharpstandard/blob/4071193271c836b3d2038a755f973795c4f223db/standard/expressions.md#L4049-L4066)を参照した。IL では命令ごとの符号を使う。

- [要約の作成](src/WordInterpreter.cs)で除数が同幅の正の定数 d=2^k と確認できる場合に解釈する。w 桁で符号付きは 0≤k≤w−2、符号なしは 0≤k≤w−1。この限定で零除算と最小値を −1 で割る例外を除外できる。変数に格納しても定数を追えれば対象になる。IL の 32 桁から 64 桁への符号拡張と零拡張も区別する。
- 負数、零、非 2 冪、定数と確認できない除数が命令に残ると未確認になる。前段で計算済みの定数に変換された場合は残った命令に従う。未対応のソース変換が IL では定数に畳み込まれ、結果が得られる場合がある。
- [決定図への変換](src/WordCircuit.cs)では、符号なしの商は下位 k 桁を落とし、余りは下位 k 桁を残す。符号付きでは x=d·t+l、0≤l<d と分解する。算術右シフトは t を与える。x が負かつ l が非零のときだけ c=1、それ以外では c=0 とすれば、零方向の商は t+c、余りは l−c·d。余りの下位 k 桁は変わらず、残りはすべて c になる。k=0 でも商は x、余りは零。例として −33 を 32 で割ると商と余りはどちらも −1。
- RyuJIT の[符号付き](https://github.com/dotnet/runtime/blob/49534a399bb279ffaf296859f7594e669f1c66ec/src/coreclr/jit/lower.cpp#L9083-L9134)では負の被除数に d−1 を足してからシフトする実装もある。上の分解で l=0 なら繰上がらず、l>0 なら 1 増えるため同じ商になる。[符号なし](https://github.com/dotnet/runtime/blob/49534a399bb279ffaf296859f7594e669f1c66ec/src/coreclr/jit/lower.cpp#L8586-L8621)には論理右シフトとマスクを使う。ここで参照した最適化の採用状況は対象ランタイムに依存する。

## 桁の比較順と作業量

`x / 16384 == x` を満たす int は零だけ。最初に結果の下位桁と入力の下位桁を順に比較すると、離れた桁の等式を同時に抱え、大きな中間図ができた。上位から比較すれば符号拡張された桁を先に制約できる。一方、丸め処理では下位からの方が小さい。

[HighFirst](src/DecisionDiagram.cs) は、同じ出力位置で二つの異なる非定数の桁を比較するとき、どちらかがその位置より上の入力桁に依存するかを調べる。決定図内の変数順は一貫して上位桁から引数ごとに交互に並べるため、根の変数から判別できる。そのような桁があれば上位を先にする。変更するのは等式や不一致の各項をまとめる順序で、意味は論理積と論理和の交換則から保存される。大小比較の優先順位は変えない。

大小比較では、下位から調べる際は新たな上位の差を優先する。上位から調べる際は、既に調べた桁がすべて一致した場合だけ、その次の桁で大小を決める。符号付きの場合は最上位桁だけ 1 の方を小さいとする。したがってどちらの走査でも最上位の異なる桁が判定を決める。最初の反例で止まれる要約間比較では引き続き出力を下位から調べる。

独立レビューで、[既存の置換条件](conditions.ja.md) 6 問、4 型で表せる正の 2 冪ごとの商・余りについて 0 または x と一致する条件 760 問、冒頭の置換 1 問を比較した。各問の上限は 50,000。`HighFirst` の本体をそれぞれ常に false、常に true とした対照群では選択の費用は発生しない。未完了は 50,001 として集計した。

| 比較順 | 既存 6 問 | 商・余り 760 問 | 配列長 1 問 | 完了数 / 767 | 作業量合計 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 下位から | 6 | 629 | 1 | 636 | 8,050,051 |
| 上位から | 2 | 760 | 1 | 763 | 3,650,717 |
| 依存で選択 | 6 | 760 | 1 | 767 | 2,747,374 |

依存で選択すると、`x / 16384 == x` の int の例に要する作業量は 4,976、配列長は 13,218、767 問の最大は 34,070 だった。別に商または剰余が x より小さいかを調べる 380 式をソースと Release IL で検査した。下位から順に判定したときに完了したのは 484/760 件。上位を先に調べる選択を加えると 760/760 件が完了した。作業量は内部の演算と探索に対する予算の消費量であり、時間やメモリとは別の指標。多数の引数や複合した式では再評価が必要になる。

## 実装 IL での効果

[通常の IL 7 DLL](initialization.ja.md) の 95,601 MethodDef から選んだ 4 型の 58 候補で、通常の `AnalyzeWords` の完了は 6 件から 9 件に増えた。型初期化の成功を仮定して初めて完了するものが別に 9 件ある。両方を試しても 40 件は未確認。除算命令を通過して次の外部またはジェネリック呼出しで止まる 2 件も未確認に含めた。

増分はすべて `BitHelper.ToIntArrayLength`。下の 3 本体はメソッドの命令バイト列が同一（`02163002162A0217591F205B17582A`）で、異なる計算として数えると 1 種類になる。対応する公開ソースを併記した。判定に使用したのは [ハッシュで固定した実装](checks/DivisionValidation.cs)。

| SDK 10.0.405 の dotnet-format 同梱 DLL | MethodDef | 公開ソース |
| --- | --- | --- |
| Microsoft.CodeAnalysis.dll | 0600393D | [Roslyn](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/roslyn/src/Dependencies/Collections/Internal/BitHelper.cs#L16-L60) |
| Microsoft.Build.dll | 06002715 | [Microsoft.CodeAnalysis.Collections](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/source-build-assets/src/textOnlyPackages/src/microsoft.codeanalysis.collections/5.0.0-1.25277.114/contentFiles/cs/net9.0/Internal/BitHelper.cs#L7-L60) |
| Microsoft.Build.dll | 06001109 | [MSBuild](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/msbuild/src/Build/Collections/RetrievableEntryHashSet/BitHelper.cs#L139-L146) |

別に [int のみの 48 候補](words.ja.md) に対し、初期化を仮定せず、[同じ手順](corpus/WordCosts.cs)で計測した。Linux x64、Release、階層コンパイル無効。毎回セッションを作成し、順序を変えた 12 周の中央値。保持は GC 後の管理ヒープの差で、実装画像のコピーを含む。

| 問い合わせ | 完了 / 48 | ms | 割当 B | 保持 B |
| --- | ---: | ---: | ---: | ---: |
| Analyze と AnalyzeAffine | 4 | 12.972 | 16,948,824 | 16,180,392 |
| 上記で未確認なら AnalyzeWords も利用（[除算対応前](https://github.com/Immutive/Immutive/blob/33a4fd8386c78d031664a1fe95c04b1e3f06f7cc5e31ed864f8b4d2cf993ff6a/docs/experiments/program-semantics/corpus/WordCosts.cs)） | 6 | 13.423 | 17,321,472 | 16,194,640 |
| 上記で未確認なら AnalyzeWords も利用（対応後） | 9 | 13.572 | 17,337,560 | 16,208,280 |
| AnalyzeWords 単独（対応後） | 8 | 12.057 | 16,649,304 | 16,202,128 |

除算対応前後は別のプロセスで計測した。割当は 16,088 B、保持は 13,640 B 増えた。小さな時間差の有意性や大規模プロジェクトへの外挿は未確認。定数倍が必要な例があるため、単独の解釈で既存の問い合わせを置き換えない。

## 検証と再現

- [4 型の検査](checks/DivisionChecks.cs)では型と除数の全 190 通りについて、商と余りを求める C#、Debug IL、Release IL を比較した。広い型で大きさだけを割り符号を復元した期待値、別名の有無、例外前の更新を含む有限標本 26,664 件が一致。未対応の 99 件で出口が生成されないこと、予算切れで保証しないことも確認した。
- [独立した検査](checks/check_division.py)では実装 3 本と C# の 24 本を対象に、幅を 2w+1 に広げ、商と余りの数学的な条件、配列長の上下界、経路の網羅と排他、到達性、境界値を照合した。Z3 4.13.3 で 352 問が期待どおり（unsat 66、sat 286）。時間切れや答えの欠落があれば失敗する。
- 独立レビューでは、メソッド宣言の符号と演算命令の符号を逆にした Release IL で全 380 演算の出力と 0、1 との一致条件を検査した。決定図の判定と Z3 のビットベクトル演算の不一致を問う 1,140 問がすべて unsat。演算結果と x の左右および比較の符号を変えた 1,520 問も同様だった。上位の一致、符号の扱い、商と余りの補正に入れた単一変異 5 件をすべて検出。これらは選んだ変換と式に対する検証であり、変換器全体の証明は残る。

対象プログラムを実行せずに、以下でリポジトリに収録した検査と計測を再現できる。独立レビューの比較用改変は含まない。Linux x64 の SDK 10.0.405 と検査用の libz3.so.4 を使用した。

```sh
sdk="$DOTNET_ROOT/sdk/10.0.405"
out=$(mktemp)
dotnet build checks -c Release
lib=checks/bin/Release/net10.0/Checks.dll
dotnet "$lib"
dotnet "$lib" --division "$sdk" > "$out"
python3 -B checks/check_division.py "$out"
dotnet build corpus -c Release
dotnet corpus/bin/Release/net10.0/Corpus.dll "$sdk" --word-scope
DOTNET_TieredCompilation=0 dotnet corpus/bin/Release/net10.0/Corpus.dll "$sdk" --words
```
