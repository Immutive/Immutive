# Roslyn の Align で前提と計算費を比較する

[Issue #626](https://github.com/Immutive/Immutive/issues/626)。整数の範囲とアフィン式だけでは `not` 命令が残り、[候補 48 件](../corpus/report.ja.md) の Align を判定できない。幅付きの式を導入する前に、同じ要求をどう表すかで結果が変わるかを調べた。以下は手転記の検算であり、共通ライブラリでこのメソッドを判定した結果には含めない。

## 実装と前提

SDK 10.0.405 Linux x64 の dotnet-format 内 Microsoft.CodeAnalysis.dll を使う。[固定版の Roslyn](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/Core/Portable/InternalUtilities/BitArithmeticUtilities.cs#L64-L76) は [SDK の版対応](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/source-manifest.json#L39-L44) による。識別子・署名・命令列は [読取り用コード](Program.cs) で確認する。対象 DLL は実行しない。

- int 版 0600013A と uint 版 06000139 は署名が異なる。命令列は同じで、32 ビットの `r = x & ~(a-1)` の後、x と等しければ r を、異なる場合は r+a の下位 32 ビットを返す。checked の例外や Debug.Assert はこの本体にない。
- [実際の呼出し](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/Core/Portable/PEWriter/MetadataWriter.cs#L2355-L2370)は int 版に a=8 を渡す。[上流のテスト補助コード](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Test/PdbUtilities/Reader/MethodDebugInfoBytes.cs#L60-L85) は a=4 を使う。上流のテスト実行、実際の呼出しで境界に到達するかの調査は含まない。
- int 版のソースにある前提は x≥0、a は正の 2 の冪。これだけでは `(int.MaxValue, 2)` が int.MinValue になる。a=8 では 2,147,483,640 はそのまま、2,147,483,641 は int.MinValue。a=0 は前提外で、実装が返す値は全 x で 0。`(2,3)` では実装 3 に対して `(x+(a-1)) & ~(a-1)` は 4 なので前提なしの置換はできない。

## 独立の条件

a=2ᵏ、0≤k≤30 とする。非負 x は x=ma+s、0≤s<a と一意に書ける。下位 k ビットを落とすと ma。s=0 なら x、それ以外は次の倍数 (m+1)a で、2³¹ も a の倍数だから 2³¹ を超えることはない。符号付きの正しい切り上げを保証できるのは x+a≤2³¹ の場合に限る。外れると 2³¹ のビット列が負の最小値と解釈される。

[照合](model.py)では結果 y に対して x≤y<x+a、y≥0、下位 k 桁ゼロを要求する。大小関係の判定に使う和は 33 ビットに拡張して求める。範囲外なら返り値のビット列を直接比較する。さらに上の置換式との等価性も問う。k ごとの前提成立、範囲超過の到達性、反例の有無で 93 問。k=0 だけは範囲超過不能。前提外の例と x の非負性を外したときの置換式の検査を含む計 97 問で 63 SAT、34 UNSAT が期待に一致した。入力が負の場合に非負整数の切り上げを主張しない。

## 同じ結論でも時間内に求められるか

`libz3.so.4` 4.13.3.0、QF_BV。正の 2 の冪であるとき、余りが零である条件と、下位のマスクと AND して零である条件は同値。式を変えることと a を定数にすることを分けた。各条件で新しく文脈を作り、実行順を循環させ 4 回ずつ測った。時間は SMT-LIB の読み取り・照合・文脈の生成破棄込み、式生成や IL 読み取りを除く。単位は ms。期限は各 check-sat に 2,500 ms で、31 分割では合計の上限が異なる。

| 倍数の要求 | a の扱い | 4 回合計 | 中央値 | 範囲 |
|---|---|---:|---:|---:|
| unsigned remainder | 変数 | 4 未確認 | 2,509.37 | 2,507.84–2,512.43 |
| 下位マスク | 変数 | 4 UNSAT | 89.91 | 89.47–94.10 |
| unsigned remainder | 31 定数 | 124 UNSAT | 120.61 | 119.57–121.24 |
| 下位マスク | 31 定数 | 124 UNSAT | 126.49 | 126.32–130.15 |

比較の未確認は判定に数えない。独立レビューでは前提と 31 分割の和の不一致が UNSAT となり、境界 299 件が整数除算と一致した。別の 1 回で剰余の一括検査の unknown の理由に timeout を確認した。上の 4 回は理由を取得していない。ここでは 31 問の実測合計も 2,500 ms 未満だった。変数のまま扱うと常に遅いという仮説は支持されない。下位マスクによる簡約は前提を確認できた場合に限る。独立した検算には固定した k の桁抽出を残す。速度差を一般化するには別の処理、別のソルバー版、変換費用とメモリ、全体予算が必要になる。

## 採否を決めるための既存技術

- LLVM 23.1.8 の [KnownBits::blsi](https://github.com/llvm/llvm-project/blob/llvmorg-23.1.8/llvm/lib/Support/KnownBits.cpp#L1394-L1403) は `x & -x` の下位ゼロ数が確定すれば該当の桁が立つと判断できる。[照合テスト](https://github.com/llvm/llvm-project/blob/llvmorg-23.1.8/llvm/unittests/Support/KnownBitsTest.cpp#L674-L679) の隣の blsmsk は XOR であり TakeLowestBit の更新側の AND とは異なる。[ValueTracking](https://github.com/llvm/llvm-project/blob/llvmorg-23.1.8/llvm/lib/Analysis/ValueTracking.cpp#L2775-L2784) はオペランドの同一性も調べる。戻り値の集合 {1,2} は桁ごとの独立したマスクだけでは {0,1,2,3} に広がるため、入力と出力の対応を保持する式か経路の分割が必要になる。
- [ConstantRange の変換](https://github.com/llvm/llvm-project/blob/llvmorg-23.1.8/llvm/lib/IR/ConstantRange.cpp#L61-L97) と [4 桁での列挙](https://github.com/llvm/llvm-project/blob/llvmorg-23.1.8/llvm/unittests/IR/ConstantRangeTest.cpp#L2619-L2660) を確認。区間だけでは区間内の倍数だけを選べない。a=8 なら y の下位 3 桁が零という情報を区間と共に保持する候補になる。前提の保証と、符号付き・符号なしの初期値、.NET の例外と書込み順は別途扱う。LLVM の実装は参照のみ。
- Lean 4 の [bv_decide と bv_check](https://github.com/leanprover/lean4/blob/4e8a19f22e1b709a8e9efef9fb61ffce5ee78c91/src/Lean/Elab/Tactic/BVDecide.lean#L21-L68) は LRAT 証明を使い、[検査成功から UNSAT を導く定理](https://github.com/leanprover/lean4/blob/4e8a19f22e1b709a8e9efef9fb61ffce5ee78c91/src/Std/Tactic/BVDecide/LRAT/Checker.lean#L24-L35) がある。[検査のコンパイル実行](https://github.com/leanprover/lean4/blob/4e8a19f22e1b709a8e9efef9fb61ffce5ee78c91/src/Lean/Meta/Tactic/BVDecide/Prover/Bitblast.lean#L27-L46) は Lean コンパイラーも信頼する。オフラインの独立照合候補。Lean での実行・証明は未実施。C#・CIL から式への変換の正しさはさらに別の義務になる。

## 再現

調査ブランチでこのディレクトリから実行する。SDK 10.0.405 を含む .NET の設置先を DOTNET_ROOT に指定する。Linux と libz3.so.4、Python 3 が必要。

```sh
dotnet run -c Release -- "$DOTNET_ROOT/sdk/10.0.405/DotnetTools/dotnet-format/Microsoft.CodeAnalysis.dll"
python3 -B model.py
```

特定の IL と手転記の照合だけを扱うため調査ブランチで保持する。入力、幅、演算の意味とアクセス順を一般の解析器から取得し、変換ミスを独立に検出できる段階でライブラリでの採否を改めて判断する。
