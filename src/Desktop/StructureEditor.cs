using System.Globalization;
using Immutive.StructuralView.Editing;
using Immutive.StructuralView.Inputs;

#if WINFORMS
namespace Immutive.StructuralView.WinForms;
#else
namespace Immutive.StructuralView.Wpf;
#endif

/// <summary>Native session view. Create, update and dispose on the owning UI thread.</summary>
public sealed partial class StructureEditor
{
    private Action? unsubscribe;
    private bool updating;
    private string? writing;
    private readonly List<Line> lines = [];

    /// <summary>Bind a form on its UI thread with separate formatting, language and EditorLabels.* overrides. Dispose the view when finished.</summary>
    public static StructureEditor Create<T, F>(EditSession<T, F> session,
        Func<EditMember, EditAccess>? access = null, CultureInfo? culture = null,
        StructureLabels? labels = null, CultureInfo? language = null, EditConversions? conversions = null)
        where T : class where F : IEditFields
    {
        ArgumentNullException.ThrowIfNull(session);
        var view = new StructureEditor();
        culture ??= CultureInfo.CurrentCulture;
        var ui = new EditorText(language ?? culture, labels);
        void RefreshView(object? sender, EventArgs args)
        {
            var visitor = new Visitor(access, culture, ui, session.IsSaving, new(session.Problems), conversions: conversions);
            session.Fields.Visit(visitor);
            view.Render(visitor.Items);
            view.ShowSummary(visitor.Summary(session.HasInvalidInput));
        }
        RefreshView(null, EventArgs.Empty);
        session.Changed += RefreshView;
        view.unsubscribe = () => session.Changed -= RefreshView;
        return view;
    }

    /// <summary>Route a current diagnostic to a visible field. Hidden and disabled fields are skipped.</summary>
    public bool TryReveal(EditProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        if (updating || unsubscribe == null) return false;
        var line = lines.FirstOrDefault(l => l.Entry.Matches(problem));
        if (line == null) return false;
        line.Reveal();
        return true;
    }

    private void Detach()
    {
        unsubscribe?.Invoke();
        unsubscribe = null;
    }

    internal static StructureEditor Detail() => new() { unsubscribe = () => { } };

    internal void Render(List<Entry> items)
    {
        updating = true;
        try
        {
            if (!lines.Select(x => (x.Entry.Address, x.Entry.Group)).SequenceEqual(items.Select(x => (x.Address, x.Group))))
            {
                lines.Clear();
                foreach (var item in items) lines.Add(new(this, item));
                ReplaceLines();
            }
            for (int i = 0; i < items.Count; i++)
            {
                var line = lines[i];
                line.Entry = items[i];
                line.ShowValue(items[i].Address != writing);
            }
        }
        finally { updating = false; }
    }

    // Keep the active spelling (e.g. "1.") while projecting the typed value to other views.
    // 入力中の表記を保ちながら、別の画面には変換済みの値を通知する。
    private void Input(Line line, string text)
    {
        if (updating || unsubscribe == null || !lines.Contains(line) || line.Entry.Cell is not { } cell) return;
        if (!cell.Access.CanEdit) { RenderCurrent(line); return; }
        writing = line.Entry.Address;
        try { cell.Input(text); }
        finally { writing = null; }
    }

    private void RenderCurrent(Line line)
    {
        if (updating || unsubscribe == null || !lines.Contains(line)) return;
        updating = true;
        try { line.ShowValue(true); }
        finally { updating = false; }
    }

    private void Undo(Line line)
    {
        if (unsubscribe != null && lines.Contains(line) && line.Entry.Cell?.Access.CanEdit == true)
            line.Entry.Revert?.Invoke();
    }

    internal sealed record Entry(string Id, string Address, string Group, string Label, string Text, bool Boolean,
        EditCell? Cell, Action? Revert, EditAccess Access, string? Original, string? Error, string Undo)
    {
        internal IEnumerable<EditProblem> Diagnostics { get; init; } = [];
        internal string? Warning { get; init; }
        internal bool Matches(EditProblem problem) =>
            Address == problem.Target && Diagnostics.Contains(problem) && Access.Focusable &&
            (Cell?.Access ?? DisplayAccess?.Invoke())?.Focusable == true;
        internal bool TextValue { get; init; }
        internal Func<EditAccess>? DisplayAccess { get; init; }
        internal object? DetailState { get; init; }
        internal List<Entry>? Children { get; init; }
        internal TableData? Table { get; init; }
        internal bool Contains(EditProblem problem) => Matches(problem) ||
            Children?.Any(item => item.Matches(problem)) == true ||
            Table?.Rows.Any(row => row.Any(item => item.Contains(problem))) == true;
        internal string Caption => Label + (Original == null ? "" : " ✎") +
            (Error == null ? "" : " !") + (Warning == null ? "" : " ⚠");
        internal string DiagnosticsText => Error == null ? Warning ?? "" : Warning == null ? Error : Error + " · " + Warning;
        internal string Detail => Error == null && Warning == null ? Original ?? "" :
            string.Join(" · ", new[] { Original, Error, Warning }.Where(s => s != null));
        internal string Hint => Children != null || Table != null || (Error == null && Warning == null) ? Detail :
            string.Join(" · ", new[] { Original, Error == null ? null : "! " + Error,
                Warning == null ? null : "⚠ " + Warning }.Where(s => s != null));
    }

    internal sealed class TableData
    {
        internal List<string?> Headings { get; } = [];
        internal List<object> Keys { get; } = [];
        internal bool Projected { get; set; }
        internal List<Entry[]> Rows { get; } = [];
    }

    internal sealed class Visitor(Func<EditMember, EditAccess>? access, CultureInfo culture,
        EditorText ui, bool saving, EditorIssues issues, string? tableId = null,
        IReadOnlyDictionary<string, Func<Func<string, EditCell?>, string>>? summaries = null, EditRowView? view = null,
        EditConversions? conversions = null) : IEditVisitor
    {
        internal List<Entry> Items { get; } = [];
        internal TableData Grid { get; } = new();
        private bool collecting;
        internal string? Summary(bool invalidInput)
        {
            bool restricted = issues.Restricted || (invalidInput && !Items.Any(item => item.Cell?.IsInvalid == true));
            if (!issues.Global.Any()) return restricted ? ui.Restricted : null;
            var messages = issues.Global.Select(p => p.GetMessage(ui.Language));
            return string.Join(" · ", restricted ? messages.Append(ui.Restricted) : messages);
        }

        private string group = "";
        private Func<EditAccess> parent = () => new(EditMode.Editable);
        private EditAccess Access(EditMember m) => access?.Invoke(m) ?? new(EditMode.Editable);
        private string Path(string name) => group.Length == 0 ? name : group + " / " + name;

        public void Field<V>(EditMember m, EditField<V> field, bool nullable)
        {
            if (tableId != null && !collecting) return;
            var ancestor = parent;
            EditAccess Policy() => ancestor().Restrict(Access(m)).Restrict(new(saving ? EditMode.Disabled : EditMode.Editable));
            var cell = conversions == null ? EditConversions.Standard(field, Policy, culture)
                : conversions.Bind(field, m.Id, Policy, culture);
            var rule = cell.Access;
            if (!rule.Visible) return;
            var diagnostics = issues.AtVisibleField(m.Address);
            var error = EditorIssues.Describe(diagnostics, ui.Language);
            if (field.InvalidUnit is { } unit) error = ui.Conversion(field.InputError, unit, error);
            if (cell.IsInvalid) error = error == null ? ui.InvalidInput : ui.InvalidInput + " · " + error;
            string label = m.Label(ui.Language);
            string? before = cell.IsChanged ? ui.OriginalPrefix + (cell.Unit == null ? "" : label + " ") +
                (field.OriginalValue is null ? "null" : Scalar<V>.Format(field.OriginalValue, culture)) : null;
            if (cell.Unit != null) label += $" ({cell.Unit})";
            Items.Add(new(m.Id, m.Address, group, label, cell.Text!, cell.Unit == null && typeof(V) == typeof(bool),
                cell, field.Revert, rule, before, error, ui.Restore)
                { Diagnostics = diagnostics, Warning = EditorIssues.Describe(diagnostics, ui.Language, warnings: true),
                  TextValue = cell.IsText, DetailState = insideGroup ? (field.Value, field.InvalidText) : null });
        }

        public void Display<V>(EditMember m, Func<V> read)
        {
            if (tableId != null && !collecting) return;
            var ancestor = parent;
            EditAccess Policy() => ancestor().Restrict(Access(m)).Restrict(new(EditMode.ReadOnly));
            var rule = Policy();
            if (!rule.Visible) return;
            string text;
            try { text = Scalar<V>.Format(read(), culture); }
            catch (ArgumentException) { text = "—"; }
            var diagnostics = issues.AtVisibleField(m.Address);
            Items.Add(new(m.Id, m.Address, group, m.Label(ui.Language), text, false, null, null, rule, null,
                EditorIssues.Describe(diagnostics, ui.Language), "")
                { Diagnostics = diagnostics, Warning = EditorIssues.Describe(diagnostics, ui.Language, warnings: true),
                  TextValue = typeof(V) == typeof(string), DisplayAccess = Policy });
        }

        public void Group(EditMember m, IEditFields fields)
        {
            if (!collecting || insideGroup) { Visit(m, m.Label(ui.Language), fields); return; }
            if (summaries == null || !summaries.TryGetValue(m.Id, out var format))
            {
                if (view == null) throw new NotSupportedException("Configure each group in the row as a column.");
                // A view exposes leaves under translated group headings unless a summary was requested.
                Visit(m, m.Label(ui.Language), fields);
                return;
            }
            var policy = parent().Restrict(Access(m));
            if (!policy.Visible) return;
            int first = Items.Count;
            insideGroup = true;
            Visit(m, m.Label(ui.Language), fields);
            insideGroup = false;
            // Repeats retain their own column and enclosing access rules, never a flattened detail.
            // グループ配下の繰り返しは親の権限を引き継いだ独立の列として残す。
            var contents = Items.GetRange(first, Items.Count - first);
            var children = contents.FindAll(item => item.Table == null);
            if (children.Count == 0) return;
            Items.RemoveRange(first, contents.Count);
            Items.AddRange(contents.Where(item => item.Table != null));
            var text = format(id => children.FirstOrDefault(c => c.Id == id)?.Cell);
            var (changes, issues, caution) = StateSummary(children);
            string caption = string.IsNullOrEmpty(text) ? m.Label(ui.Language) : text;
            Items.Add(new(m.Id, m.Address, group, m.Label(ui.Language),
                $"{caption} ↗ {changes} {issues} {caution}".TrimEnd(), false, null, null,
                saving ? new(EditMode.Disabled) : policy, changes, issues, "") { Children = children, Warning = caution });
        }

        private static (string? Changes, string? Errors, string? Warnings) StateSummary(IEnumerable<Entry> entries)
        {
            int changes = 0, errors = 0, warnings = 0;
            foreach (var entry in entries)
            {
                if (entry.Original != null) changes++;
                if (entry.Error != null) errors++;
                if (entry.Warning != null) warnings++;
            }
            return (changes == 0 ? null : $"✎ {changes}", errors == 0 ? null : $"! {errors}",
                warnings == 0 ? null : $"⚠ {warnings}");
        }

        private bool insideGroup;

        private void Visit(EditMember m, string name, IEditFields fields)
        {
            var ancestor = parent;
            var previous = group;
            parent = () => ancestor().Restrict(Access(m));
            if (name.Length != 0)
                group = collecting && !insideGroup && view != null && group.Length > 0 ? group + "\n" + name : Path(name);
            fields.Visit(this);
            group = previous;
            parent = ancestor;
        }

        public void Table<K, T, F>(EditMember m, EditRows<K, T, F> rows, bool scalarRows)
            where K : notnull where F : IEditFields
        {
            if (tableId != null)
            {
                if (collecting)
                {
                    var rule = parent().Restrict(Access(m));
                    if (!rule.Visible) return;
                    // This repeat is bound to one concrete parent row. Only the outer table uses the view query.
                    // 外側の抽出条件は子表には適用しない。親行に結び付いた繰り返しをそのまま訪問する。
                    var child = new Visitor(access, culture, ui, saving, issues, m.Id, summaries, conversions: conversions) { parent = parent };
                    child.Table(m, rows, scalarRows);
                    var (changed, invalid, caution) = StateSummary(child.Grid.Rows.SelectMany(row => row));
                    string title = Path(m.Label(ui.Language));
                    Items.Add(new(m.Id, m.Address, group, title,
                        $"{title} ({child.Grid.Rows.Count}) ▾ {changed} {invalid} {caution}".TrimEnd(), false, null, null,
                        saving || child.Grid.Rows.Count == 0 ? new(EditMode.Disabled) : rule, changed, invalid, "")
                        { Table = child.Grid, Warning = caution });
                    return;
                }
                if (tableId != m.Id) return;
                var container = parent().Restrict(Access(m));
                if (!container.Visible) return;
                collecting = true;
                Grid.Projected = view != null;
                var order = view == null ? rows.Keys().Select(k => (k, (string?)null))
                    : view.Project(rows, access == null ? null : member => container.Restrict(Access(member)), culture: culture)
                        ?? throw new ArgumentException("View belongs to another table.");
                foreach (var (key, heading) in order)
                {
                    Visit(m, "", rows.ByKey(key));
                    if (Items.Count != 0)
                    {
                        Grid.Rows.Add(Items.ToArray());
                        if (view != null) Grid.Keys.Add(key);
                        Grid.Headings.Add(heading ?? (rows.Positional ? rows.Caption(key) : null));
                    }
                    Items.Clear();
                }
                collecting = false;
                return;
            }
            var policy = parent().Restrict(Access(m));
            if (!policy.Visible) return;
            bool complete = rows.Positional && rows.Count > 0 && policy.CanCopy && issues.NeedsListCheck(m.Address);
            int position = 0;
            foreach (var key in rows.Keys())
            {
                int before = Items.Count;
                position++;
                // Captions are another projection of the key. An inaccessible key must not leak here.
                bool mayShow = rows.Positional || rows.KeyMember(key) is { } member && policy.Restrict(Access(member)).CanCopy;
                string caption = mayShow ? rows.Caption(key) : $"{ui.Row} {position}";
                Visit(m, $"{m.Label(ui.Language)} [{caption}]", rows.ByKey(key));
                if (complete && (Items.Count != before + 1 || Items[^1].Cell?.Access.CanCopy != true))
                    complete = false;
            }
            if (complete) issues.AtVisibleList(m.Address);
        }
    }
}
