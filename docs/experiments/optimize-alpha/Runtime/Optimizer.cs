using System.Reflection;
using System.Reflection.Metadata;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Immutive.Optimize;

/// <summary>Disposition of a method after its first successful call through the optimizer.</summary>
public enum OptimizationKind
{
    /// <summary>No successful observation in this process.</summary>
    Inactive,
    /// <summary>AppContext disabled optimization or the runtime cannot provide a stable method body.</summary>
    Disabled,
    /// <summary>The loaded method does not match an approved implementation.</summary>
    Unsupported,
    /// <summary>Stop at the first verified delimiter instead of splitting the entire string.</summary>
    FirstSegment,
    /// <summary>Reuse the last successful invariant numeric conversion on this thread.</summary>
    InvariantNumber
}

/// <summary>Adapts ordinary static text methods after checking their loaded bodies.</summary>
public static class Optimizer
{
    // A method that belongs to a collectible load context must not be kept alive here.
    private sealed record Decision(OptimizationKind Kind);
    private static readonly ConditionalWeakTable<MethodInfo, Decision> Decisions = new();

    /// <summary>Checks the loaded implementation without invoking it or installing a plan.
    /// This reports a compatible body, not a guarantee that a particular call is interceptable.</summary>
    public static OptimizationKind Inspect(MethodInfo method)
    {
        ArgumentNullException.ThrowIfNull(method);
        if ((AppContext.TryGetSwitch("Immutive.Optimize.Disable",out bool disabled) && disabled)
            || !RuntimeFeature.IsDynamicCodeCompiled || MetadataUpdater.IsSupported)
            return OptimizationKind.Disabled;
        return Proof.Classify(method);
    }

    /// <summary>Returns the last verified plan for a method, without calling or inspecting it.
    /// A plan does not imply that every call site was intercepted or that a cache hit occurred.</summary>
    public static OptimizationKind GetStatus(Delegate method)
    {
        ArgumentNullException.ThrowIfNull(method);
        return Decisions.TryGetValue(method.Method, out var status) ? status.Kind : OptimizationKind.Inactive;
    }

    /// <summary>Creates a reusable adapter for one text function. The original runs at least once.
    /// Keep the returned delegate for the lifetime of the call site. Unsupported methods still run normally.</summary>
    public static Func<string,T> Bind<T>(Func<string,T> original)
    {
        ArgumentNullException.ThrowIfNull(original);
        return new Site<T>(original).Invoke;
    }

    /// <summary>Releases all retained numeric inputs on the calling thread. Other threads are unaffected.</summary>
    public static void ClearCurrentThread()
    {
        Last<int>.Value = default;
        Last<long>.Value = default;
        Last<double>.Value = default;
        Last<decimal>.Value = default;
        Last<float>.Value = default;
        Last<uint>.Value = default;
        Last<ulong>.Value = default;
        Last<System.Numerics.BigInteger>.Value = default;
    }

    // One bounded entry per numeric type and physical thread. Use a separate
    // identity token so an idle worker cannot keep an assembly or delegate alive.
    private static class Last<T>
    {
        [ThreadStatic] internal static bool Miss;
        [ThreadStatic] internal static (object? Owner, string? Text, T Result) Value;
    }

    internal static void Forget<T>() => Last<T>.Value = default;
    internal static bool Missed<T>() => Last<T>.Miss;
    internal static bool TryLast<T>(object owner, string input, out T result)
    {
        ref var previous = ref Last<T>.Value;
        result=previous.Result;
        return ReferenceEquals(previous.Owner,owner) && string.Equals(previous.Text,input,StringComparison.Ordinal);
    }
    internal static void Remember<T>(object owner,string input,T result) => Last<T>.Value=(owner,input,result);

    private sealed class Site<T>(Func<string,T> original)
    {
        private volatile OptimizationKind kind;
        private Type? initializer;
        private (char A,char B,bool Guarded) separators;
        private readonly object identity = new();

        internal T Invoke(string input)
        {
            var state = kind;
            // A call made from inside an explicit type initializer can succeed
            // before that initializer throws. Never let such a result escape.
            if (initializer is { } declaringType)
                RuntimeHelpers.RunClassConstructor(declaringType.TypeHandle);
            switch (state)
            {
                case OptimizationKind.FirstSegment:
                    if (string.IsNullOrEmpty(input)) return separators.Guarded ? (T)(object)input! : original(input!);
                    int end = input.AsSpan().IndexOfAny(separators.A,separators.B);
                    return (T)(object)(end < 0 ? input : input.Substring(0,end));
                case OptimizationKind.InvariantNumber:
                    if (input is not { Length: <= 128 }) return original(input);
                    ref var previous = ref Last<T>.Value;
                    if (ReferenceEquals(previous.Owner,identity) && string.Equals(previous.Text,input,StringComparison.Ordinal))
                    {
                        Last<T>.Miss=false;
                        return previous.Result;
                    }
                    Last<T>.Miss=true;
                    var next = original(input);
                    previous = (identity,input,next);
                    return next;
                case OptimizationKind.Inactive:
                    return Observe(input);
                default:
                    return original(input);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private T Observe(string input)
        {
            // Preserve the original type initializer, even for the allocation-free replacement.
            var first = original(input);
            if (!RuntimeFeature.IsDynamicCodeCompiled)
            {
                kind = OptimizationKind.Disabled;
                return first;
            }
            var method = original.Method;
            if (original.Target != null || original.GetInvocationList().Length != 1 ||
                !method.IsStatic || method.ReturnType != typeof(T))
            {
                kind = OptimizationKind.Unsupported;
                return first;
            }
            var disposition = Decisions.GetValue(method, static m => new Decision(Inspect(m))).Kind;
            if (disposition == OptimizationKind.FirstSegment)
                separators=Proof.Separators(method);
            if (disposition == OptimizationKind.InvariantNumber && input is { Length: <= 128 })
                Last<T>.Value = (identity,input,first);
            if (disposition is OptimizationKind.FirstSegment or OptimizationKind.InvariantNumber &&
                method.DeclaringType is { } type && (type.Attributes & TypeAttributes.BeforeFieldInit) == 0)
                initializer = type;
            kind = disposition;
            return first;
        }
    }
}
