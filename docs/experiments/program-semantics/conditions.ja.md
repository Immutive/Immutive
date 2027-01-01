# 一つの引数から、置換してよい条件を導く

この記録は[比較順の変更前の固定版](https://github.com/Immutive/Immutive/tree/acb7fb4f1118422affac5278d9941c2b6d2168e1a2f433bbc16745640fc96070/docs/experiments/program-semantics)に基づく。[依存関係に応じた順序の選択と再計測](division.ja.md)も参照。

[利用例](README.ja.md) ・ [比較の前提と観測](decisions.ja.md) ・ [研究課題 #626](https://github.com/Immutive/Immutive/issues/626)

## 丸め幅について何が言えるか

実装 DLL の `Align(x, a)` を C# の `(x + (a - 1)) & ~(a - 1)` に置き換えるとする。呼出し側が a だけを調べられるとき、どの値ならすべての x で同じ振る舞いになるか。

```csharp
var rule = original.SubstitutionCondition(replacement, parameter: 1);
if (!rule.Complete) { Console.WriteLine(rule.Reason); return; }
Console.WriteLine(rule.Count);
Console.WriteLine(rule.Accepts(8)); // Int32
```

[固定した実装と置換式](checks/ConditionValidation.cs)から得た条件は次のとおり。元の DLL は同じものを使い、置換式のコンパイル設定を変えた。

| 置換式 | int 版 | uint 版 |
|---|---|---|
| 桁あふれ検査なし | 0、正の 2 冪 31 個、int.MinValue | 0 と 2 冪 32 個 |
| 桁あふれ検査あり | 1 だけ | 1 だけ |

桁あふれ検査なしなら、32 桁のうち 1 の個数が高々一つ。両型とも **33 個** ある。これは実装のビット列が一致する条件。[Roslyn のソース](https://github.com/dotnet/roslyn/blob/dd1bebd143e319fee9248b9588913c7131ee139e/src/Compilers/Core/Portable/InternalUtilities/BitArithmeticUtilities.cs#L51-L76)が Debug.Assert で示す呼出しの想定や、数学的な丸めの有効範囲は別に確認する。零や負の幅を新たに許す判断には使えない。

独立に必要性も確認できる。m を a−1 の 32 ビット剰余とする。1 が二つ以上なら `a & m` は非零。x=m とすると、元は a を返すが、置換後の結果と m の論理積は常に零。十分性について、a=0 では両方が零を返す。a が一つだけ 1 を持つ場合、x を符号なしで qa+r（0≤r<a）と分解すると、両方とも r=0 なら qa、それ以外なら (q+1)a の剰余を返す。

検査ありの置換では a=1 なら x がそのまま返る。int で a≤0 なら x=int.MinValue、a>1 なら x=int.MaxValue が反例。uint では a≠1 に対し x=uint.MaxValue が反例になる。減算または加算が例外になるためで、戻り値の剰余を比べるだけでは見落とす。

StructuralView の `TakeLowestBit` の検査設定を変えた場合、全観測で置換できる入力は零以外の 2^64−1 個。外部の最終値に限ると全 2^64 個になる。零で例外になるか、零を書き込んで返るかの差は後者の観測では分からない。

## 最も弱い条件である理由

[SubstitutionCondition](src/WordCondition.cs) は同じ署名の二つの要約と引数番号、観測を受け取る。判定の仮定は [WordSummary](words.ja.md) と同じ。前提を与えて比較する操作は [Compare](decisions.ja.md) に分けた。現時点で条件に使える引数は一つ。引数型の全ビット列を対象とし、任意の引数値に少なくとも一つの有効な入力がある。

1. [観測の差](src/WordQuery.cs)を全出口対について求める。同じ別名分割に属する対で、両方のガードと、いずれかの観測が違うという条件との論理積を取る。いずれかの桁が異なることを示す一例で比較の反証は済む。条件の合成にはすべての差の論理和が必要になる。
2. 分割ごとに指定引数のセルの代表を残し、ほかの全入力を[存在量化で消去](src/DecisionProjection.cs)する。消去する桁では 0 と 1 の場合を OR で合わせ、残す桁では検査を再構成する。節点に関する帰納法で、結果は指定値から差のある入力に拡張できることと同値。別名により代表が異なる場合も、一つの変数順にそろえて和を取る。
3. 最後に否定すると、差のある入力への拡張が一つもない値がすべて残る。任意の十分条件は除外した値を一つも許せない。従って指定引数だけを使う条件の中で最も弱い。上限に達した場合は条件も件数も返さない。
4. `Nodes` に必要な検査だけを子から先に並べる。ID 0 は拒否、1 は許可、2 以上は添字 ID−2 の節点。Bit は最下位を 0 とする。通過可能数は両枝の和を取り、検査を省いた桁ごとに 2 倍する。終端を含め 2^64 通りまで数えるため `UInt128` を使う。`Accepts<T>` は最大 64 回の検査で判定する。

先行例は [Bryant 1992 §5.2](https://www.cs.cmu.edu/~bryant/pubdir/acmcs92.pdf#page=20) の制御パラメーターを残した全入力比較。量化規則は同 §2、§4.3 と [CUDD 3.0.0 の実装](https://github.com/ivmai/cudd/blob/cudd-3.0.0/cudd/cuddBddAbs.c#L388-L462)を参照した。ここでは別名、例外前の状態、アクセス順を含む要約に適用した。量化後の式が小さくても中間の図が大きくなることがある。

## 検証と費用

[独立検査](checks/check_conditions.py)は出力した図の順序・縮約・到達性と件数を調べ、各条件について期待集合との両包含、十分性、除外された値での反例を Z3 4.13.3.0 で照合した。35 問中 24 問が充足不能、11 問が充足可能で、すべて期待と一致。件数を保った枝交換 5 件を含む出力の改変 75 件も検出した。独立仕様はこの 6 条件を対象とする。フロントエンドを含む実装全体の機械証明は未完了。

[別名・複数の観測・件数の検査](checks/WordConditionChecks.cs)では 19 条件と 93 標本を確認した。共有された子に至るとき省略した桁を数えない誤りが初版をすり抜け、到達の仕方で省略桁が変わる Fork を加えた。別の独立レビューでは、乱数生成した有限関数の射影 2,000 件、手作りの要約で 2,880 条件が列挙結果と一致。作業用コピーの単一変異 18 件を検出した。

Linux x64、SDK 10.0.405、Release、階層コンパイル無効。既存の要約から Offline で条件を合成。各 15 回の中央値。生成節点は中間を含み、出力は到達可能な検査の数。割当は当該スレッド、要約取得と JSON 出力は時間外。各問で実際に必要な作業量より 1 少ない上限でも試し、部分的な出力が残らないことを検査した。

| 比較 | 条件に合う個数 | 作業量 | 生成節点 | 出力 | ms | 割当 B |
|---|---:|---:|---:|---:|---:|---:|
| Align int | 33 | 24,154 | 3,237 | 62 | 1.1832 | 1,574,152 |
| Align uint | 33 | 24,154 | 3,237 | 62 | 0.9059 | 1,574,152 |
| Align int 検査あり | 1 | 33,974 | 3,961 | 32 | 1.3072 | 1,634,168 |
| Align uint 検査あり | 1 | 31,099 | 3,777 | 32 | 1.1499 | 1,625,496 |
| TakeLowestBit 全観測 | 2^64−1 | 4,550 | 506 | 64 | 0.0725 | 141,920 |
| TakeLowestBit 最終状態 | 2^64 | 3,133 | 443 | 0 | 0.0553 | 126,224 |

各桁の差に毎回ガードを掛けた初版では検査ありの int が 73,299、uint が 64,855 単位で、既定上限 50,000 を超えた。分配法則で差を合わせてから一度だけガードを掛けると、両方とも既定上限内に収まった。上限を広げて得た初版の 6 条件の JSONL と一致した。

## 編集後に何を再利用できるか

[独立した利用側の検査](checks/ConditionEdits.cs)では 64 件の静的メソッドについて、変更のない比較先との差を調べる。操作は `(x ^ i) + 1`。16 件は同じ実装 DLL に加算を委ねる。編集はソース 1 件または DLL の加算を検査ありに変更する。変化するメソッドでは `uint.MaxValue ^ i` だけが例外になる。

更新後に `AnalyzeWords` で依存を再検証する。比較する両方の要約が以前と同じインスタンスで、引数番号、観測、設定、仮定も固定しているときだけ、利用側が条件を再利用した。メソッド名だけをキーにすると例外入力を取り逃がす。毎回一から解析した場合と、全件で本体の依存記録、条件の根と節点、件数が一致した。再利用により差が出なかったことはこの編集に対する検査結果である。

予熱後 10 周、全件と更新の順を交替。同じ入力に新規のコンパイルを作り、セッション作成から全 64 件の条件取得まで計測した。構文解析、DLL 生成、前後の強制 GC、結果照合は時間外。各列は中央値。割当はプロセス全体、保持は旧スナップショットが生きた状態で新セッションと結果を加えた管理ヒープの差。共有データや GC による変動を含む。

| 編集 | 方法 | 条件の再利用 | ms | 割当 B | 保持増分 B |
|---|---|---:|---:|---:|---:|
| ソース | 全件 | 0 | 28.517 | 3,208,108 | 259,200 |
| ソース | 更新 | 63 | 26.003 | 966,668 | 211,632 |
| 実装 DLL | 全件 | 0 | 28.873 | 3,351,828 | 270,168 |
| 実装 DLL | 更新 | 48 | 27.236 | 1,733,496 | 238,120 |

あらかじめコンパイルの診断を取得した場合、ソースの全件と更新は 17.042 と 14.030 ms、DLL は 17.303 と 15.623 ms。診断を取る費用は時間外に移っている。多くの条件を再利用してもバインドと依存確認の費用は残る。実際の IDE の編集履歴やプロジェクト規模での効果は未確認。

対照として、同じ構文木の意味モデルをセッションの間だけ保持した。ソース編集後の更新は 24.780 ms で保持増分 453,408 B、DLL 編集後は 27.157 ms で 480,024 B。両方で約 242 KB 保持が増え、時間差が小さかったため既定動作は維持する。追試するには作業用コピーで [Source.cs](src/Source.cs) の既存の `compilation.GetSemanticModel` 2 箇所を `Model` に置き換えてから次のメンバーを Source に加える。

```csharp
private SemanticModel? last;
private SemanticModel Model(SyntaxTree tree) => last?.SyntaxTree == tree
    ? last : last = compilation.GetSemanticModel(tree);
```

## 追試

[要約の検査](words.ja.md)と同じ環境で実行する。

```sh
sdk="$DOTNET_ROOT/sdk/10.0.405"
src=../../../products/StructuralView/src/StructuralView/Engine/InspectionRuntime.Common.cs
out=$(mktemp)
dotnet build checks -c Release
lib=checks/bin/Release/net10.0/Checks.dll
dotnet "$lib"
DOTNET_TieredCompilation=0 dotnet "$lib" --conditions "$sdk/DotnetTools/dotnet-format/Microsoft.CodeAnalysis.dll" "$src" > "$out"
python3 -B checks/check_conditions.py "$out"
DOTNET_TieredCompilation=0 dotnet "$lib" --condition-edits
DOTNET_TieredCompilation=0 dotnet "$lib" --condition-edits --warm
```
