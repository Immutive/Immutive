"""Apply the post-freeze evaluation variants to a disposable copy only."""
from pathlib import Path


def inject(order: Path):
    def edit(unit, old, new):
        path = order / (unit + ".cs")
        src = path.read_text()
        if src.count(old) != 1:
            raise ValueError(f"changed mutation site: {unit} {old}")
        path.write_text(src.replace(old, new))

    # Independent holdouts, specified from the Order directory alone.
    edit("Order", "state.Revision != change.Revision",
         "Fault.Active == Bug.CompareValue ? state.Draft != change.Quantity : state.Revision != change.Revision")
    edit("Order", "Version = snapshot.Version",
         "Version = Fault.Active == Bug.RefreshByOne ? checked(Version + 1) : snapshot.Version")
    edit("Order", "new Change(intent.Id, intent.Revision,",
         "new Change(intent.Id, Fault.Active == Bug.MixedVersions ? snapshot.Version : intent.Revision,")
    edit("Order", "intent.Quantity > stock.Stock - stock.Others",
         "Fault.Active == Bug.LastUnit ? intent.Quantity >= stock.Stock - stock.Others : intent.Quantity > stock.Stock - stock.Others")
    edit("Store", "lastVersion = ++Version;", "lastVersion = Fault.Active == Bug.OldReceipt ? Version++ : ++Version;")
    edit("Delay", "readingSlot.Finish(Read(Rents, token))",
         "readingSlot.Finish(Read(Rents, Fault.Active == Bug.ParkedToken ? default : token))")

    # Prior examples, including the sixth previously withheld in #345.
    edit("Delay", "result = Acknowledge(result, token);",
         "result = Acknowledge(result, Fault.Active == Bug.IgnoreCancel ? default : token);")
    edit("Store", "if (Version != change.ExpectedVersion)",
         "if (Version != change.ExpectedVersion && Fault.Active != Bug.IgnoreConflict)")
    edit("Store", "Visit(Point.Ack);",
         "Visit(Point.Ack); if (Fault.Active == Bug.ForgetTicket && LoseReply) lastWritten = default;")
    edit("Order", "state = state.Confirm(change, receipt.Version);",
         "if (!Active && Fault.Active == Bug.UseDraft) change = change with { Quantity = Draft };\n"
         "            state = state.Confirm(change, receipt.Version);")
    edit("Delay", "readingSlot.Finish(",
         "if (Fault.Active == Bug.DoubleRead) Read(Rents, token);\n                    readingSlot.Finish(")
    edit("Order", "else if (Unconfirmed) stop", "else if (Unconfirmed && Fault.Active != Bug.RetryWhilePending) stop")

    # Deliberate bound violation, kept out of the holdout score.
    edit("Session", "readonly Editor editor;", "readonly Editor editor;\n    int consecutiveRefreshes;")
    edit("Session", "string? reply;", "string? reply;\n        if (input != Input.Refresh) consecutiveRefreshes = 0;")
    edit("Session", ' ? "Refreshed" : "Kept";',
         ' ? "Refreshed" : "Kept";\n                if (Fault.Active == Bug.ExtraMemory && ++consecutiveRefreshes == 4) reply = "Refreshed";')
