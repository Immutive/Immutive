# 同じ編集項目の経路を使い回せた回数（#560）

既存の3アプリの検査で、下書きが直前の項目の定義経路を一つだけ覚えると、どれだけ経路の作り直しを省けるかを調べた。examples 配下の追跡対象109ファイルが実行後も変更前と一致した。Optimize の追加もない。

| 既存の検査 | 検査数 | CheckField 呼出し | 経路を再利用 | FieldPath 呼出し（前→後） | CheckField 内の割り当て合計（前→後、B） |
|---|---:|---:|---:|---:|---:|
| FactorySimulator.Checks | 688 | 644 | 411 | 644→233 | 2,743,320→983,568 |
| ConfigurationEditor --check | 128 | 73 | 42 | 73→31 | 136,680→56,568 |
| BusinessDataManagement --check | 1,566 | 3 | 1 | 3→2 | 5,696→3,216 |

各版で新規プロセスを3回起動。回数は3回とも同じ。割り当ては1プロセス分の合計の中央値。工場の変更前だけ1回 2,792,520 B で、他は全試行で同値だった。[各試行](results.txt)の行は、版、アプリ、試行番号、CheckField 呼出し数、再利用分岐の実行数、FieldPath 呼出し数、バイト数の順。

- [編集処理](https://github.com/Immutive/Immutive/blob/6b6615f39af91ce42b5b45d15ec255ad130d9f5e23e13b5b3d27173261b16a4c/products/StructuralView/src/StructuralView.Editing/EditField.cs)では、テキスト入力から代入や変換失敗を経て1操作に複数回 CheckField を呼ぶことがある。連続する別の行でも同じ列なら経路を使える。項目が交互に変わると再利用できない。
- [定義の解決](https://github.com/Immutive/Immutive/blob/05460661c494b471c9004da6dd6831ed9ce95989c426ac459e9222d5d2a21ce7/products/StructuralView/src/StructuralView/Definitions.Selection.cs#L434-L444)には経路オブジェクトをキーにした弱い参照の表がある。再利用時も下書きの確認と Find は実行し、行や入力値、検証結果は共有しない。
- 計測は [Probe.cs](Probe.cs) で各 CheckField の開始から終了までに同じスレッドが割り当てた量。初回の解決を含む。下書きに増えた参照1本と経路の保持、比較の時間、アプリ全体の割り当て、描画、操作時間は測っていない。受注は対象がわずか3回で、これだけでは効果を一般化できない。

## 再現方法

Linux x64、.NET SDK 10.0.405、ランタイム 10.0.16、Release。Python 3、Git、tar と通常のビルド依存関係を使う。次の2コミットを取得してから、検証ブランチのルートで実行する。TMPDIR はチェックアウト外に置く。

```sh
dotnet --version
DOTNET_PROCESSOR_COUNT=1 python3 -B docs/experiments/field-path/observe.py
```

[observe.py](observe.py) は [変更前](https://github.com/Immutive/Immutive/tree/05460661c494b471c9004da6dd6831ed9ce95989c426ac459e9222d5d2a21ce7) を作業ツリー外の一時領域に展開し、3アプリを一度ずつビルドする。通常の実行結果を確認後、変更前と [変更後の Draft.cs](https://github.com/Immutive/Immutive/blob/6b6615f39af91ce42b5b45d15ec255ad130d9f5e23e13b5b3d27173261b16a4c/products/StructuralView/src/StructuralView.Editing/Draft.cs) でそれぞれ計数用の Editing DLL を作り、同じアプリの出力先でその DLL だけを入れ替える。計数はプロセス終了時に出力し、それ以外の検査出力が通常の実行と一致するか照合する。各アプリは段階コンパイル無効で順に実行した。

## 画面描画を除く編集の比較

[段階コンパイル有効](tiered.ja.md) ・ [無効](comparison.ja.md) ・ [全試行 有効](tiered.csv) ・ [無効](operations.csv)

[先行実験 #542 の通常版](https://github.com/Immutive/Immutive/tree/9eee17154de824be2e00f4feb61cce7f1358fe6ad6c1320dbcc273f3fd8383e3/docs/experiments/edit-impact) の実行用コピーを使った。3アプリの業務コードは共通で、起動部分に操作を繰り返すドライバーだけを追加した。受注は Workspace の partial 宣言から既存の検証を呼ぶ。編集ごとの期待値は毎回照合した。画面描画、保存、初回構築は時間に含めない。#542 の規則推論や集計の省略、アプリ固有の書き換えは使用していない。残り3つの WorkflowLab の例は StructuralView の編集を通らない。

| 表の列 | 変更したファイル | 何を使うか |
|---|---|---|
| 従来 | なし | #542 の通常版（元の main は fdb1cc93） |
| 目印だけ | 編集 DLL | 05460661 の目印 API 追加後。アプリは取得しない |
| 経路も再利用 | 編集 DLL | 6b6615f3 で書き込みのたびに直前の定義経路との一致を確認。アプリは目印を取得しない |

アプリの追跡対象ソースは各版で一致。操作の比較には計数処理を含まない DLL を使った。従来版は SDK 10.0.405、差し替えた2版は SDK 11.0.101 で net10.0 をビルドした。3版ともランタイムは 10.0.16。実行側の Validation DLL は全版で同じなので #554 の効果は含まない。目印の有無で値を比較し直す処理を自動で省く実験でもない。

各アプリについて3方式の起動順の全6通りを順に測定。各区間32〜512回、1区間を予熱として除いた7区間の中央値を1試行とする。1操作には変更と元に戻す処理を含む場合がある。[計測コード](https://github.com/Immutive/Immutive/blob/9eee17154de824be2e00f4feb61cce7f1358fe6ad6c1320dbcc273f3fd8383e3/docs/experiments/edit-impact/Measure.cs) は現在のスレッドでの割り当てと経過時間を使う。Linux x64、共有 AMD EPYC 9V74、CPU 3 固定。ビルドと他の計測は同時に走らせていない。ホストの負荷や動的なコンパイルの影響を分離できないため、中央値の前後だけで効果を確定しない。

## 操作比較の追試

#542 の調査ブランチで SDK 10.0.405 を使い、同実験が参照する #536 のコミットも取得する。Git の作業ツリー外に新しい作業場所を用意する。

```sh
cd docs/experiments/edit-impact
d=$(mktemp -d)
python3 -B setup.py "$d"
python3 -B build_cases.py "$d" original checks speed
```

別々のチェックアウトの 05460661 と 6b6615f3 の products/StructuralView で `dotnet build src/StructuralView.Editing -c Release -m:1` を実行し、各 src/StructuralView.Editing/bin/Release/net10.0/Immutive.StructuralView.Editing.dll の絶対パスを順に CHECKPOINT と REUSE に指定する。この調査ブランチの docs/experiments/field-path から、.NET 10 のランタイムを使って実行する。taskset は環境に応じて CPU 番号を選び直す。

```sh
export DOTNET_PROCESSOR_COUNT=2
taskset -c 3 python3 measure.py "$d/bin/original" "$CHECKPOINT" "$REUSE" > operations.csv
taskset -c 3 python3 measure.py "$d/bin/original" "$CHECKPOINT" "$REUSE" --tiered > tiered.csv
python3 compare.py
```

計測し直すと CSV と集計を更新する。保管済みの CSV からグラフだけを作る場合は最後の1行を実行し、comparison.html を開く。

## 減ったのは時間か、割り当てか

通常の段階コンパイル有効では、従来から経路再利用までの変更で22操作中21操作の割り当ての中央値が減った。例外は受注の外部更新で 46,480 → 46,528 B。時間の中央値は11操作で短縮、11操作で延長した。工場の休憩、受注の訂正は6組とも短縮した。設定32行の容量（60.88 → 98.21 µs）と割当（100.01 → 170.38 µs）は6組とも遅くなった。

段階コンパイル無効では割り当て減21、同じ1、時間短縮17、延長5。6組とも短縮したのは設定32行の名称と最低数で、有効時とは異なる。両条件で12組とも短縮した操作も、12組とも延長した操作もなかった。アプリ全体の高速化は結論にできない。

### 編集を始めた時と、毎回別の欄に移る時

[在庫例 #553](https://github.com/Immutive/Immutive/blob/f8f80adc7516292f6f14431445247bb3f47bca7807fceebc96ec1bf1a70de186/docs/experiments/checkpoint/README.ja.md) と同じローカルパッケージの変更前と変更後で、同じ [プログラム](Costs.cs) をビルド。共有の入力を使い、8,192回の準備後の8,192回のスレッド割り当て平均を測定。段階コンパイル無効で各版3プロセスとも同じ表示になった。[実行記録](costs.txt)

| 在庫訂正の1操作（B） | 変更前 | 変更後 |
|---|---:|---:|
| 編集開始 | 736 | 752 |
| 編集開始、最初の備考書き込みと読出し | 2,356.01 | 2,372.01 |
| 同じ備考欄を繰り返し変更 | 1,000.01 | 0.00 |
| 備考と上限を交互に変更 | 1,012.01 | 1,012.01 |
| 編集開始、最初の目印の取得と照合 | API なし | 776 |

目印の追跡用と直前の経路用に下書きの参照が計2本増えた。編集開始だけでも16 B増え、初めて目印を使うとさらに24 B増えた。交互に書き込む場合は経路の比較が増えて再利用の効果はなかった。最初に取得した欄を保持し、既存の文字列を交互に書き込む条件で 0.00 B。別途作った文字列、検証、画面更新は含まない。最後に書いた定義経路1件は下書きの存続中または次の異なる経路の解決まで残る。参照先を含めた保持量は測っていない。

### 設定32行で遅くなった操作の再調査

通常の比較で異なっていたビルド SDK を統一した。上記の2つのパッケージから net10.0 の Editing DLL だけを取り出し、#542 の設定アプリの作業用コピーに差し替えた。段階コンパイル有効。各版のプロセス内で同じ9操作を同順に4周した。起動順を交互に6組測定。初回の周も含む。24組のうち同じ起動内の4周は独立した標本ではない。

- [通常の GC](replay.ja.md) ・ [全試行](replay.csv)。容量は24組中13組、割当は20組で遅かった。割当の4周目は全6組で延長し、中央値が314.61 → 971.01 µs。名称も4周目は278.25 → 907.08 µs。各操作の最短と最長の差が大きい。全操作の速さを同じ倍率で表すことはできない。
- [周の間に GC を実行](collect.ja.md) ・ [全試行](collect.csv)。2〜4周目の直前に Collect、WaitForPendingFinalizers、Collect を追加。容量は11組、割当は14組で遅く、割当の4周目は125.01 → 129.37 µs。強制 GC 自体は計測に含まない。前の周の影響を変えるための実験であり、遅くなる原因が GC だけだとは言えない。製品は GC を強制しない。
- [32行の4操作だけ](scale.ja.md) ・ [全試行](scale.csv)。同じアプリ DLL の Scale だけを呼び出し、4操作を同じ順に8周。目印の追加だけの版も含めた3版を順序の全6通りで起動。容量は48組中22組、割当は25組で遅かった。割当の中央値は224.28 → 206.57 µs。48組の Gen0 の合計は1,093 → 1,143回に増えた。8周目で読んだ直近の GC 時点のヒープサイズの中央値は約6.11 → 3.98 MB。[記録](gc.txt) は試行番号、版、周（0始まり）、gc、Gen0〜2の回数の差、最後のヒープのバイト数。回収後の生存量や解放漏れの有無は判定できない。
- [論理 CPU 2個](dual.ja.md) ・ [全試行](dual.csv) ・ [GC 記録](dual-gc.txt)。通常の GC で実行可能な論理 CPU を3から2と3に変更し、設定9操作を4周。容量は24組中6組、割当は8組で遅かった。割当の4周目は340.39 → 73.24 µs。アプリの編集は引き続き逐次実行で、並行編集を試す条件ではない。

同じ順序でも実行環境で悪化の頻度が変わった。時間短縮を保証する根拠や、特定のランタイム機能を原因とする根拠は得られなかった。共有ホストの時間変化、段階コンパイル、GC やスレッドの実行待ちも含む。1件の定義経路を再利用する設計の採用根拠は、処理結果を保ちながら同一欄の経路作成とスレッドの割り当てを減らせることに限る。診断用の GC 強制、段階コンパイル停止、CPU 固定は製品に入れない。再調査時は実際の操作間隔と入力幅で、割当変更・保留訂正の遅い区間の CPU 時間と GC 停止時間を分けて確認する。

### 追加調査の追試

[在庫の検証ブランチの手順](https://github.com/Immutive/Immutive/blob/f8f80adc7516292f6f14431445247bb3f47bca7807fceebc96ec1bf1a70de186/docs/experiments/checkpoint/README.ja.md) で `pack.py` を使い、ローカルフィードを2つ作成。両方とも .NET SDK 11.0.101 で net10.0 の DLL を作る。以下の stock は同ブランチの docs/experiments/checkpoint の絶対パスとする。実行用の SDK は10.0.405。d と CHECKPOINT は上の #542 の追試と共通。ランタイムから見たプロセッサー数の設定は `DOTNET_PROCESSOR_COUNT=2` を維持する。

```sh
bash costs.sh "$stock/Demo" "$stock/feed-before" "$stock/feed" > costs.txt
set -- "$d/bin/original/configuration" "$stock"/feed-before/*Editing*.nupkg "$stock"/feed/*Editing*.nupkg
taskset -c 3 python3 replay.py "$@" > replay.csv
taskset -c 3 python3 replay.py "$@" --collect > collect.csv
taskset -c 3 python3 replay.py "$@" --scale "$CHECKPOINT" > scale.csv 2> scale.log
grep ' gc ' scale.log > gc.txt
taskset -c 2,3 python3 replay.py "$@" > dual.csv 2> dual.log
grep ' gc ' dual.log > dual-gc.txt
python3 compare.py
```

[replay.py](replay.py) はテストドライバーの起動方法だけを変更する。4周の初回計測と強制 GC 実験の後に GC 回数の記録を追加した。最終コードで追試すると標準エラーにその記録も出る。立ち上がりやホストの負荷も結果に影響する。計測時の版と操作ごとの返り値が一致するかを確認してから、時間の表を比較する。
