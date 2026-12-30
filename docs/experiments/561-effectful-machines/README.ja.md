# 業務で必要な操作だけ外部に依頼する試作

#561 の試作。最初に [報告書と装置の定義](Parameters/Workflows.cs) と [使い方](Parameters/Program.cs) を参照。現行 NuGet に `Trial` の API は含まれない。StateMachines 0.1.0-rc.3 の変更は不要だった。#562〜#564 は main の `1ffc7678ffd2e4379daa7f9eb95962155c4114600249820ee6eba5d02747824e` と Invariants 1.2.0、#565 は `b1f99f7b62787fefa2632f263b2070beb9ee56fdfd35d028c27b6536f8b6a267` と Invariants 1.3.0 が基準。実機と本番の外部サービスには接続しない。

## #565 実行時に決まる文面、宛先、準備番号

```csharp
var reports = Machine.Commands<Report, ReportInput, Publication>(
        new(Phase.Draft, "A"),
        s => Enum.IsDefined(s.Phase) && !string.IsNullOrWhiteSpace(s.Content))
    .On<Edit>((s, _) => s.Phase != Phase.Published, (_, e) => new(Phase.Draft, e.Content))
    .On<Approve>((s, _) => s.Phase == Phase.Draft, (s, _) => s with { Phase = Phase.Approved })
    .On<Publish>((s, p) => s.Phase == Phase.Approved && !string.IsNullOrWhiteSpace(p.Destination),
        (s, _) => s with { Phase = Phase.Published },
        effect: (next, p) => new Publication(p.Destination, next.Content));
```

- **値**　状態の整合性は値の生成時または `isValid` で検査する。Invariants の生成するファクトリを使う別例は [予約と発券](Examples/Seats.cs)。入力に応じて承認を取り消す判断は遷移の責務。
- **遷移**　`On` は元の定義を変えない。承認後に編集すると下書きに戻る。公開の候補を作れるのは承認後だけ。型付きの外部依頼は、妥当な次状態と入力から作る不変の値。通信を呼ぶ関数はここに書かない。
- **検査**　`Step` の `State` は候補。[Explore](../../../products/StateMachines/src/Immutive.StateMachines/ModelChecker.cs) はこの候補を使って、指定した入力を初期状態から幅優先で列挙する。受理した計画が成功すると仮定する。受理と拒否の全辺、最初の到達経路を保持し、探索上限で結論が出なければ `Inconclusive` を返す。外部には送らない。実際の通信失敗と再試行は #563 の試験が担当する。
- **実行**　`var run = reports.Bind("report/v2", file, endpoint);` と結び付ける。編集と承認で版が2になったとき、`await run.ExecuteAsync("publish", 2, new Publish("社内"))` で外部に依頼する。成功を確認してから公開済みを確定する。応答消失時は `Uncertain`。今回の受信契約で再開すると `NeedsReview` になり、`run.Current` は承認済みのまま。依頼 ID、宛先、内容、適用の証拠と後続の重複の恐れがないことを確認してから `Resolve` する。

### 一括で追試する

リポジトリをチェックアウトし、`docs/experiments/561-effectful-machines` で実行。Linux と .NET SDK 10.0.405、Python 3.12、Bash で確認した。初回の pack は NuGet の依存関係の復元またはキャッシュが必要。ローカルパッケージを同梱した配布用 ZIP では pack を省く。

```sh
bash pack.sh
dotnet run -c Release --project Parameters
python3 -B verify.py
DOTNET_TieredCompilation=0 dotnet Parameters/bin/Release/net10.0/Parameters.dll --measure
```

[verify.py](verify.py) は4つの利用・検査プロジェクトを実行し、強制終了専用のテスト子プロセスを停止して復旧を試す。最後に正常な呼び出しをビルドし、誤った入力、異分野の規則、異なる作用に対するコンパイルエラーをそれぞれ確認する。[結果](evidence/typed.txt)。

### 分かったことと限界

- [実装](Prototype/Commands.cs) は型ごとに1規則。登録対象は `sealed` の参照型。入力の重複登録はエラー、未登録の型は拒否。定義を列挙版と共用し、既存の StateMachine で判断する。純粋性と深い不変性は仮定。引数ごとに送信の有無を切り替える同一型の規則、複数の外部作用、任意の履歴の再検査は扱わない。
- [入力範囲の試験](Parameters/Checks.cs) では、列挙版と手書き版に対して報告書24組と装置45組が一致した。実行時は任意の文面と宛先を入力でき、装置の上限を100にすると43番に対して42番を拒否した。検査の際は登録した全型の例が必要。全型の例を与えても、`Ready(2)` を省けば到達できないと判定する状態があった。追加すると `Prepare → Cancel → Prepare → Ready(2)` で到達する。`IsComplete` は与えた入力に限った探索の完了であり、入力集合の完全性は利用者が確認する。
- [報告書](Parameters/Program.cs) も [装置](Parameters/DeviceRecovery.cs) もファイルを2度開き直す。確定の照合は業務内容と依頼キーを組にする。入力の等価性は作用に影響する値をすべて区別する必要がある。同じ ID で宛先が違う場合は保留中も確定後も競合。装置は古い応答を拒否し、起動は1回。記録した証拠や再起動前の依頼を読み出せるかも確認する。
- 利用例先行の版は `2b68c535b438aa8e3df3c50e92524ee7649f6bf650f2d04de993ee3e0d6c77f5`。独立レビュー後の `188dfe8436027cef0719c6795873fe4f65f85fbfc9b080635f6b9aa672c14e1d` で `dotnet run -c Release --project Parameters` を実行すると、装置で抽象型 DeviceInput を復元できない。JSON の識別子を4種追加して修正した。識別子や定義の意味を変えた履歴の移行は #539 の範囲。

### 型付き入力の費用

[手書き](Parameters/Handwritten.cs) と [宣言](Parameters/Workflows.cs) の2業務分を [同じ条件](Examples/Measurement.cs) で比較。#562 と同じく5回予熱、51バッチ各4,000周、Release、階層コンパイルなし。数値はバッチ平均の p50 / p95、単位は ns/手。入力と一覧は作成済みで、定義・探索・永続化・通信は含まない。

| 検索方法 | 報告書の手書き | 報告書の試作 | 装置の手書き | 装置の試作 |
| --- | ---: | ---: | ---: | ---: |
| [不変辞書](evidence/typed-index.txt) | 94.1 / 181.2 | 126.4 / 238.7 | 34.5 / 51.4 | 94.9 / 110.7 |
| [不変配列の走査](evidence/typed-scan.txt) | 89.0 / 154.4 | 82.3 / 152.3 | 37.2 / 47.4 | 68.2 / 90.6 |

- 辞書版は `4b575bfc0592bc0f05c563641eeedb39ec4860fc56a5afaed59ae990a08a16c2`。走査版は `f2df6123a21493f6bab7aa3a153d2c41c3b370ae505d0967ba23ced52233ecc6`。3・4規則の今回は配列を選択。共有環境のばらつきがある。報告書で常に高速とは言えず、装置の中央値は手書きの約1.8倍だった。割当中央値はどちらも報告書が96,000手で1,792,000 B、装置が180,000手で0 B。
- [行数の比較](counts.py) は型宣言と using を除き、型付き版では両方に状態制約を含めた。手書き26行・空白を除き1,550文字、宣言17行・1,130文字。列挙版の比較と集計範囲が違う。ファイル保存には別途、両方式で合計7個の JSON 識別子が必要になる。
- 引数を持つ操作、意図を表す値、純粋な判定と確定の分離を採用候補とする。試作の2種類のビルダー、2つの Operation と局所操作の二重書き込みを公開 API として固定する判断は保留する。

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

- `On` は新しい値を返す。入力ごとに規則は1件、未登録は拒否。定義済みの列挙値をすべて試し、別名と Flags を拒む。値を持つ入力は #565 で別途試した。状態により同じ入力で作用の種類が変わる場合は今回の範囲外。
- `Enabled` は保存先や装置の利用可否を保証しない。判定と計画の関数は純粋・決定的・全域、状態と入力と作用は深く不変で、既定の等価性が将来の振る舞いを保存すると仮定した。可変なキャプチャは検出しない。副作用を計画関数に混ぜる負例では候補列挙と検査が各1回カウンターを増やした。実際の送信処理は受信先に分離する。
- [予約と発券](Examples/Seats.cs) では実際の Invariants の生成する `TryCreate` を1回使う。人数の範囲は Seats の1か所にあり、違反時は発券計画を作らない。rc.3 の拒否理由は文字列なのでここでは最初の違反コードだけを使う。この例で永続化の互換性は確認していない。
- 専用の [手書き](Examples/Baseline.cs) と [比較試験](Examples/Checks.cs) では、報告書6状態24遷移、装置9状態45遷移で、受否、次状態、作用、失敗理由を含む結果が一致した。2回目の取消後に番号を使い切ると起動に到達できない。最短列は Prepare → Cancel → Prepare → Cancel。この上限は反例を判別するための仮定。

## #562 の再現手順

新規チェックアウトの `docs/experiments/561-effectful-machines` から実行する。最初の pack は Roslyn 等の通常の NuGet 復元またはキャッシュが必要。64桁の Git ID を受け付けない SDK の Source Link はこのローカル試作でのみ無効。クリーンな検証用フォルダーで実行し、同じ版番号の異なるキャッシュを混ぜない。

```sh
bash pack.sh
dotnet build Examples -c Release
DOTNET_TieredCompilation=0 dotnet Examples/bin/Release/net10.0/Examples.dll --measure
python3 -B counts.py
```

使用例先行のコミット `8d7d3df793cc2fad36b4019a9a06ed4010298a89b4b69cad509518cb17fc89c9` では新しい Spec が未定義。独立レビュー後の負例 `7eb815e9f2242e547dd1b0a38489809adc4efb5244bfd59258187e399432dd57` では [境界試験](Examples/Boundary.cs) の5件で失敗した。無効な準備番号0と未定義の版を拒否できなかったほか、局所操作・未初期化の表示で例外、局所操作の復元で無効な既定値の構築が起きた。検証版 `24dcf09d823cb24e7e6caab5072068b21b0c2f6493e57563c526c4ed1b1afcf9` は5件に加え、不正な変更先でも計画関数を呼び出さないことを確認。既存の Step に妥当性判定を渡すため、作用を作る場合に同じ変更先を2回検査する。製品化では結果の重複検査をなくす余地がある。

## #562 の実測と判断

[最終出力](evidence/final.txt)。Release、階層コンパイルなし。全状態・全入力の組を4,000周、5回予熱して51バッチ。表の時間はバッチ平均の p50 / p95（ns/手）。同一の状態制約と作用の判定を含め、構築・探索・入出力を含めない。計測中は受理数を確認し、計時外に結果全体を照合した。

| 対象 | 手書き switch | On |
| --- | ---: | ---: |
| 報告書 | 65.6 / 93.4 | 80.4 / 107.7 |
| 装置 | 21.3 / 29.6 | 46.4 / 97.4 |

4条件とも現スレッドの割当中央値は0 B/バッチ。試作の宣言は2例で16行、空白を除き1,000文字。手書きの例は27行、1,503文字。共通の型・状態制約を除き、両方に同じ作用表現を提供した。手書きは別名や補助関数でも短縮でき、行数はこの書式に依存する。

旧版では [走査](evidence/scan.txt) と [辞書](evidence/index.txt) も比較した。対象コミットはそれぞれ `1aba4a495eceffc393cb56a82369b54966ca0b4fb3e242842d974bd5184a56bd` と `56426f1cc96d55be71753351fb6cbe4ab51c6862e0aa7cc8fdad9b7afd95fbf4`。共有環境のばらつきがあり、状態制約を追加した最終版とは直接比較しない。4・5規則では二重に保持する辞書を見送った。規則数 R に対して検索は O(R)、定義時の配列コピーの総計は O(R²)。大規模な定義や高頻度処理の同等性能は確認できていない。

引き継ぐのは型付きの効果を明示する書き方と既存 Step の共用。実行手段を定義に閉じ込める案や独自の規則言語は採用しない。[Stateright](https://github.com/stateright/stateright) の実行と探索の共用と #538 を参考にした。外部の検査器は組み込んでいない。

## #563 確認が届くまで状態を確定しない

[利用例](Runtime/Program.cs) では `var runner = Samples.Reports.Bind("report/v1", journal, receiver);` とし、`await runner.ExecuteAsync("publish", 2, Publish)` の結果を調べる。現在の確定値は `runner.Current` から読む。ID に対する過去の応答は現在の状態と一致するとは限らない。復旧は同じ台帳を開き直し、同じ定義・受信先で `runner.Resume("publish")` を呼ぶ。

[実装](Runtime/Binding.cs) は rc.3 の Operation を2件作り、同じ台帳を共有する。独立に動かせる対象は台帳も別にする。新しい書き込みは入力から受信規則を選ぶ。再開は既存の保存済み計画だけを対象に局所用の定義 ID を照合し、不一致なら外部用の定義 ID を照合する。古い状態から業務判断を再実行しない。定義内で入力ごとの作用種別が固定され、受理された計画に対応するものだけを適用できることに依存する。

| 事象 | 結果 |
| --- | --- |
| 拒否 | 未送信、状態と版を維持 |
| 編集・承認 | 外部送信なし。局所確認は再実行可能。途中停止時もローカルに再開 |
| 送信して応答が不明 | 元の確定値と保留 ID を維持。別の変更は Busy |
| 受信先の重複排除、時計と遅延の前提あり | 保持期間10 tick、遅延上限2 tick のとき7 tick は再送可能、8 tick は要確認。より短い再送窓でも検査 |
| 再送の根拠が足りない | NeedsReview。適用済み、または未適用で今後も届かないことの証拠をホストが確認して Resolve |
| 同じ ID の再提出 | 過去の受理結果を返す。別の入力や版なら競合 |

**反例**　1つの受信契約で全操作を実行すると、単なる承認の記録後に停止しただけで、外部呼び出し0回でも要確認になった。局所確認だけは実行時刻に依存しない冪等操作として切り分けた。外部作用は既定で AtMostOnce を要求する。重複を抑止しない模擬受信先に保持1時間を申告させると、同じ ID でも2回発行して Completed になった。申告の真偽は機械だけで検査できない。装置の動作直前の安全確認や物理インターロックも別に必要。

**追試**　#562 の pack 後に同じディレクトリで実行する。[試験結果](evidence/recovery.txt) のソースは `d9f3275b696841c856a9233349632adca0138f4b9c501cf419e0ca90c0e31d12`。

```sh
dotnet build Runtime -c Release
dotnet Runtime/bin/Release/net10.0/Runtime.dll
python3 -B crash.py
```

[同期・非同期の16例](Runtime/Interleavings.cs) はバリアと模擬時計で応答待ち、取消後の確認、競合、通信例外、未着と応答消失などの順を固定した。[保存障害8例と実ファイル](Runtime/Recovery.cs) は局所・外部の2種それぞれで、計画と確定の各記録の直前・直後に例外を注入する。別に [crash.py](crash.py) は専用の一時フォルダーで模擬発行の証拠をフラッシュした後、確認前のテスト子プロセスだけを強制終了する。別プロセスが台帳を再開し、受信記録に基づき再送せず B の公開を確定する。

**限界**　単独所有者、ロールバックのない完全な台帳、JSON の往復、安定した宛先、同じ入力・規則・型の意味を前提にする。版0は初期値の一致を検査する。既存履歴は信頼し、全履歴の由来までは証明しない。定義や宛先の意味を変える場合は定義 ID も変更する。局所変更も2回書き込み、再開には最大2回の契約照合がある。これは既存の永続化・排他を保った比較用実装。製品では局所更新の単一書き込みと既存 ID の照合を同じ条件で再評価する。実時間の保証、複数の作用の原子性、任意の割込み、物理的な電源断は対象外。[Coyote](https://github.com/microsoft/coyote) のような体系的な割込み探索は行っていない。

## #564 状態が合っていても誤送信を見つける

[生成と再生](Verification/Program.cs) は検証対象の元の定義から、各到達状態への最短の接頭辞と入力を1つ組み合わせる。到達のたびに列を保存するため、この試作の保持量は列の総長に比例する。拒否と自己遷移も対象。期待値は別担当が実装を読む前に書いた [受理表](Verification/Expectations.cs) で指定する。未記載の組は拒否として扱い、導出した接頭辞の集合も独立の表からの結果と照合する。状態数を増やせる任意の実装への完全性は保証しない。

#562 の pack 後、同じディレクトリで `dotnet run -c Release --project Verification` を実行する。検証コードは `cdd283629581daa65730e166c46c000d0abf2bdd1a45d010e98aa556264e0951`。[出力と各反例](evidence/cover.txt) の X は検出。未変更の定義でも誤検出を確認する。

| 試験 | 報告書の列数 / 総手数 | 装置の列数 / 総手数 | 各分野の検出数 |
| --- | ---: | ---: | ---: |
| 正常経路1本で作用も照合 | 1 / 2 | 1 / 3 | 1 / 7 |
| 全到達状態の各入力で受否・次状態を照合 | 24 / 60 | 45 / 165 | 3 / 7 |
| 同じ列で予定する作用も照合 | 24 / 60 | 45 / 165 | 6 / 7 |
| 送信要求を拒否した履歴も別状態とする | 48 / 144 | 90 / 375 | 7 / 7 |

- 誤った状態、誤拒否、誤受理は状態と受否で判別できる。送信漏れ、余分な送信、誤った送信内容を検出するには作用の照合が要る。EditB → Approve → Publish では B を公開済みにしつつ A を発行する誤りを検出し、その列だけで再現した。装置は Prepare → Cancel → Prepare → Ready2 → Start で番号2の代わりに1で起動する誤りを検出した。どちらも元の判断では同じ列が成功した。
- 拒否した依頼も送信済みとして覚える呼出側を模擬すると、同じ業務状態に至る別の履歴が必要になる。Publish → Approve → Publish と Prepare → Start → Ready1 → Start が反例になった。常に全履歴を増やすより、違いを生む事実だけを追跡する。入力の欠落と上限で未完の試験集合は不明とする。列挙型にない業務要求の欠落や未知の隠れた状態は検出を保証できない。
- [C# のモデルベーステスト](https://www.microsoft.com/en-us/research/publication/model-based-software-testing-and-analysis-with-c/)、[SPIN の監視](https://spinroot.com/spin/Man/never.html)、#355 #538 の知見を参考にした。検査は純粋な計画の再生。外部送信は行わない。比較した7種類に限定した検出数であり、#355 の最短試験集合の証明や #360 の記号的抽象化は行っていない。
