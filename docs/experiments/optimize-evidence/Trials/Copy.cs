namespace FactorySimulator;

internal sealed partial class Trial
{
    private bool Copying => mode is Mode.Copy or Mode.HandCopy;
    private int dirty=-1;
    private Draft? tracked;
    private DraftEditSession? origin;
    // The previous operation must certify exactly one dirty speed row and
    // leave all other tables at their original versions. Key search is paid
    // once on the speed edit. Never search the table during a price edit.
    private void Track(DraftEditSession session,Draft next)
    {
        var original=session.Original;
        bool known=dirty>=0 && ReferenceEquals(tracked,saved) && ReferenceEquals(origin,session);
        origin=session;
        tracked=null;
        if (next.Rates==original.Rates || next.Machines!=original.Machines ||
            next.Lines!=original.Lines || next.Steps!=original.Steps ||
            next.Shifts!=original.Shifts || next.Products!=original.Products ||
            next.Breaks!=original.Breaks) return;
        if (IsPrice && known) { tracked=next; return; }
        if (target is not ("Rates",_,"Speed") || (!Manual && signal!="auto:m:Rates/e/m:Speed")) return;
        if (saved!.Rates!=original.Rates && !(known && saved.Rates[dirty].Id==target.Id)) return;
        for (int i=0;i<next.Rates.Length;i++)
            if (next.Rates[i].Id==target.Id) { tracked=next; dirty=i; return; }
    }

    // Preserve the original allocation boundary: new Draft, new backing array,
    // new touched record, identical references to all clean rows.
    private Draft? CopyRates(DraftEditSession session)
    {
        if (!ReferenceEquals(session,origin) || dirty<0 || tracked is null || !ReferenceEquals(tracked,saved)) return null;
        Shares++;
        var old=tracked.Rates;
        return tracked with { Price=session.Fields.Price.Value, Rates=old.SetItem(dirty,old[dirty] with {}) };
    }
}
