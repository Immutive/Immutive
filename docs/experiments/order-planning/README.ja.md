# 受注で次の操作をどう決めるか

[Immutive #492](https://github.com/Immutive/Immutive/issues/492) の実用検証。[前回の受注ガイド](../order-workflow/README.ja.md) と同じ Blazor Server、商品10万件、注文台帳、SQLite を使う。新規受注に「自動で計画」を追加した。**開発者が各操作の実行条件と効果を宣言すると、注文ごとに質問・計算・確認・保存の順を探索できた。** 顧客の回答を代行したり、許可されていない代替商品を考案したりはしない。

[動く定義](../../../examples/BusinessDataManagement/OrderDefinition.cs) · [検査と計測の記録](results.txt) · [前回と共通の依存関係](../order-workflow/licenses.ja.md)

![41個の希望に対して40個と代替品1個を提案し、差額と後続の手順を表示](Substitute.png)

## 試す

リポジトリ全体、.NET SDK 11.0.101、ASP.NET Core 10 を使う。認証のないローカル実験なので、合成データと専用の一時 DB で試す。公開中のブラウザー単独版には含まれない。

```sh
git switch spike/492-order-planning
cd examples/BusinessDataManagement
dotnet build -c Release
export InventoryPath="$(mktemp -d)/orders.db"
dotnet run --no-build -c Release --urls http://127.0.0.1:5263
```

1. [日本語画面](http://127.0.0.1:5263/?lang=ja) を2タブで開く。タブ A の新規注文で「入力例を使う」から「自動で計画」へ進む。ノート #1 は13個と28個をまとめた41個、ファイルボックス #2 は3個。#1 の在庫は40個。
2. 代替案を断ると [40個への減数](Reduce.png)、次に #1 の除外を尋ねる。すべて断ると注文が成立しない。「前の回答を見直す」で戻り、#11 による代替を選んで最終確認で止める。ここまで注文も引当も0件。
3. タブ B で #1 を7個だけ入力し「自動で計画」から保存する。タブ A の古い見積もりを保存しようとすると [競合](Conflict.png) が表示される。「最新の在庫で計画し直す」を選ぶ。
4. 代替は1個から8個になり、改めて質問が出る。承諾すると今回は予算も尋ねる。予算内と回答し、[内容を確認](Review.png) して [保存](Saved.png) する。台帳には2件、#1 の引当は合計40個。

| | 当初の見積もり | 別の注文で7個確保後 |
| --- | --- | --- |
| 元の #1 と代替の #11 | 40個と1個 | 33個と8個 |
| #2 | 3個 | 3個 |
| 希望額 $176.47 との差 | +$8.90 | +$71.20 |
| 合計 | $185.37 | $247.67 |
| 計画 | 代替承諾 → 金額計算 → 在庫照合 → 最終確認 → 保存 | 代替承諾 → 金額計算 → **予算確認** → 在庫照合 → 最終確認 → 保存 |

| 在庫を読み直した直後 | 追加された予算確認 |
| --- | --- |
| ![33個と8個への再計画](Replanned.png) | ![247.67ドルで予算内か尋ねる](Budget.png) |

## 利用側で書くもの

以下はコンパイル対象の [OrderDefinition.cs](../../../examples/BusinessDataManagement/OrderDefinition.cs) からの抜粋。ここで設定した対応表、コスト、200ドルの基準は試験用の仮定。コストは提案の好ましさを表す非負整数で、商品価格とは別。標準は代替1、減数3、除外10で、質問・計算・最終確認などには追加費用を付けていない。

```csharp
internal static SalesPolicy Standard(int minimum = 1) =>
    new([new Substitute(1, 11, Cost: 1)], minimum, BudgetCheckFromCents: 20_000);

internal static bool Goal(Sale s, SalesPolicy policy) =>
    s.Saved && (!policy.RequireAll || s.Choices.All(x => x!.Shortfall == 0));
```

同じファイルの `Actions` から3操作を示す。宣言の冒頭に保存を書いても、確認済みになるまで実行候補に入らない。金額計算と在庫照合は独立している。

```csharp
yield return new("save", 0, StepKind.Commit,
    s => s.Approved, s => s with { Saved = true });

yield return new("confirm", 0, StepKind.Review,
    s => s.StockChecked && s.Total.HasValue && !s.Approved &&
         (s.Total < p.Policy.BudgetCheckFromCents || s.WithinBudget),
    s => s with { Approved = true });

yield return new("budget", 0, StepKind.Question,
    s => s.Total >= p.Policy.BudgetCheckFromCents && !s.WithinBudget,
    s => s with { WithinBudget = true });
```

定義を変える比較は [OrderPlanningChecks.cs](../../../examples/BusinessDataManagement/OrderPlanningChecks.cs) で実行できる。`OrderDefinition.Standard() with { Substitutes = [] }` なら代替なし、`with { ReduceCost = 0 }` なら減数優先、さらに `RequireAll = true` を付けると全量を満たせる代替へ切り替わる。

| 担当 | 実際に残る仕事 |
| --- | --- |
| 業務の定義 | `OrderDefinition.cs` の52行に状態、方針、目標、操作の前提と効果を記述。代替を追加するだけなら対応表を変更する。新しい種類の質問には意味と文言も用意する。 |
| 受注固有の処理 | [SaleProblem.cs](../../../examples/BusinessDataManagement/SaleProblem.cs) が SKU ごとに希望を合算し、数量案、競合、金額、保存用の明細を組み立てる。既存の [Allocation](../../../examples/BusinessDataManagement/Model.cs) と [OrderOffer](../../../examples/BusinessDataManagement/Consent.cs) の生成ファクトリ、[台帳](../../../examples/BusinessDataManagement/Ledger.cs) の検査を使う。 |
| 探索 | [Planning.cs](../../../examples/BusinessDataManagement/Planning.cs) が任意の値型・参照型の状態をキーに、目標までの操作列を求める。受注に固有の語や画面遷移はない。 |
| 実行と表示 | [PlanSession.cs](../../../examples/BusinessDataManagement/PlanSession.cs) が予測と観測を分け、回答待ち、戻る、競合時の再読込、保存の境界を実装。[画面](../../../examples/BusinessDataManagement/PlannedOrder.razor) と [質問文](../../../examples/BusinessDataManagement/PlanText.cs) は手書き。 |

[前回](../../../examples/BusinessDataManagement/OrderFlow.cs) は商品を処理する順序や、最後の商品を除外できるかをアプリ側で分岐した。今回も受注固有のコードは多い。減数と除外だけなら前回の一括承諾が便利で速い。今回の効果は、変更のたびに「次にどのボタンを出すか」「どの商品を先に扱うか」を書き直さずに済む点にある。

## どこまで計画器に任せられたか

- **解と操作列の生成**。希望数は1行1〜100個、最大100行。商品ごとに元商品の可能な最大数を `Allocation.TryCreate` で探し、減数・除外の可否を `OrderOffer.TryCreate` で検査する。代替は対応表にあり、元商品の不足分を1種類で全数補える場合だけ。元の注文で使う代替先の数量も差し引く。最小ロットは減数にのみ適用する。どの案でも最終的に1〜100明細で在庫内に収まるか、台帳の `Book.Add` で再検査する。
- **組み合わせの検査**。検査用に #1 の不足30個と #2 の不足25個が、代替先 #11 の在庫47個を取り合う場合を作った。#1 には #21 という別の候補がある。両方を #11 で補うと55個必要になる。全量を目標にすると、`substitute:2:11 → substitute:1:21 → price → stock → confirm → save` を得た。#1 にだけ費用の高い候補を使い、両方を満たせた。この対応は計算用で、店頭の設定は #1 から #11 のみ。
- **仮定と事実の分離**。`Question` の効果は探索中の「はい」の仮定。実行時は自動操作だけ進め、実際の回答を待つ。拒否された操作をこの版の探索対象から外し、既に承諾された明細は固定する。例えば代替承諾後に予算超過と答えたらそこで止まり、前の回答に戻ってから代替を断れる。肯定が続けば同じ最短経路の残りを再検査して使う。予算の回答や代替の権限を在庫だけから推測しない。
- **保存の境界**。`Saved = true` は探索用の予測。実行時は `Review` で人が確定するまで保存せず、金額・明細・台帳条件を照合して `Ledger.SaveAsync` を呼ぶ。SQLite の同一トランザクションで更新番号を比較して注文を保存する。競合時は回答と計画を破棄し、再読込後に元の希望から探索する。保存結果が不明なら [再送せず履歴確認を案内](Uncertain.png) する。再読込と障害対応の方針は実行側に残した。

### 反例と負担

`Planner.Find` は .NET の `PriorityQueue` と Immutive.StateMachines の `Step` で実装した。既定は Dijkstra 法。受注では、未確定の各商品の最小費用を合算した下限を加える A* を使う。各商品の確定に最低1操作が必要で、共有在庫を無視した見積もりは実際の費用を超えない。同点では残り費用が小さい方、次に操作 ID 順で投入した順を使う。商品が増えても宣言順で結果が変わらないようにした。

| 比較 | 結果 |
| --- | --- |
| 汎用探索 | 3頂点、729グラフの全始点・終点6,561組で到達性と費用を独立計算と照合。逆順宣言、循環、再展開、不正な遷移、上限も検査。 |
| 受注 | 在庫、共通代替品、最小ロット、全量目標、拒否を変えた1,280条件。独立に列挙した737件の成立時の数量と費用、543件の不成立が一致。 |
| 予算確認を外す | 境界を $185.37 にすると入力例に予算確認が加わる。確認操作だけを取り除くと、代替案を出す前に、基準未満の減数案を選ぶ。 |
| 探索上限 | 欠品10商品では下限を使わない場合に512状態で打ち切り。下限ありなら15状態で解を得た。欠品100商品の初回計画は105状態、7回の中央値で35.505 ms。 |
| 100商品の承諾を順次入力 | 毎回再探索すると5,555状態、残りを再利用すると105状態。スレッド上の累積割当量は約468 MB から約31 MB に減った。 |

計測は専用 DB と合成カタログで、元商品が1〜99個ある SKU を選び、各100個を希望した。代替・予算確認は無効。初回計画は問題の構築と探索を含む。連続回答は画面・通信・実際の待ち時間・保存を含まず、セッション作成から最終確認までを各1回測定した。JIT や実行順に依存するので速度倍率を一般化しない。前回の一括承諾をこの計画画面には移しておらず、確認回数は100回残る。

### 追試

前述の Release ビルド後、同じディレクトリで実行する。画面検査は Python の Playwright とパスの通った Chromium を使う。各検査は一時 DB を作る。

```sh
dotnet bin/Release/net10.0/BusinessDataManagement.dll --check-planning
dotnet bin/Release/net10.0/BusinessDataManagement.dll --check-flow
dotnet bin/Release/net10.0/BusinessDataManagement.dll --check
python3 -B verify_planning.py --screenshots /tmp/order-planning
python3 -B verify_flow.py
python3 -B verify.py
```

[探索の比較](../../../examples/BusinessDataManagement/PlanningChecks.cs)、[受注の比較](../../../examples/BusinessDataManagement/OrderPlanningChecks.cs)、[保存テスト](../../../examples/BusinessDataManagement/PlanPersistenceChecks.cs)、[画面検査](../../../examples/BusinessDataManagement/verify_planning.py) を参照。画面から回答の訂正、連打、2タブ競合、再承諾、INSERT 失敗を起こし、別接続で SQLite を読み戻す。前回と全量注文の結果を照合した。

追加の参照はリポジトリ内の [Immutive.StateMachines 0.1.0-rc.1](../../../products/StateMachines/src/Immutive.StateMachines/Immutive.StateMachines.csproj)（[MIT](../../../products/StateMachines/LICENSE)）。`obj/project.assets.json` の net10.0 で [前回の依存](../order-workflow/licenses.ja.md) と照合した。外部の計画ライブラリや追加の NuGet パッケージは使っていない。配布する場合は既存の NOTICE とライセンス、今回の MIT 許諾表示も確認する。

## 採用判断

在庫や承諾などの事実を型で表せて、利用可能な操作が限られる場面で再利用の価値がある。**制約だけから任意の業務手順を復元する保証はない**。代替の許可、情報源、質問文、価格、外部操作と復旧方針を別途与える。受注例では今提示できる最小費用の経路を求める。すべての回答に成功できる戦略、質問数の最小化、複数案をまたいで既に得た承諾を緩める交渉は扱わない。

上限は1回の探索で展開する状態数に対するもの。組み合わせによって急増し、メモリや時間の上限は保証しない。`Limit` では未判定、候補を尽くした `Unreachable` では現在の条件下で不成立と表示する。どちらも自動保存しない。承諾履歴はセッション内だけで、永続的な監査証跡や外部決済の重複防止は未検証。

この段階では Server 版の実験に留める。別の業務で同じ操作型と実行境界を使えること、大口注文で承諾の粒度と再探索の負担を両立できること、競合や障害をまたぐ記録要件が決まることを、公開 API を検討し直す条件とする。
