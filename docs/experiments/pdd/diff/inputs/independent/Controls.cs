using Immutive.Invariants;

namespace Probe
{
    // Seat index encoded in rows of 23. The test uses row 1457, seat 18.
    [GenerateInvariantFactory]
    public sealed partial class Adjacent
    {
        public int Serial { get; }

        [Invariant(nameof(Serial))]
#if AFTER
        static bool Open(int n) => n / 23 != 1457 || n % 23 != 19;
#else
        static bool Open(int n) => true;
#endif
    }

    [GenerateInvariantFactory]
    public sealed partial class Distant
    {
        public int Serial { get; }

        [Invariant(nameof(Serial))]
#if AFTER
        static bool Open(int n) => n / 23 != 1457 || n % 23 != 4;
#else
        static bool Open(int n) => true;
#endif
    }

    [GenerateInvariantFactory]
    public sealed partial class Transfer
    {
        public int To { get; }
        public int From { get; }

        [Invariant(nameof(To), nameof(From))]
#if AFTER
        static bool Route(int to, int from) =>
            to / 23 != 1457 || to % 23 != 18 || from / 23 != 1457 || from % 23 != 4;
#else
        static bool Route(int to, int from) => true;
#endif
    }
}

namespace Other
{
    // Same simple name, property and type as Probe.Distant.
    [GenerateInvariantFactory]
    public sealed partial class Distant
    {
        public int Serial { get; }
        [Invariant(nameof(Serial))]
        static bool Open(int n) => n > 0;
    }
}

namespace Probe
{
    // Additional check chosen after the nullable context handling changed.
    [GenerateInvariantFactory]
    public sealed partial class Optional
    {
        [System.ComponentModel.DataAnnotations.Range(1, 3)]
        public int? Category { get; }
        public int Serial { get; }

        [Invariant(nameof(Category), nameof(Serial))]
#if AFTER
        static bool Open(int? tag, int n) => tag != null || n / 23 != 1457 || n % 23 != 19;
#else
        static bool Open(int? tag, int n) => true;
#endif
    }
}
