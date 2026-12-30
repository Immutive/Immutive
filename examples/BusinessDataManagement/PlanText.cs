namespace BusinessDataManagement;

public sealed partial class PlanSession
{
    private string L(string en, string ja) => Japanese ? ja : en;
    private Offer Find(string id) => problem.Lookup(id);

    private PlanStep DescribeStep(TraceStep x) =>
        new(x.Id, Label(x.Id) + (x.Answer switch
        {
            true => L(" · agreed", "・承諾"),
            false => L(" · declined", "・辞退"),
            null => ""
        }), x.Done, x.Active);

    private string Label(string id) => id switch
    {
        "budget" => L("Check customer budget", "お客様の予算を確認"),
        "project" => L("Calculate total and check stock", "金額を計算し、全明細の在庫を照合"),
        "confirm" => L("Confirm contents and price", "注文内容と金額を確認"),
        "save" => L("Save and reserve stock", "注文を保存して在庫を確保"),
        _ => Describe(Find(id))
    };

    private string Describe(Offer x) => x.Substitute != 0
        ? L($"Replace {x.Extra} of #{x.Sku} with #{x.Substitute}", $"#{x.Sku} の不足分 {x.Extra} 個を #{x.Substitute} で代替")
        : x.Keep > 0 ? L($"Reduce #{x.Sku} to {x.Keep}", $"#{x.Sku} を {x.Keep} 個に減数")
        : L($"Omit #{x.Sku}", $"#{x.Sku} を除外");

    private Offer Current => Find(interview!.Question!);
    internal string YesLabel => interview!.Question == "budget" ? L("Within budget", "予算内です") :
        Current.Substitute != 0 ? L("Accept substitute", "代替品を使う") :
        Current.Keep > 0 ? L("Accept reduction", "減数する") : L("Remove item", "注文から外す");
    internal string NoLabel => interview!.Question == "budget" ? L("Over budget", "予算を超えます") :
        L("Decline this option", "この案を断る");

    internal string Prompt => Stage switch
    {
        PlanStage.Ask when interview!.Question == "budget" =>
            L($"Is the quoted total of {Money(TotalCents)} within the customer's budget?",
              $"見積もりの合計 {Money(TotalCents)} は、お客様の予算内ですか？"),
        PlanStage.Ask => Question(Current),
        PlanStage.Review => L("Check the quantities and total. Saving reserves stock for the whole order.",
            "数量と合計金額を確認してください。保存すると全明細の在庫をまとめて確保します。"),
        PlanStage.Blocked => L("No order meets the current conditions. Change an answer or edit your request.",
            "現在の条件では注文が成立しません。回答を見直すか、希望数を変更してください。"),
        PlanStage.Limit => L("Search stopped before a decision. Edit the request or try the guided order.",
            "探索を打ち切ったため、注文できるかは未判定です。入力に戻り、希望数を調整するか受注ガイドをお試しください。"),
        PlanStage.Conflict when reloadFailed => L("Could not load stock. Try again.", "在庫の読み込みに失敗しました。もう一度お試しください。"),
        PlanStage.Conflict => L("Stock changed. Reload and answer again for your original request.",
            "別の操作で在庫が変わりました。元の希望数から計画し直し、変更点を再確認します。"),
        PlanStage.Uncertain => L("This order might already be saved. Check the order list before entering it again.",
            "すでに保存された可能性があります。再入力する前に注文履歴を確認してください。"),
        PlanStage.Saved => L("Stock is reserved for the quantities shown.", "確定した数量で在庫を確保しました。"),
        _ => L("Please wait.", "処理中です。")
    };

    private static string Money(long cents) =>
        (cents / 100m).ToString("C2", System.Globalization.CultureInfo.GetCultureInfo("en-US"));

    private string Question(Offer x)
    {
        if (x.Substitute > 0)
        {
            long delta = (store.Catalog.Get(x.Substitute)!.Price - store.Catalog.Get(x.Sku)!.Price) * (long)x.Extra;
            string change = (delta > 0 ? "+" : "") + Money(delta);
            return L($"Only {x.Keep} of {x.Requested} units of #{x.Sku} are available. Use {x.Extra} of #{x.Substitute} for the rest? This change alone is {change}.",
                $"#{x.Sku} は希望の {x.Requested} 個のうち {x.Keep} 個を用意できます。不足分の {x.Extra} 個を #{x.Substitute} で補いますか？ この変更による差額は {change} です。");
        }
        if (x.Keep > 0)
            return L($"Reduce #{x.Sku} from {x.Requested} to {x.Keep} units? The rest will not ship later.",
                $"#{x.Sku} の希望数を {x.Requested} 個から {x.Keep} 個に変更しますか？ 不足分の後日発送はありません。") +
                (policy.Pack == 1 ? "" : L($" Reduced orders use packs of {policy.Pack}.", $" 減数時は {policy.Pack} 個単位で受け付けます。"));
        return L($"Remove all {x.Requested} units of #{x.Sku}?", $"#{x.Sku} の {x.Requested} 個すべてを注文から外しますか？");
    }
}
