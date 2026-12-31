using Microsoft.CodeAnalysis;

namespace Immutive.Purity;

// Summarize only reviewed framework contracts. These are observable effects of
// the call (or property read), before specializing it to a particular caller.
// Read is the primary dependency, not an exhaustive list of what may be read.
// None applies to writes visible outside the call, not private implementation state.
internal enum InputSource { Unknown, Inputs, Culture, Clock, Random, Process, FileSystem, Console, Runtime, Platform, Conditional }
internal enum WriteTarget { Unknown, None, External, Argument, Receiver, ReceiverAndArgument, Conditional }
internal enum Stability { Unknown, FixedRuntime, ProcessDependent, PlatformDependent, Varies, Conditional }
internal enum FailureRisk { Unknown, NoKnownRisk, Possible, Conditional }
internal enum Requirement { Unknown, None, Arguments, Receiver, Comparison, Provider, Location }

internal readonly struct FrameworkEffects(InputSource read, WriteTarget write, Stability determinism,
    FailureRisk exception, Requirement condition)
{
    internal InputSource Read { get; } = read;
    internal WriteTarget Write { get; } = write;
    internal Stability Determinism { get; } = determinism;
    internal FailureRisk Exception { get; } = exception;
    internal Requirement Condition { get; } = condition;

    // A known exception risk does not imply a hidden input or mutation.
    internal static FrameworkEffects Describe(ISymbol member, FrameworkRule rule) => rule switch
    {
        FrameworkRule.Pure => Value(FailureRisk.NoKnownRisk),
        FrameworkRule.MayThrow => Value(FailureRisk.Possible),
        FrameworkRule.Math => Value(FailureRisk.Conditional, Requirement.Arguments),
        FrameworkRule.Text when !Comparison(member) => Value(FailureRisk.Conditional, Requirement.Arguments),
        // CurrentCulture can invoke user overrides of CompareInfo and NumberFormat.
        FrameworkRule.Text or FrameworkRule.Comparison =>
            Conditional(InputSource.Conditional, WriteTarget.Conditional, Requirement.Comparison),
        FrameworkRule.Numeric or FrameworkRule.Provider =>
            Conditional(InputSource.Conditional, WriteTarget.Conditional, Requirement.Provider),
        FrameworkRule.IntegerText => Conditional(InputSource.Conditional, WriteTarget.Conditional, Requirement.Receiver),
        FrameworkRule.Culture => Ambient(InputSource.Culture, WriteTarget.Conditional),
        FrameworkRule.Clock => Conditional(InputSource.Clock, WriteTarget.Conditional, Requirement.Receiver),
        FrameworkRule.Random => Conditional(InputSource.Random,
            member.Name == "NextBytes" ? WriteTarget.ReceiverAndArgument : WriteTarget.Receiver, Requirement.Receiver),
        FrameworkRule.Interlocked => Conditional(InputSource.Conditional, WriteTarget.Argument, Requirement.Location),
        FrameworkRule.Effect => External(member),
        _ => default
    };

    private static bool Comparison(ISymbol member) =>
        member is IMethodSymbol { Parameters.Length: > 0 } method &&
        method.Parameters[method.Parameters.Length - 1].Type.Name == "StringComparison";

    private static FrameworkEffects Value(FailureRisk risk, Requirement condition = Requirement.None) =>
        new(InputSource.Inputs, WriteTarget.None, Stability.FixedRuntime, risk, condition);

    private static FrameworkEffects Conditional(InputSource read, WriteTarget write, Requirement condition) =>
        new(read, write, Stability.Conditional, FailureRisk.Conditional, condition);

    private static FrameworkEffects Ambient(InputSource read, WriteTarget write) =>
        new(read, write, Stability.Varies, FailureRisk.Unknown, Requirement.None);

    private static FrameworkEffects External(ISymbol member)
    {
        var name = member.Name;
        if (member is IPropertySymbol)
            return Ambient(member.ContainingType.Name switch
            {
                "DateTime" or "DateTimeOffset" => InputSource.Clock,
                "Environment" when name is "TickCount" or "TickCount64" => InputSource.Clock,
                "Environment" or "AppDomain" or "AppContext" => InputSource.Process,
                "CultureInfo" => InputSource.Culture,
                "Console" => InputSource.Console,
                "Random" => InputSource.Random,
                _ => InputSource.Runtime
            }, name switch
            {
                // The principal and streams can be initialized lazily. Encodings may be user-defined.
                "CurrentPrincipal" or "In" or "Out" or "Error" or "InputEncoding" or "OutputEncoding" =>
                    WriteTarget.Conditional,
                _ => WriteTarget.None
            });

        // Only dispatch after FrameworkCatalog has matched the trusted type and member.
        // A method with both read-only and mutating overloads needs more evidence.
        return member.ContainingType.Name switch
        {
            "OperatingSystem" => new(InputSource.Platform, WriteTarget.None, Stability.PlatformDependent,
                FailureRisk.NoKnownRisk, Requirement.None),
            "String" when name == "GetHashCode" && Comparison(member) =>
                new(InputSource.Process, WriteTarget.Conditional, Stability.ProcessDependent,
                    FailureRisk.Conditional, Requirement.Comparison),
            "String" when name == "GetHashCode" =>
                new(InputSource.Process, WriteTarget.None, Stability.ProcessDependent,
                    FailureRisk.Conditional, Requirement.None),
            "Stopwatch" => Ambient(InputSource.Clock, WriteTarget.None),
            "Guid" => Ambient(InputSource.Random, WriteTarget.None),
            "Path" when name == "GetRandomFileName" => Ambient(InputSource.Random, WriteTarget.None),
            "Path" when name == "GetTempFileName" => Ambient(InputSource.FileSystem, WriteTarget.External),
            "Path" => Ambient(InputSource.Process, WriteTarget.None),
            "Console" => Ambient(InputSource.Console, name switch
            {
                "GetCursorPosition" => WriteTarget.None,
                "Read" or "ReadKey" or "ReadLine" => WriteTarget.Conditional,
                "OpenStandardInput" or "OpenStandardOutput" or "OpenStandardError" => WriteTarget.Unknown,
                _ => WriteTarget.External
            }),
            "File" or "Directory" => Ambient(InputSource.FileSystem, name switch
            {
                "Open" or "OpenHandle" or "OpenRead" or "OpenText" => WriteTarget.Conditional,
                "Exists" or "ResolveLinkTarget" => WriteTarget.None,
                _ when Starts("Read") => WriteTarget.Conditional, // Resources and possibly a caller-supplied Encoding.
                _ when Starts("Enumerate") => WriteTarget.Conditional,
                _ when Starts("Get") => WriteTarget.None,
                _ => WriteTarget.External
            }),
            "Environment" or "AppContext" => Ambient(InputSource.Process, name switch
            {
                "GetFolderPath" => WriteTarget.Conditional,
                "TryGetSwitch" => WriteTarget.Argument,
                _ when Starts("Get") || name == "ExpandEnvironmentVariables" => WriteTarget.None,
                _ => WriteTarget.External
            }),
            "TimeZoneInfo" => Ambient(InputSource.Runtime, name switch
            {
                "ClearCachedData" => WriteTarget.External,
                "TryFindSystemTimeZoneById" => WriteTarget.Argument,
                _ => WriteTarget.None
            }),
            "GC" when name == "GetTotalMemory" => Ambient(InputSource.Runtime, WriteTarget.Conditional),
            "GC" when Starts("Get") || name == "CollectionCount" => Ambient(InputSource.Runtime, WriteTarget.None),
            "GC" when Starts("Wait") => Ambient(InputSource.Runtime, WriteTarget.Unknown),
            "Thread" when name == "GetCurrentProcessorId" => Ambient(InputSource.Runtime, WriteTarget.None),
            "Thread" => Ambient(InputSource.Runtime, WriteTarget.Unknown),
            "GC" or "Task" or "Debug" => Ambient(InputSource.Runtime, WriteTarget.External),
            _ => default
        };

        bool Starts(string prefix) => name.StartsWith(prefix, System.StringComparison.Ordinal);
    }

    // Used only after the call's condition (system clock, shared location, etc.) was checked.
    internal string Action => (Determinism, Write, Read) switch
    {
        (Stability.PlatformDependent, _, _) => "depends on the target platform in",
        (Stability.ProcessDependent, _, _) => "uses a process-dependent hash in",
        (_, WriteTarget.Argument, _) => "may change an argument in",
        (_, WriteTarget.Receiver or WriteTarget.ReceiverAndArgument, _) => "uses random state in",
        (_, WriteTarget.External, _) => "may change external state in",
        (_, _, InputSource.Clock) => "uses the system clock in",
        (_, _, InputSource.Random) => "uses randomness in",
        (_, _, InputSource.FileSystem) => "accesses the file system in",
        (_, _, InputSource.Process) => "uses process settings in",
        (_, _, InputSource.Console) => "accesses the console in",
        (_, _, InputSource.Runtime) => "uses runtime state in",
        _ => "calls"
    };
}
