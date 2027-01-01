# ビット演算を含む整数の振る舞いを取り出す

この記録は[除算対応前の固定版](https://github.com/Immutive/Immutive/tree/f63e941b9ef0c8f4bdd3003c795c3560959d6ed6812f40ca877002e8673c1c8f/docs/experiments/program-semantics)に基づく。[定数除算の追加と再計測](division.ja.md)も参照。

[使い方](README.ja.md) ・ [#626](https://github.com/Immutive/Immutive/issues/626)

`AnalyzeWords` で実装 DLL の丸めと、製品ソースの 64 ビット更新を同じ形式で調べられた。たとえば `TakeLowestBit` は 12 を渡すと 4 を返し、8 が残る。零ではコンパイル設定により、零を書いて正常に返る場合と、書込み前に例外になる場合がある。最終値だけを見るとこの差が見えない。

## どの情報を共有するか

[前回の Align の調査](https://github.com/Immutive/Immutive/blob/ca9ca4f775801985c690823f1eff7e9e52cb0cd45eafac0ef12293c9a5d4364a/docs/experiments/program-semantics/align-reading/report.ja.md)では IL を手で式に移し、[製品での調査](scope/report.ja.md)では特定の構文と命令列を固定した。今回は通常の名前と署名で解決した本体から、同じ手続きで取り出す。実装 DLL は PE とメタデータを読み、対象は実行しない。

- Roslyn の型、組込み演算、検査設定と、IL のスタック幅、命令ごとの符号、拡張方法をそれぞれ解釈し、共通の命令に下ろす。32 ビットを 64 ビットに広げる `conv.i8` と `conv.u8` を区別する。仕様の参照先は [ECMA-335 第6版 I.12 と III](https://ecma-international.org/publications-and-standards/standards/ecma-335/) と [C# §12](https://learn.microsoft.com/dotnet/csharp/language-reference/language-specification/expressions)。
- [WordInterpreter](src/WordInterpreter.cs) は前方の経路を列挙し、同じ演算とオペランドを持つ式を一つの節点にまとめる。幅ごとの剰余、ビットごとの関係、分岐の相関を保存できる。アフィン解析の定数倍や差分制約の値域推論は別途利用できる。全プログラムの SSA 化や、既存の各領域への全演算の追加はこの問いには不要だった。
- [WordSummary](src/WordSummary.cs) に格納する式は入口の値から作った有向非巡回グラフ。出口は参照先の分割、通過条件、戻り値または桁あふれ、最終状態、順序付きの外部アクセスと根拠位置を持つ。呼出しを展開した根拠は `Trace`、参照した本体は `Dependencies` から追える。位置や最適化で消える読取りはソースと IL で異なり得る。

## 健全性の根拠と範囲

`WordSummary.Assumptions` の下で、処理できた本体の各入力は、ちょうど一つの出口と対応する。説明の要点は次の通り。

1. 参照先は同一またはバイト単位で互いに素とする。先頭の引数を各セルの代表とし、既存の代表に属する場合と新しい代表を作る場合を帰納的に列挙する。各入力に対応する分割は一意。値引数と局所変数は個別の非公開セルに置く。
2. 各命令の直前、スタックと各セルの式を入口で評価した値が、その経路での具体値に一致すると仮定する。幅 w の加減算を 2^w の剰余で表し、検査ありの場合は符号の変化または桁上げ・借りを別に判定する。比較は指定された符号で行う。分岐と桁あふれは条件とその否定で分割するので、一方だけが選ばれる。例外出口にはその時点までのストアを残す。複合代入は左辺のアドレスと元の値を右辺より先に保存する。
3. 呼出し先では、引数評価後のセルから全入力を一度に代入し、対応する分割の各出口で代表セルごとに一度更新する。非公開セルへのアクセスを外に出さず、更新後の値は呼出し元で使う。例外は直ちに外へ伝える。この置換は式の節点順の帰納法で値を保存する。
4. 前方の制御フローと有限な直接呼出しに限定する。各ステップの保存性から終了までの対応を得る。**経路の条件は矛盾し得る。** 出口の有無から到達性や頻度を推定しない。上記は変換規則の説明。コンパイラーやデコーダーを含む実装全体の機械証明は未完了。

通常の静的メソッドで、戻り値、値引数、参照引数を同じ `int` / `uint` / `long` / `ulong` に限定する。仮引数 16、局所 256 まで。乗除算、シフト、任意の変換、再帰、後方分岐、一般の例外処理、型初期化を除外できない場合、未解決呼出し等は理由を返す。別名分割数と経路数は急増し、作業量または時間の上限でも未確認になる。取消しは例外で伝える。旧 API、署名、依存する本体、設定を区別して再利用する。異なる型や、一つのセルに異なる入口値を与えた標本は拒否する。

## 独立仕様との照合

[検査コード](checks/check_words.py) は [解析出力](checks/WordValidation.cs) の演算を Z3 4.13.3.0 に翻訳する。ライブラリ本体にソルバー依存はない。6 関係で不一致等を調べた 146 問は充足不能、到達性と具体例の 38 問は充足可能だった。

- [Roslyn Align](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/Core/Portable/InternalUtilities/BitArithmeticUtilities.cs#L64-L76) の実装 IL の int 版と uint 版。各桁を残す条件から独立に定義し、零や非 2 冪を含む全ビット列で照合した。正の 2 冪については符号付き 31 通り、符号なし 32 通りをそれぞれ両出口で検査。34 ビットに広げ、最後の表現可能な倍数を越えるときは答えを 2^32 持ち上げた。入力 x 以上 x+a 未満の a の倍数は一意。たとえば x=2、a=3 で返る 3 を、任意の a に対するビットマスクでの切上げに一般化できない。
- StructuralView の実ファイル単体とそこから生成した Release IL を、桁あふれ検査あり・なしで調べた。最下位に立つ 1 を各桁と下位の桁の存在で定義し、戻り値、残り、非零での減少、零での動作、4 回の読取りと正常時だけの書込みを照合した。位置そのものと製品全体の初期化は検査範囲外。
- [境界検査](checks/WordChecks.cs) は 4 型、Debug と Release、ソースと IL で 4,740 件の標本、未対応 56 件と不正入力 12 件の拒否を確認。[混在検査](checks/WordSessions.cs) は同じ参照と異なる参照、例外前の書込み、DLL 差替え、可視性や型の変更、再利用と失効を調べた。比較の符号、例外時の状態、アクセス順、符号なし桁あふれにそれぞれ誤りを導入した作業用コピーは 4 件とも検出した。出力データを変えた負例 87 件も検出した。これらは有限の検査である。

## SDK での適用範囲と費用

[従来の標本](corpus/report.ja.md)と同じ通常 IL 7 DLL、95,601 MethodDef 中の int 系 48 候補を署名指定で調べた。[計測](corpus/WordCosts.cs)は Linux x64、SDK 10.0.405、Release、階層コンパイル無効。予熱後に順序を入れ替えながら各 12 周、毎回新しい 7 セッションの作成から計測。Offline、信頼契約なし。ファイル読込み、候補抽出、答えの照合、前後の強制 GC は時間外。割当はプロセス全体、保持は 7 セッションを生かした GC 前後の管理ヒープの差で、実装画像 16,157,104 B のコピーを含む。値は中央値、括弧内は範囲。

| 問い合わせ | 完了 / 48 | 時間 ms | 割当 B | 保持 B | 保持した要約 |
|---|---:|---:|---:|---:|---:|
| Analyze と AnalyzeAffine | 4 | 12.307 (12.183–12.711) | 16,933,176 | 16,180,344 | 6 |
| 両方未確認の 44 件に AnalyzeWords を追加 | 6 | 13.114 (12.907–13.717) | 17,296,848 | 16,194,544 | 8 |
| AnalyzeWords 単独 | 5 | 11.563 (11.381–12.359) | 16,624,128 | 16,188,544 | 5 |

追加で判定できたのは Align(int,int) と [NuGet GetHRForWin32Error](https://github.com/dotnet/dotnet/blob/13555f31c663b9fca05fc48a172e8be68c334d5c/src/nuget-client/src/NuGet.Core/NuGet.Packaging/Signing/Cms/NativeMethods.cs#L120-L128)。命令バイトも照合した。前者は長整数による切上げ 270 組、後者は負なら入力をそのまま、零以上なら 0x80070000 と下位 16 ビットを合わせる式で 9 値が一致した。

従来の完了を保って 2 件増やす費用はこの計測で約 0.81 ms、割当 363,672 B、保持 14,200 B。未確認は 42/48。単独では定数倍を含む処理を失うため、用途ごとに選ぶ。標本は探索的で、全 DLL での精度や IDE の待ち時間は推定できない。型初期化の扱いや対象型を拡張するときは分母、増える保証、初回・編集後の費用を再測定する。

## 追試

このディレクトリで実行する。Linux の検証用に libz3.so.4 を利用した。

```sh
sdk="$DOTNET_ROOT/sdk/10.0.405"
src=../../../products/StructuralView/src/StructuralView/Engine/InspectionRuntime.Common.cs
out=$(mktemp)
dotnet build -c Release checks
lib=checks/bin/Release/net10.0/Checks.dll
dotnet "$lib"
dotnet "$lib" --words "$sdk/DotnetTools/dotnet-format/Microsoft.CodeAnalysis.dll" "$src" > "$out"
python3 -B checks/check_words.py "$out"
dotnet build -c Release corpus
DOTNET_TieredCompilation=0 dotnet corpus/bin/Release/net10.0/Corpus.dll "$sdk" --words
```
