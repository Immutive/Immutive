using Immutive.Invariants;
using System.Runtime.CompilerServices;

namespace Trial;

internal static class Cases
{
    internal static void Run()
    {
        Test();
#if EXPERIMENT
        Boundaries();
#endif
        Console.WriteLine("Safety checks passed");
        int i = 0;
        Measure.Case("simple-identical", 100000, () => Cheap(42));
        Measure.Case("simple-changing", 100000, () => Cheap(42 + (++i & 1)));
        Measure.Case("costly-identical", 100000, () => Costly(990000, 1));
        Measure.Case("costly-independent", 100000, () => Costly(990000, ++i & 1));
        Measure.Case("costly-dependent", 100000, () => Costly(990000 + (++i & 1), 1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Cheap(int n) => Line.TryCreate(n, 50, 100, out var l, out _) ? l.Stock : 0;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Costly(int n, int delivery) =>
        Tariff.TryCreate(n, 100000, delivery, out var value, out _) ? value.Minimum : 0;

    private static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException();
    }

    private static void Test()
    {
        Require(Line.TryCreate(1,2,3,out var a,out _) && Line.TryCreate(1,2,3,out var b,out _) &&
            !ReferenceEquals(a,b));
        Require(!Line.TryCreate(110,-1,0,out _,out var first) && first.Count == 5);
        string Describe(IReadOnlyList<Violation> rules) =>
            string.Join('|', rules.Select(v => v.Code + "-" + string.Join(".", v.Members)));
        var original = Describe(first);
        Require(original=="RangeAttribute-Units|RangeAttribute-Stock|RangeAttribute-Limit|Enough-Units.Stock|Within-Units.Limit");
        int[] values = [-1,0,1,2,50,99,100,101,int.MinValue,int.MaxValue];
        foreach (var x in values)
        foreach (var y in values)
        foreach (var z in values)
        {
            var expected = new List<string>();
            if (x is <1 or >100) expected.Add("RangeAttribute-Units");
            if (y is <1 or >100) expected.Add("RangeAttribute-Stock");
            if (z is <1 or >100) expected.Add("RangeAttribute-Limit");
            if (x>y) expected.Add("Enough-Units.Stock");
            if (x>z) expected.Add("Within-Units.Limit");
            for (int pass=0;pass<2;pass++)
            {
                bool valid=Line.TryCreate(x,y,z,out var result,out var failures);
                Require(valid == (expected.Count==0) && valid==(result!=null) && Describe(failures)==string.Join('|',expected));
                if (result!=null) Require((x,y,z)==(result.Units,result.Stock,result.Limit));
            }
        }
        Require(Describe(first)==original);
        for (int k=0;k<2;k++)
        {
            Require(Exact.TryCreate(null,1,1m,out _,out _));
            Require(!Exact.TryCreate(null,1,1.0m,out _,out _));
            Require(Unmarked.TryCreate(1,2,3,out _,out _));
        }

        Require(Mixed.TryCreate(1,1,3,out _,out _));
        Observer.Open=false;
        Require(!Mixed.TryCreate(1,1,3,out _,out var errors) && errors is [{ Code: "Available" }]);
        Observer.Open=true;
        Observer.Nested=() =>
        {
            Observer.Nested=null;
            Require(!Mixed.TryCreate(4,1,3,out _,out var nested) && nested.Count==2);
        };
        Require(Mixed.TryCreate(1,1,3,out _,out _) && Observer.Calls==4);
        for (int pass=0;pass<2;pass++)
        {
            try { Mixed.TryCreate(-99, int.MinValue, 2, out _,out _); throw new Exception(); }
            catch(OperationCanceledException) { }
            try { Mixed.TryCreate(int.MaxValue,1,2,out _,out _); throw new Exception(); }
            catch(OverflowException) { }
        }
        Require(Observer.Calls==8 && Mixed.TryCreate(1,1,3,out _,out _) && Observer.Calls==9);
        Parallel.For(0,2048,i =>
        {
            int n = (i % 99)+1;
            bool ok=Line.TryCreate(n,50,70,out var current,out _);
            Require(ok==(n<=50) && (!ok || current!.Units==n));
        });
    }

#if EXPERIMENT
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Lifetime()
    {
        var scope = new Window();
        using (scope.Enter(false))
            for(int n=1;n<=6;n++) Require(Cheap(n)==50);
        return new WeakReference(scope);
    }

    private static void Boundaries()
    {
        var window = new Window();
        using (window.Enter(false))
        {
            Require(Cheap(2)==50);
            using (window.Enter(false)) Require(Cheap(3)==50);
            Require(Cheap(80)==0);
            // No other thread may acquire this bank while the first borrower is active.
            var t = new Thread(() => { using (window.Enter(false)) Require(Cheap(70)==0); });
            t.Start();
            t.Join();
        }
        try { using(window.Enter(false)) Mixed.TryCreate(-99,1,1,out _,out _); }
        catch (OperationCanceledException) { }
        using (window.Enter(true)) Require(Cheap(50)==50);
        using (window.Enter(false)) Require(Cheap(60)==0);
        var weak=Lifetime();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Require(!weak.IsAlive);
#if !TRIAL_TRACE
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1024;i++) Lifetime();
        long trial=GC.GetAllocatedBytesForCurrentThread()-before;
        Console.WriteLine($"window-with-6-checks-plus-weak {(trial/1024)}");
#endif
    }
#endif
}
