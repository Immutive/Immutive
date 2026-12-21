using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;
using Immutive.StructuralView;

public enum DeliveryService { Standard, Express }

[GenerateInvariantFactory, GenerateStructureSchema("consignment"), GenerateStructureEdits]
public sealed partial class Consignment
{
    public Guid Id { get; }
    public DateTimeOffset BookedAt { get; }
    public DateTime RecordedUtc { get; }
    public DateOnly PickupDay { get; }
    public TimeOnly PickupTime { get; }
    public TimeSpan HandlingTime { get; }
    public DeliveryService? Service { get; }
    public DateOnly? DeliveryDay { get; }
    [Range(1, 100)] public int? Pieces { get; }

    [Invariant(nameof(Service), nameof(PickupDay), nameof(DeliveryDay))]
    private static bool DeliveryOrder(DeliveryService? service, DateOnly pickup, DateOnly? delivery) =>
        delivery is null ? service is null : delivery >= pickup;

    [StructureRule(nameof(DeliveryDay), nameof(Pieces), Warning = true)]
    private static bool DeclarePieces(DateOnly? delivery, int? pieces) =>
        delivery is null || pieces.HasValue;

    internal static async Task<(Consignment Original, Consignment Saved)> CheckEdit()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        var id = Guid.Parse("89114829-44b6-4777-a935-1b688ea2468e");
        var booked = new DateTimeOffset(2026, 3, 31, 9, 30, 0, TimeSpan.FromHours(5.5)).AddTicks(1234567);
        var recorded = booked.UtcDateTime.AddTicks(1);
        var day = new DateOnly(2026, 4, 1);
        var time = new TimeOnly(10, 15).Add(TimeSpan.FromTicks(7));
        var handling = TimeSpan.FromMinutes(20) + TimeSpan.FromTicks(9);
        const DeliveryService partnerCode = (DeliveryService)42;
        var original = Consignment.Create(id, booked, recorded, day, time, handling, partnerCode, day, null);
        var edit = Consignment.StructureSchema.BeginEdit(original);
        Check(edit.Validation!.Issues is [{ Code: "DeclarePieces", Warning: true, Targets: ["$/DeliveryDay", "$/Pieces"] }],
            "A null count passes Range and reaches the service rule");

        foreach (var invalid in new DateOnly?[] { day.AddDays(-1), null })
        {
            edit.Fields.DeliveryDay.Set(invalid);
            Check(edit.Validation!.Issues.Any(p => p.Code == "DeliveryOrder" && !p.Warning) &&
                !edit.TryBuild(out _, out var error) && error is InvariantException { Violations: [{ Code: "DeliveryOrder" }] } &&
                !await edit.CommitConfirmedAsync((_, _) => throw new Exception("Saved an invalid delivery day")),
                "A booked service requires delivery on or after pickup, even when warnings are confirmed");
        }

        edit.Fields.DeliveryDay.Set(day.AddDays(1));
        bool attempted = false;
        Check(!await edit.CommitConfirmedAsync((_, _) =>
            {
                attempted = true;
                return Task.FromResult<Consignment?>(null);
            }) && attempted && ReferenceEquals(edit.Original, original) &&
            edit.Validation!.Issues is [{ Code: "DeclarePieces", Warning: true }],
            "Keep a single warning when the store declines a confirmed change");

        edit.Fields.Pieces.Set(0);
        Check(edit.Validation!.Issues is [{ Code: "RangeAttribute", Targets: ["$/Pieces"] }] &&
            !edit.TryBuild(out _, out var rangeError) && rangeError is InvariantException { Violations: [{ Code: "RangeAttribute" }] } &&
            !await edit.CommitConfirmedAsync((_, _) => throw new Exception("Saved zero pieces")) &&
            ReferenceEquals(edit.Original, original) && edit.Fields.Pieces.Value == 0,
            "Correcting the day leaves the invalid count available for correction");

        edit.Fields.Pieces.Set(1);
        Check(await edit.CommitAsync((value, _) => Task.FromResult<Consignment?>(value)), "Save corrected count");
        var saved = edit.Original;
        Check(saved.Pieces == 1 && saved.DeliveryDay == day.AddDays(1) && saved.Id == id && saved.Service == partnerCode &&
            saved.BookedAt.EqualsExact(booked) && saved.RecordedUtc.Kind == DateTimeKind.Utc && saved.RecordedUtc == recorded &&
            saved.PickupDay == day && saved.PickupTime == time && saved.HandlingTime == handling &&
            original.Pieces is null && original.DeliveryDay == day && edit.Validation!.Issues.Count == 0,
            "Saving preserves the unknown carrier code, identifier, exact timestamps and the original snapshot");
        return (original, saved);
    }
}
