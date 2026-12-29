internal sealed class RegressionFailure(int test, int step, Input input, Observed expected, Observed? actual)
    : Exception($"case {test}, step {step} ({input})\nexpected {expected}\nactual   {actual?.ToString() ?? "unavailable"}")
{
    public bool Available => actual.HasValue;
    public Input Action => input;
    public int Test => test;
    public int Step => step;
}

internal static class Assert
{
    public static void Step(Session session, int test, int step, Input input, Observed expected)
    {
        var actual = session.Execute(input);
        if (actual != expected) throw new RegressionFailure(test, step, input, expected, actual);
    }
}
