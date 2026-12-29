using System.Collections.Immutable;
using System.Text.Json;
using static Guard;
using Q = Query<Invoice>;

Oracle.Run(Flow.Solve);
var scope = Scope.Expected("bills");
Q left = ReportsDerived.Flagged, right = ReportsDerived.Overdue;
var both = new Question(ReportsDerived.Both, Reports.Both, "フラグがあり、1日以上超過した件数");
var exclusive = new Question(ReportsDerived.ExactlyOne, Reports.ExactlyOne, "フラグあり、1日以上超過の片方だけに該当する件数");
var later = new Question(ReportsDerived.OverTwoDays, Reports.OverTwoDays, "フラグがあり、3日以上超過した件数");
var scenarios = new List<object>();

Record Capture(Q query, ImmutableArray<Invoice> rows) =>
    Record.Capture(scope, query.Rule, Detail.Joint, rows.Length, 1, i => query.Code(rows[i]));
Answer Ask(int n, Record a, Record b, Q target) => Pair.Ask(scope, n, a, left.Rule, b, right.Rule, target);

// Each multiset represents all its permutations because neither report retains order.
// Compute the expected margins without using either generated classifier.
var groups = new Dictionary<string, Group>();
var domain = (from yen in new[]{9_999,10_000,20_000} from days in new[]{0,1,3}
              from flag in new[]{false,true} select new Invoice(yen,days,flag)).ToArray();
string Key(ImmutableArray<Invoice> rows)
{
    int[] margins = new int[8];
    foreach (var x in rows)
    {
        margins[(x.Yen >= 10_000 ? 1 : 0) + (x.Flag ? 2 : 0)]++;
        margins[4 + (x.Yen >= 20_000 ? 1 : 0) + (x.Days > 0 ? 2 : 0)]++;
    }
    return string.Join(",", margins);
}
int inputs = 0;
void Enumerate(ImmutableArray<Invoice> rows, int start)
{
    inputs++;
    string key = Key(rows);
    if (!groups.TryGetValue(key, out var g)) groups.Add(key, g = new Group(rows));
    foreach (var question in new[]{both, exclusive, later})
    {
        if (!g.Possible.TryGetValue(question, out var answers)) g.Possible.Add(question, answers = []);
        answers.Add(question.Evaluate(rows));
    }
    if (rows.Length < 4)
        for (int i = start; i < domain.Length; i++) Enumerate(rows.Add(domain[i]), i);
}
Enumerate([], 0);
Require(inputs == 7315);
int initialUnknown = 0, possibleResults = 0, impossibleResults = 0, unknownResults = 0;
int checks = 0, newExact = 0, narrowed = 0, gaps = 0, identified = 0;
foreach (var group in groups.Values)
{
    var a = Capture(left, group.Sample);
    var b = Capture(right, group.Sample);
    if (!group.Sample.IsEmpty)
        Require(string.Join(",",a.Groups[0].Concat(b.Groups[0])) == Key(group.Sample));
    foreach (var (q, possible) in group.Possible)
    {
        var answer = Ask(group.Sample.Length, a, b, q.Query);
        int min = answer.Low.Value, max = answer.High.Value;
        Require(min == possible.Min() && max == possible.Max());
        Require(answer.Low.Adjacent == possible.Contains(min+1));
        Require(answer.High.Adjacent == possible.Contains(max-1));
        for (int k = 0; k <= group.Sample.Length; k++)
        {
            if (answer.CanBe(k, usePath:false) == Feasibility.Unknown) initialUnknown++;
            switch (answer.CanBe(k))
            {
                case Feasibility.Possible: Require(possible.Contains(k)); possibleResults++; break;
                case Feasibility.Impossible: Require(!possible.Contains(k)); impossibleResults++; break;
                case Feasibility.Unknown: unknownResults++; break;
            }
        }
        int lo = Math.Max(answer.Left.Min, answer.Right.Min);
        int hi = Math.Min(answer.Left.Max, answer.Right.Max);
        Require(lo <= min && max <= hi);
        if (lo < min || max < hi) narrowed++;
        if (lo != hi && min == max) newExact++;
        if (max-min+1 > possible.Count) gaps++;
        if (answer.Parity is int p)
        {
            Require(possible.All(v => (v & 1) == p));
            if (max > min) identified++;
        }
        foreach (var end in new[]{answer.Low,answer.High})
        {
            var example = Expand(end);
            Require(q.Evaluate(example) == end.Value);
            Require(Capture(left,example).Bytes().SequenceEqual(a.Bytes()));
            Require(Capture(right,example).Bytes().SequenceEqual(b.Bytes()));
        }
        checks++;
    }
}
Console.WriteLine($"{inputs} multisets, {groups.Count} pairs, {checks} questions, {narrowed} tighter than intersecting " +
    $"separate bounds, {newExact} newly exact. Gaps: {gaps}, nontrivial parity proofs: {identified}.");

Console.WriteLine($"CanBe: {possibleResults} possible, {impossibleResults} impossible, {unknownResults} unknown (before path: {initialUnknown}).");
Require(initialUnknown == 41 && unknownResults < initialUnknown && newExact > 0 && gaps > 0);

ImmutableArray<Invoice> forced = [new(20_000,1,true),new(25_000,3,true),new(8000,0,false),new(9000,0,false)];
ImmutableArray<Invoice> disjoint = [new(20_000,1,false),new(25_000,3,false),new(8000,0,true),new(9000,0,true)];
ImmutableArray<Invoice> unknown = [new(12_000,1,true),new(12_000,0,true),new(12_000,1,false),new(12_000,0,false)];
Demo("2件に確定", "右表では、超過した2件はどちらも2万円以上です。左表では、1万円以上なら必ずフラグがあります。", forced, both);
Demo("0件に確定", "フラグがあるのは1万円未満だけ。超過したのは2万円以上だけ。両方に当てはまる明細はありません。", disjoint, both);
Demo("重なりが不明", "4件とも同じ金額帯に入ります。フラグのある2件と超過した2件が、同じ明細かどうかは分かりません。", unknown, both);
Demo("奇数は不可能", "片方だけの件数は、フラグの件数と超過の件数を足し、重なりを2回引いた値です。計算側はこの式を教わらずに偶奇を判定します。", unknown, exclusive);
Demo("3日以上に変更", "2表から1日以上の超過は分かります。3日以上になるかは、同じ区分の中でも変わります。", forced, later);

// A three-way permutation can have 0, 1 or 3 fixed points, never 2.
// Here even the parity of the answer is not fixed.
BandExample();

var a0 = Capture(left, forced);
var b0 = Capture(right, forced);
void Reject(Record other)
{
    try { Ask(4,a0,other,both.Query); }
    catch (InvalidDataException) { return; }
    throw new InvalidOperationException("Unusable report accepted");
}
Reject(b0 with { Source = scope with { Revision = "v18" } });
Reject(b0 with { Source = scope with { Dataset = "other" } });
Reject(a0);
Reject(Capture(right, Enumerable.Repeat(new Invoice(20_000, 1, true),4).ToImmutableArray()));
Console.WriteLine("Rejected revision, dataset, wrong rule and impossible margins.");

if (args.Contains("--large"))
{
    var raw = Enumerable.Range(0,1_000_000).Select(i => forced[i%4]).ToImmutableArray();
    byte[] First() => Capture(left,raw).Bytes();
    byte[] Second() => Capture(right,raw).Bytes();
    byte[] a = First(), b = Second();
    Answer Solve() => Ask(1_000_000,Record.Load(a),Record.Load(b),both.Query);
    var result = Solve();
    Require(result.Low.Value == 500_000 && result.High.Value == Reports.Both(raw));
    Require(result.High.Groups.Count <= 16);
    Console.WriteLine($"1M: {a.Length}+{b.Length}B, capture {Timing.Median(First):F3}+{Timing.Median(Second):F3}ms, " +
        $"decode + solve {Timing.Median(Solve,100):F3}ms, full LINQ {Timing.Median(()=>Reports.Both(raw)):F3}ms, " +
        $"[{result.Low.Value},{result.High.Value}], samples={result.High.Groups.Count}.");
}
int index = Array.IndexOf(args,"--html");
if (index >= 0)
{
    var data = JsonSerializer.Serialize(new { scenarios }, new JsonSerializerOptions{ PropertyNamingPolicy=JsonNamingPolicy.CamelCase });
    var html = File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Demo.html"));
    File.WriteAllText(args[index+1],html.Replace("/*DATA*/null",data));
}

static ImmutableArray<Invoice> Expand(Endpoint end) =>
    end.Groups.SelectMany(x => Enumerable.Repeat(x.Row,x.Multiplicity)).ToImmutableArray();

void Demo(string label, string description, ImmutableArray<Invoice> rows, Question q)
{
    var a = Capture(left,rows);
    var b = Capture(right,rows);
    var ans = Ask(rows.Length,a,b,q.Query);
    string Bounds(Plan plan) => plan.Min == plan.Max ? $"{plan.Min}件" : $"{plan.Min}〜{plan.Max}件";
    object[] Table(Record r, string[] labels) =>
        labels.Select((key,i) => (object)new {key, count = r.Groups[0][i]}).ToArray();
    object[] Example(Endpoint end) => Expand(end).Select(x => (object)new {
        x.Yen,x.Days,x.Flag,hit = q.Evaluate([x]) == 1
    }).ToArray();
    Require(string.Join(",", a.Groups[0].Concat(b.Groups[0])) == Key(rows));
    var possible = groups[Key(rows)].Possible[q].Order().ToArray();
    if (q == exclusive)
    {
        Require(ans.Parity == 0 && possible.SequenceEqual([0,2,4]));
        Require(ans.CanBe(2, usePath:false) == Feasibility.Unknown);
        Require(ans.CanBe(2) == Feasibility.Possible);
    }
    Console.WriteLine($"{label}: {Bounds(ans.Left)}, {Bounds(ans.Right)} -> {string.Join(",",possible)}");
    scenarios.Add(new {label, description, question = q.Text, n = rows.Length,
        left = Table(a, ["1万円未満・フラグなし","1万円以上・フラグなし","1万円未満・フラグあり","1万円以上・フラグあり"]),
        right = Table(b, ["2万円未満・超過なし","2万円以上・超過なし","2万円未満・超過あり","2万円以上・超過あり"]),
        onlyLeft = Bounds(ans.Left), onlyRight = Bounds(ans.Right), min = ans.Low.Value, max = ans.High.Value,
        note = q == exclusive ? "奇数は除外できます。両方の表を保ったまま0件の例から4件の例へ移る途中で、2件も実現できます。" : null,
        possible, low = Example(ans.Low), high = Example(ans.High) });
}

void BandExample()
{
    int[] prices = [8_000,12_000,20_000];
    int[] ages = [0,1,3];
    ImmutableArray<Invoice> Rows(int i,int j,int k) =>
        [new(prices[0],ages[i],false),new(prices[1],ages[j],false),new(prices[2],ages[k],false)];
    var sample = Rows(0,1,2);
    var a = Capture(BandsDerived.Price,sample);
    var b = Capture(BandsDerived.Days,sample);
    var pair = Pair.Ask(scope, 3, a, BandsDerived.Price.Rule, b, BandsDerived.Days.Rule, BandsDerived.SameBand);
    var possible = new SortedSet<int>();
    void Replay(ImmutableArray<Invoice> rows)
    {
        Require(Capture(BandsDerived.Price,rows).Bytes().SequenceEqual(a.Bytes()));
        Require(Capture(BandsDerived.Days,rows).Bytes().SequenceEqual(b.Bytes()));
        possible.Add(Bands.SameBand(rows));
    }
    for (int i = 0; i < 3; i++)
    for (int j = 0; j < 3; j++)
        if (i != j) Replay(Rows(i,j,3-i-j));
    Require(possible.SequenceEqual([0,1,3]) && pair.Parity == null);
    Require(pair.Low.Value == 0 && pair.High.Value == 3);
    Require(pair.Low.Adjacent && !pair.High.Adjacent);
    Require(pair.CanBe(1) == Feasibility.Possible && pair.CanBe(2) == Feasibility.Impossible);
    Require(pair.Left.Min == 0 && pair.Left.Max == 3 && pair.Right.Min == 0 && pair.Right.Max == 3);
    object[] Example(Endpoint end)
    {
        var rows = Expand(end);
        Replay(rows);
        Require(Bands.SameBand(rows) == end.Value);
        return rows.Select(x => (object)new {x.Yen,x.Days,x.Flag,hit = Bands.SameBand([x]) == 1}).ToArray();
    }
    Require(a.Groups[0].SequenceEqual([1,1,1]) && b.Groups[0].SequenceEqual([1,1,1]));
    scenarios.Add(new {
        label = "偶奇でも足りない",
        description = "金額と超過日数をそれぞれ小・中・大に分けます。各区分に1件ずつなら、2件の区分が一致した時点で残りの1件も必ず一致します。",
        question = "金額と超過日数の区分が同じ明細は何件？",
        n = 3, leftTitle = "左表　金額", rightTitle = "右表　超過日数",
        left = new[]{"小　1万円未満","中　1万円以上2万円未満","大　2万円以上"}.Select((key,i) => new {key,count=a.Groups[0][i]}),
        right = new[]{"小　超過なし","中　1〜2日","大　3日以上"}.Select((key,i) => new {key,count=b.Groups[0][i]}),
        onlyLeft = "0〜3件", onlyRight = "0〜3件", min = pair.Low.Value, max = pair.High.Value,
        note = pair.High.Adjacent ? "" : "最大の3件から、両表の件数を保ってちょうど1件だけ減らす方法がありません。",
        possible, low = Example(pair.Low), high = Example(pair.High)
    });
    // Two copies of each band. One path between optima need not contain
    // every feasible point. Enumerate 6! assignments only as a small oracle.
    var six = sample.AddRange(sample);
    var sixA = Capture(BandsDerived.Price,six);
    var sixB = Capture(BandsDerived.Days,six);
    var more = Pair.Ask(scope,6,sixA,BandsDerived.Price.Rule,sixB,BandsDerived.Days.Rule,BandsDerived.SameBand);
    var sixPossible = new SortedSet<int>();
    void Assign(int mask, ImmutableArray<Invoice> partial)
    {
        if (mask == 0) { sixPossible.Add(Bands.SameBand(partial)); return; }
        for (int i = 0; i < 6; i++)
            if ((mask & (1<<i)) != 0)
                Assign(mask ^ (1<<i), partial.Add(six[partial.Length] with { Days = six[i].Days }));
    }
    Assign(63,[]);
    var undecided = Enumerable.Range(0,7).Where(k=>more.CanBe(k) == Feasibility.Unknown).ToArray();
    foreach (int k in Enumerable.Range(0,7))
        Require(more.CanBe(k) == Feasibility.Unknown || (more.CanBe(k) == Feasibility.Possible) == sixPossible.Contains(k));
    Require(undecided.SequenceEqual([2,4]) && sixPossible.SetEquals([0,1,2,3,4,6]));
    Require(more.Left.Min == 0 && more.Left.Max == 6 && more.Right.Min == 0 && more.Right.Max == 6);
    object[] SixExample(Endpoint end)
    {
        var rows = Expand(end);
        Require(Capture(BandsDerived.Price,rows).Bytes().SequenceEqual(sixA.Bytes()));
        Require(Capture(BandsDerived.Days,rows).Bytes().SequenceEqual(sixB.Bytes()));
        Require(Bands.SameBand(rows) == end.Value);
        return rows.Select(x => (object)new {x.Yen,x.Days,x.Flag,hit = Bands.SameBand([x]) == 1}).ToArray();
    }
    scenarios.Add(new {
        label = "自動判定の限界",
        description = "各区分を2件ずつに増やしました。自動判定が保留した件数を、この例では720通りの対応を調べて確かめました。",
        question = "金額と超過日数の区分が同じ明細は何件？",
        n = 6, leftTitle = "左表　金額", rightTitle = "右表　超過日数",
        left = new[]{"小　1万円未満","中　1万円以上2万円未満","大　2万円以上"}.Select((key,i) => new {key,count=sixA.Groups[0][i]}),
        right = new[]{"小　超過なし","中　1〜2日","大　3日以上"}.Select((key,i) => new {key,count=sixB.Groups[0][i]}),
        onlyLeft = "0〜6件", onlyRight = "0〜6件", min = more.Low.Value, max = more.High.Value,
        note = "自動判定で5件を除外。2件と4件は保留になり、全列挙で初めて可能と分かりました。",
        possible = sixPossible, low = SixExample(more.Low), high = SixExample(more.High)
    });
    Console.WriteLine($"Six bands: {string.Join(",",sixPossible)}, unknown={string.Join(",",undecided)}.");
    Console.WriteLine($"Band matches: {string.Join(",",possible)}. A unit-cost change proves 1 possible, excludes 2. Parity inconclusive.");
}

internal sealed record Question(Q Query, Func<ImmutableArray<Invoice>,int> Evaluate, string Text);
internal sealed record Group(ImmutableArray<Invoice> Sample)
{
    public Dictionary<Question, HashSet<int>> Possible { get; } = [];
}
