using System.Collections.Immutable;

namespace Trial;

// Closed immutable data types. Nothing here has to inherit from a library type.
public sealed record Text(string Title, ImmutableList<string> Lines);
public enum Phase { Draft, Approved, Publishing, Published }
public sealed record Report(Text Text, Phase Phase, long LastId);
public abstract record Input;
public sealed record Edit(Text Text) : Input;
public sealed record Approve : Input;
public sealed record Publish(long Id, string Destination) : Input;
public sealed record Delivered(long Id) : Input;
public sealed record Withdraw : Input;
public sealed record Publication(long Id, string Destination, Text Text);

public static class Reports
{
    public static Machine<Report, Input, Publication> Define(Text initial) =>
        new(new(initial, Phase.Draft, 0), (s, e) => (s.Phase, e) switch
        {
            (Phase.Draft or Phase.Approved, Edit edit) =>
                new(s with { Text = edit.Text, Phase = Phase.Draft }),
            (Phase.Draft, Approve) => new(s with { Phase = Phase.Approved }),
            (Phase.Approved, Publish p) when p.Id > s.LastId && !string.IsNullOrWhiteSpace(p.Destination) =>
                new(s with { Phase = Phase.Publishing, LastId = p.Id },
                    new Publication(p.Id, p.Destination, s.Text)),
            (Phase.Publishing, Delivered d) when d.Id == s.LastId =>
                new(s with { Phase = Phase.Published }),
            (Phase.Approved, Withdraw) => new(s with { Phase = Phase.Draft }),
            _ => Transition<Report, Publication>.Reject("Unavailable or stale")
        }, s => s.Text is { Lines.Count: > 0 } && !string.IsNullOrWhiteSpace(s.Text.Title)
             && s.Text.Lines.All(line => !string.IsNullOrWhiteSpace(line)) && Enum.IsDefined(s.Phase)
             && (s.LastId > 0 || (s.LastId == 0 && s.Phase is Phase.Draft or Phase.Approved)));
}
