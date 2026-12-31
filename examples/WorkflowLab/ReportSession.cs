using static Workflows.Report;

namespace WorkflowLab;

internal enum ReportError { None, Source, Revision, Counts, Ambiguous }

internal sealed class ReportSession
{
    private Publication? published;
    public int? Both => published?.Both;
    public int Revision => published?.Source.Revision ?? Transition.Initial;
    public string Csv => published is { } report ? Render(report) : "";
    public ReportError Error { get; private set; }

    public int? Preview(Inputs input) => Plan(input)?.Both;

    public bool Publish(Inputs input)
    {
        var plan = Plan(input);
        if (plan is null) return false;
        published = plan;
        return true;
    }

    private Publication? Plan(Inputs input)
    {
        var result = Transition.Step(Revision, input);
        if (result.Accepted)
        {
            Error = ReportError.None;
            return result.Commands.Single();
        }

        // Classify a refusal for the bilingual UI. Only Transition.Step decides acceptance.
        var (source, selected) = input.Selected;
        var (other, verified) = input.Verified;
        Error = source != other || source.PopulationId <= 0 ? ReportError.Source
            : source.Revision <= Revision ? ReportError.Revision
            : selected < 0 || selected > source.Size || verified < 0 || verified > source.Size ? ReportError.Counts
            : ReportError.Ambiguous;
        return null;
    }
}
