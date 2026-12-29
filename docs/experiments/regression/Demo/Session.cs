using System.Text;

// A command may require a specific event during that invocation of Save.
internal enum Input
{
    Save, CancelAck, LoseAck, CancelWrite, RaceRead, RaceWrite,
    EditBeforeSend, Edit, Lookup, Refresh, CancelParked
}

internal enum Lane
{
    Sync, Inline, Delayed, IgnoreCancel, IgnoreConflict, ForgetTicket, UseDraft, DoubleRead,
    RetryWhilePending, SharedSync, SharedAsync
}

internal readonly record struct Screen(int Confirmed, int Version, int Draft, bool Verify);
internal readonly record struct Observed(Screen View, string Reply, int Saved, int Version, int Others, string Events);

// Only snapshot between complete commands. Include even the private lookup record and
// the next operation's sequence base. Never put an outstanding lease here.
internal readonly record struct Client(Model Form, long Sequence, Change Pending, bool Unconfirmed);
internal readonly record struct Server(int Saved, int Version, int Others, Change Ticket, int TicketVersion);
internal readonly record struct State(Client Client, Server Server);

public sealed partial class Editor
{
    internal Lane Lane { get; init; }
    internal Client Capture() => new(state, sequence, Pending, Unconfirmed);
    internal void Restore(Client c) => (state, sequence, Pending, Unconfirmed) = c;
}

public sealed partial class Store
{
    internal Lane Lane { get; init; }
    internal Server Capture() => new(Saved, Version, others, lastWritten, lastVersion);
    internal void Restore(Server s) => (Saved, Version, others, lastWritten, lastVersion) = s;

    readonly StringBuilder events = new();
    internal void Record(string item)
    {
        if (events.Length > 0) events.Append(' ');
        events.Append(item);
    }
    internal string Drain()
    {
        string text = events.ToString();
        events.Clear();
        return text;
    }
    internal static string Request(string name, Change c) =>
        $"{name}({c.Id.Value},{c.Revision},{c.Quantity},{c.ExpectedVersion})";
}

internal sealed class Session
{
    readonly Editor editor;
    readonly Store store;
    public int Waits { get; private set; }

    public Session(Lane lane, State? start = null)
    {
        editor = new() { Lane = lane };
        store = new()
        {
            Lane = lane,
            Pauses = lane is Lane.Sync or Lane.SharedSync or Lane.Inline ? Point.None : Point.All
        };
        if (start is { } saved)
        {
            editor.Restore(saved.Client);
            store.Restore(saved.Server);
        }
        else editor.Edit(30);
    }

    public State Capture() => new(editor.Capture(), store.Capture());

    // null ends this word. A requested intervention never happened. The caller
    // discards the isolated session, including any effects of that attempt.
    public Observed? Execute(Input input)
    {
        string? reply;
        switch (input)
        {
            case Input.Edit:
                editor.Edit(12);
                reply = "Edited";
                break;
            case Input.Refresh:
                using (var reader = store.OpenRead(default))
                    reply = editor.AcceptRefresh(reader.Read(default)) ? "Refreshed" : "Kept";
                break;
            case Input.Lookup:
                if (!editor.Unconfirmed) reply = "NothingPending";
                else
                {
                    reply = editor.Complete(editor.Pending, store.Lookup(editor.Pending)).ToString();
                }
                break;
            default:
                reply = Save(input);
                break;
        }

        if (editor.Active || editor.Dispatched || store.InUse || store.Waiting != Point.None ||
            store.Rents != store.Returns)
            throw new InvalidOperationException("command did not release its resources");
        var events = store.Drain();
        if (reply is null) return null;
        var view = new Screen(editor.Confirmed, editor.Version, editor.Draft, editor.Unconfirmed);
        return new(view, reply, store.Saved, store.Version, store.Capture().Others, events);
    }

    string? Save(Input input)
    {
        using var cancel = new CancellationTokenSource();
        bool fired = input == Input.Save;
        store.OnPoint = point =>
        {
            if (fired) return;
            switch (input, point)
            {
                case (Input.CancelAck, Point.Ack):
                case (Input.CancelWrite, Point.Write):
                    store.Record("Cancel");
                    cancel.Cancel();
                    break;
                case (Input.LoseAck, Point.Ack):
                    store.Record("Lose");
                    store.LoseReply = true;
                    break;
                case (Input.RaceRead, Point.Read):
                case (Input.RaceWrite, Point.Write):
                    store.Record("Compete");
                    store.Compete();
                    break;
                case (Input.EditBeforeSend, Point.OpenWrite):
                    store.Record("Edit");
                    editor.Edit(12);
                    break;
                default: return;
            }
            fired = true;
        };

        var call = store.Lane is Lane.Sync or Lane.SharedSync
            ? new ValueTask<Verdict>(Workflow.Save(editor, store, cancel.Token))
            : Workflow.SaveAsync(editor, store, cancel.Token);
        while (!call.IsCompleted)
        {
            if (store.Waiting == Point.None) throw new InvalidOperationException("uncontrolled await");
            Waits++;
            if (input == Input.CancelParked && store.Waiting == Point.Read)
            {
                fired = true;
                store.Record("Cancel");
                cancel.Cancel();
            }
            store.Resume();
        }
        var verdict = call.GetAwaiter().GetResult();
        store.OnPoint = null;
        store.LoseReply = false;
        return fired ? verdict.ToString() : null;
    }
}
