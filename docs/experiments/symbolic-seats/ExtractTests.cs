using System.Text.Json;

internal static class ExtractTests
{
    public static void Run()
    {
        const string source = """
            public readonly record struct State(int Free, int Revision);
            public static class Workflow
            {
                public static (State Next, bool Reply) Step(State state, bool reserve)
                {
                    bool ok = reserve ? state.Free > 0 : state.Free < 2;
                    int delta = reserve ? -1 : 1;
                    int free = ok ? state.Free + delta : state.Free;
                    return (new State(free, unchecked(state.Revision + 1)), ok);
                }
            }
            """;
        var original = Extract.Bind(source);
        string json = JsonSerializer.Serialize(original.Ir);
        using var expected = JsonDocument.Parse("""
            {"locals":[["ok",["?:","reserve",[">","Free",0],["<","Free",2]]],
             ["delta",["?:","reserve",["neg",1],1]],["free",["?:","ok",["+","Free","delta"],"Free"]]],
             "result":["free",["+","Revision",1],"ok"]}
            """);
        using var actual = JsonDocument.Parse(json);
        if (!JsonElement.DeepEquals(expected.RootElement, actual.RootElement) ||
            original.Step(2, int.MaxValue, true) != (1, int.MinValue, true) ||
            original.Step(0, 7, true) != (0, 8, false))
            throw new Exception("Frontend mismatch: " + json);

        var changed = Extract.Bind(source.Replace("unchecked(", "checked("));
        Expect<OverflowException>(() => changed.Step(1, int.MaxValue, true));
        if (JsonSerializer.SerializeToElement(changed.Ir).GetProperty("result")[1][0].GetString() != "checked+" ||
            original.Step(1, int.MaxValue, true) != (0, int.MinValue, true))
            throw new Exception("Stale compiled body");

        const string condition = "reserve ? state.Free > 0 : state.Free < 2";
        var guarded = Extract.Bind(source.Replace(condition,
            "state.Revision != 0 && int.MinValue % state.Revision == 0"));
        if (guarded.Step(1, 0, true).Reply) throw new Exception("Short circuit");
        Expect<OverflowException>(() => guarded.Step(1, -1, true));

        var nested = Extract.Bind(source
            .Replace("state.Free + delta", "checked(unchecked(state.Free + delta) - (-state.Revision))")
            .Replace("unchecked(state.Revision + 1)", "state.Revision & int.MaxValue"));
        using var nestedIr = JsonDocument.Parse(JsonSerializer.Serialize(nested.Ir));
        using var expectedBranch = JsonDocument.Parse("""
            ["checked-",["+", "Free", "delta"],["checkedneg","Revision"]]
            """);
        if (!JsonElement.DeepEquals(nestedIr.RootElement.GetProperty("locals")[2][1][2],
            expectedBranch.RootElement)) throw new Exception("Nested overflow mode");
        Expect<OverflowException>(() => nested.Step(1, int.MinValue, true));
        if (nested.Step(0, int.MinValue, true) != (0, 0, false)) throw new Exception("Inactive branch");

        foreach (string bad in new[]
        {
            source.Replace(condition, "Provider.Read()"),
            source.Replace(condition, "System.DateTime.UtcNow.Ticks > 1"),
            source.Replace(condition, "state.Free == 1L"),
            source.Replace(condition, "state.Free == (int)3"),
            source.Replace(condition, "reserve & reserve"),
            source.Replace(condition, "state.Free < 1u"),
            source.Replace(condition, "state.Free > 2.0"),
            source.Replace(condition, "state.Free == missing"),
            source.Replace(condition, "throw new System.Exception()"),
            source.Replace(condition, "Step(state, reserve).Reply"),
            source.Replace("int free", "int Revision = 1; int free"),
            source.Replace("int free", "int free1, free"),
            source.Replace("int free", "int Free = 0; int free"),
            source.Replace("int free", "var free"),
            source.Replace("bool ok", "while (true) {} bool ok"),
            source.Replace("int Revision);", "int Revision) { public static int Hidden; }"),
            source.Replace("int Revision);", "int Revision) { public int Free => System.Environment.TickCount; }"),
            source.Replace("int Revision);", "int Revision = 1);"),
            source.Replace("State(free,", "State(Revision: free, Free:"),
            source.Replace("readonly record", "record"),
            source.Replace("public static class", "[System.Obsolete] public static class"),
            source + " class Provider { public static bool Read() => true; }",
            "#nullable enable\n" + source,
            source[..^2]
        })
            Expect<InvalidDataException>(() => Extract.Bind(bad));
    }

    static void Expect<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception("Expected " + typeof(T).Name);
    }
}
