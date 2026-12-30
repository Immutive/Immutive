using System.Diagnostics;

namespace FactorySimulator;

internal static class Bench
{
    // 32 machines x 128 products, within the app's actual declared bounds.
    internal static Draft Large(int count)
    {
        var sample=Factory.Sample();
        if (count==2) return sample;
        var products=Enumerable.Range(1,128).Select(i=>new ProductRow(i,i==1?"A":"P"+i,"Item "+i)).ToArray();
        var machines=Enumerable.Range(1,count/128).Select(i=>new MachineRow(i,i%2==1?1:2,"M"+i,100m,5m)).ToArray();
        var rates=machines.SelectMany(m=>products.Select(p=>new RateRow(128*(m.Id-1)+p.Id,m.Id,p.Code,100m))).ToArray();
        return sample with { Machines=[..machines], Products=[..products], Rates=[..rates] };
    }

    internal static void Run(string test,Draft draft,(Cell,string)[] operations,int length,bool seed=false)
    {
        var modes=Enum.GetValues<Mode>();
        var sessions=modes.Select(m=>new Trial(draft,m)).ToArray();
        if (seed) foreach (var s in sessions) s.Set(new("Rates",1,"Speed"),"120");
        long Step(Trial t,int i)
        {
            var (cell,value)=operations[i%operations.Length];
            long before=t.View.Revision;
            t.Set(cell,value);
            if (t.View.Held || t.View.Revision!=before+1) throw new Exception("Invalid timing input");
            var p=t.View.Preview;
            return p.Output.GetHashCode() ^ p.UnitCost.GetHashCode() ^ p.Energy.GetHashCode() ^ p.Minutes;
        }
        for (int i=0;i<operations.Length;i++)
        {
            foreach (var t in sessions) Step(t,i);
            foreach (var t in sessions.Skip(1)) CheckCases.Equal(sessions[0].View,t.View);
        }
        var times=modes.Select(_=>new double[7]).ToArray();
        var sizes=modes.Select(_=>new double[7]).ToArray();
        int Repeats(Mode m)=>!seed || draft.Rates.Length<256 ? 1 :
            m is Mode.Share or Mode.HandShare ? 4096/length :
            m is Mode.Copy or Mode.HandCopy ? 1024/length :
            m is Mode.Hand or Mode.Auto or Mode.RuntimeId ? 2 : 1;
        int[] pairs=new int[modes.Length],hits=new int[modes.Length],shares=new int[modes.Length];
        long? expected=null;
        for (int batch=-1;batch<7;batch++)
        for (int j=0;j<modes.Length;j++)
        {
            int k=(j+Math.Max(0,batch)*3)%modes.Length;
            Trial t=sessions[k];
            int compared=t.Compared, kept=t.Hits, shared=t.Shares;
            int count=length*Repeats(modes[k]);
            long bytes=GC.GetAllocatedBytesForCurrentThread();
            long start=Stopwatch.GetTimestamp();
            for (int pass=0;pass<count;pass+=length)
            {
                long digest=0;
                for (int i=0;i<length;i++) digest=unchecked(digest*1_000_003+Step(t,i));
                expected??=digest;
                if (expected!=digest) throw new Exception($"Digest {test}/{modes[k]}");
            }
            long ticks=Stopwatch.GetTimestamp()-start;
            bytes=GC.GetAllocatedBytesForCurrentThread()-bytes;
            if (batch<0) continue;
            times[k][batch]=ticks*1e9/Stopwatch.Frequency/count;
            sizes[k][batch]=(double)bytes/count;
            pairs[k]=t.Compared-compared;
            hits[k]=t.Hits-kept;
            shares[k]=t.Shares-shared;
        }
        for (int k=0;k<modes.Length;k++)
        {
            var all=string.Join(" ",times[k].Select(ns=>ns.ToString("F2")));
            Console.WriteLine($"RUN,{test},{modes[k]},{length*Repeats(modes[k])},{times[k].Order().ElementAt(3):F2},{sizes[k].Order().ElementAt(3):F2},{hits[k]},{pairs[k]},{shares[k]},{expected},{all}");
            if (seed && modes[k]==Mode.Exact && pairs[k]!=length*draft.Rates.Length)
                throw new Exception("The full table did not get compared");
        }
    }
}
