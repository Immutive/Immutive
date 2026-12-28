internal readonly record struct Inputs(int A, int B, bool Enabled, int Fallback,
    int LeftSeed, int RightSeed, int TopSeed, int BottomSeed, int Load);

// One sum feeds four independent branch-sensitive recurrences, then one reduction.
// Unchecked integer arithmetic here is a synthetic CPU workload.
[Derive]
internal static partial class Formulas
{
    public static int Signal(Inputs s) => s.A + s.B;

    public static int Left(Inputs s)
    {
        int x = Signal(s) ^ (s.Enabled ? s.LeftSeed : s.Fallback);
        if (s.Load == 0) return x;
        for (int i = 0; i < 32; i++) { x = (x * 31) ^ i; }
        if (s.Load == 1) return x;
        for (int i = 0; i < 512; i++) { x = (x * 31) ^ i; }
        if (s.Load == 2) return x;
        for (int i = 0; i < 32768; i++) { x = (x * 31) ^ i; }
        return x;
    }

    public static int Right(Inputs s)
    {
        int x = Signal(s) ^ (s.Enabled ? s.RightSeed : s.Fallback);
        if (s.Load == 0) return x;
        for (int i = 0; i < 32; i++) { x = (x * 37) ^ i; }
        if (s.Load == 1) return x;
        for (int i = 0; i < 512; i++) { x = (x * 37) ^ i; }
        if (s.Load == 2) return x;
        for (int i = 0; i < 32768; i++) { x = (x * 37) ^ i; }
        return x;
    }

    public static int Top(Inputs s)
    {
        int x = Signal(s) ^ (s.Enabled ? s.TopSeed : s.Fallback);
        if (s.Load == 0) return x;
        for (int i = 0; i < 32; i++) { x = (x * 41) ^ i; }
        if (s.Load == 1) return x;
        for (int i = 0; i < 512; i++) { x = (x * 41) ^ i; }
        if (s.Load == 2) return x;
        for (int i = 0; i < 32768; i++) { x = (x * 41) ^ i; }
        return x;
    }

    public static int Bottom(Inputs s)
    {
        int x = Signal(s) ^ (s.Enabled ? s.BottomSeed : s.Fallback);
        if (s.Load == 0) return x;
        for (int i = 0; i < 32; i++) { x = (x * 43) ^ i; }
        if (s.Load == 1) return x;
        for (int i = 0; i < 512; i++) { x = (x * 43) ^ i; }
        if (s.Load == 2) return x;
        for (int i = 0; i < 32768; i++) { x = (x * 43) ^ i; }
        return x;
    }

    public static int Total(Inputs s) => Left(s) + Right(s) + Top(s) + Bottom(s);
}
