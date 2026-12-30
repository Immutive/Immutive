using Immutive.ValueCollections;

namespace BusinessDataManagement;

internal interface ISelection<T> where T : class
{
    ValueArray<T?> Choices { get; }
}

internal sealed record Resolution<T, D>(ValueArray<T?> Choices, D? Document = null,
    int Yes = 0, bool Reviewed = false, bool Committed = false) : ISelection<T>
    where T : class where D : class;

internal sealed record Option<T>(int Slot, string Id, int Cost, T Value) where T : class;

// Effect boundary supplied by the host: a changed value needs consent, the
// whole document needs explicit review, and only one terminal write is allowed.
// D is an immutable projection. No callback here performs I/O.
internal sealed class Completion<T, D> where T : class where D : class
{
    private readonly Option<T>[] values;
    private readonly string[] observations;
    private readonly Func<ISelection<T>, D> project;
    private readonly Func<D, int, bool> accepts;
    internal Resolution<T, D> Initial { get; }

    internal Completion(int count, IEnumerable<Option<T>> domain, Func<ISelection<T>, D> project,
        string question, Func<D, bool, bool> accepts)
        : this(count, domain, project, [question], (doc, mask) => accepts(doc, mask != 0)) { }

    internal Completion(int count, IEnumerable<Option<T>> domain, Func<ISelection<T>, D> project,
        string[] observations, Func<D, int, bool> accepts)
    {
        Initial = new(new ValueArray<T?>(new T?[count]));
        values = domain.OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
        this.project = project;
        this.observations = [.. observations];
        this.accepts = accepts;
        var ids = new HashSet<string>(["project", "confirm", "save"], StringComparer.Ordinal);
        if (observations.Length > 8 || observations.Any(id => string.IsNullOrWhiteSpace(id) || !ids.Add(id)) ||
            values.Any(x => x.Slot < 0 || x.Slot >= count || x.Value is null || x.Cost < 0 ||
                string.IsNullOrWhiteSpace(x.Id) || !ids.Add(x.Id)))
            throw new ArgumentException("Invalid domain or duplicate ID.");
    }

    internal bool Valid(Resolution<T, D> s) =>
        s.Choices.Count == Initial.Choices.Count && s.Yes >= 0 && s.Yes < (1 << observations.Length) &&
        (s.Document == null ? s.Yes == 0 && !s.Reviewed : !s.Choices.AsSpan().Contains(null)) &&
        (!s.Committed || s.Reviewed) && (!s.Reviewed || accepts(s.Document!, s.Yes));

    // Re-evaluate with only actual positive evidence, never the simulated suffix.
    internal bool CanPublish(Resolution<T, D> s) => s.Committed && Valid(s) &&
        EqualityComparer<D>.Default.Equals(s.Document, project(s));

    internal Route<Resolution<T, D>> Find(Resolution<T, D> start, IReadOnlySet<string> denied, int limit)
    {
        var domain = values.Where(x => !denied.Contains(x.Id)).ToArray();
        int no = 0;
        for (int i = 0; i < observations.Length; i++)
            if (denied.Contains(observations[i])) no |= 1 << i;
        if ((start.Yes & no) != 0 || !Valid(start)) throw new ArgumentException("Inconsistent observation.");

        var minimum = Enumerable.Repeat(long.MaxValue, start.Choices.Count).ToArray();
        foreach (var x in domain) minimum[x.Slot] = Math.Min(minimum[x.Slot], x.Cost);
        for (int i = 0; i < minimum.Length; i++)
            if (start.Choices[i] == null && minimum[i] == long.MaxValue)
                return new(SearchStatus.Unreachable, [], 0, 0);
        long LowerBound(Resolution<T, D> s)
        {
            long cost = 0;
            for (int i = 0; i < minimum.Length; i++)
                if (s.Choices[i] == null) cost += minimum[i];
            return cost;
        }

        IEnumerable<Operation<Resolution<T, D>>> Expand(Resolution<T, D> s)
        {
            // Each generated edge is a delta between two concrete witnesses.
            // Binding the source also prevents applying it to another quote.
            Operation<Resolution<T, D>> Edge(string id, StepKind kind, Resolution<T, D> next, int cost = 0) =>
                new(id, cost, kind, current => current == s, _ => next);

            if (s.Choices.AsSpan().Contains(null))
            {
                foreach (var x in domain)
                    if (s.Choices[x.Slot] == null)
                        yield return Edge(x.Id, StepKind.Question,
                            s with { Choices = s.Choices.SetItem(x.Slot, x.Value) }, x.Cost);
                yield break;
            }

            if (s.Document is not { } document)
            {
                yield return Edge("project", StepKind.Automatic, s with { Document = project(s) });
                yield break;
            }

            var proof = Evidence.Infer(observations.Length, mask => accepts(document, mask));
            if (proof.Sufficient(s.Yes))
            {
                if (!s.Reviewed) yield return Edge("confirm", StepKind.Review, s with { Reviewed = true });
                else yield return Edge("save", StepKind.Commit, s with { Committed = true });
                yield break;
            }

            for (int i = 0; i < observations.Length; i++)
            {
                int bit = 1 << i;
                if (proof.Relevant(bit, s.Yes, no))
                    yield return Edge(observations[i], StepKind.Question, s with { Yes = s.Yes | bit });
            }
        }
        return Planner.Explore(start, s => s.Committed, Expand, Valid, limit, LowerBound);
    }
}
