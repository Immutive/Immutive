namespace BusinessDataManagement;

internal sealed record TraceStep(string Id, bool Done, bool Active, bool? Answer = null);

// One immutable input revision. The host supplies the truth of observations,
// checks event tokens, and owns any actual external effect.
internal sealed class Interview<T, D> where T : class where D : class
{
    private readonly Completion<T, D> model;
    private readonly int limit;
    private readonly bool reuse;
    private readonly List<(Resolution<T, D> Before, TraceStep Step)> past = [];
    private IReadOnlyList<Operation<Resolution<T, D>>> pending = [];
    private Resolution<T, D> observed;

    internal Interview(Completion<T, D> model, int limit = 512, bool reuse = true)
    {
        this.model = model;
        this.limit = limit;
        this.reuse = reuse;
        observed = model.Initial;
        Search();
    }

    internal int Expanded { get; private set; }
    internal SearchStatus Status { get; private set; }
    internal Resolution<T, D>? Preview { get; private set; }
    internal string? Question => pending.FirstOrDefault()?.Kind == StepKind.Question ? pending[0].Id : null;
    internal bool CanBack => past.Exists(x => x.Step.Answer.HasValue);
    internal bool Ready => pending is [{ Kind: StepKind.Review }, { Kind: StepKind.Commit }];
    internal IEnumerable<TraceStep> Steps => past.Select(x => x.Step)
        .Concat(pending.Select((x, i) => new TraceStep(x.Id, false, i == 0)));

    private void Search()
    {
        var no = past.Where(x => x.Step.Answer == false).Select(x => x.Step.Id).ToHashSet();
        var route = model.Find(observed, no, limit);
        Status = route.Status;
        Expanded = route.Expanded;
        Present(route.Steps);
    }

    private void Present(IReadOnlyList<Operation<Resolution<T, D>>> route)
    {
        int first = 0;
        while (first < route.Count && route[first].Kind == StepKind.Automatic)
        {
            var op = route[first++];
            past.Add((observed, new(op.Id, true, false)));
            observed = Planner.Apply(observed, op, model.Valid);
        }
        pending = route.Skip(first).ToArray();
        Preview = Status == SearchStatus.Found
            ? pending.Aggregate(observed, (s, op) => Planner.Apply(s, op, model.Valid)) : null;
        if (Preview != null && !Ready && Question == null)
            throw new InvalidOperationException("Missing human decision.");
    }

    internal void Answer(bool yes)
    {
        if (Question is not { } id) return;
        past.Add((observed, new(id, true, false, yes)));
        if (yes) observed = Planner.Apply(observed, pending[0], model.Valid);
        if (!yes || !reuse) { Search(); return; }
        // Same input, same affirmative answer as the prediction. A suffix
        // of a shortest path remains shortest. Replay and recheck its edges.
        Expanded = 0;
        Present(pending.Skip(1).ToArray());
    }

    internal void Back()
    {
        int last = past.FindLastIndex(x => x.Step.Answer.HasValue);
        if (last < 0) return;
        observed = past[last].Before;
        past.RemoveRange(last, past.Count - last);
        Search();
    }

    // Called only in response to the host's final confirmation. Return the
    // actual selection, not a predicted approval or a claim of persistence.
    internal ISelection<T>? Confirm()
    {
        if (!Ready) return null;
        var expected = pending.Aggregate(observed, (s, op) => Planner.Apply(s, op, model.Valid));
        pending = [];
        return model.CanPublish(expected) ? observed : null;
    }
}
