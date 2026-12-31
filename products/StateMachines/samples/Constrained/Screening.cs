using Immutive.Invariants;

[GenerateInvariantFactory]
sealed partial record Screening
{
    public int Booked { get; }
    public int Capacity { get; }

    [Invariant(nameof(Booked), nameof(Capacity), Code = "SeatLimit")]
    private static bool Fits(int booked, int capacity) => booked >= 0 && booked <= capacity;
}

enum Request { Book, Cancel }
sealed record UpdateDisplay(int FreeSeats);
