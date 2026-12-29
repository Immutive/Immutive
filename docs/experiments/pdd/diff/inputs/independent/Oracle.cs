// Separate executable. Do not record any of these calls as test data.
using Probe;
static class InvariantRegression
{
    public static void Run()
    {
        bool before = IS_BASELINE;
        if (Adjacent.TryCreate(33530, out _, out _) != before ||
            !Adjacent.TryCreate(33529, out _, out _) ||
            Distant.TryCreate(33515, out _, out _) != before ||
            !Distant.TryCreate(33529, out _, out _) ||
            !Other.Distant.TryCreate(33515, out _, out _) ||
            Transfer.TryCreate(33529, 33515, out _, out _) != before ||
            !Transfer.TryCreate(33515, 33529, out _, out _) ||
            Optional.TryCreate(null, 33530, out _, out _) != before ||
            !Optional.TryCreate(1, 33530, out _, out _))
            throw new System.Exception("Independent controls disagree with factories");
    }
}
