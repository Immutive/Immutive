# 業務で必要な操作だけ外部に依頼する試作

#561 の試作。対象は main の `1ffc7678ffd2e4379daa7f9eb95962155c4114600249820ee6eba5d02747824e` にある StateMachines 0.1.0-rc.3 と Invariants 1.2.0。変更はこのディレクトリ内だけで、現行 NuGet に `Trial` の API は含まれない。リポジトリをチェックアウトし、Linux で .NET SDK 10.0.405、Python 3.12、Bash を使った。全試験は模擬受信先のみ。実サービス、実機、パッケージの公開を必要としない。

## #562 利用コード

[報告書と装置](Prototype/Samples.cs) では編集・承認・準備完了は局所的な変更。公開先への書き込みとモーター起動だけに `effect` を指定する。例は承認対象を A・B の2版、準備番号を2つに制限した。通常の業務で番号を再利用する根拠にはならない。

```csharp
var reports = Machine.Define<Document, ReportCommand, PublishReport>(new(Phase.Draft, Copy.A), Valid)
    .On(EditA, Editable, _ => new(Phase.Draft, Copy.A))
    .On(EditB, Editable, _ => new(Phase.Draft, Copy.B))
    .On(Approve, s => s.Phase == Phase.Draft, s => s with { Phase = Phase.Approved })
    .On(Publish, s => s.Phase == Phase.Approved, s => s with { Phase = Phase.Published },
        effect: next => new PublishReport(next.Copy));
```

[呼び出し例](Examples/Program.cs) と [実装](Prototype/Spec.cs)。`Step` が返すのは未確定の候補。拒否なら操作前の値を維持し、作用を読めない。局所更新と外部作用は `IntentKind.Local` と `IntentKind.Send` で区別する。外部受信先に渡すものは検査済みの候補から作る。`Compile()` は構築した rc.3 の機械を返す。実行時コード生成はない。

- `On` は新しい値を返す。入力ごとに規則は1件、未登録は拒否。定義済みの列挙値をすべて試し、別名と Flags を拒む。入力が値を運ぶ一般形や、同じ入力で状態により作用の種類が変わる場合は今回の範囲外。
- `Enabled` は保存先や装置の利用可否を保証しない。判定と計画の関数は純粋・決定的・全域、状態と入力と作用は深く不変で、既定の等価性が将来の振る舞いを保存すると仮定した。可変なキャプチャは検出しない。副作用を計画関数に混ぜる負例では候補列挙と検査が各1回カウンターを増やした。実際の送信処理は受信先に分離する。
- [予約と発券](Examples/Seats.cs) では実際の Invariants の生成する `TryCreate` を1回使う。人数の範囲は Seats の1か所にあり、違反時は発券計画を作らない。rc.3 の拒否理由は文字列なのでここでは最初の違反コードだけを使う。この例で永続化の互換性は確認していない。
- 専用の [手書き](Examples/Baseline.cs) と [比較試験](Examples/Checks.cs) では、報告書6状態24遷移、装置9状態45遷移で、受否、次状態、作用、失敗理由を含む結果が一致した。2回目の取消後に番号を使い切ると起動に到達できない。最短列は Prepare → Cancel → Prepare → Cancel。この上限は反例を判別するための仮定。

## 再現手順

新規チェックアウトの `docs/experiments/561-effectful-machines` から実行する。最初の pack は Roslyn 等の通常の NuGet 復元またはキャッシュが必要。64桁の Git ID を受け付けない SDK の Source Link はこのローカル試作でのみ無効。クリーンな検証用フォルダーで実行し、同じ版番号の異なるキャッシュを混ぜない。

```sh
bash pack.sh
dotnet build Examples -c Release
DOTNET_TieredCompilation=0 dotnet Examples/bin/Release/net10.0/Examples.dll --measure
python3 -B counts.py
```

使用例先行のコミット `8d7d3df793cc2fad36b4019a9a06ed4010298a89b4b69cad509518cb17fc89c9` では新しい Spec が未定義。独立レビュー後の負例 `7eb815e9f2242e547dd1b0a38489809adc4efb5244bfd59258187e399432dd57` では [境界試験](Examples/Boundary.cs) の5件で失敗した。無効な準備番号0と未定義の版を拒否できなかったほか、局所操作・未初期化の表示で例外、局所操作の復元で無効な既定値の構築が起きた。検証版 `24dcf09d823cb24e7e6caab5072068b21b0c2f6493e57563c526c4ed1b1afcf9` は5件に加え、不正な変更先でも計画関数を呼び出さないことを確認。既存の Step に妥当性判定を渡すため、作用を作る場合に同じ変更先を2回検査する。製品化では結果の重複検査をなくす余地がある。

## 実測と判断

[最終出力](evidence/final.txt)。Release、階層コンパイルなし。全状態・全入力の組を4,000周、5回予熱して51バッチ。表の時間はバッチ平均の p50 / p95（ns/手）。同一の状態制約と作用の判定を含め、構築・探索・入出力を含めない。計測中は受理数を確認し、計時外に結果全体を照合した。

| 対象 | 手書き switch | On |
| --- | ---: | ---: |
| 報告書 | 65.6 / 93.4 | 80.4 / 107.7 |
| 装置 | 21.3 / 29.6 | 46.4 / 97.4 |

4条件とも現スレッドの割当中央値は0 B/バッチ。試作の宣言は2例で16行、空白を除き1,000文字。手書きの例は27行、1,503文字。共通の型・状態制約を除き、両方に同じ作用表現を提供した。手書きは別名や補助関数でも短縮でき、行数はこの書式に依存する。

旧版では [走査](evidence/scan.txt) と [辞書](evidence/index.txt) も比較した。対象コミットはそれぞれ `1aba4a495eceffc393cb56a82369b54966ca0b4fb3e242842d974bd5184a56bd` と `56426f1cc96d55be71753351fb6cbe4ab51c6862e0aa7cc8fdad9b7afd95fbf4`。共有環境のばらつきがあり、状態制約を追加した最終版とは直接比較しない。4・5規則では二重に保持する辞書を見送った。規則数 R に対して検索は O(R)、定義時の配列コピーの総計は O(R²)。大規模な定義や高頻度処理の同等性能は確認できていない。

引き継ぐのは型付きの効果を明示する書き方と既存 Step の共用。実行手段を定義に閉じ込める案や独自の規則言語は採用しない。[Stateright](https://github.com/stateright/stateright) の実行と探索の共用と #538 を参考にした。外部の検査器は組み込んでいない。
