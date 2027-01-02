# 同じ画像の宣言を仮定して残る契約

[先に固定した条件](https://github.com/Immutive/Immutive/issues/626#issuecomment-8307337734) ・ [入力と前段の比較](https://github.com/Immutive/Immutive/blob/65be7c0b24ea8a3916cd046eda688aebd9b39227f66143b62ebdbaa3d9a4917c/docs/experiments/program-semantics/corpus/demand-validation.ja.md) ・ [実装と承認していない前提](https://github.com/Immutive/Immutive/blob/4a35fdd1684d9d0106c9147b636894edf85ccb993b22ada3a8ef0a9d1e5fed3c/docs/experiments/program-semantics/heap.ja.md#総称型の宣言から合成の候補を求める)。

## 1層の結果

初期化済みの直接入口、格納 CIL における明示的な読書き。既知の全体を2,000でたどったとき、当該操作が既知部になく、保留が唯一の ExternalCall の問を固定した。候補照合の成否で選ばず、TypeRef も含めた。全1,052入口・1,005位置。56入口では保留位置が別の本体にある。位置ごとの仮定であり、同じオペランドを一つの契約とみなさない。

[別の PE 読取り](declared_reference.py)で命令境界、オペランド、宣言型、名前・開いた署名、型変数・メソッド変数の個数、命令と本体の種類を調べ、[照合](check_declarations.py)した。定義を直接指す45入口中36、同じ画像の総称型443入口中406で候補あり。計442入口、異なる311定義。残りは TypeRef 564、通常本体なし17、仮想選択29。全入口で候補の有無・定義・位置が一致した。実装の束縛の検証ではない。

入口、照合、対象要約、[1層の合成](StorageDeclarations.cs)を合わせて2,000。読書き両方を一度に取得する。列は互いに排他的。

|問と由来|対象|被覆で十分|他の契約も必要|対象操作の候補あり|宣言は保留|予算切れ|
|---|---:|---:|---:|---:|---:|---:|
|読 MethodDef|26|0|7|17|0|2|
|読 総称型|256|9|65|163|19|0|
|読 TypeRef|295|0|0|0|295|0|
|書 MethodDef|44|0|14|18|9|3|
|書 総称型|414|14|148|216|36|0|
|書 TypeRef|553|0|0|0|553|0|

- 被覆で十分な読9・書14はすべて総称型上の宣言。読9・書8はコレクション、書6はテキスト。例は System.Collections.Immutable の 0600001F。位置の参照 0A000013 に対し 060001B1 が候補、計159。すべての訪問でこの要約が実際の呼出しを覆うと仮定すると書込みを除外できる。
- 検査では残る位置の集合を対象要約の保留位置と、条件付き判定を対象要約の命令候補の有無と照合。被覆を仮定する前の結論はすべて未確認。予算を1,000万に変更すると、打切り5問すべてに操作の候補があり、被覆だけで十分な件数は変わらなかった。
- 宣言の一致、仮想選択の検査、合法な実体化、到達可能性は別々。候補の存在だけで具体的な作用を反証に使わない。既存の取得率や有用率には含めない。

## 複数段への追試

[追試の条件](https://github.com/Immutive/Immutive/issues/626#issuecomment-8307504960) ・ [実装](StorageResolution.cs) ・ [照合](check_resolution.py)。上の「他の契約も必要」の234問だけを固定。ここからは1問ずつ計2,000。最初の1層もその費用に含め、元の仮定を保存した上で、位置を重複させずに候補を追加する。対象の命令が1つあれば、その問の不在の証明には進めないので探索を打ち切る。成功した操作、正常復帰、完全な呼出しグラフの主張はしない。

|問|被覆で十分|他の契約も必要|操作の候補あり|打切り|1層までの計|追加後の計|
|---|---:|---:|---:|---:|---:|---:|
|読72|0|31|39|2|6,021|16,818|
|書162|7|37|116|2|18,020|59,889|

- 被覆で十分になった7問は System.Collections 4、System.Collections.Immutable 2、System.Text.RegularExpressions 1。いずれも位置2個、要約3個。予算1,000万でも7問のまま。打切り4問に操作の候補が現れた。
- 残る68問の保留位置の延べ152件中139件で、宣言型を同じ画像の定義に絞れなかった。通常本体なし8・仮想選択5。TypeRef が別の画像にあると断定しない。位置数を解消可能な問の数に換算しない。
- 同じ問の中で同一の定義に対する要約の再照会を57回省いた。再照会した場合の各要約の論理費用の合計は4,090。再利用なしでは到達前に予算を使い切る可能性があり、実測した時間の短縮量とは異なる。表の費用は各ライブラリ操作の Work で、検証ドライバーの集合操作や出力は含めない。
- [対応表による合成](../src/StorageEffects.cs)とは別に、得られた要約群の命令候補の和、全保留位置から対応表のキーを除いた集合と照合した。途中での予算超過は追加の結論にしない。2回の出力が一致した。

## 再現

前段の手順で得た `$WORK/demand.tsv` と `$WORK/check_netstandard.py` を使う。対象を実行しない。

```bash
export PYTHONPATH="$WORK" DOTNET_PROCESSOR_COUNT=2
dotnet build -c Release
tool=bin/Release/net10.0/Corpus.dll
python3 -B declared_reference.py "$DOTNET_ROOT" "$WORK/demand.tsv" >"$WORK/declared.tsv"
dotnet "$tool" --storage-declarations "$DOTNET_ROOT" "$WORK/demand.tsv" >"$WORK/survey.tsv"
python3 -B check_declarations.py "$WORK/demand.tsv" "$WORK/declared.tsv" "$WORK/survey.tsv"
dotnet "$tool" --storage-resolution "$DOTNET_ROOT" "$WORK/survey.tsv" >"$WORK/deep.tsv"
python3 -B check_resolution.py "$WORK/survey.tsv" "$WORK/deep.tsv"
```

期待値・1層・複数段の SHA-256 は順に `abdf7b29c880849011117949893dd557718d5894f2b1c3e566d24cb05dda69dd`、`f79458f81f6f11180ef935747de16b0709e0dc69b7f4599937202c9e7a0254f7`、`4dea8874dab92378b2ffe3028b84576b3433dc1b24af0de7a572a23d2ec6c7af`。
