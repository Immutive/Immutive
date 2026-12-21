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

        // English overrides the shared range template for the model and then for Start.
        // 日本語では両項目に共通の Range が英語の項目別・型別の書式より優先されます。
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
            var rejected = e.Violations.Single();
            if (rejected.Code != "Order" || rejected.GetMessage(ja) != failures[0].GetMessage(ja))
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
    }
}
