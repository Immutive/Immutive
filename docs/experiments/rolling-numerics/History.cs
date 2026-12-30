using System.Collections.Immutable;
using System.Diagnostics;
using Immutive.ValueCollections;

// Save the same physical ring state after each edit. A revision can be restored
// by selecting its saved root and advancing the cursor stored with it.
internal static class History
{
    const int N=8192;
    static int round;

    internal static void Run(int pass)
    {
        round=pass;
        foreach(int width in new[]{16,512,4096})
        foreach(int stride in new[]{1,64})
        {
            int[] data=Enumerable.Range(-width,width).ToArray();
            Action[] tests = [
                () => Snap("copy", width, stride, (int[])data.Clone(),
                    (a,i,x)=>{a[i]=x;return a;}, a=>(int[])a.Clone(),(a,i)=>a[i]),
                () => Snap("standard", width, stride, data.ToImmutableList(),
                    (a,i,x)=>a.SetItem(i,x),a=>a,(a,i)=>a[i]),
                () => Snap("value",width,stride,new ValueList<int>(data),
                    (a,i,x)=>a.SetItem(i,x),a=>a,(a,i)=>a[i])
            ];
            foreach(var test in tests.Skip(pass%3).Concat(tests.Take(pass%3)))test();
        }
    }

    static void Snap<T>(string name,int width,int stride,T first,Func<T,int,int,T> edit,Func<T,T> capture,Func<T,int,int> read)
    {
        var roots=new (T Root,int Position)[N/stride];
        T window=first;
        for(int i=0;i<128;i++) read(capture(edit(window,i%width,i)),i%width);
        // For mutable storage, begin with the correct original contents again.
        for(int i=0;i<width;i++)window=edit(window,i,i-width);
        long live=GC.GetTotalMemory(true);
        long allocated=GC.GetAllocatedBytesForCurrentThread();
        long start=Stopwatch.GetTimestamp();
        for(int i=0;i<N;i++)
        {
            window=edit(window,i%width,i);
            if((i+1)%stride==0)roots[i/stride]=(capture(window),(i+1)%width);
        }
        long ticks=Stopwatch.GetTimestamp()-start;
        allocated=GC.GetAllocatedBytesForCurrentThread()-allocated;
        live=GC.GetTotalMemory(true)-live;
        for(int j=0;j<roots.Length;j++)
        {
            var (root,pos)=roots[j];
            for(int i=0;i<width;i++)
                if(read(root,(pos+i)%width)!=(j+1)*stride-width+i)
                    throw new Exception($"snapshot {j}");
        }
        GC.KeepAlive(first);
        GC.KeepAlive(window);
        // Replay selected snapshots and continue with a new sample outside the timed region.
        foreach (int j in new[]{0,roots.Length/2,roots.Length-1})
        {
            var (root,pos)=roots[j];
            var restored=new TickWindow(width);
            for(int i=0;i<width;i++)restored.Push(read(root,(pos+i)%width));
            var result=restored.Push((j+1)*stride);
            int high=(j+1)*stride;
            int low=high-width+1;
            if(result != ((low+high)*0.5,(double)width*(width+1)/12,low,high))
                throw new Exception("continue after replay");
        }
        GC.KeepAlive(roots);
        Console.WriteLine($"{round},{name},{width},{stride},{N},{roots.Length},{ticks*1e9/Stopwatch.Frequency/N:F3},{(double)allocated/N:F2},{live}");
    }
}
