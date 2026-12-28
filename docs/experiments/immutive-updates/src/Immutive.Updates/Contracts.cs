using System.Diagnostics.CodeAnalysis;
using Immutive.Invariants;

namespace Immutive.Updates;

/// <summary>Generate a typed update struct from a direct property or tuple projection.</summary>
/// <remarks>Apply to a static expression-bodied method on a top-level, mutable partial struct.</remarks>
[AttributeUsage(AttributeTargets.Method, Inherited = false, AllowMultiple = false)]
public sealed class GenerateUpdatesAttribute : Attribute;

/// <summary>The first factory to reject a change, and all violations returned by that factory.</summary>
/// <param name="Path">Relative property path to the failing model. Empty for the root.</param>
/// <param name="Violations">The original diagnostics, including member names and rule codes.</param>
public readonly record struct UpdateFailure(string Path, IReadOnlyList<Violation> Violations);

/// <summary>Applies a set of explicit changes to a validated, immutable model.</summary>
/// <typeparam name="T">The root of one update, also used as the row type in a batch.</typeparam>
public interface IUpdate<T> where T : class
{
    /// <summary>True if no property has been supplied. The default struct must be empty.</summary>
    bool IsEmpty { get; }

    /// <summary>Build a replacement or return false, null and the failing factory's diagnostics.</summary>
    /// <remarks>The input must be a non-null, already validated model. Implementations must be pure.</remarks>
    bool TryApply(T source, [NotNullWhen(true)] out T? result, out UpdateFailure? error);
}

/// <summary>Accumulate a candidate aggregate from the original row and its final unvalidated edit.</summary>
/// <remarks>Use a value-type accumulator without side effects. Do not modify the batch during a fold.</remarks>
public interface IChangeFold<T, TUpdate> where T : class where TUpdate : struct, IUpdate<T>
{
    /// <summary>Called once for each targeted row. The original is always from the supplied snapshot.</summary>
    void Add(T original, TUpdate edit);
}

/// <summary>Reasons a keyed row could not be updated.</summary>
public enum UpdateProblemKind
{
    /// <summary>A model factory rejected the changes.</summary>
    Invalid,
    /// <summary>The requested key no longer exists.</summary>
    MissingKey,
    /// <summary>More than one row has the requested key.</summary>
    DuplicateKey,
    /// <summary>The replacement would change its identity.</summary>
    KeyChanged
}

/// <summary>A failure associated with a requested key. Failure is populated only for Invalid.</summary>
public readonly record struct UpdateProblem<TKey>(
    TKey Key, UpdateProblemKind Kind, UpdateFailure? Failure = null) where TKey : notnull;
