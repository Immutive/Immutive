using System.ComponentModel;

namespace Immutive.StructuralView.Editing;

/// <summary>A diagnostic addressed to a draft member, or to the session when Target is empty.</summary>
public sealed record EditProblem(string Target, string Message, bool Warning = false)
{
    /// <summary>Stable identifier for translating a declared rule. Manual diagnostics may omit it.</summary>
    public string? Code { get; init; }
    internal ValidationText? Text { get; init; }

    /// <summary>Use this view's language, falling back to the original diagnostic.</summary>
    public string GetMessage(System.Globalization.CultureInfo language) => Text?.Read(language) ?? Message;
}

/// <summary>An opaque point in one draft. It retains neither the editor nor the model.</summary>
public readonly struct EditCheckpoint
{
    internal EditCheckpoint(EditTracking tracking, long revision) => (Tracking, Revision) = (tracking, revision);
    internal EditTracking? Tracking { get; }
    internal long Revision { get; }
}

/// <summary>One serialized writer. Observers run on the notifying thread and own their subscriptions.</summary>
public partial class EditSession<T, TFields> where T : class
{
    private readonly DefinitionContext context;
    private readonly StructureSchema<T> schema;
    private Func<bool, EditValidation<T>>? readValidation;
    private Dictionary<string, HashSet<int>>? cleanRows;
    private RuleCache? previewRules;
    private Action<EditValidation<T>, T>? completeValidation;
    private (Draft Draft, long Revision, EditValidation<T> Result)? completed;
    private readonly Func<EditScope<T>, TFields> fields;
    private readonly Func<EditScope<T>, T> build;
    private Draft draft;
    private Func<TFields, IEnumerable<EditProblem>>? validate;
    private EditScope<T> Root => new(Original, new Cursor(draft, new([])));

    /// <summary>Create a session from its schema, definition, original model and reconstruction functions.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public EditSession(StructureSchema<T> schema, StructureSchema<T> definition, T original,
        Func<EditScope<T>, TFields> fields, Func<EditScope<T>, T> build)
    {
        ArgumentNullException.ThrowIfNull(original);
        definition.Context.RequireFamily(schema.Context);
        if (schema.PreparedSelection != null) throw new ArgumentException("Editing requires a full schema.", nameof(schema));
        this.schema = schema;
        context = schema.Context;
        this.fields = fields;
        this.build = build;
        Original = original;
        draft = new(context, Edited);
    }

    /// <summary>Identify a repeat outside other collections, with the same schema checks as field binding.</summary>
    public string RepeatId<V>(StructureRepeat<T, V> repeat)
    {
        ArgumentNullException.ThrowIfNull(repeat);
        var id = repeat.Validate(context).Reference.FieldId.Value;
        if (repeat.OuterSelectors.Length != 0)
            throw new ArgumentException("Select a table outside other collections.", nameof(repeat));
        return id;
    }

    /// <summary>Filter in storage order, then group by first occurrence. Use only permitted data in labels.</summary>
    public EditRowView<K, R> RowView<K, V, R>(Func<TFields, EditRows<K, V, R>> table,
        Func<R, bool>? filter = null, Func<R, string?>? group = null) where K : notnull =>
        RowView<K, V, R, int>(table, null, false, filter, group);

    /// <summary>Evaluate the sort key once per match and keep storage order for ties.</summary>
    public EditRowView<K, R> RowView<K, V, R, S>(Func<TFields, EditRows<K, V, R>> table,
        Func<R, S>? orderBy, bool descending, Func<R, bool>? filter = null,
        Func<R, string?>? group = null, IComparer<S>? comparer = null) where K : notnull
    {
        ArgumentNullException.ThrowIfNull(table);
        return new(() => table(Fields).Source, Query)
        { StorageOrder = orderBy == null && filter == null && group == null };

        IEnumerable<(K, R, string?)> Query(IEnumerable<(K Key, R Fields)>? boundRows)
        {
            var result = boundRows ?? table(Fields).ViewRows();
            if (filter != null) result = result.Where(r => filter(r.Fields));
            if (orderBy != null)
                result = descending ? result.OrderByDescending(r => orderBy(r.Fields), comparer)
                                    : result.OrderBy(r => orderBy(r.Fields), comparer);
            var labeled = result.Select(r => (r.Key, r.Fields, Group: group?.Invoke(r.Fields)));
            return group == null ? labeled : labeled.GroupBy(r => r.Group).SelectMany(g => g);
        }
    }

    /// <summary>Describe a group shown as one table column with its own detail editor.</summary>
    public EditGroupColumn<T> GroupColumn<V>(StructureGroup<T, V> group,
        Func<Func<StructureSelection<T>, string?>, string> summarize)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(summarize);
        var placement = group.Placement;
        placement.Validate(context);
        if (!placement.HasElementSelectors || !placement.SelectsAll)
            throw new ArgumentException("Select a group through All() on its table.", nameof(group));
        var definition = context;
        return new(definition.Find(placement.Prefix).Reference.FieldId.Value,
            field => Identify(definition, field), summarize);
    }

    /// <summary>Resolve the schema identifier for a field selection.</summary>
    public string FieldId(StructureSelection<T> selection) => Identify(context, selection);

    private static string Identify(DefinitionContext context, StructureSelection<T> selection)
    {
        var bound = selection.Bind(context);
        if (bound.ElementSelectors.Any(s => !s.SelectsAll))
            throw new ArgumentException("Use All() for a column definition.", nameof(selection));
        return bound.Reference.FieldId.Value;
    }

    /// <summary>Most recently accepted immutable snapshot.</summary>
    public T Original { get; private set; }
    /// <summary>Typed access to the current draft.</summary>
    public TFields Fields => fields(Root);
    /// <summary>Mark the current draft. Returns an unusable checkpoint during a batch, save, pending external update or input conversion error.</summary>
    public EditCheckpoint CaptureCheckpoint()
    {
        if (draft.Batching || draft.Saving || ExternalUpdate != null) return default;
        // Failed conversions and structural edits end tracking. Only the first capture
        // after such a boundary needs to check the sparse draft for unconverted input.
        if (draft.Tracking == null)
        {
            if (HasInvalidInput) return default;
            draft.Tracking = new();
        }
        return new(draft.Tracking, draft.Revision);
    }

    /// <summary>Return the schema field ID after exactly one field edit since the checkpoint, or null if unknown. The ID identifies a column across rows.</summary>
    public string? GetSingleChangedFieldId(EditCheckpoint since) =>
        draft.Tracking is { } current && current == since.Tracking && draft.Revision == since.Revision + 1
            ? current.FieldId : null;

    /// <summary>Whether the draft contains pending changes.</summary>
    public bool HasChanges => draft.Root?.Changed == true;
    /// <summary>Whether any input text still needs conversion.</summary>
    public bool HasInvalidInput => draft.Root?.HasErrors == true;
    /// <summary>Whether a typed change or unconverted input would be lost by discarding this draft. Check saving and external updates separately.</summary>
    public bool HasPendingChanges => HasChanges || HasInvalidInput;
    /// <summary>Whether a commit is in progress.</summary>
    public bool IsSaving => draft.Saving;
    /// <summary>Raised synchronously on the thread changing session state.</summary>
    public event EventHandler? Changed;
    private void Notify()
    {
        // An awaited check can resume inline during a batch. Publish only its final draft.
        // 検査の継続が一括編集中に同期実行されても、途中の下書きは通知しない。
        if (draft.Batching)
        {
            draft.BatchNotify = true;
            return;
        }
        if (completed is { } last && (last.Draft != draft || last.Revision != draft.Revision)) completed = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Discard changes to the current draft.</summary>
    public void Revert() => Root.Revert();

    private EditValidation<T>? CurrentValidation =>
        completed is { } last && last.Draft == draft && last.Revision == draft.Revision
            ? last.Result : readValidation?.Invoke(true);

    /// <summary>Declared rules for this draft. Instance errors are available after a build during commit.</summary>
    public StructureValidationResult? Validation => CurrentValidation?.Result;

    /// <summary>Current declared, manual and asynchronous diagnostics. Check HasInvalidInput separately.</summary>
    public IReadOnlyList<EditProblem> Problems => remoteProblems.Length == 0 || draft.Batching
        ? Combine(CurrentValidation) : [.. Combine(CurrentValidation), .. remoteProblems];

    private EditProblem[] Combine(EditValidation<T>? result)
    {
        var manual = validate?.Invoke(Fields);
        return result is null ? manual?.ToArray() ?? [] : [.. result.Problems, .. manual ?? []];
    }

    /// <summary>Run schema validation alongside the application's ValidateWith rules.</summary>
    [System.Diagnostics.CodeAnalysis.RequiresUnreferencedCode("Preserve model members, validation attributes and rule methods.")]
    public void EnableValidation()
    {
        draft.Check(true);
        if (draft.Batching) throw new InvalidOperationException("Finish the batch before enabling validation.");
        if (readValidation != null) return;
        if (Fields is not IEditFields) throw new NotSupportedException("Validation requires visitable edit fields.");
        InvalidateCheck();
        cleanRows = new();
        previewRules = new();
        readValidation = preview =>
        {
            var result = new EditValidation<T>(schema, preview ? cleanRows : null, preview ? previewRules : null);
            result.Read((IEditFields)(object)Fields!);
            return result;
        };
        completeValidation = static (result, candidate) => result.Complete(candidate);
        Notify();
    }

    /// <summary>Register application rules that run alongside declared validation.</summary>
    public void ValidateWith(Func<TFields, IEnumerable<EditProblem>> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        draft.Check(true);
        if (draft.Batching) throw new InvalidOperationException("Finish the batch before replacing rules.");
        InvalidateCheck();
        validate = rules;
        Notify();
    }

    /// <summary>Reevaluate dependent view state after external conditions change.</summary>
    public void Refresh()
    {
        completed = null;
        cleanRows?.Clear();
        previewRules?.Clear();
        draft.Advance();
        InvalidateCheck();
        Notify();
    }

    /// <summary>Apply a rectangular paste atomically or leave the draft unchanged.</summary>
    public PasteResult Paste(EditRange range, string text, Func<Exception, bool>? expected = null)
    {
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(text);
        if (IsSaving) return PasteResult.Denied;
        try
        {
            Batch(fields =>
            {
                try { range.Apply(draft, text); }
                catch (StaleEditException) { throw new EditRange.Rejected(PasteResult.Stale); }
                var check = readValidation?.Invoke(false);
                if (Combine(check).Any(p => !p.Warning) || !TryBuild(out var candidate, out _, expected))
                    throw new EditRange.Rejected(PasteResult.Invalid);
                if (check != null) completeValidation!(check, candidate);
                if (check?.Result.IsValid == false)
                    throw new EditRange.Rejected(PasteResult.Invalid);
            });
            return PasteResult.Applied;
        }
        catch (EditRange.Rejected e) { return e.Reason; }
    }

    /// <summary>Coalesce synchronous writes. An exception restores the prior draft.</summary>
    public void Batch(Action<TFields> update)
    {
        ArgumentNullException.ThrowIfNull(update);
        draft.Check(true);
        if (draft.Batching) throw new InvalidOperationException("Nested batches are not supported.");
        var saved = draft.Root?.Copy();
        var revision = draft.Revision;
        draft.BatchEdited = false;
        draft.BatchNotify = false;
        // Even rollback restores a revision that a later edit can reuse.
        draft.Tracking = null;
        draft.Batching = true;
        try { update(Fields); }
        catch
        {
            draft.Root = saved;
            draft.Revision = revision;
            draft.BatchEdited = false;
            throw;
        }
        finally
        {
            // Roll back local edits, never a change in external conditions.
            // 下書きを戻しても、外部条件の変更による再検査は取り消さない。
            draft.Batching = false;
            if (draft.BatchEdited) Edited();
            else if (draft.BatchNotify) Notify();
        }
    }

    /// <summary>Probe construction without saving. This does not establish that validation passed.</summary>
    /// <remarks>Factory invariant failures are returned in error even when draft validation is disabled.</remarks>
    public bool TryBuild(out T candidate, out Exception? error, Func<Exception, bool>? expected = null)
    {
        if (HasInvalidInput)
        {
            candidate = default!;
            error = new FormatException("Resolve invalid inputs before building.");
            return false;
        }
        try
        {
            candidate = HasChanges ? build(Root) : Original;
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is Immutive.Invariants.InvariantException || expected?.Invoke(ex) == true)
        {
            candidate = default!;
            error = ex;
            return false;
        }
    }

    /// <summary>Return true when the save callback supplies an accepted snapshot. Return false if blocked or the callback returns null.</summary>
    public Task<bool> CommitAsync(Func<T, CancellationToken, Task<T?>> save,
        CancellationToken cancellationToken = default) => CommitCore(save, false, cancellationToken);

    /// <summary>Commit after confirming warnings. Errors still block saving.</summary>
    public Task<bool> CommitConfirmedAsync(Func<T, CancellationToken, Task<T?>> save,
        CancellationToken cancellationToken = default) => CommitCore(save, true, cancellationToken);

    private bool RememberFailure(EditValidation<T>? validation, Exception? error)
    {
        if (validation == null || error is not Immutive.Invariants.InvariantException rejected) return false;
        validation.Reject(rejected);
        completed = (draft, draft.Revision, validation);
        return true;
    }

    private bool AsyncCheckReady => AsyncState is EditCheckState.Disabled or EditCheckState.Completed;

    private async Task<bool> CommitCore(Func<T, CancellationToken, Task<T?>> save,
        bool confirmed, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(save);
        draft.Check(true);
        if (draft.Batching) throw new InvalidOperationException("Finish the batch before committing.");
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasChanges || HasInvalidInput || ExternalUpdate != null ||
            !AsyncCheckReady ||
            remoteProblems.Any(p => !p.Warning || !confirmed)) return false;
        draft.Tracking = null;
        draft.Saving = true;
        try
        {
            Notify();
            bool Blocks(EditProblem problem) => !problem.Warning || !confirmed;
            var check = readValidation?.Invoke(false);
            if (check != null && Combine(check).Any(Blocks))
            {
                check.ReleaseInputs();
                completed = (draft, draft.Revision, check);
                return false;
            }
            if (!TryBuild(out var candidate, out var error))
            {
                RememberFailure(check, error);
                return false;
            }
            if (check != null)
            {
                completeValidation!(check, candidate);
                completed = (draft, draft.Revision, check);
                if (check.Problems.Any(Blocks)) return false;
            }
            else if (Problems.Any(Blocks)) return false;
            cancellationToken.ThrowIfCancellationRequested();
            // A synchronous Changed observer can call Refresh when saving starts.
            // 保存開始通知で外部条件が変わり、検査結果が無効になっている場合がある。
            if (!AsyncCheckReady) return false;
            var accepted = await save(candidate, cancellationToken);
            if (accepted is null) return false;
            ReplaceBaseline(accepted);
            return true;
        }
        finally
        {
            draft.Saving = false;
            Notify();
        }
    }
}
