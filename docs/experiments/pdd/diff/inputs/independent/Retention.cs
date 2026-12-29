// Separate recording with one model. The omitted final call is known to differ.
static class InvariantRegression
{
    public static void Run()
    {
        for (int i = 0; i < 4096; i++)
            for (int repeats = 0; repeats < 2; repeats++)
                if (!Probe.Batch.TryCreate(100000 + i, out _, out _))
                    throw new System.Exception("Unexpected rejection");
        if (!Probe.Batch.TryCreate(558310, out _, out _))
            throw new System.Exception("Expected the old factory");
    }
}
