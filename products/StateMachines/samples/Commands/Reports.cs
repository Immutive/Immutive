using Immutive.StateMachines;
using static Immutive.StateMachines.Decision;

namespace CommandExamples;

internal enum Phase { Draft, Approved, Publishing, Published }
internal sealed record Report(string Text, Phase Phase, long LastId);

internal abstract record ReportEvent;
internal sealed record Edit(string Text) : ReportEvent;
internal sealed record Approve : ReportEvent;
internal sealed record Withdraw : ReportEvent;
internal sealed record Publish(long Id, string Destination) : ReportEvent;
internal sealed record Delivered(long Id) : ReportEvent;

internal sealed record Publication(long Id, string Destination, string Text);

internal static class Reports
{
    // Only the matching delivery receipt completes publication.
    internal static Transition<Report, ReportEvent, Publication> Define(string text) =>
        new(new(text, Phase.Draft, 0), (s, e) => (s.Phase, e) switch
        {
            (Phase.Draft or Phase.Approved, Edit edit) => Accept(s with { Text = edit.Text, Phase = Phase.Draft }),
            (Phase.Draft, Approve) => Accept(s with { Phase = Phase.Approved }),
            (Phase.Approved, Withdraw) => Accept(s with { Phase = Phase.Draft }),
            (Phase.Approved, Publish p) when p.Id > s.LastId && !string.IsNullOrWhiteSpace(p.Destination) =>
                Accept(s with { Phase = Phase.Publishing, LastId = p.Id },
                    new Publication(p.Id, p.Destination, s.Text)),
            (Phase.Publishing, Delivered d) when d.Id == s.LastId => Accept(s with { Phase = Phase.Published }),
            _ => Reject("Unavailable or stale")
        }, isValid: s => !string.IsNullOrWhiteSpace(s.Text) && Enum.IsDefined(s.Phase) &&
            (s.Phase is Phase.Draft or Phase.Approved ? s.LastId == 0 : s.LastId > 0));
}
