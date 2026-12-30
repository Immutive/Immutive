namespace FactorySimulator;

internal static class CheckCases
{
    internal static void Equal(Editor a, Editor b)
    {
        static bool Money(decimal? x,decimal? y) => x.HasValue==y.HasValue && Trial.Bits(x??0,y??0);
        static bool Same(Draft x,Draft y) =>
            Money(x.Price,y.Price) && x.Lines.SequenceEqual(y.Lines) && x.Steps.SequenceEqual(y.Steps) &&
            x.Products.SequenceEqual(y.Products) && x.Shifts.SequenceEqual(y.Shifts) && x.Breaks.SequenceEqual(y.Breaks) &&
            x.Machines.SequenceEqual(y.Machines) && x.Rates.SequenceEqual(y.Rates) &&
            x.Rates.Zip(y.Rates).All(r=>Money(r.First.Speed,r.Second.Speed));
        var p=a.Preview; var q=b.Preview;
        if (a.Revision!=b.Revision || a.CanUndo!=b.CanUndo || a.CanRedo!=b.CanRedo ||
            a.Held!=b.Held || !Same(a.Working,b.Working) || !Same(a.Valid,b.Valid) || !Same(a.Committed,b.Committed) ||
            !a.Problems.SequenceEqual(b.Problems) || !a.Conflicts.SequenceEqual(b.Conflicts) ||
            !a.Pending.SequenceEqual(b.Pending) || p.Minutes!=q.Minutes || !Money(p.Output,q.Output) ||
            !Money(p.Energy,q.Energy) || !Money(p.UnitCost,q.UnitCost) || !p.Steps.SequenceEqual(q.Steps) ||
            !p.Steps.Zip(q.Steps).All(x=>Money(x.First.Capacity,x.Second.Capacity)))
            throw new Exception($"diverged at {a.Revision}, {p} / {q}");
    }

    internal static void Run(Draft sample,Draft extended)
    {
        Cell p=new("",0,"Price"), r=new("Rates",1,"Speed"), unused=new("Rates",3,"Speed"),
             start=new("Shifts",1,"Start"), end=new("Shifts",1,"End");
        Trial[] All(Draft d)=>Enum.GetValues<Mode>().Select(m=>new Trial(d,m)).ToArray();
        Trial[] sessions=All(extended);
        int checks=0;
        void Verify()
        {
            foreach (var s in sessions.Skip(1)) Equal(sessions[0].View,s.View);
            checks++;
        }
        void Change(Cell cell,string text,Route? expected=null,bool trace=false)
        {
            foreach (var s in sessions) s.Set(cell,text);
            Verify();
            var auto=sessions[(int)Mode.Auto];
            var v=auto.View;
            var q=v.Preview;
            if (expected!=null && auto.Last!=expected)
                throw new Exception($"{cell} expected {expected}, got {auto.Last}, {auto.Signal}");
            if (trace) Console.WriteLine($"STEP,{cell.Field},{cell.Id},{text},{v.Held},{v.Valid.Price},{v.Valid.Rates[0].Speed},{q.Minutes},{q.Output},{q.UnitCost},{auto.Last},{sessions[(int)Mode.Exact].Compared}");
        }
        void Other(Action<Editor> action)
        {
            foreach (var s in sessions) s.Other(action);
            Verify();
        }
        Change(r,"120",Route.Full,true);
        Change(p,"40",Route.Price,true);
        Change(unused,"85",Route.Unused,true);
        Change(end,"1080",Route.Shift,true);
        Change(p,"bad",Route.Full,true);
        Change(r,"100",Route.Full,true);
        Change(p,"45",Route.Full,true);
        Change(p,"50",Route.Price,true);
        Change(start,"740",Route.Full,true); // valid total, invalid break containment
        Change(start,"480",Route.Full,true);
        Change(r,"120");
        Change(r,"120.00");
        Change(r,"100.00");
        Change(p,"-0.00");
        Change(p,"0");
        Change(p,"1.00001");
        Change(p,"40.00");
        Change(p,"40");
        Change(unused,"0");
        Change(unused,"80");
        Other(e=>e.Undo());
        Other(e=>e.Redo());
        Other(e=>e.Apply(r));
        Other(e=>e.MoveStep(1,1));
        Other(e=>e.Paste([1],false,"A\t120",e.Revision));
        Other(e=>e.Rename(1,"C"));
        Other(e=>e.Cancel());
        Other(e=>e.Reset());
        // A caller can mutate a previously returned result array.
        foreach (var t in sessions)
            ((StepResult[])t.View.Preview.Steps)[0]=new(99,-5,false);
        Change(p,"42",Route.Price);
        foreach (var t in sessions) t.View.Set(r,"112"); // missed write, no dispatcher
        Change(p,"39",Route.Full);
        sessions=All(extended);
        // A nested standalone calculation must never replace this editor's
        // dependency graph. Power 20 instead of 10 would yield 225 vs 135.
        Other(_=>Factory.Calculate(sample with {
            Machines=sample.Machines.SetItem(0,sample.Machines[0] with { Power=20m }) }));
        Change(end,"1080",Route.Shift);
        if (sessions[(int)Mode.Auto].View.Preview.Energy!=135m) throw new Exception("Crossed editors");
        // Observe the precise allocation boundary, including a changed middle row.
        foreach (var mode in Enum.GetValues<Mode>())
        {
            var test=new Trial(extended,mode);
            test.Set(new("Rates",2,"Speed"),"125");
            var before=test.View.Valid.Rates;
            test.Set(p,"41");
            var after=test.View.Valid.Rates;
            var shared=mode is Mode.Share or Mode.HandShare;
            if ((before==after)!=shared || ReferenceEquals(before[1],after[1])!=shared ||
                !ReferenceEquals(before[0],after[0]) || !ReferenceEquals(before[2],after[2]))
                throw new Exception($"Row identity {mode}");
            test.Other(e=>e.UseBaseline());
            var reset=test.View.Valid;
            test.Set(p,"43");
            if (test.View.Valid.Rates!=reset.Rates) throw new Exception("Stale session");
        }
        sessions=All(sample with { Machines=sample.Machines.SetItem(0,sample.Machines[0] with {Uptime=0m}) });
        Change(end,"1090",Route.Shift);
        Change(p,"100",Route.Price);
        sessions=All(extended with {Shifts=extended.Shifts.Add(new(2,1080,1140))});
        Change(end,"1090",Route.Full);
        Change(end,"1040",Route.Full);
        sessions=All(extended);
        var random=new Random(444);
        (Cell cell,string[] values)[] changes=[
            (p,["10","12.50","1.00009","-1","x","10.00","0","1000000"]),
            (r,["0","120","100.00","99","14.2500","x"]),
            (unused,["23.40","0","1000","65","65.00"]),
            (start,["719","720","721","480","-1"]), (end,["779","780","781","1020","1441"]),
            (new("Machines",1,"Power"),["0","1.0","0.25","10","10.000"])];
        for (int i=0;i<512;i++)
        {
            int k=random.Next(18);
            if (k==0) Other(e=>e.Undo());
            else if (k==1) Other(e=>e.Redo());
            else if (k==2) Other(e=>e.Cancel());
            else {
                var (cell,values)=changes[random.Next(changes.Length)];
                Change(cell,values[random.Next(values.Length)]);
            }
        }
        Console.WriteLine($"PASS editor {checks} transitions across {sessions.Length} routes, decimal bits, history, stale state and caller mutation");
    }
}

// Count retained slots in the current Working + last 80 Working drafts only.
// ImmutableArray equality compares backing storage. A distinct allocation
// count here is independent of timing and GC sampling.
internal sealed partial class Editor
{
    internal void CountStorage(Mode mode)
    {
        var tables=undo.Select(s=>s.Working.Rates).Append(Working.Rates).Distinct().ToArray();
        var retained=tables.Sum(x=>(long)x.Length)*IntPtr.Size;
        int rows=tables.SelectMany(t=>t).Distinct(ReferenceEqualityComparer.Instance).Count();
        bool shared=mode is Mode.Share or Mode.HandShare;
        if (undo.Count!=80 || tables.Length!=(shared?1:81) || rows!=(shared?4096:4176))
            throw new Exception("Unexpected storage");
        Console.WriteLine($"STORAGE,{mode},{tables.Length},{rows},{retained}");
    }
}
