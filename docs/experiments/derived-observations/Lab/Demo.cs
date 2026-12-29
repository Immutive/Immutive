using System.Collections.Immutable;
using System.Text.Json;
using static OrdersDerived;
using static Checks;

internal static class Demo
{
    public static void Run(string? path)
    {
        var scenarios = new List<object>();
        void Show(string name, string description, string reason, int[] codes, Memory mode,
            params (int Index, Bill Row)[] edits)
        {
            var before = codes.Select(Invoice).ToImmutableArray();
            var after = before;
            var initial = Hold.Capture(before, mode);
            var existence = initial.Confirm();
            var history = initial.Confirm(everyStep: true);
            var count = Cases.Capture(initial.Rows).Confirm();
            int reads = 0, classified = 0;
            var routes = new List<string>();
            foreach (var (index, value) in edits)
            {
                after = after.SetItem(index, value);
                existence = existence.Set(index, value);
                history = history.Set(index, value);
                count = count.Set(index, value);
                var v = existence.Current;
                Require(Orders.Hold(after) == v.Answer && Orders.Cases(after) == count.Current.Count);
                reads += v.Reads;
                classified += v.Classified;
                routes.Add(v.Route);
            }
            var final = existence.Current;
            int beforeCount = Orders.Cases(before), afterCount = Orders.Cases(after);
            bool kept = !existence.NeedsReview(), countKept = !count.NeedsReview(), historyKept = !history.NeedsReview();
            Require(kept == (Orders.Hold(before) == Orders.Hold(after)) && countKept == (beforeCount == afterCount));
            var route = string.Join(" → ", routes);
            string Reasons(Evidence.Finding result)
            {
                string[] keys = ["高額", "期限超過", "フラグあり"];
                return string.Join(" または ", result.Reasons.Select(bits =>
                    string.Join("＋", keys.Where((_, index) => (bits & (1 << index)) != 0))));
            }
            var proof = final.Marginals is { } facts ?
                $"3条件の件数だけなら{facts.Min}〜{facts.Max}件。" +
                (facts.Reasons.Length == 0 ? "有無を確定するには、ほかの根拠が必要です。" :
                  $"有無の確定に必要な最小の根拠は{facts.MinimumSize}条件です。") :
                mode == Memory.First ? "先頭に該当行がある間は、後ろの編集を調べずに有無を答えられます。" :
                "変更1回で動く該当件数は最大1件です。確実に残る件数から判断しています。";
            if (initial.Marginals is { Reasons.Length: > 1 } prior && final.Marginals is { Reasons.Length: > 0 } later)
                proof += $" 十分な件数の組は「{Reasons(prior)}」から「{Reasons(later)}」に変わりました。";
            Console.WriteLine($"{name} {beforeCount} → {afterCount} 件 / 有無・件数・途中を引継ぎ {kept} {countKept} {historyKept} / {route}, 分類 {classified}, 再読 {reads}");
            object Graph(bool paused)
            {
                Desk Values(View<Bill> v) => new(paused, v.Ask(Hold).Answer, v.Count);
                var view = Cases.Capture(before);
                var start = Notices.Capture(Values(view));
                var approval = start.Approve(Notices.Node.Show | Notices.Node.Badge | Notices.Node.Team);
                var graph = start;
                var ran = Notices.Node.None;
                foreach (var (position, row) in edits)
                {
                    view = view.Set(position, row);
                    graph = graph.Update(Values(view));
                    ran |= graph.Ran;
                }
                return new { ran = (int)ran, pending = (int)approval.Pending(graph),
                    show = graph.Show, badge = graph.Badge, team = graph.Team };
            }
            var nodes = new[] {
                new { id = (int)Notices.Node.Show, label = "通知を表示するか" },
                new { id = (int)Notices.Node.Badge, label = "表示件数" },
                new { id = (int)Notices.Node.Team, label = "チーム対応が必要か" }
            };
            scenarios.Add(new { nodes, graphs = new[] { Graph(false), Graph(true) }, name, description, before, after, beforeCount, afterCount, route, reads,
                classified, reason, min = final.Possible.Min, max = final.Possible.Max, proof, kept, countKept,
                historyKept, everChanged = history.ChangedAlongWay });
        }
        Show("2件から1件へ", "2行目のフラグを外します。「最後の件数」に切り替えてみてください。",
            "1行目の該当が確定済みなので、2行目がどう変わっても対象は残ります。件数を確認した場合は別途、差分を数えます。",
            [7,7,0,0], Memory.First, (1, Edits.ClearFlag(Invoice(7))));
        Show("メモだけ変更", "1行目のメモを変更します。", "メモは判定式が読み取る項目に含まれていません。",
            [7,3,0,0], Memory.Facts, (0, Invoice(7) with { Memo = 9 }));
        Show("もう1件残る", "1行目のフラグを外します。次の「最後の1件」と条件別の合計を比べてください。",
            "1万円以上が2件、期限超過が2件、フラグありが1件。属性が同じ行に重なるかは集計だけでは分かりません。2行目がすべて満たします。",
            [7,7,0,0], Memory.Facts, (0, Invoice(3)));
        Show("最後の1件", "同じフラグ変更です。2行目と3行目の組み合わせだけが違います。",
            "1万円以上が2件、期限超過が2件、フラグありが1件。2行目もフラグなしです。残りに1万円以上がないのでここで止まります。",
            [7,3,4,0], Memory.Facts, (0, Invoice(3)));
        Show("根拠が1つ消える", "1行目を1万円以上に訂正します。", "「高額な行がない」という根拠は消えても、「フラグが1つもない」という別の根拠が残ります。",
            [2,2,0,0], Memory.Facts, (0, Invoice(3)));
        Show("外して元に戻す", "1行目のフラグを外して、もう一度付けます。「途中も有無を維持」に切り替えてみてください。",
            "途中で対象が0件になりました。最終値だけでよい場合と、途中で判断が変わると失効する場合を区別します。",
            [7,3,3,3], Memory.Facts, (0, Invoice(3)), (0, Invoice(7)));
        Show("どの1件でも安全", "対象4件のうち1件を変更します。", "どの1件をどう変えても、3件は必ず残ります。編集行の条件すら調べずに答えられます。",
            [7,7,7,7], Memory.Margin, (0, Invoice(0)));

        var rules = new List<object>();
        void Ask(string label, string was, string now, string explanation, ImmutableArray<Bill> bills,
            Query<Bill> from, Query<Bill> to, Memory memory, bool expected)
        {
            var original = from.Capture(bills, memory);
            var changed = original.Ask(to);
            Require(changed.Answer == expected);
            rules.Add(new { label, was, now, explanation, previous = original.Answer, answer = changed.Answer,
                min = changed.Possible.Min, max = changed.Possible.Max, reads = changed.Reads, route = changed.Route,
                raw = bills.Select(b => b.Yen) });
            Console.WriteLine($"{was} → {now} / {original.Answer} → {changed.Answer}, {changed.Route}, 再読 {changed.Reads}");
        }
        ImmutableArray<Bill> cheap = [Invoice(0), Invoice(2), Invoice(4), Invoice(6)];
        var mixed = cheap.SetItem(1, Invoice(7) with { Yen = 60_000 });
        ImmutableArray<Bill> grouped = [Invoice(3),Invoice(3),Invoice(1),Invoice(2)];
        Ask("条件を厳しく", "1万円以上", "5万円以上", "1万円以上が1件もなければ、5万円以上も0件です。",
            cheap, Large, Expensive, Memory.First, Orders.Expensive(cheap));
        Ask("条件を緩く", "5万円以上", "1万円以上", "5万円以上があると知っているので、その1件は必ず1万円以上でもあります。",
            mixed, Expensive, Large, Memory.First, Orders.Large(mixed));
        Ask("どちらもあり得る", "1万円以上", "5万円以上", "1万円以上の1件は、1万2千円かもしれません。新しい判定で最初の該当行まで調べます。",
            mixed, Large, Expensive, Memory.First, Orders.Expensive(mixed));
        Ask("集計を組み合わせる", "高額・超過・フラグあり", "高額かつ期限超過",
            "4件中、高額が3件、期限超過も3件。合計6件から全体4件を引くと、少なくとも2件が重なります。フラグは全件なしです。",
            grouped, Hold, Unpaid, Memory.Facts, Orders.Unpaid(grouped));
        if (path == null) return;
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Rules.cs"));
        var payload = JsonSerializer.Serialize(new { scenarios, rules, source },
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
        var template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Playground.html"));
        File.WriteAllText(path, template.Replace("/*DATA*/null", payload));
    }
}
