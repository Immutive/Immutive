using Immutive.Invariants;
using System.Runtime.CompilerServices;
namespace Trial;

internal static class Memory
{
    private static Window? keep;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Open(int n)
    {
        keep = new Window();
        using (keep.Enter(false))
            for (int i=0;i<n;i++)
                if (!Line.TryCreate(1,2,3,out _,out _)) throw new Exception();
    }

    private static long Cost(Action op)
    {
        for(int i=0;i<256;i++) op();
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<4096;i++) op();
        return (GC.GetAllocatedBytesForCurrentThread()-before)/4096;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] Release()
    {
        var refs = new WeakReference[128];
        for (int i=0;i<refs.Length;i++) { Open(4); refs[i]=new WeakReference(keep); keep=null; }
        return refs;
    }

    internal static void Run()
    {
        long model = Cost(() => { if (!Line.TryCreate(1,2,3,out _,out _)) throw new Exception(); });
        Console.WriteLine($"fresh model {model} B");
        foreach (var n in new[]{0,1,2,4,5,16})
        {
            var total = Cost(()=>Open(n));
            Console.WriteLine($"first {n} calls = {total} B, window and slots = {total-model*n} B");
        }
        var stable = new Window();
        long allocated=Cost(() =>
        {
            using(stable.Enter(false))
                for(int k=1;k<=4;k++)
                    if (!Line.TryCreate(k,10,20,out _,out _)) throw new Exception();
        });
        Console.WriteLine($"repeat 4 calls = {allocated} B, overhead = {allocated-4*model} B");
        var refs=Release();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        int alive=refs.Count(x => x.IsAlive);
        Console.WriteLine($"live windows after collection = {alive}");
        if (alive!=0) throw new InvalidOperationException();
    }
}
