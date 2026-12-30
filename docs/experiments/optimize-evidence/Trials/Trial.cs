using Immutive.StructuralView.Editing;
namespace FactorySimulator;

internal enum Mode { Plain, Identity, Exact, RuntimeId, Auto, Hand, Copy, HandCopy, Share, HandShare }
internal enum Route { Full, Same, Price, Unused, Shift }

// One synchronous editor owns the cached result. No global value/row cache.
// The scope is also the benchmark switch. Production would not need all seven arms.
internal sealed partial class Trial
{
    [ThreadStatic] private static Trial? active;
    internal readonly Editor View;
    private readonly Mode mode;
    private readonly Facts facts;
    private Draft? saved, candidate;
    private Result? result;
    private Factory? graph, prepared;
    private Draft? building;
    private DraftEditSession? writing;
    private Cell target;
    private string? signal;
    private decimal amount;
    private bool accepting;
    private int? duration;
    private Route ready;
    internal Route Last { get; private set; }
    internal int Compared, SkippedChecks, Shares, Hits, Lookups, Reslices;
    internal string? Signal => signal;
    private bool Manual => mode is Mode.Hand or Mode.HandShare or Mode.HandCopy;
    private bool Can(Facts bits) => (facts & bits)==bits;

    internal Trial(Draft input, Mode mode, Facts allowed=Facts.All)
    {
        this.mode=mode;
        facts=Plan.Found & allowed;
        var outer=active;
        active=this;
        try { View=new Editor(input); }
        finally { active=outer; }
    }

    internal void Set(Cell cell,string text)
    {
        var outer=active;
        active=this;
        Begin();
        accepting=Manual || ((mode is Mode.Auto or Mode.RuntimeId or Mode.Share or Mode.Copy) && Can(Facts.Edits|Facts.Frozen));
        if (Manual) target=cell; // programmer's edit description, independent of the typed tap
        try { View.Set(cell,text); }
        finally { active=outer; End(); }
    }

    internal void Other(Action<Editor> operation)
    {
        var outer=active;
        active=this;
        Begin();
        tracked=null;
        origin=null;
        try { operation(View); }
        finally { active=outer; End(); }
    }

    private void Begin()
    {
        signal=null;
        ready=Last=Route.Full;
        duration=null;
        // A pending valid edit behind a different invalid target may be released
        // by a later correction. The previous preview cannot explain that draft.
        accepting=false;
    }

    private void End()
    {
        if (!ReferenceEquals(saved,tracked)) { tracked=null; origin=null; }
        accepting=false;
        writing=null;
        candidate=null;
    }

    private bool Anchored => !View.Held && ReferenceEquals(saved,View.Working) &&
        ReferenceEquals(saved,View.Valid) && result!=null;

    internal static void Open(DraftEditSession session,Cell cell)
    {
        if (active is not { accepting:true } s || !s.View.Owns(session) || !s.Anchored) return;
        if (!s.Manual) s.target=cell;
        s.writing=session;
    }

    internal static bool Listening => active is { writing:not null, Manual:false };
    internal static void Note<T>(EditField<T> field,decimal value=0)
    {
        var s=active!;
        if (s.signal!=null) { s.writing=null; return; }
        s.signal=s.mode==Mode.RuntimeId ? field.Id : Plan.Path(s.target);
        s.amount=value;
    }

    // Separate, explicit value-only experiment. A client observing the identity
    // of Working.Rates could tell the difference. Default Auto never takes this.
    internal static Draft? Share(DraftEditSession session)
    {
        if (active is not {} s || !ReferenceEquals(session,s.writing) || !s.IsPrice) return null;
        if (s.Copying) return s.CopyRates(session);
        if (s.mode is not (Mode.Share or Mode.HandShare)) return null;
        s.Shares++;
        return session.HasChanges ? s.saved! with { Price=session.Fields.Price.Value } : session.Original;
    }

    private bool IsPrice => target is ("",0,"Price") && (Manual || signal=="auto:m:Price");

    internal static void Close(DraftEditSession session,Draft next)
    {
        if (active is not {} s || !ReferenceEquals(session,s.writing)) return;
        s.writing=null;
        if (s.Copying) s.Track(session,next);
        s.candidate=next;
    }

    internal static IReadOnlyList<Problem> Validate(Draft input)
    {
        if (active is {} s && ReferenceEquals(input,s.candidate))
        {
            s.ready=s.Manual ? s.ByHand(input) : s.Select(input);
            if (s.ready!=Route.Full)
            {
                s.SkippedChecks++;
                return Array.Empty<Problem>();
            }
        }
        return Factory.Validate(input);
    }

    private Route Select(Draft input)
    {
        if (IsPrice && Plan.Price(input.Price)) return Route.Price;
        if (!Can(Facts.Index) || graph==null) return Route.Full;
        if (target is ("Rates",_,"Speed") && signal=="auto:m:Rates/e/m:Speed" && Plan.Speed(amount))
        {
            // This projection is unchanged by price, time and unused speed edits.
            // Look up only the selected key of each machine, never diff two tables.
            foreach (var line in graph.Lines)
            foreach (var step in line.Steps)
            foreach (var machine in step.Machines)
            {
                Lookups++;
                if (Plan.Selected(machine,line)==target.Id) return Route.Full;
            }
            return Route.Unused;
        }
        if (Can(Facts.Pure|Facts.Window) && graph.Shifts.Count==1 && graph.Lines.Count==1 &&
            target.Table=="Shifts" && target.Field is "Start" or "End" &&
            signal==(target.Field=="End" ? "auto:m:Shifts/e/m:End" : "auto:m:Shifts/e/m:Start"))
        {
            var shift=input.Shifts[0];
            var old=graph.Shifts[0];
            if (!OperatingWindow.TryCreate(shift.Start,shift.End,old.Window.BreakMinutes,out var ok,out _))
                return Route.Full;
            // The generated invariant checks totals. It cannot prove containment.
            foreach (var b in old.Breaks)
                if (b.Start < shift.Start || b.End > shift.End) return Route.Full;
            duration=Plan.Minutes(ok!.Start,ok.End,ok.BreakMinutes);
            return Route.Shift;
        }
        return Route.Full;
    }

    internal static Factory Built(Draft input,Factory value)
    {
        if (active is {} s && ReferenceEquals(s.building,input)) s.prepared=value;
        return value;
    }

    internal static Result Calculate(Draft input)
    {
        if (active is not {} s || s.mode==Mode.Plain || !s.Manual && !s.Can(Facts.Frozen))
            return Factory.Calculate(input);
        return s.Preview(input);
    }

    private Result Preview(Draft input)
    {
        Route route=ReferenceEquals(input,candidate) ? ready : Route.Full;
        if (mode is Mode.Identity or Mode.Exact)
            route=Match(input) ? Route.Same : Route.Full;
        Last=route;
        if (route==Route.Full)
        {
            // Bind the projection only to a successful calculation of this
            // draft. Other factories may run within the synchronous scope.
            if (Manual || Can(Facts.Index) && (mode is Mode.Auto or Mode.RuntimeId or Mode.Share or Mode.Copy))
                building=input;
            try
            {
                var fresh=Factory.Calculate(input);
                result=fresh with { Steps=fresh.Steps.ToArray() };
                graph=prepared;
                saved=input;
                return fresh;
            }
            finally { prepared=null; building=null; }
        }
        var old=result!;
        Hits++;
        int minutes=old.Minutes;
        decimal output=old.Output, energy=old.Energy;
        if (Manual && route==Route.Shift)
        {
            Reslices++;
            (minutes,output,energy)=HandShift(old);
        }
        else if (route==Route.Shift)
        {
            Reslices++;
            minutes=duration!.Value;
            // Single production line only. Keep the original decimal operation
            // order, including addition to zero and the first minimum on a tie.
            var line=graph!.Lines[0];
            decimal minimum=old.Steps.Min(x=>x.Capacity);
            output=0m+minimum*minutes;
            decimal power=0m;
            foreach (var step in line.Steps)
                foreach (var m in step.Machines) power+=m.Machine.Power*m.Machine.Uptime/100m;
            energy=0m+power*minutes/60m;
        }
        decimal? cost=Manual ? output==0m ? null : energy*input.Price/output : Plan.Cost(energy,input.Price,output);
        saved=input;
        if (route==Route.Shift) result=new(minutes,output,energy,cost,old.Steps);
        return new(minutes,output,energy,cost,Array.ConvertAll((StepResult[])old.Steps,static x=>x with {}));
    }
}
