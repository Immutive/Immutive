# [#525](https://github.com/Immutive/Immutive/issues/525)　診断取得の途中でキャンセルして再実行する

## 再現

.NET SDK 11.0.101 と Python 3 を用意し、このディレクトリで実行する。`PKG` は検証する nupkg ファイルのパス。実行時のパッケージ名と SHA-256 は [実行記録](run.txt) を参照。

```sh
DOTNET_PROCESSOR_COUNT=2 python3 run.py "$PKG"
```

一時ディレクトリにパッケージ内の `Immutive.Purity.Analyzers.dll` を展開し、SDK 同梱の Roslyn と組み合わせる。パッケージの Generator で属性を生成してから、同じ DLL の Analyzer と試験用 Analyzer を同じドライバーに渡す。

## 確認範囲

128 個のメソッドが `Rate.Add(line.Quantity)` を呼ぶ。Purity がコンパイル開始時に設定キーを問い合わせたことと、試験用 Analyzer が呼び出し側のメソッドを 8 件処理し始めたことを確認し、未完了の診断取得要求をキャンセルする。固定時間の待機でキャンセルのタイミングを決めず、試験用 Analyzer のコールバックと同期する。

同じ `CompilationWithAnalyzers` で再試行し、診断がないことを確認する。次に、呼び出し側の構文木と Analyzer のインスタンスを維持して `Rate.Add` の構文木だけを置き換える。変更後のコンパイルごとにドライバーを作り、時計を読むときは全 128 件で `System.Environment.TickCount` の位置に PURE001 が出て、復元すると診断が消えることを検査する。

事前キャンセルとは別の追加試験で、標準試験の件数には含めない。並行解析を無効にした単一の試行であり、Purity 内の特定の命令やキャッシュ更新中に処理が中断したか、キャンセルの応答時間や並行実行時の挙動は確認していない。
