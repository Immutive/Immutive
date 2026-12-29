internal sealed record Test(Input[] Inputs, Observed[] Expected)
{
    public void Run(Lane lane)
    {
        var session = new Session(lane);
        for (int i = 0; i < Inputs.Length; i++)
        {
            var actual = session.Execute(Inputs[i]);
            if (actual != Expected[i])
                throw new Failed(Inputs, i, Expected[i], actual);
        }
    }
}

internal sealed class Failed(Input[] word, int index, Observed expected, Observed? actual)
    : Exception($"{string.Join(" ", word[..(index + 1)])}\n" +
        $"expected {expected}\nactual   {actual?.ToString() ?? "unavailable"}")
{
    public bool Unavailable => actual == null;
}
