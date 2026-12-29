internal static class CompilerTests
{
    public static void Run()
    {
        const string fixture = """
            public readonly record struct State(bool Pending, bool Audit);

            public static class Workflow
            {
                public static (State Next, bool Reply) Step(State state, bool save)
                {
                    bool seen = state.Pending;
                    return (new State(save, !state.Audit), save || seen);
                }
            }
            """;

        Machine original = Closed.Compile(fixture);
        if (original.Bits != 2) throw new InvalidOperationException("State width");
        for (int i = 0; i < 4; i++)
        foreach (bool save in new[] { false, true })
        {
            var expected = ((save ? 1 : 0) + (i < 2 ? 2 : 0), save || i % 2 == 1);
            if (original.Step(i, save) != expected) throw new InvalidOperationException("State codec");
        }

        // Recompilation must bind the replacement and leave the first instance unchanged.
        Machine changed = Closed.Compile(fixture.Replace("save || seen", "save && seen"));
        if (changed.Step(1, false).Reply || !original.Step(1, false).Reply)
            throw new InvalidOperationException("Stale implementation");

        foreach (string source in new[]
        {
            fixture.Replace("save || seen", "Provider.Read()"),
            fixture.Replace("save || seen", "System.DateTime.UtcNow.Ticks > 0"),
            fixture.Replace("save || seen", "state.Extra"),
            fixture.Replace("save || seen", "(state.Audit = false)"),
            fixture.Replace("save || seen", "throw new System.Exception()"),
            fixture.Replace("bool seen", "while (true) {} bool seen"),
            fixture.Replace("bool seen", "const bool seen"),
            fixture.Replace("bool seen", "bool unused, seen"),
            fixture.Replace("bool seen", "var seen"),
            fixture.Replace("save, !state.Audit", "Audit: save, Pending: !state.Audit"),
            fixture.Replace("save || seen", "Reply: save || seen"),
            fixture.Replace("bool Audit);", "bool Audit) { public static bool Extra; }"),
            fixture.Replace("bool Audit);", "bool Audit) { public bool Pending => System.Random.Shared.Next() == 0; }"),
            fixture.Replace("bool Pending", "int Pending"),
            fixture.Replace("bool Audit", "bool Audit = true"),
            fixture.Replace("bool Pending, bool Audit", ""),
            fixture.Replace("bool Pending, bool Audit", "bool A,bool B,bool C,bool D,bool E,bool F,bool G,bool H,bool I,bool J,bool K"),
            fixture.Replace("public static class", "[System.Obsolete] public static class"),
            fixture.Replace("readonly record", "record"),
            fixture.Replace("save || seen", "Step(state, save).Reply"),
            fixture.Replace("save || seen", "missing"),
            fixture + " class Provider { public static bool Read() => true; }",
            "#nullable enable\n" + fixture,
            fixture[..^2]
        })
        {
            try { Closed.Compile(source); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException($"Unsupported input accepted\n{source}");
        }
    }
}
