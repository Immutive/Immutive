# #425　呼び出しごとの採否とアプリ全体の差

[使い方](README.ja.md) ・ [生成器](Generator/CallGenerator.cs) ・ [実行時の選択](Runtime/Adaptive.cs) ・ [実装の検査](Runtime/Proof.cs) ・ [境界例](tests/Auto.cs)

## どこに効いたか

同じ C# をパッケージあり・なしでビルドした。自作と NuGet の両方で入力分布に応じた採否を確認した。アプリの終了時刻まで短縮できるかは別途計測が必要だった。

|処理・入力|通常 ns/回|自動|常に候補|手書き|
|---|---:|---:|---:|---:|
|自作の金額変換、反復|127.31|43.89|53.25|5.71|
|自作の金額変換、64値循環|130.56|152.85|188.61|152.75|
|別プロジェクトの金額、反復|125.52|45.29|47.29|6.60|
|QuantConnect の Decimal、反復|124.14|40.50|36.25|5.40|
|同じ箇所、64値循環|137.88|123.78|169.20|158.84|
|同じ箇所、再度反復|182.13|40.40|36.47|13.09|
|同じ箇所、同値で異なる参照|171.70|50.72|45.06|15.21|
|QuantConnect の Double、反復|174.60|37.65|28.40|4.62|
|短い文字列の先頭行、64値循環|225.63|50.30|50.59|39.05|

[通常・手書き](evidence/plain.csv) ・ [自動](evidence/adaptive.csv) ・ [常時](evidence/force.csv) ・ [診断](evidence/adaptive.log)。[対象の C#](trials/Consumer/Program.cs) は同じ5か所を通る。1段階あたり 131,072 回 × 7 組の中央値、さらに方式の実行順を回した3プロセスの中央値。単一スレッド、段階的コンパイル無効。データ生成と最初の4,096回は除外。割当と時間はハッシュ集計を含む。CSV の first_ns は最初の測定組の1回あたり。手書きは専用の1件保持か先頭だけの切り出し。自動の先頭行は 192 → 41.04 B/回、数値は 0 → 0 B/回。decimal のビット列、double の符号、文字列の参照、例外型と引数名も別に比較した。

診断は別プロセスで実施。各数値変換で採用83回、見送り28回、連続不一致による撤回1回。先頭行では111回採用した。自動の判断は各候補の実行部分だけを比べ、計測や検査、共通の分岐の費用は引かない。違う入力を順に使うため、処理の重さが偏ることもある。強制より損を減らせても、通常版に負けるケースが残る。

## 単価と累積の違い

[金額変換の累積費用](evidence/cost.csv) は、両方にパッケージを参照し、生成停止と自動を起動順を入れ替え7回ずつ取り直した。各プロセスでループに入った時点から測り、プロセス起動を除く。65回目に初めて実装を検査する。計測中の割当の中央値は最終的に 1,184 → 11,624 B だった。保持量とは異なる。

|同じ金額を処理した回数|生成停止 ms|自動 ms|
|---:|---:|---:|
|1|8.65|12.94|
|64|8.66|12.95|
|65|8.66|55.27|
|512|8.69|63.66|
|131,072|28.51|69.39|
|1,048,576|179.25|129.49|

この例では約13万回時点でも初期費用が残り、約105万回で短縮に転じている。その間の境界は測定していない。[キットの実行記録](evidence/demo.txt) では同じ呼び出しの use → pass → use、連番処理の除外を確認できる。

## プロセス起動から出力・終了まで

[NLedger](https://github.com/dmitry-merzlyakov/nledger/tree/2374b410486fb84d09c612db42dcbb54a3056830) の本体292、CLI 2、Python 拡張16の C# を編集せず、同じ SDK プロジェクトで両版を再ビルド。本体・CLI にパッケージを追加した。上流の配布バイナリそのものの評価とは異なる。Python 処理は使わない。28日間の合成仕訳で起動順を交互に変えて7組。通常版と出力の SHA-256、長さ、終了状態を照合した。

|処理|件数|通常 → 自動 ms|自動が速い組|ピーク RSS MiB|
|---|---:|---:|---:|---:|
|残高|128|533.00 → 468.84|6/7|43.82 → 44.14|
|明細|128|851.47 → 875.71|4/7|81.50 → 81.33|
|残高|10,000|1,817.50 → 1,496.60|5/7|173.70 → 173.01|
|明細、先頭512件を表示|10,000|3,805.92 → 3,136.33|4/7|192.81 → 192.49|

[通常の起動](evidence/ledger.txt) で1万件の残高は中央値が17.7%短く見えた。別の診断で12候補中、頻度が64回を超えたのは3か所。BigInteger.Parse と Pow が採用され、日付は見送り。128件の残高ではまだどの判断も終わっていない。

[同時起動の追試](evidence/paired.txt) で1万件の残高は逆に7組中6組、明細は4組で自動版が遅かった。[通常版同士の対照](evidence/control.txt) でも残高の組ごとの差は −68% から +201%。同時起動には資源の競合もある。いずれの実行方法でも一律の効果を主張できない。

そこで残高1万件を[同じ仮想 CPU で同時起動](evidence/pinned.txt)し、終了までの各プロセスの CPU 時間（ユーザー＋システム）を比較した。各組の変化率 (自動 ÷ 通常 − 1) の中央値は −1.42%、7組中6組で自動が短い。[同じ CPU で通常版同士](evidence/pinned-control.txt) を比べると中央値 +0.85%、範囲 −6.23〜+13.31%。小さな効果の可能性はある。利用者の待ち時間が短くなったと結論づけるには、負荷を隔離した追試が要る。

## 価格の並びを変える

[この実験用の日報](statement/Program.cs) では、30万件の CSV を読み、日付、価格、取引番号を扱い、5日 × 6チームの件数と売買代金を出力する。公式の QuantConnect.Common 2.5.18356 を利用。同じ120価格の出現頻度で並び順を変えた。各入力の出力は別途 Python で計算した整数セントの集計と一致。

- 25件ずつ同じ価格が続くと、別の診断では価格変換を10回とも採用した。全体は 1,010.36 → 987.25 ms。
- 毎回価格が変わると、価格変換を10回とも見送った。全体は 1,100.18 → 1,250.50 ms。
- [交互起動](evidence/statement/timings.csv) で自動版が速いのはどちらも4/7組。価格以外の処理、起動、GC や環境変動を含む。日報は作成した例で、公開業務アプリの NLedger と分けて評価した。

[同時起動の追試](evidence/statement/paired.csv) では価格反復の中央値が 1,463.56 → 1,582.64 ms、毎回変化が 1,721.59 → 1,638.29 ms とどちらも逆転した。[追試の診断](evidence/statement/paired.txt) では価格反復で7回採用・3回見送り、毎回変化では10回見送り。入力列が同じでも判断は固定されない。

## 検査と再現

Linux x64、.NET SDK 10.0.405、Release、DOTNET_PROCESSOR_COUNT=4、共有 VM。時間は機種・入力・やり直しで変わる。各アプリの[生成量・ビルド](evidence/build.txt)は復元後の1回。NLedger の生成は 9,695 B、DLL は 850,944 → 858,112 B。ビルドは 44.36 → 57.46 秒で、別の検証ビルドと一部重なった。差分のすべてを生成器の費用とは評価できない。

初期実験では自作の薄い Parse ラッパー内部も置き換え、検査したい IL 自体が変化した。内側を除外し、診断で5か所の一致と重複の不在を確認した。自動・強制・停止・DLL 差し替え・生成停止のテストは性能の勝敗に依存しない。[パッケージ検査10件](evidence/tests.txt) はすべて通過した。次の実験では履歴から初回費用を回収できる呼び出しだけを次回ビルドで生成し、未導入の実行と比較したい。

ソースのこのディレクトリで実行する。外部依存の復元にはネットワークか既存のローカルフィードを使用。NLedger は上記コミットを改行変換なしで取得した未ビルドの場所を NL に、公式 pythonnet 3.0.0-preview2021-10-05 の nupkg を PYNET に指定する。スクリプトはソース・DLL 等のハッシュを確認する。外部コードや第三者のパッケージは同梱しない。

```sh
export DOTNET_PROCESSOR_COUNT=4
d=$(mktemp -d)
dotnet pack Runtime -c Release -o packages
python3 -B tests/run.py packages
python3 -B sample/cost.py
python3 -B trials/run.py --feed packages --online --out "$d/t" --blocks 3
python3 -B statement/run.py --feed packages --qc-feed "$d/t/packages" --out "$d/s" --rounds 7
python3 -B statement/run.py --reuse "$d/s" --out "$d/s2" --rounds 7 --paired
python3 -B ledger/run.py --source "$NL" --pythonnet "$PYNET" --feed packages --out "$d/l" --sizes 128 10000 --rounds 7
python3 -B ledger/run.py --reuse --out "$d/l" --sizes 10000 --rounds 7 --paired --placebo
python3 -B ledger/run.py --reuse --out "$d/l" --sizes 10000 --rounds 7 --paired
taskset -c 1 python3 -B ledger/run.py --reuse --out "$d/l" --sizes 10000 --tasks balance --rounds 7 --paired --placebo
taskset -c 1 python3 -B ledger/run.py --reuse --out "$d/l" --sizes 10000 --tasks balance --rounds 7 --paired
```

保存した数値から操作画面だけ作るには次を実行する。

```sh
python3 -B report.py evidence evidence/ledger.txt --control evidence/control.txt --paired evidence/paired.txt --statement evidence/statement --paired-statement evidence/statement/paired.csv --out "$d/Optimize-auto.html"
```
