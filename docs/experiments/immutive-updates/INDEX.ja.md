# #289　行の位置を別の下書きで再利用する

[Issue #289](https://github.com/Immutive/Immutive/issues/289) ・ [使い方](README.ja.md) ・ [前回の検証](RESULTS.ja.md)

## 問い

前回は同じバッチを使い続ける場合に位置を再利用できた。グリッドは入力のたびに下書き全体を読み直す。新しいバッチを毎回作っても、キーから位置を引く処理だけを共有すれば、手書きと同じ費用に近づけるか。班の合計と計画全体の終業を検査し、利用者に結果を返すまでの差も調べる。

## 何を共有するか

- [RowIndex](src/Immutive.Updates/RowIndex.cs) は親ごとに持つ。空でないバッチの初回検査で全行を走査し、キーと配列内の位置を記録する。辞書は最後まで走査できた場合だけ公開する。重複しているキーは位置の代わりに重複を記録し、そのキーを変更する場合だけ拒否する。
- [UpdateBatch](src/Immutive.Updates/UpdateBatch.cs) は毎回独立して変更を保持する。置換後も同じ比較器でキーを確認する。読み出した配列の参照が前回と違う場合は、同じキー・同じ順序でも位置を引き直す。対象の追加、作業中の文字列、エラーはバッチ間で共有しない。
- [PlanStore](samples/Planning/Program.cs) は版を照合してから、既存の班だけに索引を用意する。利用はロック内に限る。画面の並べ替えは原本を変更しない。確定で版が変わったら全班の索引を破棄する。別の版で同じ ID が別の作業に割り当てられたかどうかは、索引からは判別できない。
- [PlanRules](samples/Planning/Plan.cs) は両方式で同じ。変更対象の班の合計を入力時にも計算し、確定時は全班を検査する。位置を再利用しても親の検査と確定時の配列コピーは残る。

## 追試方法

実験のディレクトリで実行する。前提は [README](README.ja.md) に記載した。ローカルの実験版は `0.1.0-alpha.2` に分けた。以前のパッケージをキャッシュから選ぶ事故を避けるため、検査ごとに空のキャッシュも使う。

```sh
python3 verify.py --fetch --jit
python3 tests/grid_ui.py
python3 tests/grid_latency.py
```

.NET SDK 10.0.405 の GitHub Source Link ではこのリポジトリの 64 桁のリビジョンを扱えない。ソース書庫と Git 作業ツリーのどちらでもビルドできるよう、この実験の [Directory.Build.props](Directory.Build.props) でソース管理情報の自動取得を無効にした。

### サーバーの反復測定

```sh
set -e
export DOTNET_TieredCompilation=0
for run in 1 2 3 4 5; do
    echo "Run $run"
    dotnet tests/BatchTests/bin/Release/net10.0/BatchTests.dll
    dotnet samples/Planning/bin/Release/net10.0/Planning.dll --compare-grid
done
```

- Linux x64、.NET 10.0.16、Release。プロセスごとにウォームアップし、順番を入れ替えた 7 ラウンドの中央値を取る。割当は `GC.GetAllocatedBytesForCurrentThread` で測る。保持メモリは原本を共有して複数のオブジェクトを保持し、`GC.GetTotalMemory(true)` の前後差で推定する。共有環境での探索的な測定であり、小さな差の再現性は保証しない。
- [センサー](tests/BatchTests/BatchComparison.cs) は 1,024 行の配列で、1 行の変更と残る 1,023 行の参照共有を検査する。1 ラウンド 1,500 回。保持量は同じ原本を参照する 128 個の索引から求める。
- [作業計画](samples/Planning/GridComparison.cs) は同じ作業 ID を持つ 2 班。人数は各行 1 人、上限 99 人で、1 班の行数を 3・32・96 と変える。`PlanStore.Submit` に文字列を含むリクエストを渡し、変換・検証・応答オブジェクト作成までを測る。HTTP と JSON は含まない。初回は新規ストアの作成を含む。同じセルの 2 人と 3 人を交互に入力する場合と、先頭行・末尾行を切り替える場合には準備済みのストアを使う。それぞれ 2,500 回。16 回の連続入力はストア作成から 180 組、検査・確定・次の版の検査はストア作成から 400 組。保持量は 512 個のストアで 1 班だけを編集して求める。
- [ブラウザー](tests/grid_latency.py) はローカルの別々のサーバーで 2 班各 96 行を表示する。Playwright で同じ欄に 2 人、3 人と交互に入力し、Chromium の入力イベントから「確定できます。」の DOM 反映までを計る。150 ms の入力待ち、HTTP と JSON、画面の処理を含む。ピクセルの描画完了は測らない。各方式で 2 回の慣らし後、順序を交互にして各 24 回。95 パーセンタイルは昇順で 23 番目の値。
