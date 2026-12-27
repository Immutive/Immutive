using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using EditingDomain;
using Immutive.StructuralView;
using Immutive.StructuralView.Editing;
using LegacyOrders;
using ReflectionEditing;

static class ReversibleContracts
{
    private static void Check(bool ok, string rule)
    {
        if (!ok) throw new Exception(rule);
    }

    private static EditAccess Allow() => new(EditMode.Editable);

    private static void CheckSignedClipboard()
    {
        var draft = Shipment.StructureSchema.BeginEdit(
            new Shipment(new(10, 20), [new(7, -80.5m, 1), new(8, 5m, 2)], 5m, "box"));
        var source = draft.Fields.Parcels.ByKey(7).Price;
        var target = draft.Fields.Parcels.ByKey(8).Price;
        var de = CultureInfo.GetCultureInfo("de-DE");
        var formats = new EditConversions();
        var invariant = CultureInfo.InvariantCulture;
        EditCell Signed(EditField<decimal> f) => f.Bind(Allow, v => v.ToString("+0.00;-0.00;0.00", invariant),
            text => (decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, invariant, out var d), d));
        var from = new EditRange([[formats.Bind(source, Allow, de), Signed(target)]]);
        var to = new EditRange([[formats.Bind(target, Allow, de), Signed(source)]]);
        var tsv = from.Copy();
        Check(tsv == "'-80,5\t'+5.00", "Keep formula protection on exported signed values: " + tsv);
        draft.EnableHistory(4);
        int events = 0;
        draft.Changed += (_, _) => events++;
        Check(draft.Paste(to, tsv!) == PasteResult.Applied && target.Value == -80.5m &&
            source.Value == 5m && events == 1, "Restore a localized decimal and a custom sign before conversion");
        Check(draft.Undo() && source.Value == -80.5m && target.Value == 5m && events == 2, "One undo for signed values");
        foreach (string text in new[] { "'5", "'-80.5", "''+5.00", "'=5", "'@5", "'+1+1" })
            Check(draft.Paste(to, "'-80,5\t" + text) == PasteResult.Invalid && events == 2 && !draft.HasChanges,
                "Reject a malformed, doubled or unnecessary numeric escape: " + text);
        var denied = new EditRange([[formats.Bind(target, Allow, de), formats.Bind(source, () => new(EditMode.ReadOnly), de)]]);
        Check(draft.Paste(denied, tsv!) == PasteResult.Denied && events == 2 && !draft.HasChanges,
            "Protection never grants permission to write a cell");
        Check(draft.Paste(to, "'-80,5\t'+1+1") == PasteResult.Invalid && events == 2 &&
            !draft.HasInvalidInput && !draft.HasChanges && draft.Redo() && target.Value == -80.5m,
            "Invalid protected input cannot partially update cells or break redo");

        // A numeric view can be backed by text. The clipboard follows the view,
        // and the exponent may be outside the range of the decimal export check.
        var log = TimingLog.StructureSchema.BeginEdit(new TimingLog([], "-1E+100"));
        var field = log.Fields.Note;
        var scale = new EditConversions().Add(field, "s", s => double.Parse(s, invariant),
            value => value.ToString("R", invariant));
        var range = new EditRange([[scale.Bind(field, Allow, invariant)]]);
        string copy = range.Copy()!;
        field.Set("1");
        Check(copy.StartsWith("'-", StringComparison.Ordinal) && log.Paste(range, copy) == PasteResult.Applied &&
            double.Parse(field.Value, invariant) == -1E+100, "Large signed exponent uses the numeric binding");
    }

    internal static async Task Run(bool measure)
    {
        CheckSignedClipboard();
        CheckFloatingPoint<Half>();
        CheckFloatingPoint<float>();
        CheckFloatingPoint<double>();
        var culture = CultureInfo.InvariantCulture;
        var schema = TimingLog.StructureSchema;
        var original = new TimingLog([new(7, 1500), new(8, 1501)], "A");
        var edit = schema.BeginEdit(original);
        var first = edit.Fields.Samples.ByKey(7).Milliseconds;
        var second = edit.Fields.Samples.ByKey(8).Milliseconds;
        var units = TimingLog.Seconds(first);
        var mode = EditMode.Editable;
        EditAccess Policy() => new(mode);
        var seconds = units.Bind(first, Policy, culture);
        var rounded = new EditConversions().Add(first, "s", ms => ms / 1000m, s => checked((int)(s * 1000m)),
            (s, c) => s.ToString("0.0", c));
        var direct = first.Bind(Policy, v => v.ToString(culture), s => (int.TryParse(s, out var ms), ms));
        var cells = new[] { seconds, direct, new EditConversions().Bind(first, Policy, culture) };
        mode = EditMode.Hidden;
        Check(cells.All(cell => cell.Text == null && !cell.Input("3")) && !edit.HasChanges, "Hide after binding");
        mode = EditMode.ReadOnly;
        Check(cells.All(cell => cell.Text != null && !cell.Input("3")) && !edit.HasChanges, "Lock after binding");
        mode = EditMode.Editable;
        var descending = edit.RowView(f => f.Samples, r => r.Milliseconds.Value, true,
            filter: r => r.Milliseconds.Value > 1000);
        edit.EnableHistory(12);
        int saves = 0;
        Task<TimingLog?> Save(TimingLog candidate, CancellationToken token)
        {
            saves++;
            return Task.FromResult<TimingLog?>(candidate);
        }

        // RV01, RV02 and RV04. Compare and save storage values, independent of rounded display or row rank.
        for (int i = 0; i < 10; i++)
            Check(rounded.Bind(second, Allow, culture).Text == "1.5" &&
                units.Bind(second, Allow, culture).Text == "1.501" && second.Value == 1501, "Read-only projection");
        Check(!edit.HasChanges && !edit.CanUndo && seconds.Text == "1.5" && seconds.Input("2.25") &&
            direct.Text == "2250" && first.Value == 2250 && second.Value == 1501 &&
            descending.Rows()[0].Key == 7 && original.Samples[0].Milliseconds == 1500, "Write through to key 7");
        Check(edit.TryBuild(out var next, out _) && schema.Compare(original, next).Changes.Single() is
            { Before.Value: 1500, After.Value: 2250 }, "Compare one storage field");
        Check(direct.Input("500") && seconds.Text == "0.5" && descending.Rows().Single().Key == 8 &&
            edit.Undo() && seconds.Text == "2.25" && edit.Redo() && direct.Text == "500" &&
            edit.Undo() && seconds.Text == "2.25", "Stable target through filtering and history");
        Check(await edit.CommitAsync(Save) && saves == 1 && edit.Original.Samples[1].Milliseconds == 1501,
            "Preserve other field precision");
        first = edit.Fields.Samples.ByKey(7).Milliseconds;
        second = edit.Fields.Samples.ByKey(8).Milliseconds;
        seconds = units.Bind(first, Allow, culture);
        Check(seconds.Text == "2.25" && seconds.Input("2.250") && !edit.HasChanges &&
            !await edit.CommitAsync(Save) && saves == 1, "Equivalent representation");
        edit.Fields.Note.Set("B");
        Check(await edit.CommitAsync(Save) && saves == 2 && edit.Original.Samples[1].Milliseconds == 1501,
            "Unrelated save preserves full precision");
        first = edit.Fields.Samples.ByKey(7).Milliseconds;
        second = edit.Fields.Samples.ByKey(8).Milliseconds;
        second.Set(1502);
        Check(rounded.Bind(second, Allow, culture).Text == "1.5" &&
            edit.TryBuild(out next, out _) && schema.Compare(edit.Original, next).Changes.Single() is
            { Before.Value: 1501, After.Value: 1502 }, "Same display, different storage");
        edit.Revert();

        // RV03. A unit switch does not reinterpret raw input. Error metadata follows the sparse draft.
        seconds = units.Bind(first, Allow, culture);
        direct = first.Bind(Allow, v => v.ToString(culture));
        foreach (var (text, error) in new[]
        {
            ("-", EditInputError.Format), ("", EditInputError.Format), ("2,25", EditInputError.Format),
            ("0.0005", EditInputError.Inexact), ("0.00000000000000000000000000001", EditInputError.Inexact),
            ("2.2500000000000000000000000000001", EditInputError.Inexact),
            ("2147483.648", EditInputError.Overflow), ("-2147483.649", EditInputError.Overflow)
        })
        {
            Check(!seconds.Input(text) && seconds.IsInvalid && seconds.Text == text && direct.Text == "2250" &&
                first.InvalidUnit == "s" && first.InputError == error && first.Value == 2250 &&
                !await edit.CommitConfirmedAsync(Save) && saves == 2, "Invalid input: " + text);
        }
        var storage = new EditConversions().Bind(first, Allow, culture);
        Check(!storage.Input("2147483648") && first.InputError == EditInputError.Overflow &&
            first.InvalidUnit == null && first.Value == 2250 && edit.Undo() && first.InvalidUnit == "s",
            "Overflow retains its category even without a unit conversion");
        var de = units.Bind(first, Allow, CultureInfo.GetCultureInfo("de-DE"));
        Check(de.Input("1,75") && first.Value == 1750 && first.InputError == null &&
            edit.Undo() && first.InvalidUnit == "s" && first.InvalidText == "-2147483.649" &&
            edit.Redo() && de.Text == "1,75", "Input provenance in history");
        Check(seconds.Input("-2147483.648") && first.Value == int.MinValue &&
            seconds.Input("2147483.647") && first.Value == int.MaxValue && seconds.Input("0") && first.Value == 0,
            "Inclusive limits");
        edit.Revert();
        var optional = DeliveryOptions.StructureSchema.BeginEdit(new(false, Service.Economy, new(2026, 1, 1), null, 0));
        var days = optional.Fields.Days;
        var hours = new EditConversions().Add(days, "h", d => d * 24, h => h / 24).Bind(days, Allow, culture);
        Check(hours.Text == "" && !hours.Input("") && days.Value == null && days.InvalidText == "" &&
            hours.Input("0") && days.Value == 0 && hours.Input("48") && days.Value == 2, "Null, empty, zero");

        // RV05. A missing inverse restricts access even if the host would allow editing.
        var display = new EditConversions().Add(first, "s", ms => ms / 1000m).Bind(first, Allow);
        Check(!display.Input("4") && display.Access.Mode == EditMode.ReadOnly &&
            !units.Bind(first, () => default).Input("4") &&
            edit.Paste(new([[seconds, display]]), "1\t2") == PasteResult.Denied, "Denied input");
        var range = new EditRange([[seconds], [units.Bind(second, Allow, culture)]]);
        Check(edit.Paste(range, "1\r\n0.0005") == PasteResult.Invalid && !edit.HasChanges &&
            !edit.HasInvalidInput && first.Value == 2250 && second.Value == 1501, "Atomic paste");
        Check(edit.Paste(range, "1\r\n2") == PasteResult.Applied && first.Value == 1000 &&
            second.Value == 2000 && edit.Undo() && !edit.HasChanges, "One paste, one undo");
        var excluded = schema.Without(TimingLog.StructureFields.Note).BeginEdit(original);
        try
        {
            units.Bind(excluded.Fields.Note, Allow);
            throw new Exception("Excluded field bound");
        }
        catch (InvalidOperationException) { }
        var adapter = new OrderEditor((o, lines) => o.Replace(lines));
        var external = adapter.Begin(new Order("East", [new(7, 5m, 1)]));
        var price = external.Fields.ByKey(7).Price;
        var cents = new EditConversions().Add(price, "¢", p => p * 100m, c => c / 100m);
        Check(cents.Bind(price, Allow, culture).Input("525") && external.TryBuild(out var order, out _) &&
            order.Parcels[0].Price == 5.25m, "Explicit reflection adapter");
        CheckSchemaIdentity();
        if (measure) Measure(units, original);
        Console.WriteLine("Reversible editing: precision, identity, invalid units, permissions, paste and storage passed");
    }

    private static void CheckSchemaIdentity()
    {
        var schema = Shipment.StructureSchema;
        var fields = Shipment.StructureFields;
        var input = new Shipment(new(1, 2), [new(7, 5m, 1)], 1m, "Box");
        var fees = schema.WithFieldId(fields.Fee, "value");
        var prices = schema.WithFieldId(fields.Parcels.All().Price, "value");
        var fee = fees.BeginEdit(input).Fields.Fee;
        var other = prices.BeginEdit(input);
        var price = other.Fields.Parcels.ByKey(7).Price;
        var cents = new EditConversions().Add(fee, "¢", x => x * 100m, x => x / 100m);
        Check(fee.Id == price.Id && cents.Bind(fees.BeginEdit(input).Fields.Fee, Allow).Input("700"),
            "Reuse conversions across sessions of exactly the same schema");
        try
        {
            cents.Bind(price, Allow).Input("7");
            throw new Exception("A fee conversion reached an unrelated price with the same field ID");
        }
        catch (ArgumentException) { }
        try
        {
            cents.Add(other.Fields.Fee, "¢", x => x * 100m);
            throw new Exception("One registry accepted two different schema instances");
        }
        catch (ArgumentException) { }
        Check(price.Value == 5m && !other.HasChanges, "A rejected binding must leave the draft intact");
    }

    // RV03. A nonzero input must not become zero, or lose digits before the inverse sees it.
    private static void CheckFloatingPoint<T>() where T : IFloatingPointIeee754<T>, IMinMaxValue<T>
    {
        var invariant = CultureInfo.InvariantCulture;
        var session = TimingLog.StructureSchema.BeginEdit(new TimingLog([], "1.5"));
        var field = session.Fields.Note;
        int inversions = 0;
        var units = new EditConversions().Add(field, "s", text => T.Parse(text, invariant),
            value => { inversions++; return value.ToString("R", invariant); });
        var cell = units.Bind(field, Allow, invariant);
        foreach (var (text, error) in new[]
        {
            ("1e-999", EditInputError.Inexact), ("-1e-999", EditInputError.Inexact),
            ("1e999", EditInputError.Overflow), ("-1e999", EditInputError.Overflow),
            ("2.2500000000000001", EditInputError.Inexact), ("NaN", EditInputError.Format)
        })
            Check(!cell.Input(text) && inversions == 0 && field.Value == "1.5" &&
                field.InputError == error && field.InvalidUnit == "s" && field.InvalidText == text &&
                !session.TryBuild(out _, out _), $"Reject {typeof(T).Name} {text}");

        Check(cell.Input("1e1") && field.Value == "10" && cell.Input("001.2300") && field.Value == "1.23" &&
            cell.Input("0e-999") && field.Value == "0", "Equivalent numeric spellings");
        var de = units.Bind(field, Allow, CultureInfo.GetCultureInfo("de-DE"));
        Check(de.Input("  +123,00e-2 ") && field.Value == "1.23" && !de.Input("2,2500000000000001") &&
            field.InputError == EditInputError.Inexact && field.Value == "1.23", "Localized precision");
        foreach (var culture in new[] { invariant, CultureInfo.GetCultureInfo("de-DE"), CultureInfo.GetCultureInfo("ar-EG") })
        foreach (var value in new[] { T.Epsilon, -T.Epsilon, T.Pi, T.MinValue, T.MaxValue })
            Check(units.Bind(field, Allow, culture).Input(value.ToString("R", culture)) &&
                T.Parse(field.Value, invariant) == value, $"Round trip {typeof(T).Name} {value} in {culture}");
    }

    private static void Measure(EditConversions units, TimingLog original)
    {
        var c = CultureInfo.InvariantCulture;
        void Trial(bool direct, bool report)
        {
            var session = TimingLog.StructureSchema.BeginEdit(original);
            var field = session.Fields.Samples.ByKey(7).Milliseconds;
            var cell = direct
                ? field.Bind(Allow, ms => (ms / 1000m).ToString("0.###", c),
                    s => (true, checked((int)(decimal.Parse(s, NumberStyles.Float, c) * 1000m))))
                : units.Bind(field, Allow, c);
            long start = Stopwatch.GetTimestamp(), before = GC.GetAllocatedBytesForCurrentThread();
            long sum = 0;
            for (int i = 0; i < 10000; i++)
            {
                var text = i % 2 == 0 ? "2.25" : "1.5";
                Check(cell.Input(text) && cell.Text == text, "Equal input and output");
                sum += field.Value;
            }
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            var time = Stopwatch.GetElapsedTime(start);
            Check(sum == 18750000 && !session.HasChanges, "Equal stored values");
            if (report)
                Console.WriteLine($"seconds direct={direct} n=10000 {time.TotalMilliseconds:F2} ms {bytes} B");
        }

        // Both sessions start with identical data and no history. Alternate order after warm-up.
        for (int trial = 0; trial < 7; trial++)
        {
            Trial(trial % 2 == 0, trial >= 2);
            Trial(trial % 2 != 0, trial >= 2);
        }
    }
}
