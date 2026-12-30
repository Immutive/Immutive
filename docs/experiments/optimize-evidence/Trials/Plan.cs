namespace FactorySimulator;

[Flags]
internal enum Facts { None=0, Frozen=1, Edits=2, Index=4, Window=8, Pure=16, All=31 }

internal static partial class Plan
{
    internal static readonly Facts Found;
    internal static readonly string Diagnostics;
    internal static Func<decimal,bool> Price = _=>false, Speed = _=>false;
    internal static Func<Cell,string?> Path = _=>null;
    internal static Func<int,int,int,int> Minutes = null!;
    internal static Func<decimal,decimal,decimal,decimal?> Cost = null!;
    internal static Func<FactoryMachine,FactoryLine,int> Selected = null!;

    static Plan()
    {
        Facts facts=Facts.None;
        string report="unreviewed";
        Collect(ref facts,ref report);
        Found=facts;
        Diagnostics=report;
    }
    static partial void Collect(ref Facts facts,ref string report);
}

internal sealed partial class Editor
{
    internal bool Owns(DraftEditSession edit) => ReferenceEquals(session,edit);
}
