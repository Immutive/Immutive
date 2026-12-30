# Purity の並行開発と照合（#536）

3アプリの Model.cs からファクトリを生成するレコードを抜き出し、生成器と同じ Roslyn の型・規則を調べる。入力の宣言、Immutability のマーカー生成器と解析、Invariants の属性宣言は [main の検証時点](https://github.com/Immutive/Immutive/commit/64276a82a23e257ec45c75ec9a0c5727345927941a12d3a062bdca8707c4a347) で固定した。比較側のコピーでは [PR #532 の検証時点](https://github.com/Immutive/Immutive/commit/7b4085b6d8bf61ef12ad0310bbf4e0bbe24f1b97c19f289e05de2c09a6ad3bff) の Purity 解析ソースだけを差し替える。

このフォルダーから実行する。Python 3.12、.NET 10 SDK、Git、上記2コミットのローカルオブジェクト、ビルド依存が必要。2組のソースを git archive で新しい作業先に展開する。

```sh
d=$(mktemp -d)
python3 -B run.py "$d/crosscheck"
```

各実行では、試作の Proof.Pure の判定が、Purity の Inspection を仮定なしで直接呼ぶ判定、手書きの期待値の両方と一致するか確認する。アプリの5規則と、追加の整数式、明示的な checked、変数による除算、時計参照が対象。Proof.Immutable についてはモデルの検証に加え、宣言なしと可変プロパティの拒否を確認する。生成される Range の判定は5規則に含めない。アプリ実行、全機能の互換性、実行時間はこの比較の対象外。

[実行結果](results.txt) は Linux x64、SDK 10.0.405。両版で通常設定の5件を許可し、checked では加減算を含む工場と受注の Fits が PURE002 となり3件を許可した。追加の長い整数式も通常設定のみ許可。時計は PURE001、明示的な checked と変数除算は PURE002。2つの型の反例も拒否し、この範囲では版による差はなかった。
