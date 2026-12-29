# 再送された要求を一度だけ実行するには、何を覚える必要があるか

[English](README.md) · [研究 #385](https://github.com/Immutive/Immutive/issues/385)

同じ依頼でラベルを必ず1枚だけ印刷したい。動作と安全条件、完了条件を C# で渡すと、この例では依頼ごとに **2状態（1ビット）** とその更新規則が得られる。再起動を許すなら、印刷と記録が一緒に確定するという仮定が要る。実際の装置を動かさずにこの仮定を検討するための試作。

## 完全な使用例

.NET 10 SDK でこのディレクトリから実行する。外部パッケージは不要。[Demo/Program.cs](Demo/Program.cs) から [Engine](Engine) を参照する。最初の要求が配送中に止まり、照会後の再送が先に着く。その応答を失い、再起動後に再照会してから最初の要求が着く。JSON の往復は確定済みの状態の復元を模擬する。

```sh
dotnet run -c Release --project Demo
```

```csharp
using System.Text.Json;
using RetryMemory;

static Receiver<int> Build(Goal<int> goal)
{
    var result = Synthesis.Find(goal, Boundary.Atomic, maxStates: 2);
    return result.Machine ?? throw new InvalidOperationException($"{result.Status} {result.Reason}");
}

var print = new Goal<int>(
    Initial: 0,
    Apply: count => count + 1,
    Safe: count => count <= 1,
    Complete: count => count == 1);

var receiver = Build(print);
Console.WriteLine($"Print states = {receiver.StateCount}");

var state = receiver.Initial;
void Deliver(Input input)
{
    var step = receiver.Handle(state, input);
    state = step.Next;
    Console.WriteLine($"{input} -> {step.Decision}, labels={state.Value}, memory={state.Memory}");
}

// The first send is delayed. The caller asks what to do.
Deliver(Input.Query);
Deliver(Input.Delivery); // The retry arrived. Its acknowledgement was lost.

// Simulate restoring the last atomic commit after a restart.
string saved = JsonSerializer.Serialize(state);
state = JsonSerializer.Deserialize<Snapshot<int>>(saved);
Deliver(Input.Query);
Deliver(Input.Delivery); // The original send finally arrived.

if (state.Value != 1) throw new InvalidOperationException("Expected one label.");

var replace = new Goal<int>(0, _ => 7, total => total <= 7, total => total == 7);
var once = replace with { CountExecutions = true };
Console.WriteLine($"Replace states = {Build(replace).StateCount}");
Console.WriteLine($"Replace once states = {Build(once).StateCount}");
```

```text
Print states = 2
Query -> Retry, labels=0, memory=0
Delivery -> Apply, labels=1, memory=1
Query -> Confirm, labels=1, memory=1
Delivery -> Skip, labels=1, memory=1
Replace states = 1
Replace once states = 2
```

`Find` は設計時に実行し、得た受け手を使い回す。`Handle` は不変な次の状態と判断を返す。実行側は `Decide(memory, input)` で判断と次の記憶だけを取得できる。照会への応答が相手に届いたか、古い要求が配送中か、印刷枚数がいくつかは判断に使えない。入力は同じ論理要求に対する到着と照会のみ。探索した表の1つが次の4行になる。

| 記憶 | 到着時の動作 → 次の記憶 | 照会への回答 → 次の記憶 |
|---|---|---|
| 0 | Apply → 1 | Retry → 0 |
| 1 | Skip → 1 | Confirm → 1 |

`0` を未実行、`1` を実行済みと解釈できるのは探索後。実行済みフラグや代入式を人が与える必要はない。別解では `1` での照会にも `Retry` を返し、再送を `Skip` して成功を返す。列挙順で前者を採った。最小化するのは記憶の状態数で、送信回数や応答時間は評価に含めていない。

## 業務で変わる最小状態数

[4つの条件](Business/Goals.cs) は初期値0から始める。印刷は1ずつ増やし、イベント加算は7ずつ増やす。上書きは7を代入する。常に目標値以下、完了時には目標値と同じことを求める。`CountExecutions` は実行回数の上限を1にする。初期値が完了条件を満たさないので、この例では必ず1回になる。

| 条件 | 再起動なし | 一体で確定 | 記憶が揮発 | 実行と記録が分断 |
|---|---:|---:|---:|---:|
| 印刷 | 2 | 2 | 不成立 | 不成立 |
| イベント加算 | 2 | 2 | 不成立 | 不成立 |
| 同じ値の上書き | 1 | 1 | 1 | 1 |
| 上書きの実行も1回まで | 2 | 2 | 不成立 | 不成立 |

`NoRestart` では実行中の記憶を保つ。`Atomic` は業務結果と受け手の記憶を不可分に保存する。`Volatile` では再起動で記憶だけ初期値に戻る。`Split` では実行時の障害で業務結果だけ、または記憶だけが残ることもある。上書きは毎回 `Apply`、照会には常に `Retry` で最終値を守れる。1状態は論理的に0ビットを意味する。

## 最小性と限界

[反例](evidence/witnesses.txt) の要点は、応答が来ない次の2通りを区別できるかどうかにある。

1. 最初の要求が届かなかった。次の照会以降、少なくとも1回は実行が必要。
2. 実行済みで応答だけを失った。次の照会以降、もう実行してはいけない。

通常の初回到着を `Skip` すると、未実行で成功してしまう。従って初回は `Apply` が必要。1状態では両方の照会が同じに見える。以後の通信を同じように回復させれば、どちらも同じ判断を続ける。実行すれば片方で重複し、実行せずに成功すればもう片方で不足し、待ち続ければ完了しない。これが下限であり、上の2状態の表が上限を与える。

揮発なら両方を再起動させる。分断なら後者で実行だけを残す。どれだけ状態を増やしても同じ記憶で照会を受ける。逆順でも記録だけ残った場合と、一体で確定して応答を失った場合が区別できない。表の「不成立」はこの履歴の対から言える。2状態までの探索で解が見つからなかったことだけでは言えない。

同じ依頼の試行番号を使い回しても、この表は番号を見ない。**別の依頼**が同じ識別子と内容と試行番号を使うと事情が変わる。初回が遅延した場合と消失した場合を考える。両方で照会、再送、成功までが同じに見える。次に前者の初回が届くなら無視、後者の新規依頼が届くなら実行が必要になる。新旧を識別する情報がなければ区別できない。これは2件の手作業の反例で、次の1件の全探索の対象外。

## 探索と検証

- [#382](https://github.com/Immutive/Immutive/issues/382) の送信手順を固定した。未着、応答喪失、照会とその応答の喪失、再起動を任意の有限回許す。遅延中の要求は最大1件で、成功後にも届き得る。通常到着の `Apply` と `Skip` は共に応答が届けば成功。照会の `Confirm` は成功、`Retry` は再送、`Wait` は再照会。回復後は遅延分を先に届け、その後は通信と保存が確実に成功する。無期限の障害中の完了は求めない。
- [探索](Engine/Synthesis.cs) は決定的な受け手の動作と遷移先を小さい状態数から同時に選ぶ。k状態なら候補は `(6k²)^k`。違反に至る経路か回復後の循環で参照した全行が同じなら、その反例を再現できるので候補を除外できる。印刷の最初の解までに184候補中19件でグラフを調べ、165件を除外した。
- [検査](Engine/Proof.cs) は到達可能な全状態で安全性、成功時の完了条件、回復後の循環の有無を確認する。実行回数は0・1・2回以上に分ける。通信相手の状態、遅延、回数は検査専用。[独立な Python 検査](oracle.py) は直積で表を全列挙し、回復後の終点から逆にたどる。4条件 × 4境界 × (6 + 576) の **9,312件すべてで一致**し、272件が成立。C# 側も除外候補を1件ずつ再検査した。[全組合せの結果](evidence/summary.txt)
- `Found` はこのモデルでの最小解。`NoSolutionWithinBound` は指定範囲内で解なし。`Inconclusive` は予算切れ。状態数は1〜3、既定の候補数は除外分込み20万、1候補の到達状態は4,096まで。独立照合は1〜2状態に限る。
- 受け手を1件ずつ直列に動かす。復元できるのは同じ論理要求・同じ表の到達可能な確定状態に限る。記憶の値域は検査するが、出所や永続化の保証は呼出側が担う。`T` は不変で、等しい値からは将来も同じ判断が得られ、関数は決定的かつ到達値で例外なく完了する必要がある。`struct` 制約だけでは保証されない。実機の排紙とローカルの記録を一体で確定できるとは限らない。

## 手書きとの比較

印刷10万件で各3回、再送の到着、応答喪失後の照会、遅延した初回の到着に対する判断と記憶更新を測った。全方式で10万回の実行判断と10万回の完了回答を確認した。保存、照合キーの検索、業務処理、通信、観測値の構築を除く。#382 は `NoAge` の4観測を事前に用意し、可能なら `Confirm` を選択した。

| 方式 | 1件あたり | 計測中の追加割り当て | 印刷用の探索1回 |
|---|---:|---:|---:|
| 手書きの bool | 5.65 ns | 0 B | なし |
| #382 で記録の有無を入力 | 80.72 ns | 0 B | 67.1 µs / 55,632 B |
| #385 で記憶も導出 | 17.76 ns | 0 B | 86.6 µs / 87,120 B |

3方式で必要な記憶は1件1ビット。今回の `Snapshot` には1状態の場合も `byte` が1つある。印刷の共有表は4行 × 2 B。配列ヘッダー、配置の空き、業務値や識別子は別。#382 は観測を指定して許す動作の集合を求め、今回は決定的な表を1つ求めた。探索内容は異なる。実行時の割り当ては手書きと並んだが、判断時間は手書きの約3.1倍だった。

.NET SDK 10.0.405、Linux x64、Release、段階的コンパイル無効。インライン展開しない呼出部分を揃え、2回の準備後11回の中央値を採用。順番を交互にした5組の別プロセスでその中央値を比較した。共有環境での参考値。[今回の計測とばらつき](evidence/costs.csv) · [比較元](Baseline/costs.csv)

## 再現手順

.NET 10 SDK と Python 3.12 で実行する。単体配布でリポジトリの `products/` がないときは1行目に `--skip-purity` を追加する。

```sh
python3 -B verify.py --bundle RetryMemory.cs
dotnet run --file RetryMemory.cs
```

通常の検証は [#383](https://github.com/Immutive/Immutive/pull/383) の Purity ソースで [業務関数の `with` 式](Business/Goals.cs) を検査し、時刻を読むコンストラクターと getter が `PURE001` になることも確認する。任意のデリゲートの純粋性を証明する機能は含まない。比較計測には別に [#382 のソース](https://github.com/Immutive/Immutive/tree/2f4bf9b158464b0dbe61d424e264b919d9f34f0c5f11ac62d866463d76ca9e91/docs/experiments/receiver-rules) を用意する。

```sh
python3 -B Baseline/compare.py /path/to/receiver-rules
```
