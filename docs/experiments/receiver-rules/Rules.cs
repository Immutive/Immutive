// The consumer deals only in visible fields and sets of permitted actions.
internal sealed class Rule
{
    private readonly Dictionary<Observation, ActionId[]> rows;

    public Rule(Graph graph, Solution solution)
    {
        rows = graph.Rows.ToDictionary(row => row, row => Enum.GetValues<ActionId>()
            .Where(a => row.IsQuery == (a >= ActionId.Confirm) && (row.Cell(a) & solution.Table) != 0)
            .ToArray());
    }

    public ReadOnlySpan<ActionId> Allowed(Observation observation) => rows[observation];
    public IEnumerable<string> Conditions() =>
        rows.Select(x => $"{x.Key.When} => {string.Join(" | ", x.Value)}");

    public static Rule[] Infer<T>(Goal<T> goal, View view) where T : struct
    {
        Graph graph = Receiver.Build(goal, view);
        return Search.Infer(graph).Frontier.Select(s => new Rule(graph, s)).ToArray();
    }
}
