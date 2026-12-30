# 比較を再実行する

ローカルのソースとパッケージだけを使う。NuGet の依存パッケージと .NET SDK 10.0.405、11.0.101、dotnet-coverage 18.12.0 が必要。アナライザーはコンパイラー内で動作するので、信頼する入手元のファイルに限る。

1. [beta.6 の製品コミット](https://github.com/Immutive/Immutive/commit/c3feb1b6030b9968b5c1870c2428cc2eedd0efed3be0ea317700b3cf5734e090) をクリーンな状態で使用する。[beta.5](https://github.com/Immutive/Immutive/commit/903f3e5529286c4ccb6ac16f1e0ba128e994d1a3cadff8f13ea1599cec6f1d14) は別の作業ツリーで同様にパックする。生成物は公開リリースではない。
2. Linux で `products/Purity` に移動する。`X` はこの検証ディレクトリを別の場所にコピーしたもの、`BASE` は beta.5 の nupkg、`OUT` は空の作業ディレクトリ。いずれも絶対パスを使う。メソッドの比較は同じ版の製品群のソースを両アナライザーで検査する。
3. 実行中に別の負荷測定を並行させない。受注の検査に使う Immutability はビルドを一度だけ行う。繰り返す場合は同じ DLL を指定し、`legacy.immutability_sha256` の一致を確認する。単独の編集試験は Purity のみを使用する。

```sh
export DOTNET_PROCESSOR_COUNT=4
export DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_CLI_USE_MSBUILD_SERVER=0
export UseSharedCompilation=false MSBUILDDISABLENODEREUSE=1 NuGetAudit=false
dotnet build ../Immutability/src/Immutive.Immutability -c Release --artifacts-path "$OUT/sibling" -m:1
FIXED="$OUT/sibling/bin/Immutive.Immutability/release/Immutive.Immutability.Analyzers.dll"
dotnet pack src/Immutive.Purity -c Release -o "$OUT" -m:1 --disable-build-servers
PKG="$OUT/Immutive.Purity.1.0.0-beta.6.nupkg"
python3 -B eng/quality.py --package "$PKG" --baseline "$BASE" --companion "$FIXED" --out "$OUT/verified"
python3 -B "$X/compare.py" "$OUT/verified/baseline-census.json" "$OUT/verified/census.json" "$OUT"
python3 -B "$X/projects/edits.py" "$BASE" "$PKG" "$OUT/projects.json"
python3 -B "$X/single/run.py" "$BASE" "$PKG" "$OUT/single.json"
```

[型付きの判断](decisions/README.ja.md) と [初回の内訳](selection/README.ja.md) も個別に再現できる。記録済みの測定では `python3 -B "$X/summarize.py"` で表を復元できる。追試の表を作る場合は、コピーした側で `performance.json`、`projects/packages.json`、`single/single.json` と `decisions/beta5.txt`、`decisions/beta6.txt` を対応する追試の結果にそろえる。再ビルドしたパッケージと元のバイナリが同一とは仮定しない。

## 判定方法

- 8か所と128か所では1つの計算を複数の呼び出し元で共有。受注は StructuralView の LegacyOrders をコピー。3条件で結果を照合し、Purity を入れた受注では18・22行に PURE002 が各1件（既定の重大度）出ることを確認する。初回ビルドの後に計算と受注明細に時計を入れて診断を確認し、元に戻してから再測定する。別途、製品の Field 試験でも時計の混入を調べる。
- 初回は各条件1回で、起動順を固定している。初回単独の差を採用根拠にしない。再ビルドは全6順列を使う。時間は各条件の中央値。率は同じ組で計算した比の中央値。目標は未導入比 +10% 以内。CPU と最大常駐メモリはビルド全体の値で、保持された管理ヒープの量とは異なる。
- 文書診断とそれに続く全体診断に分ける。編集試験では各版ごとに新しいプロセスで開始し、実行順を交互に変えた6組を比較。各組で6回の編集の中央値を取る。初回を編集に含めない。時計の有無で診断の内容・位置・重大度を比較する。同一プロジェクトではヘルパーを含む129件、参照先は呼び出し側の128件が対象。
- 条件の違う計測値を足し合わせない。単独の差分試験は検査対象の選定に絞り、パッケージの比較は型付きの戻り値と診断理由の変更も含む。保持メモリの測定は単独試験で使った短い履歴に限る。

## 小規模な編集の追試

初回のビルド比較に含まれた文書要求では8か所の例で時間が延びた。起動順を入れ替え、小さい2条件を再実行する。前のビルドと同じファイルで生成した受注の属性を使う。1つの処理内で初回の文書要求と全体、予熱後の時計追加と復元を測る。プロセスの費用は起動とすべての処理を含む。

```sh
python3 -B "$X/small_edits.py" "$BASE" "$PKG" "$FIXED" "$OUT/small.json"
```

受注の全体診断が6組すべてで長くなったため、同じ例を4条件で追試する。`SEL` は beta.5 から Contracts.cs と PurityAnalyzer.cs だけを候補にした DLL。`GEN` は反対にこの2ファイルだけが beta.5 相当で、ほかの解析コードを候補にした DLL。後者は Construction.cs のコメントの文言が候補と1行異なる。既定の Release 構成で両方をビルドする。比較する4条件すべてで同じホストとパスを使い、各プロセスを起動する前にアナライザー DLL を差し替える。各条件が各位置に1回ずつ現れ、隣り合う2条件の順序も全12通りになる。

```sh
python3 -B "$X/isolate.py" "$BASE" "$PKG" "$FIXED" "$GEN" "$SEL" "$OUT/isolated.json"
```

各組で時計の追加・復元を交互に6回行い、文書と全体の時間の中央値をそれぞれ求める。組内で基準版に対する比を取り、さらに組をまたいで中央値を求めた。小規模な追試の最初の2条件と4条件の結果は別々に集計する。先行する測定の不利な値も残す。

[小さい例の表](tables.ja.md) の末尾は `python3 -B review_small.py` で復元する。受注例の4組での baseline は beta.5、selection は選定の変更、generics は型付きの判断への対応、package は beta.6。プロセス CPU 差は1プロセスで実行する両診断に共通で、各行を合計しない。
