using System;
using System.Linq;

public static class Scenario
{
    public static string Run()
    {
        Rows rows = new(Enumerable.Range(0,5).Select(i => Batch.Create(i + 3,i + 1)));
        var auto = new Auto();
        auto.Scan(rows);
        static long Square(int x) => (long)x * x;
#if REDIRECT
        static long Term(Batch b) => Square(b.Station);
#else
        static long Term(Batch b) => Square(b.Units);
#endif
        long hand = rows.Sum(Term);
        for (int i=0;i<32;i++)
        {
            int at=i%rows.Count;
            bool units=i%4==0;
            int value=i+20;
            var old = rows[at];
            var next = Batch.Create(units ? value : old.Units, units ? old.Station : value);
#if EFFECT
            Schedule.Offset = i+1;
            hand += rows.Count;
#endif
            hand = hand - Term(old) + Term(next);
            if (!auto.Apply(ref rows,at,units,value) || rows[at]!=next ||
                auto.Last!=Schedule.Total(rows) || auto.Last!=hand)
                throw new Exception($"Diverged on edit {i}");
        }
        var counts = $"{auto.Scans-1},{auto.Patches},{auto.Skips}";
        var saved = rows;
        if (auto.Apply(ref rows,0,false,201) || !ReferenceEquals(saved,rows) || auto.Last!=hand)
            throw new Exception("Invalid station was committed");
        // Several edits bypass the session. An invalid edit in between must not
        // rebase the cached sum. A final unrelated edit still requires a scan.
        int previousScans = auto.Scans;
        rows = Schedule.Replace(rows,2,Batch.Create(100,90));
        if (auto.Apply(ref rows,3,false,0) || auto.Last!=hand)
            throw new Exception("Rejected station altered the preview");
        rows = Schedule.Replace(rows,4,Batch.Create(80,120));
        rows = Schedule.Replace(rows,2,Batch.Create(70,60));
        if (!auto.Apply(ref rows,0,false,17) || auto.Last!=Schedule.Total(rows) ||
            auto.Scans!=previousScans+1) throw new Exception("Missed outside edits");
        if (!auto.Apply(ref rows,0,true,15) || auto.Last!=Schedule.Total(rows))
            throw new Exception("Did not recover after outside edits");
        // A no-op in StructuralView is relative to the *current* baseline.
        if (!auto.Apply(ref rows,0,true,15) || auto.Last!=Schedule.Total(rows))
            throw new Exception("No-op changed the result");
        try { auto.Apply(ref rows,-1,true,7); throw new Exception("Invalid index accepted"); }
        catch (ArgumentOutOfRangeException) { }
#if UNBOUNDED
        var high=Batch.Create(int.MaxValue,1);
        rows = new(new[] { high, high, Batch.Create(0,1) });
        auto.Scan(rows);
        try { auto.Apply(ref rows,2,true,100_000); throw new Exception("Lost overflow"); }
        catch (OverflowException) { }
        if (rows[2].Units!=100_000) throw new Exception("Reordered the write");
        try { Schedule.Total(rows); throw new Exception("Unexpected overflow"); }
        catch (OverflowException) { }
        if (!auto.Apply(ref rows,2,true,0) || auto.Last!=Schedule.Total(rows))
            throw new Exception("Could not recover after overflow");
#endif
        return counts;
    }
}
