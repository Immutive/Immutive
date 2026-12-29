using System.Collections.Immutable;
using static Checks;
using static Notices;
using static OrdersDerived;

internal static class Composition
{
    public static void Run()
    {
        // The application binds two aggregate observations to the downstream
        // input. No handwritten dependency lists, dirty flags or change masks.
        static Desk Project(View<Bill> cases, bool paused)
        {
            var any = cases.Ask(Hold);
            Require(any.Reads == 0, "Count must imply Any without rereading the rows");
            return new(paused, any.Answer, cases.Count);
        }

        ImmutableArray<Bill> data = [Invoice(7), Invoice(7), Invoice(0)];
        var initial = Cases.Capture(data);
        var old = Capture(Project(initial, false));
        var approval = old.Approve(Node.Badge | Node.Show | Node.Team);
        var updated = initial.Set(0, Invoice(3));
        var next = old.Update(Project(updated, false));
        Require(next.Ran == (Node.Badge | Node.Team) && next.Changed == next.Ran &&
                approval.Pending(next) == next.Ran && next.Show && next.Badge == 1 && !next.Team);
        var paused = old.Update(Project(initial, true));
        var background = paused.Update(Project(updated, true));
        Require(background.Ran == Node.None && background.Changed == Node.None &&
            background.Reads(Node.Team) == Input.Paused);
        var resumed = background.Update(Project(updated, false));
        Require(resumed.Badge == 1 && resumed.Show && !resumed.Team);
        Console.WriteLine($"Cases 2 → 1: ran {next.Ran}; pending {approval.Pending(next)}; paused {background.Ran}.");

        int tested = 0;
        for (int mask = 0; mask < 8; mask++)
        for (int settings = 0; settings < 4; settings++)
        {
            var source = Enumerable.Range(0, 3).Select(j => Invoice(((mask >> j) & 1) * 7)).ToImmutableArray();
            var basis = Cases.Capture(source);
            var graph = Capture(Project(basis, (settings & 1) != 0));
            var confirmed = graph.Approve(Node.Show | Node.Badge | Node.Team);
            for (int row = 0; row < 3; row++)
            for (int bits = 0; bits < 8; bits++)
            {
                bool mute = (settings & 2) != 0;
                var change = Invoice(bits);
                var current = source.SetItem(row, change);
                var fresh = graph.Update(Project(basis.Set(row, change), mute));
                var expected = new Desk(mute, Orders.Hold(current), Orders.Cases(current));
                var difference = (graph.Show == Show(expected) ? Node.None : Node.Show)
                    | (graph.Badge == Badge(expected) ? Node.None : Node.Badge)
                    | (graph.Team == Team(expected) ? Node.None : Node.Team);
                Require(fresh.Show == Show(expected) && fresh.Badge == Badge(expected) &&
                    fresh.Team == Team(expected) && confirmed.Pending(fresh) == difference);
                tested++;
            }
        }
        Console.WriteLine($"Aggregate → scalar DAG: {tested} edits and confirmation comparisons.");
    }
}
