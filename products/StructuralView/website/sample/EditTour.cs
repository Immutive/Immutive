#if EDITING
using Checkout;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;

namespace Basics;

// <snippet editModel>
[GenerateStructureSchema("appointment"), GenerateStructureEdits]
public sealed record Appointment(HourRange Hours);
// </snippet>

// <snippet targetModel>
[GenerateStructureSchema("pool"), GenerateStructureEdits]
public sealed record Pool(int Capacity, IReadOnlyList<QueueLimit> Queues);

public sealed record QueueLimit([property: StructureSchemaKey] int Id, int Slots);
// </snippet>

// <snippet unitModel>
[GenerateStructureSchema("timer"), GenerateStructureEdits]
public sealed record TimerReading(int Milliseconds);
// </snippet>

internal static class EditTour
{
    private static Task<Appointment?> UnexpectedSave(Appointment value, CancellationToken token) =>
        throw new InvalidOperationException("A blocked commit reached storage.");

    internal static async Task Run(TextWriter? output = null)
    {
        // <snippet editInput>
        var original = new Appointment(new HourRange(9, 17));
        var edit = Appointment.StructureSchema.BeginEdit(original);
        var start = edit.Fields.Hours.Start;
        start.Set(11);
        bool parsed = start.SetInput("-", text => (int.TryParse(text, out var n), n));
        bool available = start.TryGetInputValue(out var current);
        // </snippet>
        if (parsed || available || current != default || !edit.HasPendingChanges || !edit.HasInvalidInput || start.InvalidText != "-" || start.Value != 11 ||
            edit.Problems.Count != 0 || edit.TryBuild(out _, out var error) || error is not FormatException ||
            await edit.CommitAsync(UnexpectedSave) || await edit.CommitConfirmedAsync(UnexpectedSave))
            throw new InvalidOperationException("Unconverted text alone must block construction and saving.");
        output?.WriteLine($"Input: {start.InvalidText}, value: {start.Value}");

        // <snippet editBuild>
        start.Set(18);
        bool built = edit.TryBuild(out var draft, out var failure);
        var violations = edit.Validation!.Issues;
        var targets = edit.Problems;
        // </snippet>
        if (!built || failure != null || draft.Hours.Start != 18 || edit.HasInvalidInput ||
            !start.TryGetInputValue(out current) || current != 18 ||
            violations is not [{ Code: "Order" }] || targets.Count != 2 ||
            await edit.CommitAsync(UnexpectedSave) || await edit.CommitConfirmedAsync(UnexpectedSave))
            throw new InvalidOperationException("A constructed value can still violate a rule.");
        output?.WriteLine($"Built: {built}, errors: {violations.Count}, fields: {targets.Count}");

        // <snippet editHistory>
        start.Revert();
        edit.EnableHistory(5);
        edit.Batch(fields =>
        {
            fields.Hours.Start.Set(10);
            fields.Hours.End.Set(21);
        });
        var undone = edit.Undo();
        var restored = edit.Redo();
        // </snippet>
        if (!undone || !restored || !edit.HasChanges || !edit.CanUndo || edit.CanRedo ||
            !edit.Validation!.IsValid || edit.Fields.Hours.Start.Value != 10 || edit.Fields.Hours.End.Value != 21 ||
            edit.Problems is not [{ Warning: true }])
            throw new InvalidOperationException("Expected one undo step and one warning.");

        // <snippet editDiff>
        if (!edit.TryBuild(out var changed, out var reason))
            throw new InvalidOperationException("Cannot preview.", reason);
        var differences = Appointment.StructureSchema.Compare(edit.Original, changed);
        var count = differences.Changes.Count();
        // </snippet>
        if (count != 2 || original.Hours != new HourRange(9, 17))
            throw new InvalidOperationException("Expected two differences and an intact original.");
        output?.WriteLine($"Changes: {count}, warning: {edit.Problems.Single().Code}");

        // <snippet editCommit>
        var calls = 0;
        Task<Appointment?> Save(Appointment value, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            calls++;
            return Task.FromResult<Appointment?>(calls == 1 ? null : value);
        }

        bool blocked = !await edit.CommitAsync(Save);
        // </snippet>
        if (!blocked || calls != 0 || !edit.HasChanges)
            throw new InvalidOperationException("A warning should require confirmation.");
        // <snippet editConfirmed>
        bool accepted = await edit.CommitConfirmedAsync(Save);
        bool pending = edit.HasPendingChanges;
        bool retried = await edit.CommitConfirmedAsync(Save);
        // </snippet>
        if (accepted || !pending || !retried || calls != 2 || edit.HasChanges || edit.CanUndo ||
            edit.Original != changed || original.Hours.Start != 9)
            throw new InvalidOperationException("The retry should advance the baseline exactly once.");
        output?.WriteLine($"Accepted: {accepted}, retry: {retried}, calls: {calls}");

        await CheckCommit(original);
        await CheckExternal(original);
        CheckTargets();
        CheckViews(output);
        CheckSearch(output);
        CheckUnits();
    }

    private static async Task CheckCommit(Appointment original)
    {
        var session = Appointment.StructureSchema.BeginEdit(original);
        if (!session.TryBuild(out var initial, out _) || !ReferenceEquals(initial, original) ||
            await session.CommitAsync(UnexpectedSave) || await session.CommitConfirmedAsync(UnexpectedSave))
            throw new InvalidOperationException("An unchanged draft should return the original without saving.");

        session.Fields.Hours.Start.Set(11);
        var accepted = new Appointment(new HourRange(12, 17));
        if (!session.TryBuild(out var preview, out _) || preview.Hours != new HourRange(11, 17) ||
            session.Problems.Count != 0 || !ReferenceEquals(session.Original, original) ||
            !await session.CommitAsync((candidate, _) => Task.FromResult<Appointment?>(
                candidate == preview ? accepted : null)) ||
            !ReferenceEquals(session.Original, accepted) || session.HasChanges)
            throw new InvalidOperationException("The accepted snapshot should become the baseline, including corrections.");
    }

    private static async Task CheckExternal(Appointment original)
    {
        // <snippet editCheck>
        var session = Appointment.StructureSchema.BeginEdit(original);
        session.ValidateWith(f => f.Hours.Start.TryGetInputValue(out var hour) && hour < 8
            ? [f.Hours.Start.Problem("Opens at 8.")] : []);
        session.ValidateWithAsync((value, token) =>
            Task.FromResult<IReadOnlyList<EditProblem>>(
                value.Hours.Start == 10 ? [new("", "Already booked.")] : []));
        session.Fields.Hours.Start.Set(10);
        await session.ValidateAsync();
        // </snippet>
        if (session.AsyncState != EditCheckState.Completed ||
            session.Problems is not [{ Target: "", Message: "Already booked." }] ||
            await session.CommitConfirmedAsync(UnexpectedSave))
            throw new InvalidOperationException("A completed check may report errors.");
        session.Fields.Hours.Start.Set(7);
        await session.ValidateAsync();
        if (session.AsyncState != EditCheckState.Required ||
            session.Problems is not [{ Message: "Opens at 8." }])
            throw new InvalidOperationException("A change must invalidate the old check.");

        // <snippet editExternal>
        session.Fields.Hours.Start.Set(11);
        await session.ValidateAsync();
        var latest = new Appointment(new HourRange(8, 16));
        session.ObserveExternal(latest);
        var localStart = session.Fields.Hours.Start.Value;
        // </snippet>
        if (session.ExternalUpdate != latest || localStart != 11 || session.AsyncState != EditCheckState.Required ||
            await session.CommitAsync(UnexpectedSave) || await session.CommitConfirmedAsync(UnexpectedSave))
            throw new InvalidOperationException("A conflict must block the save.");
        if (!session.ReloadExternal() || session.HasChanges || session.Original != latest)
            throw new InvalidOperationException("Only an explicit reload should discard local edits.");
    }

    private static void CheckTargets()
    {
        // <snippet targetEdit>
        var pool = new Pool(7, [new(41, 5), new(9, 3)]);
        var edit = Pool.StructureSchema.BeginEdit(pool);
        var table = StructurePath.Root.AppendMember(nameof(Pool.Queues));
        var capacity = StructurePath.Root.AppendMember(nameof(Pool.Capacity));
        edit.ValidateWith(fields =>
        {
            if (!fields.Capacity.TryGetInputValue(out var limit)) return [];
            var rows = fields.Queues;
            var keys = rows.Keys();
            long total = 0;
            foreach (var key in keys)
            {
                if (!rows.ByKey(key).Slots.TryGetInputValue(out var slots)) return [];
                total += slots;
            }
            if (total <= limit) return [];
            var targets = keys.Count == 0
                ? EditTargets.At(capacity)
                : EditTargets.Rows(table, keys, nameof(QueueLimit.Slots), related: capacity);
            return targets.Problems(fields, "Total", $"The queues need {total} slots.");
        });
        var problems = edit.Problems;
        // </snippet>
        var rows = edit.Fields.Queues;
        if (!problems.Select(p => p.Target).SequenceEqual([
                edit.Fields.Capacity.Problem("").Target,
                rows.ByKey(41).Slots.Problem("").Target,
                rows.ByKey(9).Slots.Problem("").Target]) ||
            problems.Any(p => p.Code != "Total" || p.Message != "The queues need 8 slots."))
            throw new InvalidOperationException("One overrun should identify all three fields.");

        var single = EditTargets.At(capacity);
        if (single.Count != 1 || !single[0].Equals(capacity) ||
            single.Problems(edit.Fields, "Limit", "Check capacity.").Single().Target != problems[0].Target)
            throw new InvalidOperationException("The same capacity path should identify the same field.");

        var first = rows.ByKey(41).Slots;
        first.SetInput("-", text => (int.TryParse(text, out var n), n));
        if (!edit.HasInvalidInput || edit.Problems.Count != 0)
            throw new InvalidOperationException("Defer the sum until every input converts.");
        first.Set(5);

        // <snippet editCheckpoint>
        var before = edit.CaptureCheckpoint();
        var capacityField = edit.Fields.Capacity;
        capacityField.Set(8);
        bool onlyCapacity = edit.GetSingleChangedFieldId(before) == capacityField.Id;
        // </snippet>
        if (!onlyCapacity || edit.Problems.Count != 0)
            throw new InvalidOperationException("Raising capacity alone should clear all three diagnostics.");
        first.Set(6);
        if (edit.GetSingleChangedFieldId(before) != null)
            throw new InvalidOperationException("Two edits cannot be attributed to a single field.");
    }

    private static void CheckUnits()
    {
        // <snippet unitEdit>
        var edit = TimerReading.StructureSchema.BeginEdit(new TimerReading(1500));
        var ms = edit.Fields.Milliseconds;
        var units = new EditConversions().Add(ms, "s",
            value => value / 1000m,
            seconds => checked((int)(seconds * 1000m)),
            (seconds, culture) => seconds.ToString("0.###", culture));
        var cell = units.Bind(ms, () => new(EditMode.Editable),
            System.Globalization.CultureInfo.InvariantCulture);
        var shown = cell.Text;
        var accepted = cell.Input("2.25");
        // </snippet>
        if (shown != "1.5" || !accepted || ms.Value != 2250 || edit.Original.Milliseconds != 1500 ||
            cell.Input("0.0005") || ms.Value != 2250 || ms.InputError != EditInputError.Inexact ||
            ms.InvalidUnit != "s" || edit.TryBuild(out _, out _))
            throw new InvalidOperationException("Only exact milliseconds can reach storage.");
    }

    private static void CheckSearch(TextWriter? output)
    {
        var (before, _) = Review.Inputs();
        // <snippet searchRoutes>
        var edit = Service.StructureSchema.BeginEdit(before);
        var view = edit.RowView(f => f.Routes);
        var route = Service.StructureFields.Routes.All();
        var id = edit.FieldId(route.Id);
        var path = edit.FieldId(route.Path);
        var timeout = edit.FieldId(route.Policy.TimeoutMs);
        view.Project(edit.Fields.Routes);
        bool accepted = view.Search("STAT", id, path);
        var found = view.Rows();
        bool filtered = view.Filter(timeout, ">=1000");
        var both = view.Rows();
        bool replaced = view.Search("500", timeout);
        string retained = view.SearchText;
        view.Search(null);
        var remaining = view.Rows();
        // </snippet>
        if (!accepted || found is not [{ Key: "health" }] || !filtered || both.Count != 0 ||
            replaced || retained != "STAT" || view.SearchText != "" || remaining is not [{ Key: "pay" }] ||
            edit.HasChanges)
            throw new InvalidOperationException("Search across text columns and keep the timeout filter.");
        output?.WriteLine($"Search: {found[0].Key}, with filter: {both.Count}, filter only: {remaining[0].Key}");
    }

    private static void CheckViews(TextWriter? output)
    {
        var (before, _) = Basic.Inputs(false);
        // <snippet editViews>
        var editor = Data.StructureSchema.Editor();
        var session = editor.Begin(before);
        var view = session.RowView(f => f.Items, row => row.Position.X.Value,
            descending: true, filter: row => row.Position.X.Value > 0);
        var top = view.Rows()[0];
        var rows = session.Fields.Items;
        var firstKey = rows.Keys()[0];
        // </snippet>
        if (top.Key != "B" || firstKey != "A" || view.Project(rows)?[0].Key != "B" ||
            editor.Schema.Compare(before, session.Original).Changes.Any())
            throw new InvalidOperationException("A query must preserve storage order.");

        // <snippet headerQuery>
        var x = session.FieldId(Data.StructureFields.Items.All().Position.X);
        view.Sort(x, descending: false);
        bool appliedFilter = view.Filter(x, ">=15");
        var selected = view.Rows();
        view.Clear();
        // </snippet>
        if (!appliedFilter || selected.Count != 1 || selected[0].Key != "B" ||
            view.Rows().Count != 2 || session.HasChanges)
            throw new InvalidOperationException("Filter all matching rows without editing them.");

        // <snippet multipleValues>
        bool matchedAny = view.FilterAny(x, ["10", "30"]);
        var accepted = view.FilterValues(x);
        var visible = view.Rows();
        view.FilterAny(x, []);
        // </snippet>
        if (!matchedAny || !accepted.SequenceEqual(["10", "30"]) || visible.Count != 1 ||
            visible[0].Key != "A" || view.Rows().Count != 2 || session.HasChanges)
            throw new InvalidOperationException("Keep accepted values even if they currently have no matches.");

        // <snippet gridSummary>
        var permitted = new HashSet<string> { "A", "B" };
        var choices = new HashSet<int> { 10, 20 };
        var candidates = view.Rows().Where(r => permitted.Contains(r.Key))
            .GroupBy(r => r.Fields.Position.X.Value)
            .Select(g => (X: g.Key, Count: g.Count())).ToArray();
        var matches = candidates.Where(c => choices.Contains(c.X)).ToArray();
        int count = matches.Sum(c => c.Count);
        long total = matches.Sum(c => (long)c.X * c.Count);
        double? average = count == 0 ? null : (double)total / count;
        // </snippet>
        if (!candidates.SequenceEqual([(20, 1), (10, 1)]) || count != 2 || total != 30 || average != 15)
            throw new InvalidOperationException("Summarize all permitted matches before paging.");

        // <snippet gridAdapter>
        var grid = session.RowView(f => f.Items);
        bool Restore(string columnId, string condition)
        {
            grid.Clear();
            grid.Project(rows, access: _ => new(EditMode.ReadOnly),
                include: permitted.Contains, culture: System.Globalization.CultureInfo.InvariantCulture);
            if (!grid.CanQuery(columnId) || !grid.Filter(columnId, condition)) return false;
            grid.Sort(columnId, descending: true);
            return true;
        }
        // </snippet>
        permitted.Remove("B");
        if (Restore("missing", ">=10") || Restore(x, "bad") || !Restore(x, ">=10") ||
            grid.Project(rows, include: permitted.Contains) is not [{ Key: "A" }] || session.HasChanges)
            throw new InvalidOperationException("Recheck columns and row access before restoring a grid.");

        // <snippet editAccess>
        var access = new EditAccess(EditMode.Editable);
        var cell = top.Fields.Position.X.Bind(
            () => access, n => n.ToString(),
            text => (int.TryParse(text, out var n), n));
        var range = new EditRange([[cell]]);
        var copied = range.Copy();
        var applied = session.Paste(range, "5");
        access = new EditAccess(EditMode.ReadOnly, AllowCopy: false);
        session.Refresh();
        var canCopy = cell.Access.CanCopy;
        var denied = session.Paste(range, "10");
        // </snippet>
        if (copied != "20" || applied != PasteResult.Applied || canCopy || denied != PasteResult.Denied ||
            range.Copy() != null || cell.Input("30") || cell.Text != "5" ||
            !cell.IsChanged || cell.IsInvalid || view.Rows()[0].Key != "A" ||
            rows.PendingRows().Single().Key != "B" || rows.Changes().Count != 0)
            throw new InvalidOperationException("Permissions or live row identity changed.");
        output?.WriteLine($"First row: {top.Key} -> {view.Rows()[0].Key}, B.X: {cell.Text}");

        // <snippet editColumn>
        var point = Data.StructureFields.Items.All().Position;
        var xId = session.FieldId(point.X);
        var column = session.GroupColumn(point.Source, text => text(point.X) ?? "—");
        string Summary() => column.Format(id => id == xId ? cell : null);
        // </snippet>
        if (Summary() != "—" || xId != top.Fields.Position.X.Id)
            throw new InvalidOperationException("A summary must respect copy permissions.");
        access = new EditAccess(EditMode.ReadOnly);
        session.Refresh();
        if (Summary() != "5") throw new InvalidOperationException("Expected the permitted summary.");

        // <snippet editRows>
        rows.Add(new Item("C", new Point(30, 3)));
        rows.Remove("A");
        var structural = rows.Changes();
        rows.Revert("A");
        rows.RevertAll();
        // </snippet>
        if (structural is not [{ Key: "A", Operation: RowOperation.Removed, Before: 0, After: null },
            { Key: "C", Operation: RowOperation.Added, Before: null, After: 1 }] || session.HasChanges)
            throw new InvalidOperationException("Adding and removing rows must be reversible.");

        // <snippet editObserve>
        var preview = view.Rows()[0].Key;
        void OnChanged(object? sender, EventArgs e) => preview = view.Rows()[0].Key;
        session.Changed += OnChanged;
        try
        {
            rows.ByKey("A").Position.X.Set(25);
        }
        finally
        {
            session.Changed -= OnChanged;
        }
        // </snippet>
        if (preview != "A") throw new InvalidOperationException("Refresh the second view.");
        session.Revert();
        if (preview != "A" || view.Rows()[0].Key != "B")
            throw new InvalidOperationException("The detached observer must retain its last result.");
    }
}
#endif
