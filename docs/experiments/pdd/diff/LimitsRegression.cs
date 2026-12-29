// Recorded from the previous build. Review the behavior before adopting it.
internal static class InvariantRegression
{
    internal static void Run()
    {
        {
            var ok = global::@Limits.TryCreate(4, 4, out var value, out var errors);
            if (ok != true || (value is not null) != ok || errors.Count != 0
               )
                throw new global::System.InvalidOperationException("Invariant changed: global::@Limits(4, 4)");
        }
        {
            var ok = global::@Limits.TryCreate(0, 4, out var value, out var errors);
            if (ok != false || (value is not null) != ok || errors.Count != 1
                || errors[0].Code != "RangeAttribute"
                || errors[0].Members.Count != 1
                || errors[0].Members[0] != "Left"
               )
                throw new global::System.InvalidOperationException("Invariant changed: global::@Limits(0, 4)");
        }
    }
}
