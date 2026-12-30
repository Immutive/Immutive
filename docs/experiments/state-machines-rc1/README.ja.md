# 送信前に記録の上限を調べる版の再計測

[#479](https://github.com/Immutive/Immutive/issues/479) の判断材料。通常の小さな依頼でも、保存する操作計画に照合記録が入る余地を確認する版で測った。記録本体を再度直列化する大きな依頼の時間は含めていない。

[計測したソース](https://github.com/Immutive/Immutive/tree/249108d0c177bcab21d2e95a2109e8445f57ecb057c4c9575cea673e508550eb/products/StateMachines) の `products/StateMachines` で、別の空の出力先を使う。計測対象はローカルの 0.1.0-rc.1 で、実行したパッケージの SHA-256 は `e34055c9bad078d6fff1366fef43529f45a1a37469234efee8c7adf37e6b22ad`。その後、案内と埋め込みデバッグパスが変わり、最終梱包物は異なる。再計測では新たに作ったパッケージを指定する。

```sh
dotnet pack src/Immutive.StateMachines -c Release
python3 -B verify.py --package packages/Immutive.StateMachines.0.1.0-rc.1.nupkg --measure artifacts/recheck
```

Linux x64、Xeon Platinum 8573C、CPU 上限4、overlay、.NET SDK 10.0.405、ランタイム10.0.16、SQLite 3.46.1。別プロジェクトのビルドと試験が並行して動いていたため、[最初の測定](../../../products/StateMachines/PERFORMANCE.ja.md)との時間差を変更の効果とは判定しない。同じ実行内の比較で選択の傾向を確認した。仮想環境、JIT、ディスクに左右される。

## 選択の目安

- [100組の連続入力](profile.csv) では、100万件の中央値は手書き4.59 ms、通常の規則20.41 ms、構造体4.43 ms。すべて割当0 B。構造体でも p99 は22.17 ms で手書きの17.84 ms より長い。適用条件は [同じ規則・同じ拒否の照合](../../../products/StateMachines/tests/CostProfile/README.ja.md) を参照。10万件のログ保持は約39.8 MB、再構築の追加保持は約6.52 MB。再構築は1万件3.16 ms、10万件38.16 ms。
- [手書きとの80組の比較](costs.csv) と [測定値](samples.csv) ではメモリ上の同期実行は手書き515 ns、製品394 ns。復旧は467 ns と479 ns。初期化は134 ns と252 ns。ホストの通信は含まない。
- [ファイル](disk-cost.csv) では128件の実行で1件当たり1.36 ms、再開2.62 ms。別の保証を持つ [索引版8組](indexed-cost-summary.csv) と [測定値](indexed-cost.csv) では同じ SQLite 保存層で確定まで手書き11.10 ms、製品11.45 ms。応答消失時は11.41 ms と11.16 ms、要確認は9.87 ms と11.20 ms。索引版の制御コストだけを比較した。
- [一括の比較](group-cost-summary.csv) と [各応答](group-cost.csv) では到着済み32件をまとめると中央値412.04 ms から15.90 ms、64コミットから2コミット。8件の最後だけ50 ms 待つと、最初の結果は一括65.02 ms、4件ずつで12.97 ms。停止を隔離する場合は所有者を分ける。

実測は保証値ではない。単純な規則から始めて必要な箇所だけ構造体を検討する。保存ではコミット回数が重要だが、独立に結果を返す必要がある対象は分ける。200万件での履歴量比較は元の検証を参照し、今回の再測定には含めていない。
