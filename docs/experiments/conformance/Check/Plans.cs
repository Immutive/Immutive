// The same typed replay loop for every plan. Preserve the original independent
// expectations (#340 Examples) and the five steps selected by #345 Regression.
internal static class Plans
{
    static readonly Observed Conflict = new(new(8, 1, 30, false), "Conflict", 8, 2, 9,
        "RentR Read(1,10,8) ReturnR RentW Compete Write(1,1,30,1) ReturnW");
    static readonly Test[] Manual =
    [
        new([Input.CancelAck, Input.Save, Input.Lookup],
            [new(new(8, 1, 30, true), "Verify", 30, 2, 10,
                "RentR Read(1,10,8) ReturnR RentW Write(1,1,30,1) Ack Cancel ReturnW"),
             new(new(8, 1, 30, true), "Verify", 30, 2, 10, ""),
             new(new(30, 2, 30, false), "Saved", 30, 2, 10, "Lookup(1,1,30,1)")]),
        new([Input.RaceWrite, Input.Refresh, Input.Save],
            [Conflict, new(new(8, 2, 30, false), "Refreshed", 8, 2, 9, "RentR Read(2,9,8) ReturnR"),
             new(new(30, 3, 30, false), "Saved", 30, 3, 9,
                 "RentR Read(2,9,8) ReturnR RentW Write(2,1,30,2) Ack ReturnW")])
    ];
    static readonly Test[] Known =
    [
        new([Input.RaceWrite], [Conflict]),
        new([Input.LoseAck, Input.Edit, Input.Lookup, Input.CancelAck],
            [new(new(8, 1, 30, true), "Verify", 30, 2, 10,
                 "RentR Read(1,10,8) ReturnR RentW Write(1,1,30,1) Ack Lose ReturnW"),
             new(new(8, 1, 12, true), "Edited", 30, 2, 10, ""),
             new(new(30, 2, 12, false), "Saved", 30, 2, 10, "Lookup(1,1,30,1)"),
             new(new(30, 2, 12, true), "Verify", 12, 3, 10,
                 "RentR Read(2,10,30) ReturnR RentW Write(2,2,12,2) Ack Cancel ReturnW")])
    ];

    public static Dictionary<string, Test[]> Load()
    {
        var outputs = new Dictionary<string, Observed>();
        var plans = new Dictionary<string, List<Test>>();
        var alphabet = Enum.GetValues<Input>();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, "index.tsv")).Skip(1))
        {
            var parts = line.Split('\t');
            string word = parts[0];
            outputs.Add(word, Generated.Values[int.Parse(parts[1])]);
            if (parts[2] == "-") continue;
            var test = new Test(word.Select(c => alphabet[c - 'A']).ToArray(),
                Enumerable.Range(1, word.Length).Select(n => outputs[word[..n]]).ToArray());
            foreach (string name in parts[2].Split(','))
            {
                if (!plans.ContainsKey(name)) plans.Add(name, []);
                plans[name].Add(test);
            }
        }
        var local = plans["local"].ToDictionary(t => string.Join(" ", t.Inputs));
        foreach (var t in Generated.Selected)
            if (!local.Remove(string.Join(" ", t.Inputs), out var match) || !t.Expected.SequenceEqual(match.Expected))
                throw new InvalidOperationException("Generated test differs from the frozen trace.");
        if (local.Count > 0) throw new InvalidOperationException("Missing generated tests.");
        return new()
        {
            ["manual"] = Manual, ["known"] = Known, ["access"] = plans["access"].ToArray(),
            ["edge"] = plans["edge"].ToArray(), ["uniform"] = plans["uniform"].ToArray(),
            ["local"] = Generated.Selected, ["all"] = plans["all"].ToArray()
        };
    }
}
