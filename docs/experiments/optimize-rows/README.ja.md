# 通常の編集画面で行の再検索を省く

[#482](https://github.com/Immutive/Immutive/issues/482) の追試。業務コードとプロジェクトは同じものを使い、ビルドで Optimize を追加する。元の3アプリで候補が0件だった整数 LINQ の置換は今回も0件。増えたのは StructuralView が生成する編集用の表のバインドである。

## 再現

SDK 10.0.405、Python 3.12。製品の検証点は [#483 の実装](https://github.com/Immutive/Immutive/tree/d1a9ca688f5447ee2a3e2d0ac55391856f0cc5c2242fd0d55d052bdc0cef04ba)。このブランチのルートから、別の空きディレクトリを使う。信頼できるリポジトリとローカルパッケージで実行する。同じ版を作り直すときは新しい NuGet キャッシュを使う。

```sh
git worktree add --detach ../row-product d1a9ca688f5447ee2a3e2d0ac55391856f0cc5c2242fd0d55d052bdc0cef04ba
here=$PWD/docs/experiments/optimize-rows
product=$PWD/../row-product
export NUGET_PACKAGES=$PWD/../row-cache
(cd "$product/products/Optimize" && dotnet pack src/Immutive.Optimize -c Release -o artifacts/feed)
package="$product/products/Optimize/artifacts/feed/Immutive.Optimize.0.2.0-beta.2.nupkg"
python3 -B "$here/run.py" "$package" --root "$product" --late --modes auto plain off explain --stage ../row-stage
python3 -B "$here/observe.py" "$package" --root "$product"
python3 -B "$here/run.py" "$package" --measure ../row-stage --modes plain auto
```

- `plain` は同じ StructuralView 開発版で Optimize 参照なし。`auto` はパッケージ参照だけ、`off` は無効、`explain` は選択根拠を出す。`--late` は Directory.Build.targets で指定し、未指定ならコマンドラインで指定する。ビルド時に復元したパッケージの SHA-512 を検査。生成ファイル数とサイズは全生成器の合計。初回は依存先のビルドを含み、ビルド時間の差を採否に使わない。
- 通常プログラムを先に起動。業務ソースを書き換えずに既存検査を通した後、時間測定用のビルドだけ起動点 Program.cs を差し替える。受注の測定は Razor の partial クラスに測定用コードを足して実際の Validate と Total を呼ぶ。工場は Browser とソースを共有する Checks の Editor.Read と Copy。設定の read は Keys と ByKey の同じ読み方を再現し、repair は実際の DraftRules.Validate を呼ぶ。いずれもブラウザー描画、通信、DB書込の速度を含まない。
- `observe.py` は回数だけを測る別プロセス。作業用コピーの既存検査の終了直後と測定ドライバの終了直後に読み取る。追加したカウンターは製品には含めない。indexed は構築時または読み取り時に索引で判定した回数で、キーが存在しない場合を含む。reuses はそのうち構築を伴わなかった回数。slots は確保した配列の累計要素数。検査と測定ドライバの入力の出現割合は実利用の頻度とは異なる。
- 時間測定は回数観測を含まない。Release、段階コンパイル無効、最初に正解と照合し1区間を暖機、その後7区間。区間内の1操作当たりの時間の中央値、最小、最大（µs）、呼び出しスレッドの割り当て中央値（B）。正解検査込み。新規セッションを作る操作と開いたまま繰り返す操作を分ける。工場の全行は1区間1操作。アプリ間で絶対時間や操作数を合算しない。逆転とばらつきに注意。

## 方式の比較と失敗

このブランチの製品ディレクトリは、初回走査に成功した原本と選択関数に限定して辞書を遅延構築する最初の実験である。実行には #464 のローカル 0.2.0-beta.1 を渡し、--root にこのチェックアウトを指定する。旧版で --late を指定したとき、off でも工場で7件が生成されて検査が止まることを再現した。MSBuild の設定取得が早すぎた。新しいパッケージでは compiler config 出力直前に決める。モジュール初期化中に計測して終了する案は終了時に停止したので捨てた。

試作の全行比較では工場で大幅短縮があった一方、受注16行の再検証は33.978 → 47.294 µs、設定32行の新規編集を含む読出しは9,160 → 10,072 B。ばらつきが大きく、製品の性能判断には後掲の独立測定を使う。辞書の再構築、整数ハッシュの偏り、失効後の保持、異なる表の参照で古いハンドルに辞書が残ることを考慮し、製品では下書きの1表だけに直接位置配列を持たせた。間隔が広いキーは固定幅の上限を超えるため見送る。

## 何を証明できたか

- Immutability の宣言は候補の選別。キーを読むコード自体は、同一プロジェクトで宣言された非派生・非 partial の sealed record class のコンパイラー生成 int プロパティと確認する。独自の getter や属性の名前だけから読み取りを省略しない。
- StructuralView の原本、キー、現在の下書き、失効の情報を利用。ImmutableArray の元配列と選択関数の参照が一致したときだけ位置を使う。重複は検索したキーだけが例外。未検査の末尾の null が先行する重複の例外を追い越さないように初回は従来どおり。確定時に切り離す。
- ValueCollections の値に対する既存の整数集計、Purity の純粋性検査、Invariants による構築時検証は併用できる。3アプリのキー索引の直接の根拠には使わない。特に未確定中の制約成立、外部関数の例外の有無、キーの一意性を推測しない。業務規則の呼出回数を減らしていない。

## 製品での観測

[実行経路](paths.txt) ・ [時間と割り当て](results.csv)。Linux x64、.NET 10.0.16。通常版と自動版の実行順を入れ替えた2回で、どちらも中央値が下がった操作は28件中15件、上がった操作は6件、順序により逆転した操作は7件。第1試行では10件、第2試行では9件で中央値が上がった。小さな差や区間が重なる結果には改善を断定できない。各回で測ったのは同じ数の操作であり、利用頻度で重みを付けていない。

| アプリ | 生成箇所 | 既存検査のキー検索 | 既存検査での構築後再利用 | 測定ドライバでの構築後再利用 / キー検索 |
|---|---:|---:|---:|---:|
| 工場 | 7 | 3,154 | 1 | 92,671 / 192,032 |
| 設定 | 1 | 347 | 0 | 241,851 / 491,726 |
| 受注 | 1 | 2 | 0 | 919,442 / 999,462 |

各構成で工場598、設定124、受注1,525件を確認。通常版・off の選択は0件。auto の生成ファイル数増分は0で、生成したソースのバイト数は工場 −105、設定 −15、受注 −15（型引数が一つ減る）。アプリ DLL のバイト数は同じ。ライブラリのコードやパッケージ、ビルドの費用はある。既存検査で使われたのは工場1表のみ。測定ドライバでも工場7表すべてを高速化できたとは判定しない。

| 操作 | 通常 → 自動の中央値 µs | 逆順の通常 → 自動 µs | 第1試行の割り当て B |
|---|---:|---:|---:|
| 工場 4,096 行の製品・速度 | 423843 → 4717 | 447584 → 4033 | 5603256 → 5603256 |
| 工場 128 行のコピー | 30114 → 770 | 28878 → 508 | 707272 → 707272 |
| 工場 2 行の編集開始と1セル | 59 → 127 | 35 → 49 | 23320 → 23320 |
| 設定 32 行を全件読む | 21.02 → 5.53 | 21.28 → 10.33 | 8088 → 8088 |
| 設定 32 行を開いて読む | 26.65 → 13.66 | 22.79 → 22.12 | 9160 → 10104 |
| 受注 100 行の再検証 | 265.44 → 59.82 | 198.02 → 69.73 | 53144 → 53144 |
| 受注 16 行の新規検証 | 77.02 → 81.84 | 77.08 → 80.68 | 42224 → 42488 |

新しいセッションを作るだけでも通常版にコストがある。CSV の original は同じ plain のアプリで Editing だけを変更前の 4d4df3a9 のソースからビルドした対照。工場の編集開始は変更前の2行23,312 Bが変更後の通常版23,320 B。Draft に参照が1つ増える。元の表を探索しない操作、起動、レンダリングも速くなるとは言えない。位置配列のデータは4,096連番なら16 KiB、最大64 KiB。これに配列ヘッダー、選択関数と既存の原本への参照を含む管理オブジェクトがある。この上限はアプリの全保持量や既存のハンドル別辞書には適用されない。ヒープ常駐量の長期変化は未測定。

タイミング取得は別作業のビルドを止め、taskset -c 3、DOTNET_PROCESSOR_COUNT=3。逆順は --measure の --modes auto plain。通常プログラム検査は PR 準備中のスナップショット、別プロセスでのカウンターは分岐整理後、並行読者向け公開順の修正前。時間測定では測定済みアプリの出力先に検証点の Editing を再ビルドして揃えた。アプリと生成器は共通。最終版の回帰検査は #488 の Linux・Windows CI を参照。

## 手書きとの比較

[別のカート例](Cart/Program.cs)で、行の入替え・削除・確定がない間の全行の数量を読む。4,096行で毎回 Fields を開く実装は off 186.5 ms、auto 1.43 ms。表を単一のローカル変数にすれば off 3.33 ms、auto 0.59 ms。手書きで項目まで全件保持した場合の off は 0.147 ms、定常時の割り当て0 B。手書きの初期構築は表を暖機した後でも 857,264 B の割り当てがあり、行の削除や確定を扱う作り直しを比較に含めていない。自動版の毎回の Fields での割り当ては 2,686,976 B で改善していない。カーソルの参照同一性や失効判定を保った割り当て削減が次の候補。

カートは5製品＋Optimizeのローカルキットの例。展開後のルートで次を実行する。パッケージを作り直す場合は Cart.csproj にあるローカル版を別の作業ツリーで指定し、Core、Validation、Editing の版を揃えて Invariants、Immutability、Purity、ValueCollections とともに feed へ pack する。Immutive.Optimize は上記コマンドで作成する。試作の StructuralView は使用しない。

```sh
export DOTNET_TieredCompilation=0
dotnet run --project Cart -c Release -p:ImmutiveOptimize=off -- 4096 --compare
dotnet run --project Cart -c Release -p:ImmutiveOptimize=auto -- 4096 --compare
dotnet run --project Cart -c Release -- 256 --edit
```

## 追試 1.1.0 との混在とセッションの寿命

開発版のビルドに使う3パッケージと、旧版の3パッケージを一つのローカルソースに置く。旧版は [StructuralView 1.1.0 のタグのソース](https://github.com/Immutive/Immutive/tree/5c37431a122fba0f3ef36a1fd84262979115e223119a5b356651c14d46ea8f20/products/StructuralView) を SDK 10.0.405 で組み立てた。公開バイナリの再取得や、ビルド後の DLL 差し替えの試験はしていない。開発版の検証点、キットの版番号と Cart は上記と同じ。キットの中身を別のディレクトリに展開し、以下の kit をその絶対パスにする。調査ブランチのルートから実行する。

```sh
export DOTNET_PROCESSOR_COUNT=1
here=$PWD/docs/experiments/optimize-rows
product=$PWD/../row-product
work=$(mktemp -d)
git archive 5c37431a122fba0f3ef36a1fd84262979115e223119a5b356651c14d46ea8f20 products/StructuralView | tar -xC "$work"
cp -R "$kit/feed" "$work/feed"
for p in StructuralView StructuralView.Validation StructuralView.Editing; do
    dotnet pack "$work/products/StructuralView/src/$p" -c Release -o "$work/feed" -m:1
done
python3 -B "$here/compatibility.py" "$work/feed" "$product"
mkdir "$work/lifetime"
cp "$here/Cart/Cart.csproj" "$work/lifetime/"
cp "$here/Lifetime.cs" "$work/lifetime/Program.cs"
cd "$work/lifetime"
export NUGET_PACKAGES="$work/cache"
for mode in off auto; do
    dotnet build -c Release -p:ImmutiveOptimize="$mode" --source "$work/feed" -o "../check-$mode"
done
for mode in off auto auto off; do
    DOTNET_TieredCompilation=0 dotnet "../check-$mode/Cart.dll" "$mode"
done
```

[組合せの検査](compatibility.py) は各構成で別のプロジェクトを作り、同じ256行の入力、保留中の別行の変更、訂正、Undo、Redo を実行する。旧版のみ、新しい Core と古い Editing、Optimize を外した開発版、off は既存の Rows を選択。開発版で explain を指定すると IndexedRows を選択。混在時の説明は「Editing does not provide IndexedRows」。すべて標準出力が一致し、訂正後と Redo 後の合計は769。日英で共通の README のカート例は Optimize、Editing、Immutability の直接参照でビルドでき、5を返した。

[保持量の試験](Lifetime.cs) と [2試行の結果](lifetime.txt)。Linux x64、.NET 10.0.16。検査用にだけリフレクションで位置配列の弱参照を得る。原本1個を共有する128セッションで同一の2行を検索した後、強制 GC 後のマネージドヒープ増分を比べた。モデルは基準測定前から存在する。観測用の弱参照と一時的な測定誤差を含み、実プロセスの常駐量は測っていない。

| 行数 | キー間隔 | off の増分 B | 自動の増分 B | 128 セッションの差 B |
|---:|---:|---:|---:|---:|
| 16 | 1 | 77,824 | 98,304 | 20,480 |
| 4,096 | 1 | 77,800 | 2,187,240 | 2,109,440 |
| 8,192 | 2 | 77,800 | 8,478,696 | 8,400,896 |

- 1表の上限はプロセスの上限にならない。4,096行で1セッション当たり約16.1 KiB増。新しい原本を読み込み、失効した入力欄を保持したまま強制 GC を行うと、自動版の位置配列は128個から0個になった。一方、セッションそのものは両構成とも128個残る。古い欄を手放すとどちらも0個だった。
- 4,096行で128セッションずつ開いて原本を入れ替え、合計12,800セッションを終了した。1,280セッションごとに強制 GC。区間内の自然な第0世代回収は off で全区間0回、自動で各1回、合計10回に増えた。第1・第2世代は両方0回。最後の強制回収後は両試行とも off 223,144 B、自動226,248 B。強制回収のない長時間運転、同時書き込み、異なる原本を保持する画面での増加率には換算できない。
