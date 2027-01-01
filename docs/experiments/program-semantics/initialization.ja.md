# 型初期化とメソッド本体の境界

この記録は[除算対応前の固定版](https://github.com/Immutive/Immutive/tree/33a4fd8386c78d031664a1fe95c04b1e3f06f7cc5e31ed864f8b4d2cf993ff6a/docs/experiments/program-semantics)に基づく。[定数除算の追加と再計測](division.ja.md)も参照。

[使い方](README.ja.md) ・ [整数の要約](words.ja.md) ・ [研究課題 #626](https://github.com/Immutive/Immutive/issues/626)

**型の初期化が既に正常完了したという前提の下で、SDK 同梱の通常 IL の 9 件を追加で解析できた。** 前提なしの `AnalyzeWords` は 58 候補のうち 6 件で完了する。追加の 9 件にはそれぞれ確認が必要な前提がある。この 2 群を一緒に無条件の保証として数えない。

## いつ利用できるか

[AnalyzeWordsAfterInitialization](src/AnalysisSession.cs) は実装 DLL のみを含むセッションで、型初期化子を持つ型の静的な葉メソッドに使う。解析開始点を初期化の正常完了後に置く。初期化の本体、開始時点、正常完了、失敗、再入、待機、他のスレッドへの影響は推論しない。

- `RequiredInitialization` はアセンブリ名、宣言型、実装画像の SHA-256 を示す。依存記録の `AssumedInitialization` と、本体を読んだ `IL` を区別する。比較、頻度、置換条件の `Evidence.RequiredInitializations` に必要な前提を残す。異なる画像の同名型は別に記録する。入力例と反例も前提を持つ。再生して得る標本は再生先の要約の前提に従う。
- 実際の呼出しより前に、**該当する実行時の型について**初期化が正常完了したことを利用側が別途確認する必要がある。複数のロード文脈では同一画像の同名型にも別の状態がある。重複をまとめた前提記録は各実体に対して満たす必要がある。型の識別情報からは成功を確認できない。
- `static Broken() => throw new Exception();` と `static int Id(int x) => x;` が同じ型にある場合にも、本体の条件付きの式は x になる。前提を満たせないため、実際の呼出しが x を返すとは言えない。この例では反例も実際に起こることを示さない。成功が分からないときは通常の入口で未確認を維持する。
- [解決処理](src/IlModule.cs)はモジュール初期化子、フィールドアクセス、他メソッドの呼出し、同期付きメソッド、参照専用画像等を拒否する。別の型への前提の拡張は行わない。通常の本体・結果キャッシュから分離し、条件付きの要約を別の呼出し元に取り込まない。対象のコードは実行しない。

[Purity の検討 #638](https://github.com/Immutive/Immutive/issues/638)に関係する[通常入口の検査](checks/Program.cs)では、Step 自身は外部読取り Must、書込み May、桁あふれ May。値引数のコピーを二つの参照に渡す F は両アクセス Never、桁あふれ May。C#、IL、混在の F で 41 が 42 になり、int.MaxValue が例外の証人になる。Guard は範囲外になる加算へ到達せず、同じ値の書戻しは書込み Must、引数での時計参照は未確認。外部アクセスの一つを除外できても、他の懸念や呼出し側の規則は引き続き確認する。配布した Analyzer の診断の変更は検査していない。

## 初期化の扱いを分ける理由

- [ECMA-335 第6版 I.8.9.5](https://ecma-international.org/wp-content/uploads/ECMA-335_6th_edition_june_2012.pdf#page=69) によると、beforefieldinit では型が定義した静的フィールドの最初のアクセス時またはそれ以前に初期化できる。静的メソッドだけから実行の有無を確定できない。指定がなければ静的メソッド呼出しも契機になる。[II.10.5.3](https://ecma-international.org/wp-content/uploads/ECMA-335_6th_edition_june_2012.pdf#page=177) は初期状態と循環待ちを扱う。Rationale 内の実装例と必須の規則を区別する。
- [C# の循環例](https://github.com/dotnet/csharpstandard/blob/4071193271c836b3d2038a755f973795c4f223db/standard/classes.md#L5219-L5254)では再入時に既定値を観測できる。[例外の規定](https://github.com/dotnet/csharpstandard/blob/4071193271c836b3d2038a755f973795c4f223db/standard/exceptions.md#L24-L34)は初期化中に捕捉されない例外を TypeInitializationException に包む。モジュールには[別の初期化規則](https://github.com/dotnet/runtime/blob/49534a399bb279ffaf296859f7594e669f1c66ec/docs/design/specs/Ecma-335-Augments.md#L404-L418)がある。
- CoreCLR の[初期化判定](https://github.com/dotnet/runtime/blob/49534a399bb279ffaf296859f7594e669f1c66ec/src/coreclr/vm/jitinterface.cpp#L3875-L3920)、[初期化と失敗の記録](https://github.com/dotnet/runtime/blob/49534a399bb279ffaf296859f7594e669f1c66ec/src/coreclr/vm/methodtable.cpp#L3749-L3854)、[待ち循環の検出](https://github.com/dotnet/runtime/blob/49534a399bb279ffaf296859f7594e669f1c66ec/src/coreclr/vm/threads.cpp#L6472-L6502)も確認した。再入や循環があると初期化要求から戻った事実だけでは完了を証明できない。これは固定した実装の読解である。

## 同じ DLL の署名と阻害要因

[従来と同じ](corpus/report.ja.md) Linux x64 SDK 10.0.405 の通常 IL 7 DLL、95,601 MethodDef で、静的メソッドを対象に戻り値と引数の型を一種類にそろえて抽出した。[列挙と命令の調査](corpus/WordScope.cs)では型の公開性を問わず、非入れ子・非総称型、値または ref の引数を扱う。通常 IL の実装画像を PE として読み、署名を指定した。物理的な DLL ごとの件数で、同じ処理の重複を含む。

| 型 | 候補 | 通常の AnalyzeWords で完了 | 初期化済みの場合だけ追加 | 両方で未確認 |
|---|---:|---:|---:|---:|
| int | 48 | 5 | 7 | 36 |
| uint | 1 | 1 | 0 | 0 |
| long | 6 | 0 | 2 | 4 |
| ulong | 3 | 0 | 0 | 3 |
| 合計 | 58 | 6 | 9 | 43 |

通常の未確認 52 件の最初の理由は型初期化 30、シフト 9、除算 5、外部・総称呼出し 2、例外処理 2、呼出し先での型の混在 2、局所の初期化を確認できないもの 1、乗算 1。int の 48 件について別のアフィン解析も合わせると定数倍を含む 1 件を追加で判定できる。表は単独の問い合わせを比較した。

型初期化の 30 件中 29 件が beforefieldinit、1 件は指定なし。前提付きの 9 件は Roslyn の添字 1、圧縮整数の長さ 2、MSBuild の 64 ビット加減算 2 と 32 ビット論理演算 4。残る 21 件はシフト 6、フィールド関係 5、呼出し 4、局所の型 2、乗算・除算・剰余・例外処理が各 1。これは最初の阻害要因で、複数の要因を持つものもある。

[独立期待値](corpus/InitializedChecks.cs) と実装 IL のバイト列を照合した。添字の剰余、負値と境界での長さ、Int128 に広げた加減算、桁ごとの真理値によるビット演算で計 61,084 標本が一致した。各要約の桁あふれと外部読書きは初期化済みの前提で Never。[失敗や再束縛の検査](checks/InitializationChecks.cs)では、初期化子だけを変更した同名 DLL、合成初期化子、例外前の書込み、キャッシュの混入、時間と作業量の上限も確認。独立レビューの Debug・Release 計 214 項目と、作業用コピーの単一変異 10 件の検出は有限の検査である。

**再評価の条件**　型初期化を含めた呼出し全体の解析には初期化の契機、作用、例外、再入や非停止について別の証拠が要る。並行性や初期化状態を証明できない状況では未確認を維持する。シフトは後方分岐や別の演算と重なることがあるので、シフト命令を解釈しただけで 9 件すべてが確定するとは見積もれない。次に、正の定数による除算と、いま単独で解けていない処理の重なりを比較する。

## 追試

```sh
dotnet run --project checks -c Release
dotnet run --project corpus -c Release -- "$DOTNET_ROOT/sdk/10.0.405" --word-scope
```

標準出力は画像、トークン、型、署名、型初期化、例外領域、構造上の特徴、通常の判定、前提付きの判定、IL。前提付きの欄のハイフンは対象外を表す。構造上の特徴は IL のオペランドを読み飛ばしながら命令を列挙したもので、到達の有無は含まない。標準エラーには画像ごとのメソッド総数と SHA-256 を出す。
