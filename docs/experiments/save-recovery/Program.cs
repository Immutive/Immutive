using BusinessDataManagement;
using ConfigurationEditor;
using Immutive.StructuralView.Editing;
using OrderDraft = BusinessDataManagement.Draft;
using SettingsDraft = ConfigurationEditor.Draft;

await Exercise("order", OrderDraft.StructureSchema.BeginEdit(new OrderDraft("North", [new(1, 1, 5)])),
    f => f.Lines.ByKey(1).Quantity, x => x.Lines.Single().Quantity,
    new OrderDraft("South", [new(1, 1, 6)]), x => x.Customer == "South");
await Exercise("settings", SettingsDraft.StructureSchema.BeginEdit(new SettingsDraft(new(1, 10), [new(1, "Jobs", 5)])),
    f => f.Queues.ByKey(1).Slots, x => x.Queues.Single().Slots,
    new SettingsDraft(new(1, 12), [new(1, "Jobs", 6)]), x => x.Pool.Capacity == 12);

static async Task Exercise<T, F>(string name, EditSession<T, F> edit, Func<F, EditField<int>> field,
    Func<T, int> read, T latest, Func<T, bool> keptRemoteChange) where T : class
{
    var original = edit.Original;
    edit.EnableHistory(8);
    var writes = new List<T>();
    var checks = new List<T>();
    var response = new TaskCompletionSource<IReadOnlyList<EditProblem>>(TaskCreationOptions.RunContinuationsAsynchronously);
    Task<T?> Save(T candidate, CancellationToken token)
    {
        writes.Add(candidate);
        // The first call explicitly refuses without writing. A lost response needs a separate policy.
        return Task.FromResult(writes.Count == 1 ? null : candidate);
    }
    // These examples use a single writer, a known refusal and no validation warnings.
    // Compare invocation counts per attempt. A previous rejection says nothing about the next attempt.
    async Task<string> Attempt()
    {
        int before = writes.Count;
        if (await edit.CommitAsync(Save)) return "saved";
        if (writes.Count != before) return "refused";
        if (edit.HasInvalidInput) return "correct";
        if (edit.ExternalUpdate != null) return "compare";
        if (!edit.HasPendingChanges) return "unchanged";
        if (edit.AsyncState == EditCheckState.Pending) return "wait";
        return "inspect validation";
    }

    void Expect(bool ok, string step)
    {
        if (!ok) throw new InvalidOperationException($"{name} / {step}");
        Console.WriteLine($"{name} / {step} / saves={writes.Count} checks={checks.Count}");
    }

    Expect(await Attempt() == "unchanged" && writes.Count == 0 && !edit.HasPendingChanges &&
        edit.ExternalUpdate == null && ReferenceEquals(edit.Original, original), "unchanged");

    var input = field(edit.Fields);
    input.SetInput("7x", text => (int.TryParse(text, out int value), value));
    Expect(await Attempt() == "correct" && writes.Count == 0 && !edit.HasChanges && edit.HasPendingChanges &&
        edit.HasInvalidInput && input.InvalidText == "7x" && input.Value == 5 &&
        ReferenceEquals(edit.Original, original), "correct input");
    input.Set(7);
    edit.ValidateWithAsync((candidate, token) =>
    {
        checks.Add(candidate);
        return response.Task;
    });
    var pending = edit.ValidateAsync();
    Expect(await Attempt() == "wait" && edit.AsyncState == EditCheckState.Pending &&
        writes.Count == 0 && checks.Count == 1 && read(checks[0]) == 7 &&
        input.InvalidText == null && input.Value == 7 && edit.CanUndo &&
        ReferenceEquals(edit.Original, original), "wait for current check");
    response.SetResult([]);
    await pending;
    Expect(edit.AsyncState == EditCheckState.Completed && edit.Problems.Count == 0, "check complete");

    edit.ObserveExternal(latest);
    Expect(await Attempt() == "compare" && writes.Count == 0 && ReferenceEquals(edit.ExternalUpdate, latest) &&
        ReferenceEquals(edit.Original, original) && input.Value == 7 && read(latest) == 6 &&
        edit.CanUndo && edit.AsyncState == EditCheckState.Required, "compare versions");
    // The user explicitly chooses to keep 7 for key 1 after reviewing 5, 6 and 7.
    int reviewed = input.Value;
    Expect(edit.ReloadExternal() && ReferenceEquals(edit.Original, latest) && !edit.CanUndo &&
        !edit.HasPendingChanges && edit.ExternalUpdate == null, "accept new baseline");
    field(edit.Fields).Set(reviewed);
    Expect(await Attempt() == "inspect validation" && writes.Count == 0 && checks.Count == 1 &&
        edit.AsyncState == EditCheckState.Required, "recheck the rebased draft");
    await edit.ValidateAsync();
    Expect(await Attempt() == "refused" && writes.Count == 1 && checks.Count == 2 &&
        keptRemoteChange(writes[0]) && read(writes[0]) == 7 && read(edit.Original) == 6 &&
        field(edit.Fields).Value == 7 && edit.HasChanges && edit.CanUndo &&
        edit.AsyncState == EditCheckState.Completed, "confirmed refusal");
    Expect(await Attempt() == "saved" && writes.Count == 2 && checks.Count == 2 &&
        ReferenceEquals(edit.Original, writes[1]) && keptRemoteChange(edit.Original) &&
        read(edit.Original) == 7 && read(original) == 5 && read(latest) == 6 &&
        !edit.HasPendingChanges && !edit.CanUndo, "retry after refusal");

    var next = edit.Original;
    edit.ObserveExternal(latest);
    Expect(!edit.HasPendingChanges && ReferenceEquals(edit.ExternalUpdate, latest) &&
        await Attempt() == "compare" && writes.Count == 2 && ReferenceEquals(edit.Original, next),
        "external change without local edits");
}
