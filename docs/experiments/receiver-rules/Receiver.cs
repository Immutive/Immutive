// These are observations and physical actions. No named fault prevention
// clauses are inputs. Null means the endpoint cannot see that field.
internal enum View { Full, QueryOnly, NoAge, QueryNoAge, Volatile, Blind }
internal enum ActionId { Apply, Skip, Confirm, Retry, Wait }

internal sealed record Observation(bool IsQuery, bool? Older, bool? Recorded)
{
    public static Observation Delivery(View v, bool older, bool recorded) => new(false,
        v is View.Full or View.QueryOnly or View.Volatile ? older : null,
        v is View.Full or View.NoAge or View.Volatile ? recorded : null);

    public static Observation Query(View v, bool recorded) =>
        new(true, null, v == View.Blind ? null : recorded);

    // A bit represents exactly one (observation, decision) table cell.
    public int Offset => IsQuery ? 8 + (Recorded == true ? 3 : 0)
        : (Older == true ? 4 : 0) + (Recorded == true ? 2 : 0);
    public int All => (IsQuery ? 7 : 3) << Offset;
    public int Cell(ActionId action)
    {
        if (IsQuery != (action >= ActionId.Confirm)) throw new ArgumentException("Wrong endpoint");
        return 1 << (Offset + (int)action - (IsQuery ? 2 : 0));
    }

    public string When => (IsQuery ? "Query" : "Receive")
        + (Older.HasValue ? (Older.Value ? " && older" : " && !older") : "")
        + (Recorded.HasValue ? (Recorded.Value ? " && recorded" : " && !recorded") : "");

    public string Actions(int mask) => string.Join(" | ", Enum.GetValues<ActionId>()
        .Where(a => IsQuery == (a >= ActionId.Confirm) && (mask & Cell(a)) != 0));

    public static Observation[] Rows(View v)
    {
        bool[] bits = [false, true];
        return bits.SelectMany(old => bits.Select(r => Delivery(v, old, r)))
            .Concat(bits.Select(r => Query(v, r))).Distinct().OrderBy(row => row.Offset).ToArray();
    }
}

internal enum Phase { Send, Query, Done }
internal enum Slot { Empty, Open, Past }
internal readonly record struct State<T>(T Value, Phase Client = Phase.Send, bool Recorded = false,
    Slot Pending = Slot.Empty, int Runs = 0) where T : struct;

internal readonly record struct Edge(int To, string Event, int Cell, bool Reliable);
internal sealed record Vertex(string Facts, int Runs, string? Error, bool Complete, Edge[] Edges, bool Recorded = false);
internal sealed record Graph(string Job, View View, Observation[] Rows, Vertex[] Nodes)
{
    public int All => Rows.Aggregate(0, (mask, row) => mask | row.All);
    public bool Total(int table) => (table & ~All) == 0 && Rows.All(r => (table & r.All) != 0);
}

internal sealed class Unknown(string reason) : Exception(reason);

internal static class Receiver
{
    // Materialize the unconstrained world once. Always keep every loss and
    // interleaving. Cell 0 denotes a step outside the receiver's control.
    public static Graph Build<T>(Goal<T> goal, View view, int limit = 4096) where T : struct
    {
        var states = new List<State<T>>();
        var indices = new Dictionary<State<T>, int>();
        var nodes = new List<Vertex>();
        int Intern(State<T> next)
        {
            if (indices.TryGetValue(next, out int known)) return known;
            if (states.Count >= limit) throw new Unknown("state budget");
            indices.Add(next, states.Count);
            states.Add(next);
            return states.Count - 1;
        }

        Intern(new(goal.Initial));
        for (int i = 0; i < states.Count; i++)
        {
            var s = states[i];
            var edges = new List<Edge>();
            bool empty = s.Pending == Slot.Empty;
            string? error = !goal.Safe(s.Value) ? "unsafe value"
                : goal.CountExecutions && s.Runs > 1 ? "second execution"
                : s.Client == Phase.Done && !goal.Complete(s.Value) ? "false completion" : null;
            bool complete = s.Client == Phase.Done && empty && error == null;
            if (error == null)
            {
                if (s.Recorded && view == View.Volatile)
                    Add("Restart", s with { Recorded = false });
                if (!empty) Deliver(late: true);
                if (s.Client == Phase.Send)
                {
                    Add("RequestLost", s with { Client = Phase.Query });
                    if (empty) Add("Delay", s with { Client = Phase.Query, Pending = Slot.Open });
                    Deliver(late: false);
                }
                if (s.Client == Phase.Query)
                {
                    Add("QueryLost", s);
                    // The receiver remembers the largest attempt number it
                    // was asked about, even when that reply gets lost.
                    var asked = s with { Pending = empty ? Slot.Empty : Slot.Past };
                    Answer(ActionId.Confirm, Phase.Done);
                    Answer(ActionId.Retry, Phase.Send);
                    Answer(ActionId.Wait, Phase.Query);
                    void Answer(ActionId action, Phase client)
                    {
                        int cell = Observation.Query(view, s.Recorded).Cell(action);
                        Add($"Query.{action}", asked with { Client = client }, cell, empty);
                        Add($"Query.{action}.ReplyLost", asked, cell);
                    }
                }
            }

            void Add(string name, State<T> to, int cell = 0, bool reliable = false) =>
                edges.Add(new(Intern(to), name, cell, reliable));

            void Deliver(bool late)
            {
                var obs = Observation.Delivery(view, late && s.Pending == Slot.Past, s.Recorded);
                var effect = s with { Value = goal.Apply(s.Value), Recorded = true, Runs = Math.Min(2, s.Runs + 1) };
                Finish(ActionId.Apply, effect);
                Finish(ActionId.Skip, s);
                void Finish(ActionId action, State<T> outcome)
                {
                    int cell = obs.Cell(action);
                    if (late)
                        Add($"Late.{action}", outcome with { Pending = Slot.Empty }, cell, true);
                    else
                    {
                        Add($"Send.{action}", outcome with { Client = Phase.Done }, cell, empty);
                        Add($"Send.{action}.ReplyLost", outcome with { Client = Phase.Query }, cell);
                    }
                }
            }

            string facts = $"{s.Value}, record={s.Recorded}, queue={s.Pending}, client={s.Client}";
            nodes.Add(new(facts, s.Runs, error, complete, edges.ToArray(), s.Recorded));
        }
        return new(goal.Name, view, Observation.Rows(view), nodes.ToArray());
    }
}
