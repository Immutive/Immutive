# #579 の単独ライブラリを #566 の利用例で確認する

[研究時点の #566](https://github.com/Immutive/Immutive/tree/03f884436f9f848bf7fa8da9330cb7114ab725b55f12ed25bafe80b5978eea21/docs/experiments/memoization) と同じ処理に製品版の `Memoize.ByIdentity` と `Memoize.ByValue` を使った。工場の13操作・5参照、設定の36入力・5規則、編集索引、履歴、構造共有木の結果が直接評価と一致した。工場の Undo・Redo・分岐、設定の診断順序と位置、言語切替と2セッション、例外の検査を含む。

## 記録を照合する

このディレクトリで Python 3 を使う。既存の [#566 の生データ](../data/) と照合し、focus の方式別中央値を表示する。欠けた試行、重複、誤値、トレースの違いを検知すると失敗する。

```sh
python3 confirm.py
```

|記録|.NET 10|.NET 11|各ランタイムの照合対象|
|---|---|---|---|
|all|[CSV](all-10.csv)|[CSV](all-11.csv)|[合成負荷](../Bench/method.ja.md)の53条件 × 9方式を1組。477行のチェックサムと評価・失敗件数|
|replay|[CSV](replay-10.csv)・[トレース](replay-10.txt)|[CSV](replay-11.csv)・[トレース](replay-11.txt)|[既存アプリなど](../Cases/method.ja.md)の104通り × 2組。全トレース、192行の過去のチェックサム。プロセスごとに変わる hash-* の16行は同一実行内で HashCache と比較|
|focus|[CSV](focus-10.csv)|[CSV](focus-11.csv)|再利用率100%の rate 3条件と reload 64種を9方式 × 6組。216行の照合と参考計測|

## 製品ディレクトリを指定して再実行する

[元実験の環境](../reproduce.ja.md)と同じく SDK 11.0.101、ランタイム10.0.16 と11.0.1、Python 3、既存依存の NuGet 復元を使う。研究ブランチでこのディレクトリを開く。別のチェックアウトにある[製品ディレクトリ（検証版 d66505e5）](https://github.com/Immutive/Immutive/tree/d66505e5b3c1d7a7753a89705cd618a8fc7dca1a1f6da3681917bd246bc2d7d4/products/Memoization)を引数にする。記録時の `src/Immutive.Memoization/Memoize.cs` の SHA-256 は `290955a14f7f40fbf21920420ab44b31eb5f1b115225dc59e84db84fd1324ec0`。

```sh
dotnet build ../Cases -c Release -m:1
python3 run.py /path/to/product-checkout/products/Memoization
```

最初のコマンドで #566 のアプリと依存 DLL を準備する。[run.py](run.py) は `obj` 以下の新しいディレクトリに製品の csproj と Memoize.cs、元の実験コードをコピーし、試作品への参照と呼出しを差し替える。既存製品と生成器は上で準備した Release の DLL を使う。実行時は `DOTNET_TieredCompilation=0`。出力先は冒頭の Output 行で確認できる。実行後に自動で照合する。再集計には `python3 confirm.py 出力先` を使える。

## 再利用と費用

64文字を16回走査する条件で、同一参照を繰り返すと Identity は両版で2,000回の計算をすべて省略した。毎回同じ内容を別の参照で作り直すと Identity は2,000回すべてを計算し、Value128 は64種の全件を再利用した。再生成した入力の構築は測定区間の外に置いた。

|16走査、参照再利用100%|直接実行|標準 CWT + Box|再入検査付き手書き|Identity|
|---|---:|---:|---:|---:|
|.NET 10|862.9|27.2|25.6|33.2|
|.NET 11|1265.4|26.3|26.7|34.4|

単位は1操作当たり ns、各バッチ平均の中央値。表の4方式で測定中の管理割当は0 B/操作。長さだけ読む場合の直接実行は約6〜7 ns で、キャッシュを使う方が遅かった。時間は共有環境での6組の参考値。全条件20組の再計測、保持量、WASM、AOT、配布物の確認はこの追試の対象外。
