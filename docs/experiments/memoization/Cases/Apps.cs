using System.ComponentModel.DataAnnotations;
using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using ConfigurationEditor;
using FactorySimulator;
using Immutive.Invariants;
using Immutive.StructuralView.Editing;
using MemoStudy;
using Plant = FactorySimulator.Draft;
using SettingsDraft = ConfigurationEditor.Draft;
using RuleInput = ConfigurationEditor.QueueValidation.Inputs;

public static partial class Cases
{
    // Keep the original Result (array exposed as IReadOnlyList) inside the read-only
    // component. When sharing a result across callers, first freeze that array.
    private static Result Frozen(Plant draft)
    {
        var answer = Factory.Calculate(draft);
        return answer with { Steps = answer.Steps.ToImmutableArray() };
    }

    private static bool Same(Result x, Result y) =>
        x == (y with { Steps = x.Steps }) && x.Steps.SequenceEqual(y.Steps);

    public static void Apps()
    {
        var editor = new Editor(Factory.Sample());
        var states = new List<(Plant Before, Plant After, Result Preview)>();
        void Observe()
        {
            Require(Same(Factory.Calculate(editor.Valid), editor.Preview));
            states.Add((editor.Baseline, editor.Valid, editor.Preview));
        }
        var cell = new Cell("Rates",1,"Speed");
        Observe();
        editor.Set(cell,"120"); Observe();
        editor.Set(cell,"bad"); Require(editor.Held); Observe();
        editor.Set(cell,"-1"); Require(editor.Held); Observe();
        editor.Set(cell,"115"); Require(!editor.Held); Observe();
        Require(editor.Apply()); Observe();
        Require(editor.Undo()); Observe();
        Require(editor.Undo() && editor.Held); Observe();
        Require(editor.Redo()); Observe();
        Require(editor.Redo()); Observe();
        editor.UseBaseline(); Observe();
        Require(editor.Undo()); Observe();
        editor.Set(cell,"90"); Require(!editor.CanRedo); Observe();
        var cache = Memoization.ByIdentity<Plant,Result>(Frozen);
        foreach (var s in states)
        {
            Require(Same(Factory.Calculate(s.Before), cache.Get(s.Before)));
            Require(Same(Factory.Calculate(s.After), cache.Get(s.After)));
        }
        var invalid = editor.Valid with { Lines = [] };
        static string Failure(Func<Result> call)
        {
            try { call(); throw new Exception("Missing failure"); }
            catch (ArgumentException e) { return e.Message; }
        }
        for (int i = 0; i < 2; i++)
            Require(Failure(() => cache.Get(invalid)) == Failure(() => Factory.Calculate(invalid)));
        Console.Error.WriteLine($"Factory steps={states.Count} roots={states.SelectMany(s => new[]{s.Before,s.After}).Distinct(ReferenceEqualityComparer.Instance).Count()} held/undo/redo/branch/throw=ok");

        // One actual history per batch. The baseline and preview are read in UI order.
        static long Read(Result a, Result b) => (long)(a.Output + b.Output);
        foreach (int length in new[] { 1, states.Count })
            Replay($"factory-{length}", length,
                new("current", () => i => Read(Factory.Calculate(states[i].Before), Factory.Calculate(states[i].After))),
                new("preview", () => i => Read(Factory.Calculate(states[i].Before), states[i].Preview)),
                new("last+preview", () =>
                {
                    Plant? previous = null;
                    Result? result = null;
                    return i =>
                    {
                        var s = states[i];
                        if (!ReferenceEquals(s.Before, previous))
                        {
                            result = Factory.Calculate(s.Before);
                            previous = s.Before;
                        }
                        return Read(result!, s.Preview);
                    };
                }),
                new("BCL", () =>
                {
                    var table = new ConditionalWeakTable<Plant,Result>();
                    return i => Read(table.GetValue(states[i].Before, Frozen), table.GetValue(states[i].After, Frozen));
                }),
                new("identity", () =>
                {
                    var memo = Memoization.ByIdentity<Plant,Result>(Frozen);
                    return i => Read(memo.Get(states[i].Before), memo.Get(states[i].After));
                }));
        Rules();
        Index();
    }

    private static void Rules()
    {
        var inputs = (from min in new[] { 0, 1, 64, 65 } from cap in new[] { 0, 2, 64 }
                      from total in new[] { 0, 4, 65 } select new RuleBudget.Input(min,cap,total)).ToArray();
        var checks = RuleBudget.Rules.Select(rule =>
            Memoization.ByValue<RuleBudget.Input,bool?>(rule.IsSatisfied, EqualityComparer<RuleBudget.Input>.Default,64)).ToArray();
        foreach (var input in inputs.Concat(inputs.Reverse()))
        {
            var full = input.Evaluate();
            bool accepted = Budget.TryCreate(input.Minimum, input.Capacity, input.Allocated, out _, out var baseline);
            Require(accepted == (full.Model != null) && baseline.Count == full.Violations.Count);
            for (int j = 0; j < baseline.Count; j++)
                Require(baseline[j].Code == full.Violations[j].Code &&
                    baseline[j].Members.SequenceEqual(full.Violations[j].Members));
            var rejected = RuleBudget.Rules.Where((rule,j) =>
            {
                bool? valid = checks[j].Get(input);
                Require(valid == rule.IsSatisfied(input));
                return valid == false;
            }).ToArray();
            Require((full.Model == null) == (rejected.Length != 0) && rejected.Length == full.Violations.Count);
            for (int j = 0; j < rejected.Length; j++)
                Require(rejected[j].Code == full.Violations[j].Code &&
                    rejected[j].Members.SequenceEqual(full.Violations[j].Members));
        }
        var fits = RuleBudget.Rules.Single(r => r.Code == "Total");
        Replay("budget-rule", 16384,
            new("IsSatisfied", () => i => fits.IsSatisfied(inputs[i % inputs.Length]) == true ? 1 : 0),
            new("value64", () =>
            {
                var memo = Memoization.ByValue<RuleBudget.Input,bool?>(fits.IsSatisfied, EqualityComparer<RuleBudget.Input>.Default,64);
                return i => memo.Get(inputs[i % inputs.Length]) == true ? 1 : 0;
            }));

        // Cache only the factory result. Regenerate row targets and localized messages per pass.
        var drafts = (from capacity in new[] { 0, 4, 8, 64 } from key in new[] { 1, 7 }
                      select new SettingsDraft(new(6,capacity), [new(key,"A",4), new(9,"B",4)])).ToArray();
        static ValueMemo<RuleInput,(Budget?,IReadOnlyList<Violation>)> Session() =>
            Memoization.ByValue<RuleInput,(Budget?,IReadOnlyList<Violation>)>(x =>
            {
                var (budget, rules) = x.Check();
                return (budget,rules.ToImmutableArray());
            }, EqualityComparer<RuleInput>.Default, 16);
        static (Budget? Pool,IReadOnlyList<SettingsIssue> Issues) Evaluate(SettingsDraft d,
            ValueMemo<RuleInput,(Budget?,IReadOnlyList<Violation>)>? session)
        {
            var check = new QueueValidation(d.Pool.Minimum,d.Pool.Capacity,d.Queues.Length);
            foreach (var row in d.Queues) check.Add(row.Id,row.Name,row.Slots);
            return session == null ? check.Finish() : check.Finish(session.Get);
        }
        foreach (var session in new[] { Session(), Session() })
        foreach (var d in drafts.Concat(drafts.Reverse()))
        {
            var (settings, issues) = Settings.Evaluate(d);
            var (pool, actual) = Evaluate(d,session);
            Require(settings?.Pool == pool && issues.Count == actual.Count);
            for (int i = 0; i < issues.Count; i++)
            {
                var x = issues[i];
                var y = actual[i];
                Require(x.Code == y.Code && x.Value == y.Value && x.Capacity == y.Capacity &&
                    x.Paths.SequenceEqual(y.Paths) && x.Rule!.Members.SequenceEqual(y.Rule!.Members) &&
                    DraftRules.Describe(x,true) == DraftRules.Describe(y,true) &&
                    DraftRules.Describe(x,false) == DraftRules.Describe(y,false));
            }
        }
        Console.Error.WriteLine($"Budget inputs={inputs.Length} rules={checks.Length} targets/order/ja/en/two-sessions=ok");
        Replay("settings-finish", 1024,
            new("current", () => i => Evaluate(drafts[i%8],null).Issues.Count),
            new("value16", () =>
            {
                var memo = Session();
                return i => Evaluate(drafts[i%8],memo).Issues.Count;
            }));
    }

    private static void Index()
    {
        // ImmutableArray is a struct. Use its actual array identity, scoped to ONE
        // trusted selector and one draft. For valid, unique, dense IDs only.
        Func<RateRow,int> selector = x => x.Id;
        foreach (int versions in new[] { 1, 8 })
        {
            var tables = Enumerable.Range(0,versions).Select(v => Enumerable.Range(1,256)
                .Select(i => new RateRow(i + v,1,"A",i)).ToImmutableArray()).ToArray();
            Replay($"index-{versions}", 1024,
                new("scan", () => i =>
                {
                    var rows = tables[i%versions];
                    int match = -1;
                    for (int k = 0; k < rows.Length; k++)
                        if (selector(rows[k]) == 80) match = k;
                    return match;
                }),
                new("OriginalKeyIndex", () =>
                {
                    OriginalKeyIndex<RateRow>? index = null;
                    return i =>
                    {
                        var rows = tables[i%versions];
                        if (index != null && index.Matches(rows,selector) && index.TryLookup(80,out var pos))
                            return pos ?? -1;
                        index = new(rows,selector,80,out pos);
                        return pos ?? -1;
                    };
                }),
                new("value8", () =>
                {
                    var memo = Memoization.ByValue<ImmutableArray<RateRow>,OriginalKeyIndex<RateRow>>(
                        rows => new(rows,selector,80,out _), EqualityComparer<ImmutableArray<RateRow>>.Default,8);
                    return i => memo.Get(tables[i%versions]).TryLookup(80,out var pos) ? pos ?? -1 : throw new Exception();
                }));
        }
        ImmutableArray<RateRow> bad = [new(1,1,"A",1),new(1,1,"B",2),null!];
        try { _ = new OriginalKeyIndex<RateRow>(bad,selector,1,out _); throw new Exception(); }
        catch (InvalidOperationException e) when (e.Message == "Duplicate row key") { }
        try { _ = new OriginalKeyIndex<RateRow>(bad,selector,2,out _); throw new Exception(); }
        catch (NullReferenceException) { }
        Console.Error.WriteLine("OriginalKeyIndex duplicate-before-null depends on requested key=ok");
    }
}

// Same declarations as ConfigurationEditor.Budget with the existing opt-in enabled.
// Compare the two generated factories before using the individual rule results.
[GenerateInvariantFactory(GenerateRules = true)]
internal sealed partial record RuleBudget
{
    [Range(1, 64)] public int Minimum { get; }
    [Range(1, 64)] public int Capacity { get; }
    [Range(1, 64)] public int Allocated { get; }

    [Invariant(nameof(Minimum), nameof(Capacity), Code = "Order")]
    private static bool Ordered(int minimum, int capacity) => minimum <= capacity;

    [Invariant(nameof(Allocated), nameof(Capacity), Code = "Total")]
    private static bool Fits(int allocated, int capacity) => allocated <= capacity;
}
