internal static class WindowCheck
{
    static void Require(bool ok)
    {
        if (!ok) throw new InvalidOperationException("Window result differs.");
    }

    static void Reject(Action test)
    {
        try { test(); }
        catch (ArgumentException) { return; }
        catch (NotSupportedException) { return; }
        throw new InvalidOperationException("Unsafe plan accepted.");
    }

    public static void Run()
    {
        var three = Examples.Seats().Compile();
        var four = new Window(4, w => !w.Contains(false)).Compile();
        var change = new Reuse(three, four);
        Require(three.Count == 12 && three.ScannerStates == 4);
        var a = Row.Build([true,true,true,false], three);
        var b = Row.Build([false,true,true,true], three);
        var tail = Row.Build([true], three);
        Require(a.Found && b.Found && !a.Ask(change, out _, out _) && !b.Ask(change, out _, out _));
        Require(!a.Join(tail).Ask(change, out _, out _) && b.Join(tail).Ask(change, out _, out _));
        Reject(() => a.Join(Row.Build([false], four)));
        Reject(() => a.Ask(new Reuse(four, three), out _, out _));
        Reject(() => new Window(13, w => true).Compile());
        Reject(() => new Window(6, w => w.Count(true) > 3).Compile());

        // Same old summary as "11", different extension of the new one.
        bool[] shortWord = [true, true], longWord = [true, true, false, true, true];
        byte code3 = three.Summarize(shortWord);
        Require(code3 == three.Summarize(longWord) &&
            four.Summarize(shortWord) != four.Summarize(longWord));
        Require(change.Summary(code3, 5) < 0 &&
            new Reuse(three, four, 4).Summary(code3, 5) == four.Summarize(longWord));

        var signal = Examples.Signal().Compile();
        var on = Row.Build([true], signal);
        var off = Row.Build([false, false], signal);
        Require(on.Join(off).Found && !off.Join(on).Found);
        var majority = new Window(6, w => w.Count(true) > 3);
        var tracked = new Counted(Row.Build([true, false, true, false, true, false]), majority.Local);
        Require(!tracked.Found && tracked.Set(1, true).Found && !tracked.Found);

        // Every Boolean predicate of widths 1 to 3, every bit string up to length 7.
        int queries = 0, joins = 0, edits = 0;
        for (int width = 1; width <= 3; width++)
        for (int mask = 0; mask < (1 << (1 << width)); mask++)
        {
            bool Match(ReadOnlySpan<bool> w)
            {
                int x = 0;
                foreach (var bit in w) x = x * 2 + (bit ? 1 : 0);
                return (mask & (1 << x)) != 0;
            }
            int Reference(bool[] input)
            {
                int hits = 0;
                for (int i = 0; i <= input.Length - width; i++)
                    if (Match(input.AsSpan(i, width))) hits++;
                return hits;
            }

            var window = new Window(width, Match);
            var index = window.Compile();
            var fromThree = new Reuse(three, index);
            var withSize = new Reuse(three, index, 3);
            for (int i = 0; i < index.Count; i++)
            for (int j = 0; j < index.Count; j++)
            for (int k = 0; k < index.Count; k++)
            {
                byte x = (byte)i, y = (byte)j, z = (byte)k;
                Require(index.Join(index.Join(x, y), z) == index.Join(x, index.Join(y, z)));
            }

            for (int code = 1; code < 256; code++)
            {
                var bits = Convert.ToString(code, 2)[1..].Select(c => c == '1').ToArray();
                int expected = Reference(bits);
                var row = Row.Build(bits, index);
                Require(row.Found == (expected != 0) && window.Local.Build(row) == expected);
                Require(window.Local.Scan(row, out _) == row.Found);
                queries++;
                for (int cut = 0; cut <= bits.Length; cut++)
                {
                    var split = Row.Build(bits.AsSpan(0, cut), three).Join(Row.Build(bits.AsSpan(cut), three));
                    Require(split.Ask(fromThree, out _, out _) == row.Found);
                    Require(split.Ask(withSize, out _, out _) == row.Found);
                    Require(index.Join(index.Summarize(bits.AsSpan(0, cut)), index.Summarize(bits.AsSpan(cut))) ==
                        index.Summarize(bits));
                    joins++;
                }
                for (int k = 0; k < bits.Length; k++)
                {
                    bits[k] = !bits[k];
                    var next = row.Set(k, bits[k]);
                    int count = Reference(bits);
                    Require(next.Found == (count > 0) && row[k] != bits[k]);
                    Require(window.Local.Update(expected, row, next, k, out _) == count);
                    bits[k] = !bits[k];
                    edits++;
                }
            }
        }

        var slots = new bool[8200];
        var local = Examples.Seats().Local;
        for (int i = 4094; i < 4099; i++) slots[i] = true;
        var original = Row.Build(slots, three);
        var changed = original.Set(4096, false);
        Require(original.Found && !changed.Found && original.Set(4096, true) == original);
        Require(local.Build(original) == 3 && local.Update(3, original, changed, 4096, out int calls) == 0 && calls == 6);
        Require(local.Update(3, original, original, 4096, out calls) == 3 && calls == 0);
        Console.WriteLine($"Windows: 276 predicates, {queries} rows, {joins} ordered splits (2 reuse plans), {edits} edits.");
    }
}
