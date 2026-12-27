using System.Diagnostics;
using BusinessDataManagement;
using ConfigurationEditor;
using Factories;
using Q = P4a.Edit<ConfigurationEditor.QueueRule>;
using L = P4a.Edit<BusinessDataManagement.Line>;

namespace P4a;

// Follow examples/ConfigurationEditor/{Comparison,SnapshotComparison}.cs.
// Each delegate returns its actual reference-type output, including null on rejection.
internal static class Bench
{
    private static readonly Mode[] WithUi = [.. Contracts.Modes, Mode.Interactive];

    internal static void Run(Catalog catalog, string folder)
    {
        Directory.CreateDirectory(folder);
#if COUNT_CALLS
        using var counts = File.CreateText(Path.Combine(folder, "counts.csv"));
        counts.WriteLine("case,mode,root_checks,trycreate,explicit_rules,new_domain_nodes,unchanged_rows_or_shipment,shared");
#endif
#if !COUNT_CALLS
        using var csv = File.CreateText(Path.Combine(folder, $"runtime-{Environment.Version.Major}.csv"));
        csv.WriteLine("case,phase,mode,round,n,ns,allocated_B,live_B");
#endif
        void Series(string name, string phase, int n, Func<Mode,object?> operation, bool ui = false, object? original = null)
        {
            var modes = ui ? WithUi : Contracts.Modes;
            var work = modes.Select(m => new Func<object?>(() => operation(m))).ToArray();
#if COUNT_CALLS
            if (phase is "total" or "apply")
                for (int i = 0; i < modes.Length; i++) Counts.Capture(counts, name, modes[i], original!, work[i]);
#else
            foreach (var action in work) Sample(action, n);
            for (int round = 0; round < 8; round++)
            for (int i = 0; i < modes.Length; i++)
            {
                int j = (round+i)%modes.Length;
                var (ns, bytes) = Sample(work[j], n);
                csv.WriteLine(FormattableString.Invariant($"{name},{phase},{modes[j]},{round},{n},{ns:F2},{bytes:F2},"));
            }
            if (phase is "commit" or "stage") return;
            int keep = name == "wide" ? 128 : 4096;
            for (int r = 0; r < 3; r++)
            for (int i = 0; i < modes.Length; i++)
            {
                int j = (r+i)%modes.Length;
                double live = Retained(work[j], keep);
                csv.WriteLine(FormattableString.Invariant($"{name},{phase},{modes[j]},{r},{keep},,,{live:F2}"));
            }
            csv.Flush();
#endif
        }

        var basic = Contracts.Initial();
        var many = Settings.Accept(new(new(2,64), [.. Enumerable.Range(1,32).Select(i => new QueueRule(i,"Job",1))]))!;
        foreach (var (name, current, cap, edits) in new (string, Settings, int?, Q[])[] {
            ("none",basic,null,[]), ("one",basic,null,[Q.Set(1,4)]),
            ("batch",basic,4,[Q.Set(1,3),Q.Set(2,1)]), ("reject",basic,4,[Q.Set(1,3),Q.Set(2,2)]),
            ("all32",many,null,[.. Enumerable.Range(1,32).Select(i => Q.Set(i,2))]) })
        {
            var input = current.Edit();
            var target = Applications.Stage(Mode.C,input,cap,edits);
            var expected = Settings.Accept(target);
            if (name == "all32")
                Contracts.Require(expected?.Pool is { Capacity:64, Allocated:64 } && expected.Queues.Count == 32 &&
                    expected.Queues.Select((row,i) => row.Id == i+1 && row.Slots == 2).All(ok => ok), "Every row");
            var text = edits.Select(op => (op.Key, Text:op.Value.ToString())).ToArray();
            string? limit = cap?.ToString();
            Settings? Complete(Mode mode) => Applications.Update(mode, current, limit == null ? null : int.Parse(limit),
                Parse(text), out _);
            foreach (var m in WithUi)
            {
                var stage = Applications.Stage(m,input,cap,edits);
                Contracts.Require(stage.Pool == target.Pool && stage.Queues.SequenceEqual(target.Queues) &&
                    Applications.Commit(m,current,target,out _) == expected && Complete(m) == expected &&
                    (expected == null) == (name == "reject"), $"Measurement preflight {name} {m}");
            }
            int n = name == "all32" ? 64 : 512;
            Series(name,"stage",n,m => Applications.Stage(m,input,cap,edits),true);
            Series(name,"commit",n,m => Applications.Commit(m,current,target,out _));
            Series(name,"total",n,Complete,true,current);
        }

        var book = Contracts.Initial(catalog);
        var draft = book.Orders[1].Edit();
        foreach (int quantity in new[] { 10, 11 })
        {
            string name = quantity == 10 ? "order" : "stock-fail";
            string second = quantity.ToString();
            L[] edits = [L.Set(1,20),L.Set(2,quantity)];
            var target = Applications.Stage(Mode.C,draft,edits);
            Book? Complete(Mode m) => Applications.Update(m,book,catalog,
                [L.Set(1,int.Parse("20")),L.Set(2,int.Parse(second))],out _);
            foreach (var mode in Contracts.Modes)
            {
                var result = Complete(mode);
                Contracts.Require(quantity == 10 ? result?.Reserved[1] == 40 : result is null, name);
            }
            Series(name,"stage",512,m => Applications.Stage(m,draft,edits));
            Series(name,"commit",512,m => Applications.Commit(m,book,catalog,target,out _));
            Series(name,"total",512,Complete,original:book);
        }

        var allocation = Allocation.Create(catalog.Get(1)!.OnHand,book.Without(1).Reserved[1],8);
        var plan = DeliveryPlan.Create(Dispatch.Create(Service.Standard,null),DeliveryWindow.Create(10,20),20);
        Series("budget","apply",2048,m => Submodels.Pool(m,basic.Pool,4,4));
        Series("allocation","apply",2048,m => Submodels.Stock(m,allocation,30));
        Series("delivery","apply",2048,m => Delivery.Move(m,plan,30,40,40,out _),original:plan);
        Series("d1","apply",1024,m => Depth.Run1(m,2));
        Series("d3","apply",1024,m => Depth.Run3(m,2));
        Series("d10","apply",512,m => Depth.Run10(m,2));
        var wide = Wide.Stage(Mode.C,Wide.Original,Wide.Changes);
        Series("wide","stage",32,m => Wide.Stage(m,Wide.Original,Wide.Changes));
        Series("wide","commit",32,_ => Wide.Accept(wide));
        Series("wide","total",32,m => Wide.Accept(Wide.Stage(m,Wide.Original,[Q.Set(Wide.Count*2,int.Parse("2"))])),original:Wide.Original);
    }

    private static Q[] Parse((int Key,string Text)[] values)
    {
        if (values.Length == 0) return [];
        var edits = new Q[values.Length];
        for (int i = 0; i < edits.Length; i++) edits[i] = Q.Set(values[i].Key, int.Parse(values[i].Text));
        return edits;
    }

    private static (double,double) Sample(Func<object?> run, int count)
    {
        object? last = null;
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < count; i++) last = run();
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        GC.KeepAlive(last);
        return (ns/count,(double)bytes/count);
    }

    private static double Retained(Func<object?> run, int count)
    {
        var retained = new object?[count];
        long before = GC.GetTotalMemory(true);
        for (int i = 0; i < count; i++) retained[i] = run();
        long bytes = GC.GetTotalMemory(true) - before;
        GC.KeepAlive(retained);
        GC.KeepAlive(run);
        return (double)bytes/count;
    }
}
