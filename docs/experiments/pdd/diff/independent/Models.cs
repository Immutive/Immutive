using System;
using System.ComponentModel.DataAnnotations;
using Immutive.Invariants;

namespace Probe;

[GenerateInvariantFactory]
public sealed partial class Limit
{
    [Range(-4, 7)] public int Current { get; }
    [Range(-4, 7)] public int Target { get; }

    [Invariant(nameof(Current), nameof(Target), Code = "Fit")]
#if AFTER
    static bool Fit(int n, int t) => n < t;
#else
    static bool Fit(int n, int t) => n <= t;
#endif
}

[GenerateInvariantFactory]
public sealed partial class Nulls
{
    public int? Count { get; }
    public bool? Approved { get; }

    [Invariant(nameof(Count), nameof(Approved))]
#if AFTER
    static bool Set(int? n, bool? ok) => n.HasValue || ok.HasValue;
#else
    static bool Set(int? n, bool? ok) => true;
#endif
}

[GenerateInvariantFactory]
public sealed partial class Edge
{
    public int Value { get; }

    [Invariant(nameof(Value))]
#if AFTER
    static bool Within(int n) => n != int.MaxValue;
#else
    static bool Within(int n) => n != int.MinValue;
#endif
}

[GenerateInvariantFactory]
public sealed partial class Members
{
    public bool A { get; }
    public bool B { get; }

#if AFTER
    [Invariant(nameof(B), nameof(A))]
#else
    [Invariant(nameof(A), nameof(B))]
#endif
    static bool Choose(bool a, bool b) => a || b;
}

[GenerateInvariantFactory]
public sealed partial class Order
{
    public bool A { get; }
    public bool B { get; }

#if AFTER
    [Invariant(nameof(B), Code = "bad")] static bool Second(bool b) => b;
    [Invariant(nameof(A), Code = "bad")] static bool First(bool a) => a;
#else
    [Invariant(nameof(A), Code = "bad")] static bool First(bool a) => a;
    [Invariant(nameof(B), Code = "bad")] static bool Second(bool b) => b;
#endif
}

[GenerateInvariantFactory]
public sealed partial class Count
{
    public bool Enabled { get; }

    [Invariant(nameof(Enabled), Code = "Required")] static bool First(bool e) => e;
#if AFTER
    [Invariant(nameof(Enabled), Code = "Required")] static bool Second(bool e) => e;
#endif
}

[GenerateInvariantFactory]
public sealed partial class @event
{
    public bool @class { get; }

#if AFTER
    [Invariant(nameof(@class), Code = "New")]
#else
    [Invariant(nameof(@class), Code = "旧\"\\\r\n")]
#endif
    static bool Check(bool v) => v;
}

[GenerateInvariantFactory]
public sealed partial class Declaration
{
#if AFTER
    public int End { get; }
    public int Start { get; }
#else
    public int Start { get; }
    public int End { get; }
#endif

    [Invariant(nameof(Start), nameof(End))]
    static bool Ordered(int a, int b) => a < b;
}

[GenerateInvariantFactory]
public sealed partial class Refactoring
{
    public bool? Flag { get; }
    [Invariant(nameof(Flag))]
#if AFTER
    static bool Check(bool? f) => !(f == false);
#else
    static bool Check(bool? f) => f is not false;
#endif
}

[GenerateInvariantFactory]
public sealed partial class Sparse
{
    public int Value { get; }

    [Invariant(nameof(Value))]
#if AFTER
    static bool Check(int n) => n != 743521;
#else
    static bool Check(int n) => true;
#endif
}

[GenerateInvariantFactory]
public sealed partial class Budget
{
    public bool A { get; }
    public bool B { get; }

    [Invariant(nameof(A), nameof(B))]
#if AFTER
    static bool Check(bool a, bool b) => !(a && b);
#else
    static bool Check(bool a, bool b) => true;
#endif
}

[GenerateInvariantFactory]
public sealed partial class Unsupported
{
    public long Price { get; }
    [Invariant(nameof(Price))]
#if AFTER
    static bool Positive(long n) => n > 0;
#else
    static bool Positive(long n) => n >= 0;
#endif
}

[GenerateInvariantFactory]
public sealed partial class Throws
{
    public bool Active { get; }

    [Invariant(nameof(Active))]
#if AFTER
    static bool Check(bool e) => e ? true : throw new InvalidOperationException("No verdict");
#else
    static bool Check(bool e) => e;
#endif
}
