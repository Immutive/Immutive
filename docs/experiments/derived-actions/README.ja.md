# 受注の成立条件から、質問と操作を生成する

[検証 #506](https://github.com/Immutive/Immutive/issues/506) では [#492 の受注アプリ](https://github.com/Immutive/Immutive/blob/81bf56eb4770614801e432ab3d1414491d9d6faef6589d7ea517fea96acf577d/docs/experiments/order-planning/README.ja.md) の `Actions` を通常ビルドから外した。**開発者が「この操作の前提は何か」「実行するとどの状態に変わるか」を1件ずつ書かなくても、同じ画面で注文を確定できた。** 見積もりの成立条件、値の範囲、どの事実を尋ねられるか、外部への保存方法は人が定義する。

[利用側の定義](../../../examples/BusinessDataManagement/OrderRules.cs) · [数量の生成と接続](../../../examples/BusinessDataManagement/SaleProblem.cs) · [検査と計測](results.txt)

## 最初に試した反例

ノート #1 を13個と28個、ファイルボックス #2 を3個希望。#1 の在庫は40個。代替品を断り、減数する場合だけ3個単位とする。最大在庫数40だけを検査すると、条件に合わないので39個を見落とす。今回は `Allocation.TryCreate` が通る範囲で `OrderOffer.TryCreate` に数量と許可の組を与え、許可ごとに最大の成立例を求めた。申込者の回答を仮定した段階では保存も引当も行わない。

![3個単位の制約から希望41個、在庫40個に対して39個の提案を生成](Pack.png)

| 変更した条件 | 代替を断った直後の提案 | 結果 |
| --- | --- | --- |
| 1個単位 | [40個に減数](Reduce.png) | #492 と同じ |
| 3個単位 | 39個に減数 | 実画面で確認し、保存後の SQLite で #1 が39個、#2 が3個 |
| 41個単位 | #1 を除外 | 正の数量が成立せず、残る #2 だけを注文できるか尋ねる |

単位の条件は [OrderOffer.Lot](../../../examples/BusinessDataManagement/Consent.cs) に1回だけある。減数の提案に適用し、希望通りの数量と代替を含む全量の提案には適用しない。`#1` から `#11` への代替、代替・減数・除外の費用1・3・10、200ドル以上の予算確認は前回と同じ試験用の方針。

## 利用者が書くコード

[OrderRules.cs](../../../examples/BusinessDataManagement/OrderRules.cs) の全体。`Quote` は計算した見積もりで、`Checkout` はその見積もりが成立する条件。`Budget` は顧客から観測する事実である。

```csharp
using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

namespace BusinessDataManagement;

internal sealed record Substitute(int Product, int Replacement, int Cost);
internal sealed record SalesPolicy(ImmutableArray<Substitute> Substitutes, int Minimum,
    int ReduceCost = 3, int OmitCost = 10, bool RequireAll = false, long BudgetCheckFromCents = long.MaxValue, int Pack = 1)
{
    internal static SalesPolicy Standard(int minimum = 1, int pack = 1) =>
        new([new Substitute(1, 11, Cost: 1)], minimum, BudgetCheckFromCents: 20_000, Pack: pack);
}

[GenerateInvariantFactory]
internal sealed partial record Quote
{
    public long Total { get; }
    public bool Available { get; }
    [Range(0, 10_000)] public int Missing { get; }
    public bool RequireAll { get; }
    public long BudgetCheckFromCents { get; }
}

[GenerateInvariantFactory]
internal sealed partial class Checkout
{
    public Quote Order { get; }
    public bool Budget { get; }

    [Invariant(nameof(Order), nameof(Budget))]
    private static bool Allowed(Quote q, bool budget) =>
        q.Available && (!q.RequireAll || q.Missing == 0) &&
        (q.Total < q.BudgetCheckFromCents || budget);
}
```

[SaleProblem.Derive](../../../examples/BusinessDataManagement/SaleProblem.cs) で数量の範囲、金額と在庫を計算する既存の関数、予算について尋ねる手段と生成ファクトリを渡す。

```csharp
internal Completion<Offer, Quote> Derive() => new(SlotCount,
    Offers.Select(x => new Option<Offer>(x.Slot, x.Id, x.Cost, x)),
    s => Quote.Create(Price(s), CanBook(s), s.Choices.Sum(x => x!.Shortfall),
        Policy.RequireAll, Policy.BudgetCheckFromCents),
    "budget", (q, budget) => Checkout.TryCreate(q, budget, out _, out _));
```

`"budget"` は観測先の識別子。どの金額で質問するかは `Checkout.Allowed` だけにある。`Offers` はあらかじめ注文案を列挙したリストではなく、今回の入力から計算した商品ごとの選択肢。代替対応表、元商品の不足を1種類で補う方針、価格、在庫の取得、質問文は受注固有の処理として残る。

## 業務手順はどこに残ったか

1. **値を求める。** 同一 SKU の希望を合算し、元の注文で全量確保できる商品は固定する。欠品分は商品ごとに、在庫と規則を満たす値を探索する。減数・除外の許可2項目には各数量あたり4通りの仮定がある。許可の包含関係を使い、余分な許可を要求する案を取り除く。代替は明示された対応表と代替在庫の範囲でのみ提案する。
2. **必要な事実を求める。** 見積もりを作り、[Evidence](../../../examples/BusinessDataManagement/Evidence.cs) が生成ファクトリを副作用なしで評価する。予算内が未確認でも成立する場合は聞かない。肯定が必要なら問い合わせ、どの組み合わせでも成立しなければ別の数量案を探す。実際の回答と計算上の仮定を別に保持する。
3. **操作にする。** [Completion](../../../examples/BusinessDataManagement/Completion.cs) は探索中の状態と次の状態の対から `Operation` を作る。前提は元の状態と一致すること、効果はその差分を適用すること。[計画器](../../../examples/BusinessDataManagement/Planning.cs) は展開する状態で必要な操作だけを受け取り、非負の優先費用と残り費用の下限を使って経路を選ぶ。回答を断ればその操作を除き再探索する。
4. **人と外部システムの境界を保つ。** [Interview](../../../examples/BusinessDataManagement/Interview.cs) が自動計算だけを進め、実際の回答、訂正、最終承認を待つ。[PlanSession](../../../examples/BusinessDataManagement/PlanSession.cs) は見積もりと実際の回答から作る明細を照合し、更新番号を検査して SQLite に書く。競合すれば前の回答を捨て、元の希望から再計算する。書き込み結果が不明なら自動再送しない。

**共通処理にも固定した方針はある。** 変更には同意が必要、全明細が決まったら見積もる、必要な事実がそろったら人が最終確認し、最後に一度だけ保存する。この順序は業務をまたいで共用する仮定で、静的な不変条件から自動的に分かるものではない。前回の独立した金額計算と在庫照合は今回 `project` という1操作にまとめた。従って以前の全操作と内部の順番が一致することは条件にしていない。

## 制約変更だけで操作も変わるか

[DerivedChecks.Permissions](../../../examples/BusinessDataManagement/DerivedChecks.cs) は同じ見積もり、予算と発注書の2項目、同一の実行器を使う。2つの生成ファクトリで実質的な違いは `a || b` と `a && b` だけ。両方の項目がある比較は C# 上の検査で、店頭の標準画面で使うのは予算だけ。

| 成立条件 | 最初に生成した経路 | 予算内に「はい」 | 予算内に「いいえ」 |
| --- | --- | --- | --- |
| 予算内 または 発注書あり | 見積もり → 予算 → 最終確認 → 保存 | 最終確認へ | 発注書を確認 |
| 予算内 かつ 発注書あり | 見積もり → 予算 → 発注書 → 最終確認 → 保存 | 発注書を確認 | 現在の回答では不成立 |

通常の画面でも、別タブの注文で7個が先に確保されると、代替1個が8個に増える。合計が $185.37 から $247.67 に変わり、再承諾に加えて予算確認が必要になる。

| [当初の代替案](Substitute.png) から [競合](Conflict.png) して再計画 | 改めて同意した後に追加された質問 |
| --- | --- |
| ![在庫更新後の代替案](Replanned.png) | ![予算を確認する画面](Budget.png) |

## どれだけ記述が減ったか

[計測スクリプト](measure.py) が [比較元のコミット](https://github.com/Immutive/Immutive/commit/81bf56eb4770614801e432ab3d1414491d9d6faef6589d7ea517fea96acf577d) と作業ツリーの物理行を数える。コメント、空行、using を含む。各行は上からの累計。

| 計測範囲 | #492 | 今回 | 差 |
| --- | ---: | ---: | ---: |
| 操作を含む定義ファイル → 成立条件と型の定義ファイル | 52 | 35 | −17 |
| ＋数量生成と接続 | 198 | 167 | −31 |
| ＋実行・表示文言 | 465 | 373 | −92 |
| ＋受注プランナーの画面 | 672 | 580 | −92 |
| ＋既存ガイドの制約・起動処理・ホスト画面 | 1,099 | 1,022 | −77 |
| ＋共通探索・導出・回答処理 | 1,216 | 1,425 | +209 |

`OrderDefinition.Actions` にある6か所の `yield return` は利用側から消えた。共通処理は117行から403行に増えた。定義だけを35行と数えても、業務固有の値の範囲や保存処理は必要。共通部を含む計測対象全体では増加した。従来の台帳や商品データなど不変のファイル、テストファイル、比較専用の旧実装、プロジェクトファイル、ビルド生成物は表に含めない。起動処理のテスト用分岐は含む。行数から開発時間は判断できない。

## 結果と限界

- [対照テスト](../../../examples/BusinessDataManagement/ReferenceChecks.cs) では同じ数量候補を前回の手書き操作と今回の生成器に渡した。198条件で108件が成立、89件が不成立、1件が探索上限。費用、質問の集合、保存予定の明細と金額が一致した。この比較単独では数量の生成を検証できないので、別途 [独立に列挙した期待値](../../../examples/BusinessDataManagement/DerivedChecks.cs) と3,840条件で照合した。2,145件が成立、1,695件が不成立。共有する代替在庫、最小ロット、単位、全量必須、代替の拒否を変えた。
- [実画面の検査](../../../examples/BusinessDataManagement/verify_planning.py) で代替の拒否、減数、除外、すべて拒否した場合、回答の訂正、二重クリック、2タブの在庫競合、[最終確認](Review.png)、[保存内容](Saved.png)、[保存障害](Uncertain.png) を確認した。確認前に注文が増えないこと、保存後の数量は別接続の SQLite で照合した。[C# の検査](../../../examples/BusinessDataManagement/PlanPersistenceChecks.cs) でも古い回答と重複確定を試した。
- [実行記録](results.txt) の計測は Release、プロセス内、各7回の中央値。初期化済みの Store から台帳・セッションを作り、最初の質問と表示データが用意できるまで。欠品1・10・100商品でそれぞれ約0.67・1.33・119 ms。100商品では103状態展開し、呼出スレッドの累積割当は約18 MB。代替なし・予算確認なし・各100個希望の例で、100回の承諾が必要な点は残った。ブラウザー通信や人の待ち時間は含めない。#492 の初回計画の測定と範囲が違うので性能差は結論にしない。
- **事実は最大8項目、単調な肯定条件に限定**。項目が増えるごとに全組み合わせの数は倍になる。追加の肯定で成立が取り消される規則は例外として拒否する。[3変数の全256真理値表の検査](../../../examples/BusinessDataManagement/EvidenceChecks.cs) では単調な20表の540通りの観測状態を照合し、残り236表は対象外として検出した。単独の数量変更は1種類の許可で足りる場合に限る。計画は1回512状態で打ち切り、未判定と不成立を区別する。
- **候補範囲にも制約がある**。許可ごとに最大数量を残す方法は「減数では可能な最大数を提案する」前提に依存する。例えば安くするために最大よりさらに少なくする交渉や、複数の代替品を混ぜる場合には、残す数量候補と優先費用を見直す必要がある。拒否した回答は同一版の探索から外す。既に承諾した明細を再交渉するには回答を戻す。
- 対応する質問、外部操作の存在や権限、障害復旧方針は制約単独からは決められない。今回の生成は有限の入力範囲と観測可能な項目から実行時に行う。承諾の監査ログや外部決済の再送防止は対象外。別業務にも同じ境界を適用し、複数業務での削減量と変更の負担を測る段階で製品への採用を再検討する。

## 再現する

合成商品10万件の **Blazor Server 版** を使う。認証のないローカル検証用なので、専用の一時 DB と架空の注文で行う。公開中のブラウザー単独版には含まれない。依存パッケージの追加はない。[前回のライセンス確認](../order-workflow/licenses.ja.md) と [StateMachines の MIT 表示](../../../products/StateMachines/LICENSE) を参照。

```sh
git switch spike/506-derived-actions
cd examples/BusinessDataManagement
dotnet build -c Release
export InventoryPath="$(mktemp -d)/orders.db"
export Intake__ReductionPack=3
dotnet run --no-build -c Release --urls http://127.0.0.1:5263
```

[日本語画面](http://127.0.0.1:5263/?lang=ja) で「入力例を使う」→「自動で計画」→「この案を断る」を選ぶと、39個への変更を尋ねる。設定は新しい計画画面の減数だけに適用される。標準設定の比較や検査を行う際はアプリを終了して変数を解除する。

```sh
unset Intake__ReductionPack InventoryPath
dotnet bin/Release/net10.0/BusinessDataManagement.dll --check-planning
dotnet bin/Release/net10.0/BusinessDataManagement.dll --check-flow
dotnet bin/Release/net10.0/BusinessDataManagement.dll --check
python3 -B verify_planning.py --screenshots /tmp/derived-actions
python3 -B verify_flow.py
python3 -B verify.py
python3 -B ../../docs/experiments/derived-actions/measure.py
```

Python 版 Playwright と PATH 上の Chromium が必要。行数の比較には #492 の Git 履歴を使う。[プロジェクトファイル](../../../examples/BusinessDataManagement/BusinessDataManagement.csproj) で通常は旧 `OrderDefinition.cs` をコンパイル対象から外す。以下のビルドでのみ比較用の手書き操作とテストを追加する。最後のコマンドで通常の構成に戻す。

```sh
dotnet build -c Release -p:WithReference=true
dotnet bin/Release/net10.0/BusinessDataManagement.dll --check-planning
dotnet build -c Release
```
