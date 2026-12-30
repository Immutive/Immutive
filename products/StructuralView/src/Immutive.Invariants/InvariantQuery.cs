namespace Immutive.Invariants;

/// <summary>Finds inputs that a checked factory accepts and keeps the models it created.</summary>
public static class InvariantQuery
{
    /// <summary>Enumerates an inclusive integer range in ascending order or by distance from a preferred value.</summary>
    /// <param name="minimum">The smallest input to consider.</param>
    /// <param name="maximum">The largest input to consider.</param>
    /// <param name="nearestTo">Try the closest input first, breaking ties in favor of the smaller input. May be outside the range.</param>
    /// <exception cref="ArgumentOutOfRangeException">The maximum is less than the minimum.</exception>
    public static IEnumerable<int> Integers(int minimum, int maximum, int? nearestTo = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maximum, minimum);
        return Enumerate(minimum, maximum, Math.Clamp(nearestTo ?? minimum, minimum, maximum));
    }

    private static IEnumerable<int> Enumerate(int minimum, int maximum, int first)
    {
        yield return first;
        int lower = first, upper = first;
        while (lower > minimum || upper < maximum)
        {
            if (lower > minimum) yield return --lower;
            if (upper < maximum) yield return ++upper;
        }
    }

    /// <summary>Tests inputs in order and returns each accepted input with the model created for it.</summary>
    /// <param name="inputs">Possible values or combinations, including any duplicates, in preference order.</param>
    /// <param name="tryCreate">Returns a model on success or null on rejection. Use the same fixed facts for every attempt.</param>
    /// <param name="maxChecks">Maximum number of calls to the factory, including rejections. Zero permits no calls.</param>
    /// <param name="maxMatches">Maximum number of accepted inputs to keep. Use one to find the first acceptable change.</param>
    /// <param name="cancellationToken">Cancels the scan between steps. Does not interrupt a running iterator or factory.</param>
    /// <remarks>
    /// The scan may advance the enumerator once beyond either limit to distinguish exhaustion from a partial result.
    /// Use a side-effect-free sequence and factory. Exceptions propagate. A result only describes the supplied inputs.
    /// </remarks>
    /// <exception cref="ArgumentNullException">The input sequence or factory is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The check limit is negative or the match limit is less than one.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public static InvariantQueryResult<TInput, TModel> Scan<TInput, TModel>(
        IEnumerable<TInput> inputs, Func<TInput, TModel?> tryCreate, int maxChecks,
        int maxMatches = int.MaxValue, CancellationToken cancellationToken = default)
        where TModel : class
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(tryCreate);
        ArgumentOutOfRangeException.ThrowIfNegative(maxChecks);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMatches);
        cancellationToken.ThrowIfCancellationRequested();

        List<(TInput Input, TModel Model)>? matches = null;
        int checks = 0;
        using var iterator = inputs.GetEnumerator();

        // An extra step distinguishes exhaustion from a partial result, even at a limit.
        bool Advance()
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool more = iterator.MoveNext();
            cancellationToken.ThrowIfCancellationRequested();
            return more;
        }

        bool more;
        while ((more = Advance()) && checks < maxChecks)
        {
            TInput input = iterator.Current;
            cancellationToken.ThrowIfCancellationRequested();
            TModel? model = tryCreate(input);
            checks++;
            if (model is null) continue;
            if (maxMatches == 1)
            {
                bool complete = !Advance();
                return new([(input, model)], checks, complete);
            }

            (matches ??= new()).Add((input, model));
            if (matches.Count == maxMatches)
            {
                more = Advance();
                break;
            }
        }
        return new(matches is null ? [] : [.. matches], checks, isComplete: !more);
    }
}

/// <summary>Describes which inputs were accepted and whether the scan covered the entire sequence.</summary>
public sealed class InvariantQueryResult<TInput, TModel> where TModel : class
{
    internal InvariantQueryResult(IReadOnlyList<(TInput Input, TModel Model)> matches, int checkedCount, bool isComplete)
        => (Matches, CheckedCount, IsComplete) = (matches, checkedCount, isComplete);

    /// <summary>Accepted inputs in scan order with the corresponding models. Input and model objects are not cloned.</summary>
    public IReadOnlyList<(TInput Input, TModel Model)> Matches { get; }

    /// <summary>Number of factory calls, including rejected inputs.</summary>
    public int CheckedCount { get; }

    /// <summary>Whether every input in the supplied sequence was tested.</summary>
    public bool IsComplete { get; }

    /// <summary>True if any input succeeded, false if all inputs were ruled out, or null if the scan stopped without a match.</summary>
    public bool? IsFeasible => Matches.Count > 0 ? true : IsComplete ? false : null;
}
