using System.ComponentModel;

namespace Immutive.Interning;

/// <summary>
/// Opts a sealed partial positional record into structural sharing.
/// The model assembly must reference the generator. Construction and ordinary equality are unchanged.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class InternableAttribute : Attribute;

/// <summary>
/// Generated model contract. Manual implementations are unsupported.
/// Only the generated implementation may perform comparisons inside a pool.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public interface IInternable<T> where T : class, IInternable<T>
{
    /// <summary>Normalizes children in the receiving context before comparing parents.</summary>
    static abstract T NormalizeChildren(InterningContext context, T value);

    /// <summary>Hashes all construction state, using identity for normalized children.</summary>
    static abstract int StructuralHash(T value);

    /// <summary>Compares all construction state of two normalized values.</summary>
    static abstract bool StructuralEquals(T left, T right);
}

/// <summary>Representation comparisons used by generated code across assemblies.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class StructuralBits
{
    /// <summary>Compares decimal digits, scale and sign, including the sign of zero.</summary>
    public static bool Equals(decimal left, decimal right)
    {
        Span<int> x = stackalloc int[4];
        Span<int> y = stackalloc int[4];
        decimal.GetBits(left, x);
        decimal.GetBits(right, y);
        return x.SequenceEqual(y);
    }

    /// <summary>Includes all four words of the decimal representation.</summary>
    public static int Hash(decimal value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(value, bits);
        return HashCode.Combine(bits[0], bits[1], bits[2], bits[3]);
    }
}
