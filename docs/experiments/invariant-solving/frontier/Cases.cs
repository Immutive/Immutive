using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

// Counts of boxes. Every unit must ship, with no overpacking.
[GenerateInvariantFactory]
public sealed partial class Pack
{
    [Range(0, 1_000_000_000)] public int Demand { get; }
    [Range(0, 200_000_000)] public int FiveLimit { get; }
    [Range(0, 120_000_000)] public int EightLimit { get; }
    [Range(0, 200_000_000)] public int Five { get; }
    [Range(0, 120_000_000)] public int Eight { get; }

    [Invariant(nameof(Five), nameof(Eight), nameof(Demand))]
    private static bool Exact(int x, int y, int demand) => 5 * x + 8 * y == demand;

    [Invariant(nameof(Five), nameof(FiveLimit), nameof(Eight), nameof(EightLimit))]
    private static bool Supply(int x, int a, int y, int b) => x <= a && y <= b;
}

[GenerateInvariantFactory]
public sealed partial class Shift
{
    [Range(0, 1_000_000_000)] public int Earliest { get; }
    [Range(0, 1_000_000_000)] public int Deadline { get; }
    [Range(0, 1_000_000_000)] public int First { get; }
    [Range(0, 1_000_000_000)] public int Second { get; }

    [Invariant(nameof(First), nameof(Second), nameof(Earliest), nameof(Deadline))]
    private static bool InShift(int a, int b, int lo, int hi)
        => lo <= a && lo <= b && a + 5 <= hi && b + 8 <= hi;

    [Invariant(nameof(First), nameof(Second))]
    private static bool Separate(int a, int b) => a + 5 <= b || b + 8 <= a;

    [Invariant(nameof(First), nameof(Second))]
    private static bool Break(int a, int b)
        => (a + 5 <= 25 || a >= 35) && (b + 8 <= 25 || b >= 35);
}

// Before learning demand, choose a preparation quantity. More may be added later.
[GenerateInvariantFactory]
public sealed partial class Supply
{
    [Range(0, 1_000_000_000)] public int Low { get; }
    [Range(0, 1_000_000_000)] public int High { get; }
    [Range(0, 1_000_000_000)] public int Capacity { get; }
    [Range(0, 1_000_000_000)] public int Extra { get; }
    [Range(0, 1_000_000_000)] public int Waste { get; }
    [Range(0, 1_000_000_000)] public int Prepared { get; }
    [Range(0, 1_000_000_000)] public int Demand { get; }
    [Range(0, 1_000_000_000)] public int TopUp { get; }

    [Invariant(nameof(Low), nameof(Demand), nameof(High))]
    private static bool Forecast(int lo, int n, int hi) => lo <= n && n <= hi;

    [Invariant(nameof(Prepared), nameof(Capacity), nameof(TopUp), nameof(Extra))]
    private static bool Limits(int first, int cap, int later, int extra) => first <= cap && later <= extra;

    [Invariant(nameof(Prepared), nameof(TopUp), nameof(Demand), nameof(Waste))]
    private static bool Fulfil(int first, int later, int n, int waste)
        => n <= first + later && first + later <= n + waste;
}

// One room will close. Only some reservations can move after the announcement.
[GenerateInvariantFactory]
public sealed partial class Venue
{
    [Range(0, 1_000_000_000)] public int LastRoom { get; }
    [Range(0, 1_000_000_000)] public int LastClosure { get; }
    [Range(0, 1)] public int CanMove { get; }
    [Range(0, 1_000_000_000)] public int Booked { get; }
    [Range(0, 1_000_000_000)] public int Closed { get; }
    [Range(0, 1_000_000_000)] public int Final { get; }

    [Invariant(nameof(Closed), nameof(LastClosure), nameof(LastRoom))]
    private static bool Announcement(int closed, int limit, int last) => closed <= limit && limit <= last;

    [Invariant(nameof(Booked), nameof(Final), nameof(LastRoom), nameof(Closed))]
    private static bool Open(int booked, int room, int last, int closed)
        => booked <= last && room <= last && room != closed;

    [Invariant(nameof(Booked), nameof(Final), nameof(CanMove))]
    private static bool Commitment(int booked, int room, int move) => booked == room || move == 1;
}

// A ticket determines the unloading lane and the final position on that lane.
[GenerateInvariantFactory]
public sealed partial class Sorter
{
    [Range(0, 1_000_000_000)] public int LastTicket { get; }
    [Range(0, 1)] public int Lane { get; }
    [Range(0, 1_000_000_000)] public int Ticket { get; }
    [Range(0, 500_000_000)] public int Position { get; }

    [Invariant(nameof(Ticket), nameof(LastTicket))]
    private static bool Issued(int n, int last) => n <= last;

    [Invariant(nameof(Ticket), nameof(Lane), nameof(Position))]
    private static bool Address(int n, int lane, int index) => 2 * index + lane == n;
}

// The output of a row is the only state passed to the next row.
[GenerateInvariantFactory]
public sealed partial class Booking
{
    [Range(0, 1_000_000_000)] public int Previous { get; }
    [Range(0, 1_000_000_000)] public int Low { get; }
    [Range(0, 1_000_000_000)] public int High { get; }
    [Range(0, 1_000_000_000)] public int Next { get; }

    [Invariant(nameof(Previous), nameof(Low), nameof(High), nameof(Next))]
    private static bool Schedule(int previous, int lo, int hi, int next)
        => previous < next && lo <= next && next <= hi && (next <= 20 || next >= 35);
}

[GenerateInvariantFactory]
public sealed partial class Ramp
{
    [Range(0, 1_000_000_000)] public int Previous { get; }
    [Range(0, 1_000_000_000)] public int Low { get; }
    [Range(0, 1_000_000_000)] public int High { get; }
    [Range(0, 1_000_000_000)] public int Step { get; }
    [Range(0, 1_000_000_000)] public int Next { get; }

    [Invariant(nameof(Previous), nameof(Low), nameof(High), nameof(Step), nameof(Next))]
    private static bool Change(int previous, int lo, int hi, int step, int next)
        => lo <= next && next <= hi && previous - step <= next && next <= previous + step;
}

[GenerateInvariantFactory]
public sealed partial class Gapped
{
    [Range(0, 1_000_000_000)] public int Previous { get; }
    [Range(0, 1_000_000_000)] public int Low { get; }
    [Range(0, 1_000_000_000)] public int High { get; }
    [Range(0, 1_000_000_000)] public int Step { get; }
    [Range(0, 1_000_000_000)] public int Next { get; }

    [Invariant(nameof(Previous), nameof(Low), nameof(High), nameof(Step), nameof(Next))]
    private static bool Change(int previous, int lo, int hi, int step, int next)
        => lo <= next && next <= hi && previous - step <= next && next <= previous + step && next != 1;
}

// Staying put is always allowed if the current value is in the window.
// With a fixed end, a longer suffix can require arbitrarily many isolated values
// as the state bound increases.
[GenerateInvariantFactory]
public sealed partial class Stride
{
    [Range(0, 1_000_000_000)] public int Previous { get; }
    [Range(0, 1_000_000_000)] public int Low { get; }
    [Range(0, 1_000_000_000)] public int High { get; }
    [Range(0, 1_000_000_000)] public int Next { get; }

    [Invariant(nameof(Previous), nameof(Low), nameof(High), nameof(Next))]
    private static bool Move(int previous, int lo, int hi, int next)
        => lo <= next && next <= hi && (next == previous || next == previous + 2);
}

// Reset opens a new choice. Other rows hold the value and exclude one option.
[GenerateInvariantFactory]
public sealed partial class Veto
{
    [Range(0, 1_000_000_000)] public int Previous { get; }
    [Range(0, 1_000_000_000)] public int Blocked { get; }
    [Range(0, 1)] public int Reset { get; }
    [Range(0, 1_000_000_000)] public int Next { get; }

    [Invariant(nameof(Previous), nameof(Blocked), nameof(Reset), nameof(Next))]
    private static bool Keep(int previous, int blocked, int reset, int next)
        => (reset == 1 || previous == next) && next != blocked;
}
