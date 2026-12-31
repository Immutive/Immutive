using System.Collections.Generic;

namespace Immutive.Collections;

/// <summary>A snapshot in nondecreasing order under its own comparison.</summary>
/// <remarks>
/// Count, positions, enumeration order and comparisons must remain stable. Enumeration
/// follows the indexer. Comparison ties may include distinct values and occupy successive
/// positions. Neither element equality nor structural equality of snapshots is implied.
/// Implementers must document their key domain and reject unsupported keys. A declared
/// interface is not validation of an untrusted source. No complexity bound is implied.
/// </remarks>
public interface ISortedSequence<T> : IReadOnlyList<T>
{
    /// <summary>Stable total preorder in iteration order, including any reversal.</summary>
    IComparer<T> OrderingComparer { get; }

    /// <summary>Number of elements x for which OrderingComparer.Compare(x, key) is negative.</summary>
    int LowerBound(T key);

    /// <summary>Number of elements x for which OrderingComparer.Compare(x, key) is zero or negative.</summary>
    int UpperBound(T key);
}

/// <summary>A strictly ordered sequence of finite doubles generated with a fixed step.</summary>
/// <remarks>
/// Each value is a single rounding of origin + step * (offset + index) for the original
/// origin and index offset. The first value of a slice may already be rounded.
/// Use the indexer to obtain values. Do not use the first value to regenerate a slice.
/// </remarks>
public interface ISteppedSequence : ISortedSequence<double>
{
    /// <summary>Finite nonzero step in the formula. Negative for descending order.</summary>
    double Step { get; }
}
