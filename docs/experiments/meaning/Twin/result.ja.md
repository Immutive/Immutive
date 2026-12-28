# 矢印を 1 本変えると審査が逆転する例を探す

1,000 円の商品 10 個、値引き 0 円、税率 10%、11,000 円を超えると要審査。値引きの前後どちらに課税しても、いまは 11,000 円で審査不要。どの入力を変えると違いが見えるか。

.NET 10 SDK で Twin から実行する。

```sh
dotnet build -c Release -m:1 -p:UseSharedCompilation=false
dotnet bin/Release/net10.0/Twin.dll --write obj/evidence
dotnet bin/Release/net10.0/Twin.dll --compare obj/evidence/Invoice.mmd
dotnet bin/Release/net10.0/Twin.dll --compare obj/evidence/Rerouted.mmd
```

最初の図は [C# の配線](Quote.cs) から復元した図。次の図では `Net -->|net| Tax[Tax]` の始点を `Subtotal` に替えた。図のコピーを編集して `--compare` に渡すと、元の C# と比べて違いが出る入力を探せる。`--write` は両方の生成コードと反例も保存する。

## 何を比べたか

[配線の変換](Wiring.cs) は Roslyn のシンボルと引数の対応を使う。`Tax(percent: rate, net: net)` も引数名で結ぶ。図を経由して [#297 の型付きグラフと生成器](../Scale/Flow/FlowGenerator.cs) に合流する。業務式は [Invoice.cs](../Scale/Invoice.cs) を共有し、明細の合計には [Pricing.Total](../Purity/Pricing.cs) に対応する [Running](../Scale/Running.cs) を使う。

[実験](Program.cs) は入力 4 項目の 7 × 7 × 5 × 5 通りを同じ初期版から分岐させる。最小の基準はこの範囲で変えた入力項目数。返品や小数桁だけの違いも含む。2 配線とも、C# 経由と DFD 経由で生成コード全文が一致し、各 1,225 件の出力・実行順・値の変化が一致した。出力は生成前の C# 関数の直接実行とも照合した。

| 観測した違い | 件数 | 最少変更の例 | 値引き後に課税 | 値引き前に課税 |
|---|---:|---|---|---|
| 請求額の数値 | 640 | 1,000 円引く | 9,900 円 | 10,000 円 |
| 数値は同じで decimal の表現が異なる | 120 | 値引き 0.00 円、税率 12.5% | 11250.000 | 11250.00 |
| 審査判断 | 8 | **11 個にして 1,000 円引く** | 11,000 円・不要、2 段実行 | 11,100 円・必要、5 段実行 |
| 再実行した計算の列 | 40 | 値引きの 0 を 0.00 にする | 4 段実行 | 3 段実行 |

行間に重複がある。最後の例は両者の出力ビットが同じでも、税額の再計算有無が違う。1 項目ずつ変える試験だけでは今回の審査差に気付けない。

## 範囲

[The synchronous dataflow programming language Lustre](https://www-verimag.imag.fr/~halbwach/lustre-ieee.html) §4.2 の COMPARE と同様に、同じ入力を 2 系統に与えて観測結果を比べる。今回は有限列挙であり、一般の等価性は証明しない。対象はこの請求モデルの直列なローカル宣言、引数・ローカルの直接接続、名前付きタプルの返却。式の自動逆生成、任意の Mermaid や時系列のフィードバックは扱わない。

型違い、入力不足、循環、時計参照、引数内の計算、再代入、対象外の呼び出し、識別子衝突、C# の実行順が入れ替わる例を拒否した。純粋でも算術例外の順序は変わり得るため、C# 経由では生成された実行順を照合する。この検査は既存生成器の内部名に依存する。
