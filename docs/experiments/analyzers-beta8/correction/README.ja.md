# #448 の比較 CSV の訂正

以前の `methods.csv` は、版別の列に C# の戻り値の型を入れていた。`ProductCensus.Row.Result` は型、`Diagnostic` は主診断を表す。前回の `Diagnostic` 列と報告の総数には影響しない。

[訂正版](beta7-corrected.csv) は前回の beta.6 と beta.7 の2ファイルを読み、ファイル名・行・列・メソッド名などで照合した。全1,968件で判定が一致している。診断なし9件、PURE002 は15件、PURE003 は1,944件。今回の beta.7 と beta.8 の比較表にはそれぞれの診断を別々の列に記録し、未知の診断や未確認の件数が合わない場合に処理を停止する。

以前の証拠 ZIP 内の verified ディレクトリを引数にして `python3 -B repair.py /path/to/verified` を実行する。
