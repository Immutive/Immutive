using System.Text.Json;

internal readonly record struct Test(string Word, string Expected)
{
    public static Test[] Read(string name, string kind, Machine reference, int limit)
    {
        using var file = JsonDocument.Parse(File.ReadAllBytes($"Frozen/{name}.{kind}.json"));
        var root = file.RootElement;
        if (root.GetProperty("limit").GetInt32() != limit) throw new InvalidDataException("Wrong horizon");
        return root.GetProperty("cases").EnumerateObject().Select(p =>
        {
            var test = From(reference, p.Name);
            if (test.Expected != p.Value.GetString()) throw new InvalidDataException("Stale expected reply");
            return test;
        }).ToArray();
    }

    public static Test From(Machine program, string word)
    {
        if (word.Length == 0 || word.Any(c => c is not ('A' or 'B')))
            throw new InvalidDataException("Invalid commands");
        int state = 0;
        var outputs = new char[word.Length];
        for (int i = 0; i < word.Length; i++)
        {
            (state, bool reply) = program.Step(state, word[i] == 'A');
            outputs[i] = reply ? '1' : '0';
        }
        return new Test(word, new string(outputs));
    }

    public static string? Mismatch(Machine program, Test[] cases)
    {
        foreach (var test in cases)
        {
            int state = 0;
            for (int i = 0; i < test.Word.Length; i++)
            {
                (state, bool reply) = program.Step(state, test.Word[i] == 'A');
                if (reply != (test.Expected[i] == '1')) return test.Word[..(i+1)];
            }
        }
        return null;
    }
}

internal sealed class Verified
{
    public readonly Bounds Reference;
    readonly Test[] free;

    public Verified(string name, Machine original)
    {
        Reference = Bounds.Derive(original);
        int h = 2*Reference.Width - 1;
        var capped = Test.Read(name, "capped", original, h);
        free = Test.Read(name, "free", original, 0);
        // Independent of the solver, including when reloading a changed reference.
        Census.Run(Reference.Reduced, capped.Select(t => t.Word).ToArray(), free.Select(t => t.Word).ToArray());
    }

    // A failed check can never produce a positive verdict. Analyze and
    // execute the very same compiled function with the very same reset.
    public string Verify(string source)
    {
        try
        {
            Machine candidate = Purity.Bind(source);
            var bound = Bounds.Derive(candidate);
            if (bound.Width > Reference.Width)
                return $"OUTSIDE width {bound.Width} > {Reference.Width}";
            var first = Test.Mismatch(candidate, free);
            return first is null ? "PASS" : $"FAIL at {first}";
        }
        catch (InvalidDataException e)
        {
            return $"UNKNOWN {e.Message}";
        }
    }
}
