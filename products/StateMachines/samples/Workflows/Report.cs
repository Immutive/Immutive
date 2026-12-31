using Immutive.StateMachines;

namespace Workflows;

// Publish an exact intersection only if both counts determine it uniquely.
internal static class Report
{
    internal readonly record struct Source(int PopulationId, int Revision, int Size);
    internal readonly record struct Summary(Source Source, int Count);
    internal readonly record struct Inputs(Summary Selected, Summary Verified);
    internal readonly record struct Publication(Source Source, int Both);

    internal static readonly Transition<int, Inputs, Publication> Transition = new(
        0, Prepare, lastRevision => lastRevision >= 0);

    private static Decision<int, Publication> Prepare(int lastRevision, Inputs input)
    {
        var source = input.Selected.Source;
        if (source.PopulationId <= 0 || source != input.Verified.Source || source.Revision <= lastRevision)
            return Decision<int, Publication>.Reject("Use a single population and a newer snapshot.");
        int a = input.Selected.Count;
        int b = input.Verified.Count;
        if (a < 0 || b < 0 || a > source.Size || b > source.Size)
            return Decision<int, Publication>.Reject("Counts must fit the population.");
        int min = Math.Max(0, a - (source.Size - b));
        if (min != Math.Min(a, b))
            return Decision<int, Publication>.Reject("Read the source rows to determine the intersection.");
        return Decision<int, Publication>.Accept(source.Revision, new(source, min));
    }

    internal static string Render(Publication report) =>
        FormattableString.Invariant($"population,revision,size,selected_and_verified\n{report.Source.PopulationId},{report.Source.Revision},{report.Source.Size},{report.Both}\n");
}
