namespace FactorySimulator;

internal sealed partial class Trial
{
    // Standalone decision for the same application. The hand implementation
    // knows Editor.Set's input and the application's concrete validation rules.
    // It does not consume generated paths, projections, or purity checks.
    private Route ByHand(Draft draft)
    {
        if (target is ("",0,"Price") && draft.Price is >=0m and <=1_000_000m &&
            decimal.Round(draft.Price,4)==draft.Price) return Route.Price;
        if (target is ("Rates",_,"Speed"))
        {
            var id=target.Id;
            var rate=draft.Rates.First(x=>x.Id==id);
            if (rate.Speed<=0m || rate.Speed>1_000_000m || decimal.Round(rate.Speed,4)!=rate.Speed)
                return Route.Full;
            foreach (var line in graph!.Lines)
            foreach (var step in line.Steps)
            foreach (var machine in step.Machines)
                if (machine.Machine.Id==rate.MachineId)
                    return rate.Product==line.Line.Product ? Route.Full : Route.Unused;
        }
        if (target is ("Shifts",_,"Start" or "End") && draft.Shifts.Length==1 && draft.Lines.Length==1)
        {
            var row=draft.Shifts[0];
            if (row.Start<0 || row.End>1440 || row.Start>=row.End) return Route.Full;
            int minutes=row.End-row.Start;
            foreach (var br in draft.Breaks)
            {
                if (br.Start<row.Start || br.End>row.End) return Route.Full;
                minutes-=br.End-br.Start;
            }
            if (minutes<0) return Route.Full;
            duration=minutes;
            return Route.Shift;
        }
        return Route.Full;
    }

    private (int,decimal,decimal) HandShift(Result old)
    {
        int minutes=duration!.Value;
        decimal bottleneck=old.Steps[0].Capacity;
        foreach (var step in old.Steps)
            if (step.Capacity<bottleneck) bottleneck=step.Capacity;
        decimal watts=graph!.Lines[0].Steps.SelectMany(s=>s.Machines)
            .Sum(m=>m.Machine.Power*m.Machine.Uptime/100m);
        return (minutes,0m+bottleneck*minutes,0m+watts*minutes/60m);
    }

    // Same equality as #440, counting every examined pair including failures.
    private bool Match(Draft d)
    {
        if (saved is not {} a || a.Lines!=d.Lines || a.Steps!=d.Steps ||
            a.Machines!=d.Machines || a.Shifts!=d.Shifts || a.Breaks!=d.Breaks ||
            a.Products!=d.Products || !Plan.Price(d.Price)) return false;
        if (a.Rates==d.Rates) return true;
        if (mode!=Mode.Exact || a.Rates.Length!=d.Rates.Length) return false;
        for (int i=0;i<a.Rates.Length;++i)
        {
            Compared++;
            var x=a.Rates[i]; var y=d.Rates[i];
            if (x.Id!=y.Id || x.MachineId!=y.MachineId || x.Product!=y.Product || !Bits(x.Speed,y.Speed)) return false;
        }
        return true;
    }

    internal static bool Bits(decimal x,decimal y)
    {
        Span<int> a=stackalloc int[4], b=stackalloc int[4];
        decimal.GetBits(x,a);
        decimal.GetBits(y,b);
        return a.SequenceEqual(b);
    }
}
