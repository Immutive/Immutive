// <snippet invariantModel>
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Immutive.Invariants;

namespace Factories;

internal sealed class Text;

[GenerateInvariantFactory(ResourceType = typeof(Text))]
public sealed partial class DeliveryWindow
{
    [Range(0, 60)]
    public int Start { get; }
    [Range(0, 60)]
    public int End { get; }

    [Invariant(nameof(Start), nameof(End), Code = "Order")]
    private static bool InOrder(int start, int end) => start <= end;
}
// </snippet>

// <snippet dispatchModel>
public enum Service { Standard, Express }

[GenerateInvariantFactory]
public sealed partial record Dispatch
{
    public Service Method { get; }
    public DateOnly? ShipDate { get; }

    [Invariant(nameof(Method), nameof(ShipDate))]
    private static bool CanShip(Service method, DateOnly? date) =>
        method switch
        {
            Service.Standard => true,
            Service.Express => date.HasValue,
            _ => false
        };
}
// </snippet>

// <snippet dispatchDraft>
internal readonly record struct DispatchDraft(Service Method, DateOnly? ShipDate);
// </snippet>

// <snippet planModel>
[GenerateInvariantFactory]
public sealed partial class DeliveryPlan
{
    public Dispatch Shipment { get; }
    public DeliveryWindow Window { get; }
    public int Deadline { get; }

    [Invariant(nameof(Window), nameof(Deadline))]
    private static bool WithinDeadline(DeliveryWindow window, int deadline) =>
        window.End <= deadline;
}
// </snippet>

internal static class Program
{
    public static void Main()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        // <snippet invariantCreate>
        var window = DeliveryWindow.Create(10, 20);
        Console.WriteLine($"{window.Start}–{window.End}");

        if (!DeliveryWindow.TryCreate(30, 20, out var candidate, out var failures))
        {
            foreach (var failure in failures)
                Console.WriteLine($"{failure.Code}: {string.Join(", ", failure.Members)}");
        }
        // </snippet>

        if (candidate is not null || failures.Count != 1 ||
            !DeliveryWindow.TryCreate(20, 20, out var instant, out var none) ||
            instant.Start != instant.End || none.Count != 0)
            throw new InvalidOperationException("Check the inclusive boundary and the rejected result.");

        // <snippet invariantMessages>
        var en = CultureInfo.GetCultureInfo("en-US");
        var ja = CultureInfo.GetCultureInfo("ja-JP");
        foreach (var failure in failures)
        {
            Console.WriteLine(failure.GetMessage(en));
            Console.WriteLine(failure.GetMessage(ja));
        }
        // </snippet>

        // Both languages use the same field and model keys.
        // 日英で同じ項目別・型別キーを使います。
        CheckRange(-1, 20, "Start", "Choose a start time between 0 and 60 minutes.",
            "開始時刻は0～60の範囲で指定してください。");
        CheckRange(10, 61, "End", "End time must be between 0 and 60 minutes.",
            "終了時刻は0～60の範囲で指定してください。");

        void CheckRange(int start, int end, string member, string english, string japanese)
        {
            if (DeliveryWindow.TryCreate(start, end, out var result, out var violations) ||
                result != null || violations is not [{ Code: "RangeAttribute", Members: [var target] }] ||
                target != member || violations[0].GetMessage(en) != english || violations[0].GetMessage(ja) != japanese)
                throw new InvalidOperationException($"Check the translated range for {member}.");
        }

        if (DeliveryWindow.TryCreate(30, window.End, out var updated, out var errors) ||
            updated is not null || errors is not [{ Code: "Order" }] || window is not { Start: 10, End: 20 })
            throw new InvalidOperationException("An invalid update must leave the original untouched.");

        try
        {
            DeliveryWindow.Create(30, 20);
            throw new InvalidOperationException("Expected Create to reject the reversed window.");
        }
        catch (InvariantException e)
        {
            var violation = e.Violations.Single();
            if (violation.Code != "Order" || violation.GetMessage(ja) != failures[0].GetMessage(ja))
                throw new InvalidOperationException("Both factories must explain the same rejection.");
        }

        // <snippet dispatchCreate>
        var standard = Dispatch.Create(Service.Standard, null);
        var express = Dispatch.Create(Service.Express, new DateOnly(2028, 2, 29));
        bool accepted = Dispatch.TryCreate(Service.Express, null, out _, out var issues);
        // </snippet>

        if (standard.ShipDate != null || express.ShipDate != new DateOnly(2028, 2, 29) ||
            accepted || issues is not [{ Code: "CanShip", Members: ["Method", "ShipDate"] }] ||
            issues[0].GetMessage(en) != "CanShip" ||
            Dispatch.TryCreate((Service)42, express.ShipDate, out _, out _))
            throw new InvalidOperationException("Express needs a date and every service must be known.");

        // <snippet dispatchUpdate>
        var draft = new DispatchDraft(express.Method, express.ShipDate);
        var retained = draft with { Method = default };
        var cleared = draft with { ShipDate = null };
        bool canClear = Dispatch.TryCreate(cleared.Method, cleared.ShipDate,
            out var invalid, out var reasons);

        var both = cleared with { Method = default };
        bool changed = Dispatch.TryCreate(both.Method, both.ShipDate,
            out var replacement, out var remaining);
        // </snippet>

        if (retained.Method != Service.Standard || retained.ShipDate != new DateOnly(2028, 2, 29) ||
            canClear || invalid is not null ||
            reasons is not [{ Code: "CanShip", Members: ["Method", "ShipDate"] }] ||
            !changed || replacement is not { Method: Service.Standard, ShipDate: null } ||
            remaining.Count != 0 || express.Method != Service.Express || express.ShipDate != new DateOnly(2028, 2, 29))
            throw new InvalidOperationException("Keep omitted values and validate the complete draft on each attempt.");

        // <snippet planUpdate>
        var plan = DeliveryPlan.Create(standard, window, 20);
        var later = DeliveryWindow.Create(30, 40);
        bool fits = DeliveryPlan.TryCreate(plan.Shipment, later, plan.Deadline,
            out var rejected, out var conflicts);
        var moved = DeliveryPlan.Create(plan.Shipment, later, 40);
        // </snippet>

        if (fits || rejected is not null ||
            conflicts is not [{ Code: "WithinDeadline", Members: ["Window", "Deadline"] }] ||
            !ReferenceEquals(plan.Shipment, moved.Shipment) ||
            plan is not { Window.End: 20, Deadline: 20 } || moved is not { Window.End: 40, Deadline: 40 })
            throw new InvalidOperationException("Check the window and its deadline together.");

#if !INVARIANTS_1_0
        // <snippet invariantQuery>
        DeliveryWindow? TryStart(int start) =>
            DeliveryWindow.TryCreate(start, window.End, out var result, out _) ? result : null;

        var starts = InvariantQuery.Integers(0, 60, nearestTo: 30);
        InvariantQueryResult<int, DeliveryWindow> preview =
            InvariantQuery.Scan(starts, TryStart, maxChecks: 61, maxMatches: 1);
        // </snippet>

        if (preview.IsFeasible != true || preview.IsComplete || preview.CheckedCount != 20 ||
            preview.Matches is not [{ Input: 20, Model: { Start: 20, End: 20 } }] ||
            window is not { Start: 10, End: 20 })
            throw new InvalidOperationException("Suggest the closest start and preserve the original window.");

        // <snippet invariantChoices>
        var choices = InvariantQuery.Scan(InvariantQuery.Integers(0, 60), TryStart, maxChecks: 61);
        var minutes = choices.Matches.Select(match => match.Input).ToArray();
        // </snippet>

        if (!choices.IsComplete || !minutes.SequenceEqual(Enumerable.Range(0, 21)) ||
            InvariantQuery.Scan(starts, TryStart, maxChecks: 19).IsFeasible is not null ||
            InvariantQuery.Scan(InvariantQuery.Integers(21, 30), TryStart, maxChecks: 10).IsFeasible != false)
            throw new InvalidOperationException("Distinguish an incomplete scan from an impossible change.");
#endif
    }
}
