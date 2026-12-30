using System.Collections.Immutable;

namespace BusinessDataManagement;

internal enum FlowState { Edit, Ask, Blocked, Review, Saving, Conflict, Saved, Uncertain }

internal sealed record Request(Product Product, int Requested, int Reserved, Choice Root)
{
    internal int Available => Product.OnHand - Reserved;
    internal int Offer { get; } = Maximum(Root);
    private static int Maximum(Choice node) => node switch
    {
        Resolve result => result.Quantity ?? 0,
        Ask question => Math.Max(Maximum(question.Yes), Maximum(question.No)),
        _ => throw new InvalidOperationException()
    };
}

// A plan belongs to one revision. Share the question trees, never expand their
// cartesian product. A path is just the sequence of answers on this revision.
internal sealed class OrderPlan
{
    internal ImmutableArray<Request> Items { get; }
    private readonly Request[] ordered;
    private readonly Choice? requiredLast;

    internal OrderPlan(Catalog catalog, Book book, Draft draft, int minimum)
    {
        Items = [.. draft.Lines.GroupBy(l => l.Product).Select(group =>
        {
            var product = catalog.Get(group.Key)!;
            int quantity = group.Sum(l => l.Quantity);
            int reserved = book.Reserved.GetValueOrDefault(product.Id);
            return new Request(product, quantity, reserved,
                Consent.Decide(product.OnHand, reserved, quantity, canOmit: true, minimum));
        })];
        // Resolve unavailable items first. Refusing their removal ends the
        // intake before asking about unrelated reductions.
        ordered = [.. Items.OrderBy(x => x.Offer > 0)];
        var last = ordered[^1];
        if (last.Offer > 0)
            requiredLast = Consent.Decide(last.Product.OnHand, last.Reserved, last.Requested, canOmit: false, minimum);
    }

    internal sealed record Path(Dictionary<int, int> Chosen, Request? Pending, Ask? Question);

    // Collapse only consecutive positive reductions. Once the first one is
    // accepted the order is nonempty, so later items use their ordinary roots.
    // Stop at any other question. In particular, never infer removal consent.
    internal ImmutableArray<Request> Reductions(Path path)
    {
        if (path.Question is not { Permission: Permission.Reduce }) return [];
        var group = ImmutableArray.CreateBuilder<Request>();
        int start = Array.IndexOf(ordered, path.Pending!);
        for (int i = start; i < ordered.Length; i++)
        {
            var item = ordered[i];
            var node = i == start ? path.Question : item.Root;
            if (node is Resolve { Quantity: > 0 }) continue;
            if (node is not Ask(Permission.Reduce, Resolve { Quantity: > 0 } accepted, _) ||
                accepted.Quantity != item.Offer || item.Offer >= item.Requested) break;
            group.Add(item);
        }
        return group.Count > 1 ? group.ToImmutable() : [];
    }

    internal Path Evaluate(IReadOnlyList<bool> answers)
    {
        var chosen = new Dictionary<int, int>();
        if (requiredLast == null) return new(chosen, ordered[^1], null);
        // Show settled quantities even when a different SKU has an open question.
        foreach (var item in Items)
            if (item.Root is Resolve { Quantity: > 0 } fixedItem)
                chosen.Add(item.Product.Id, fixedItem.Quantity.Value);
        int index = 0;
        bool any = false;
        foreach (var item in ordered)
        {
            // A nonempty order is required. Omission is meaningless when there
            // will be no remaining item, even if the original draft had many.
            Choice node = !any && item == ordered[^1] ? requiredLast : item.Root;
            while (node is Ask ask)
            {
                if (index == answers.Count) return new(chosen, item, ask);
                node = answers[index++] ? ask.Yes : ask.No;
            }
            if (((Resolve)node).Quantity is not int accepted) return new(chosen, item, null);
            any |= accepted > 0;
            chosen[item.Product.Id] = accepted;
        }
        return new(chosen, null, null);
    }
}

// One instance per Blazor circuit. Only this adapter can commit. In particular,
// the client never supplies the rows to save in response to the confirmation.
internal sealed class OrderFlow(Store store, Ledger ledger, int minimum = 1)
{
    internal OrderFlow(Store store) : this(store, new Ledger(store)) { }
    private readonly List<bool> answers = [];
    private readonly Stack<int> checkpoints = new();
    internal ImmutableArray<Request> ReductionBatch { get; private set; } = [];
    private Draft? request;
    private OrderPlan? plan;
    private OrderPlan.Path? path;
    private int committing;

    internal FlowState State { get; private set; }
    internal long Token { get; private set; }
    internal long Version => ledger.Version;
    internal int Minimum => minimum;
    internal long SavedId => State == FlowState.Saved ? ledger.Selected : 0;
    internal string? Error { get; private set; }
    internal Draft? Proposal { get; private set; }
    internal Permission? Question => path?.Question?.Permission;
    internal int? QuestionSku => path?.Question == null ? null : path.Pending?.Product.Id;
    internal Request? Pending => path?.Pending;
    internal ImmutableArray<Request> Items => plan?.Items ?? [];
    internal int? Chosen(int sku) => path != null && path.Chosen.TryGetValue(sku, out int n) ? n : null;
    internal int AnswerCount => checkpoints.Count;
    internal int Available(Product product) => ledger.Current.Available(product);

    internal void Begin(Draft draft)
    {
        if (State != FlowState.Edit) return;
        if (ledger.UnconfirmedCreation)
        {
            Error = "前の注文の保存結果を注文一覧で確認してください。";
            State = FlowState.Uncertain;
            return;
        }
        Token++;
        Error = null;
        if (!Book.ValidCustomer(draft.Customer)) Error = "顧客名を前後に空白を入れず、1〜60文字で入力してください。";
        else if (draft.Lines.IsDefaultOrEmpty || draft.Lines.Length > Book.Limit)
            Error = $"商品を1〜{Book.Limit}行で指定してください。";
        else
        {
            var ids = new HashSet<int>();
            foreach (var line in draft.Lines)
            {
                if (line == null || line.Id <= 0 || !ids.Add(line.Id)) { Error = "明細番号を確認してください。"; break; }
                if (store.Catalog.Get(line.Product) == null) { Error = $"商品 #{line.Product} が見つかりません。"; break; }
                if (Book.LineTotals.OutsideRange(line.Quantity))
                {
                    Error = $"商品 #{line.Product} の希望数を1行につき1〜100個で入力してください。";
                    break;
                }
            }
        }
        if (Error != null) return;
        request = draft;
        Replan();
    }

    private void ClearAnswers()
    {
        answers.Clear();
        checkpoints.Clear();
        ReductionBatch = [];
    }

    private void Replan()
    {
        ClearAnswers();
        plan = new OrderPlan(store.Catalog, ledger.Current, request!, minimum);
        Advance();
    }

    private void Advance()
    {
        Token++;
        Error = null;
        Proposal = null;
        path = plan!.Evaluate(answers);
        ReductionBatch = plan.Reductions(path);
        if (path.Question != null) { State = FlowState.Ask; return; }
        if (path.Pending != null) { State = FlowState.Blocked; return; }
        var lines = plan.Items.Where(x => path.Chosen[x.Product.Id] > 0)
            .Select((x, i) => new Line(i + 1, x.Product.Id, path.Chosen[x.Product.Id]));
        var next = new Draft(request!.Customer, [.. lines]);
        // The ordinary application remains authoritative, including any rules
        // added there later. Fail closed if a derived plan disagrees.
        if (Version == long.MaxValue || ledger.Current.WithOrder(store.Catalog, Version + 1, next, out _) != null)
        {
            State = FlowState.Blocked;
            Error = "この注文は台帳の登録条件を満たしません。入力と在庫を確認してください。";
            return;
        }
        Proposal = next;
        State = FlowState.Review;
    }

    internal void Answer(bool yes)
    {
        if (State != FlowState.Ask) return;
        checkpoints.Push(answers.Count);
        answers.Add(yes);
        Advance();
    }

    internal void AcceptReductions(long token)
    {
        if (State != FlowState.Ask || token != Token || ReductionBatch.IsEmpty) return;
        // Re-evaluate the actual questions before making a single reversible
        // edit to the path. The client cannot supply any SKU or quantity.
        var candidate = new List<bool>(answers);
        foreach (var item in ReductionBatch)
        {
            var next = plan!.Evaluate(candidate);
            if (next.Pending != item || next.Question is not Ask(Permission.Reduce, Resolve accepted, _)
                || accepted.Quantity != item.Offer || item.Offer <= 0) return;
            candidate.Add(true);
        }
        checkpoints.Push(answers.Count);
        answers.AddRange(candidate.Skip(answers.Count));
        Advance();
    }

    internal void Back()
    {
        if (State is not (FlowState.Review or FlowState.Blocked or FlowState.Ask)) return;
        if (answers.Count == 0) { Edit(); return; }
        int checkpoint = checkpoints.Pop();
        answers.RemoveRange(checkpoint, answers.Count - checkpoint);
        Advance();
    }

    internal void Edit()
    {
        if (State is not (FlowState.Review or FlowState.Blocked or FlowState.Ask)) return;
        Token++;
        ClearAnswers();
        request = Proposal = null;
        plan = null;
        path = null;
        Error = null;
        State = FlowState.Edit;
    }

    internal async Task ConfirmAsync(long token)
    {
        if (Interlocked.Exchange(ref committing, 1) != 0) return;
        try
        {
            if (State != FlowState.Review || token != Token || Proposal == null) return;
            Token++;
            State = FlowState.Saving;
            var error = await ledger.SaveAsync(0, Proposal);
            if (error == null) { State = FlowState.Saved; return; }
            Proposal = null;
            ClearAnswers();
            path = null;
            if (ledger.Conflict) { State = FlowState.Conflict; return; }
            // A failed acknowledgement may hide a committed insert.
            // Do not rebase it onto a new revision or submit it again.
            State = FlowState.Uncertain;
            Error = "保存結果を確認できません。再登録の前に注文一覧を確認してください。";
        }
        finally { Volatile.Write(ref committing, 0); }
    }

    internal async Task ReloadAsync()
    {
        if (State != FlowState.Conflict) return;
        Token++;
        State = FlowState.Saving;
        if (await ledger.ReloadAsync(0) != null)
        {
            Error = "在庫を読み込めませんでした。接続を確認して再度お試しください。";
            State = FlowState.Conflict;
            return;
        }
        Replan();
    }
}
