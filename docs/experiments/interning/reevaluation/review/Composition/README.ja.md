# #314　統合後の両ライブラリを参照する

価格の「1.00」と「1.0」を表示上で区別したいとき、比較の条件と保持の責任がどこにあるかを調べる。#593 の統合後、[main 66c407a9](https://github.com/Immutive/Immutive/commit/66c407a90b3993744e0075b97549c69b484b0ab4c22dafc06ec5a748a8bad0da) で Interning のモデル DLL と Memoization を同じ呼出側から参照する。製品間の依存はない。単一スレッドで呼出回数を計測する。性能測定とは分離した。

## 再現

このディレクトリで SDK 11.0.101 と .NET 10・11 を使う。統合版のチェックアウトがあればその絶対パスを IntegratedRoot に設定する。既存の作業フォルダーを変更しない例を示す。

```sh
set -e
root=$(mktemp -d)
git fetch origin main
git worktree add --detach "$root/integrated" 66c407a90b3993744e0075b97549c69b484b0ab4c22dafc06ec5a748a8bad0da
dotnet build -c Release -p:IntegratedRoot="$root/integrated" --disable-build-servers -m:1 -p:UseSharedCompilation=false -warnaserror
for v in 10 11; do
  for s in 0 1; do
    DOTNET_gcServer=$s dotnet bin/Release/net$v.0/Composition.dll
  done
done > "$root/result.txt"
diff -u observed.txt "$root/result.txt"
```

[検査](Program.cs) と [出力](observed.txt) を照合する。ランタイムの版と実際に選ばれた GC 方式は実行環境によって異なる。プロセッサが1個と認識される環境ではサーバー GC が選ばれないことがある。

## 観測結果

- 同じ価格を持つ商品 A と B、桁だけを変えた A、元の A、共有していない同額の価格を順に表示した。子の代表を ByIdentity に渡した場合の累積計算回数は 1、1、2、2、3。別の商品でも同じ子なら再利用し、1.0 と 1.00 の表示を保てた。A に戻ると最初の参照が戻る。
- 同じ代表を ByValue に渡しても、Price の既定の比較器では 1.0 に対して 1.00 を返した。表示に必要な区別が既定の値等価性にはない。これは計算に対する比較器の選択を誤った例。Interning は他の比較器の契約を変えない。
- 弱い表と ByIdentity のほかに、容量1の ByValue を参照等価の比較器で併用すると、保持中のキーは回収されなかった。別のキーで押し出すと回収され、同じ構造で次に読み込むと再計算された。参照を比較する規則と、参照をいつまで持つかは独立。試験のために明示的に GC を実行しており、実アプリでの回収時期を示すものではない。
