using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

if (args is ["--storage-facade", var platformImage])
{
    StorageFacadeChecks.Run(File.ReadAllBytes(platformImage));
    return;
}

if (args is ["--stored-il", var readyToRun])
{
    StoredILChecks.Run(File.ReadAllBytes(readyToRun));
    return;
}

if (args is ["--heap-declarations", var declarationsSdk])
{
    HeapDeclarationSdkChecks.CheckSdk(declarationsSdk);
    return;
}

if (args is ["--heap-strings", var stringSdk])
{
    HeapStringSdkChecks.CheckSdk(stringSdk);
    return;
}

if (args is ["--heap-framework", var framework])
{
    FrameworkSdkChecks.CheckSdk(framework);
    return;
}

if (args is ["--heap-images", var callerImage, var dependencyImage])
{
    var primaryBytes = File.ReadAllBytes(callerImage);
    var library = File.ReadAllBytes(dependencyImage);
    HeapImageSdkChecks.CheckSdk(primaryBytes, library);
    HeapFriendSdkChecks.CheckSdk(primaryBytes, library);
    HeapRuntimeSdkChecks.CheckSdk(primaryBytes, library);
    return;
}

if (args is ["--heap-bits", var csharpImage])
{
    HeapBitsChecks.CheckSdk(File.ReadAllBytes(csharpImage));
    return;
}
if (args is ["--heap-arrays", var arrayImage])
{
    HeapArrayChecks.Run(arrayImage);
    return;
}
if (args is ["--heap-filters"])
{
    HeapFilterChecks.Run(export: true);
    return;
}
if (args is ["--heap-conditions"])
{
    HeapConditionChecks.Run(export: true);
    HeapQuantifierChecks.Run(export: true);
    HeapFreshConditionChecks.Run(export: true);
    return;
}
if (args is ["--predicates", var finite, var sdkDirectory])
{
    PredicateValidation.Export(finite, sdkDirectory);
    return;
}
if (args is ["--termination", var fixtures])
{
    TerminationValidation.Export(fixtures);
    return;
}
if (args is ["--shifts", var compilerImage])
{
    ShiftReplacement.Xml(compilerImage);
    return;
}
if (args is ["--division", var sdk])
{
    DivisionValidation.Export(sdk);
    return;
}
if (args is ["--condition-edits"] or ["--condition-edits", "--warm"])
{
    ConditionEdits.Run(args.Length == 2);
    return;
}
if (args is ["--conditions", var roslyn, var fixture])
{
    ConditionValidation.Export(roslyn, fixture);
    return;
}
if (args is ["--decisions", var implementation, var file])
{
    DecisionValidation.Export(implementation, file);
    return;
}
if (args is ["--words", var sdkImage, var sourceFile])
{
    WordValidation.Export(sdkImage, sourceFile);
    return;
}
if (args is ["--smt"] or ["--smt", _])
{
    Console.Write(SummaryValidation.Generate(args.Length == 2 ? args[1] : null));
    return;
}
if (args.Length != 0) throw new ArgumentException("Expected --storage-facade <CrossPlatEngine.dll>, --stored-il <Connections.Common.dll>, --heap-declarations <sdk>, --heap-strings <sdk>, --heap-framework <net472 directory>, --heap-images <caller.dll> <dependency.dll>, --heap-bits <CSharp.dll>, --heap-arrays <Roslyn.dll>, --heap-conditions, --heap-filters, --predicates <finite.py> <sdk>, --termination <sdk>, --shifts <Roslyn.dll>, --division <sdk>, --condition-edits [--warm], --words, --conditions or --decisions <Roslyn.dll> <source>, --smt [Spectre.Console.dll] or no arguments");

const string step = """
public static class Counter
{
    public static int Step(ref int a, ref int b)
    {
        a = checked(a + 1);
        return b;
    }
}
""";
const string caller = """
public static class Usage
{
    public static int F(int x) => Counter.Step(ref x, ref x);
}
""";
var source = Compile(step + "\n" + caller);
var sourceOnly = new AnalysisSession(source);
var summary = sourceOnly.Analyze("Usage.F");
Require(summary.Complete, summary.Reason ?? "missing summary");
Require(summary.Evaluate([41]).ReturnValue == 42, "updated local");
Require(summary.Evaluate([int.MaxValue]).Overflow, "checked failure");

static CSharpCompilation Compile(string code, string name = "Subject", params MetadataReference[] additional) =>
    CSharpCompilation.Create(name, [CSharpSyntaxTree.ParseText(code, path: "test.cs")],
        [MetadataReference.CreateFromFile(typeof(object).Assembly.Location), .. additional],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));

static void Require(bool condition, string detail)
{
    if (!condition) throw new Exception(detail);
}
Independent.Run();
StorageChecks.Run();
StorageWitnessChecks.Run();
StorageResultChecks.Run();
StorageReceiverChecks.Run();
StorageArgumentChecks.Run();
StorageFacadeChecks.Scope();
StorageCaseChecks.Run();
StorageCompositionChecks.Run();
StorageDemandChecks.Run();
StorageBodyFlowChecks.Run();
StorageTraceChecks.Run();
StorageReceiverIndexChecks.Run();
StorageEntryChecks.Run();
StorageTargetChecks.Run();
HeapChecks.Run();
HeapRecursionChecks.Run();
HeapLoopChecks.Run();
HeapConditionChecks.Run();
HeapAlternativeChecks.Run();
HeapConstructorChecks.Run();
HeapConstructorBindingChecks.Run();
HeapSignatureChecks.Run();
HeapSchemaChecks.Run();
HeapEffectChecks.Run();
HeapReuseChecks.Run();
HeapForChecks.Run();
HeapInstanceChecks.Run();
HeapHierarchyChecks.Run();
HeapAssumptionChecks.Run();
HeapBitsChecks.Run();
HeapCastChecks.Run();
HeapImageChecks.Run();
HeapInheritedChecks.Run();
HeapFriendChecks.Run();
HeapReadChecks.Run();
HeapRuntimeChecks.Run();
FrameworkIdentityChecks.Run();
HeapStringChecks.Run();
HeapDeclarationChecks.Run();
HeapAutoPropertyChecks.Run();
HeapScalarReadChecks.Run();
HeapDispatchChecks.Run();
HeapCallChecks.Run();
HeapSequenceChecks.Run();
HeapSwitchChecks.Run();
HeapQuantifierChecks.Run();
HeapComparisonChecks.Run();
HeapFreshConditionChecks.Run();
HeapFilterChecks.Run();
WordChecks.Run();
WordSessions.Run();
WordProofChecks.Run();
WordConditionChecks.Run();
InitializationChecks.Run();
DivisionChecks.Run();
ShiftChecks.Run();
ShiftValidation.Run();
ShiftReplacement.Check();
TerminationChecks.Run();
TerminationValidation.Check();
PredicateChecks.Run();

static byte[] Emit(CSharpCompilation compilation, bool referenceOnly = false)
{
    using var output = new MemoryStream();
    var result = compilation.Emit(output, options: new Microsoft.CodeAnalysis.Emit.EmitOptions(
        metadataOnly: referenceOnly, includePrivateMembers: !referenceOnly));
    Require(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    return output.ToArray();
}

var dependency = Compile(step, "Library");
byte[] image = Emit(dependency);
var client = Compile(caller, "Client", MetadataReference.CreateFromImage(image));
var mixed = new AnalysisSession(client, image);
var ilOnly = new AnalysisSession(implementation: Emit(source));
// A consumer without an initialization proof can rely only on results
// for ordinary entry. Keep the exception question separate from writes.
static void CheckEvents(WordSummary method, Frequency read, Frequency write, Frequency overflow)
{
    foreach (var (property, expected) in new[] { (WordEvent.ExternalRead, read),
        (WordEvent.ExternalWrite, write), (WordEvent.Overflow, overflow) })
    {
        var result = method.Classify(property);
        Require(result.Frequency == expected && result.Evidence.RequiredInitializations.IsEmpty,
            $"{method.Method} {property} expected {expected}: {result.Reason}");
    }
}
foreach (var session in new[] { sourceOnly, ilOnly, mixed })
{
    var local = session.AnalyzeWords("Usage.F");
    CheckEvents(local, Frequency.Never, Frequency.Never, Frequency.May);
    Require(local.Evaluate<int>([41]).ReturnValue == 42 &&
        local.Classify(WordEvent.Overflow).Example?.InputBits is [int.MaxValue], "private update or overflow");
}
CheckEvents(sourceOnly.AnalyzeWords("Counter.Step"), Frequency.Must, Frequency.May, Frequency.May);
var guards = new AnalysisSession(Compile("""
    static class Guards
    {
        static int Guard(int x) => x == int.MaxValue ? x : checked(x + 1);
        static int Unchecked(int x) => unchecked(x + 1);
        static int Clock(int x) => Unchecked(System.Environment.TickCount);
        static int Same(ref int x) { x = x | 0; return x; }
    }
    """));
foreach (string key in new[] { "Guards.Guard", "Guards.Unchecked" })
    CheckEvents(guards.AnalyzeWords(key), Frequency.Never, Frequency.Never, Frequency.Never);
CheckEvents(guards.AnalyzeWords("Guards.Same"), Frequency.Must, Frequency.Must, Frequency.Never);
CheckEvents(guards.AnalyzeWords("Guards.Clock"), Frequency.Unknown, Frequency.Unknown, Frequency.Unknown);

var old = sourceOnly.Analyze("Counter.Step");
Require(old.Throws == Frequency.May && old.ExternalReads == Frequency.Must &&
    old.ExternalWrites == Frequency.May && old.Exits.Length == 4, "separate normal and overflow exits");
Require(old.Verify(Property.ReturnsInputPlus, new(0, int.MinValue, int.MaxValue - 1),
    parameter: 0, offset: 1, cells: [0, 0]).Verdict == Verdict.Proved, "aliased relation");
Require(old.Verify(Property.ReturnsInputPlus, new(0, int.MinValue, int.MaxValue - 1),
    parameter: 1, cells: [0, 1]).Verdict == Verdict.Proved, "disjoint relation");
Require(old.Verify(Property.ReturnsInputPlus, new(0, int.MinValue, int.MaxValue - 1),
    parameter: 1, cells: [0, 0]).Verdict == Verdict.Refuted, "stale load rejected");

foreach (var session in new[] { sourceOnly, ilOnly, mixed })
{
    var f = session.Analyze("Usage.F");
    Require(f.Complete, f.Reason ?? "missing F");
    Require(f.Compare(summary).Verdict == Verdict.Proved && f.Dependencies.Length == 2, "F relation");
    Require(f.Verify(Property.NoExternalWrite).Verdict == Verdict.Proved &&
        f.ExternalReads == Frequency.Never && f.Throws == Frequency.May, "effects vs failure");
    var finding = f.Verify(Property.NoOverflow);
    Require(finding is { Verdict: Verdict.Refuted, Counterexample.Inputs: [int.MaxValue] } &&
        f.Evaluate([.. finding.Counterexample.Inputs]).Overflow, "exact counterexample");
    Require(f.Verify(Property.ReturnsInputPlus, new(0, int.MinValue, int.MaxValue - 1), offset: 1)
        .Verdict == Verdict.Proved, "safe domain");
    Require(f.Verify(Property.NoOverflow, new(0, 4, 3)).Verdict == Verdict.Unknown, "no vacuous proof");
    Require(f.Exits.Single(e => !e.Overflow).ReturnRange == (int.MinValue + 1, int.MaxValue), "range");
    foreach (int input in new[] { int.MinValue, -1, 0, 41, int.MaxValue - 1, int.MaxValue })
    {
        var point = f.Evaluate([input]);
        Require(point.ReturnValue == (input == int.MaxValue ? null : input + 1) &&
            point.After.SequenceEqual([input]) && point.Writes.IsEmpty, "private argument");
    }
}
Require(mixed.Analyze("Usage.F").Exits.All(e => e.Trace.Any(t => t.Contains("test.cs(")) &&
    e.Trace.Any(t => t.Contains("IL_"))), "mixed provenance");

foreach (var configuration in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
{
    var dll = Emit(source.WithOptions(source.Options.WithOptimizationLevel(configuration)));
    var stepIl = new AnalysisSession(implementation: dll).Analyze("Counter.Step");
    Require(stepIl.Compare(old).Verdict == Verdict.Proved, stepIl.Reason ?? "IL relation");
    var random = new Random(626);
    for (int i = 0; i < 1000; i++)
    {
        int a = i % 19 == 0 ? int.MaxValue : (int)random.NextInt64(int.MinValue, 1L + int.MaxValue);
        bool alias = i % 2 == 0;
        int b = alias || i % 3 == 0 ? a : random.Next();
        var point = stepIl.Evaluate([a, b], [0, alias ? 0 : 1]);
        bool overflow = a == int.MaxValue;
        int next = overflow ? a : a + 1;
        Require(point.Overflow == overflow && point.ReturnValue == (overflow ? null : alias ? next : b) &&
            point.After.SequenceEqual([next, alias ? next : b]) &&
            point.Writes.Length == (overflow ? 0 : 1), "IL oracle");
    }
}

byte[] wrap = Emit(Compile(step.Replace("checked", "unchecked"), "Library"));
var changed = mixed.Update(client, wrap);
var wrapped = changed.Analyze("Usage.F");
Require(wrapped.Compare(new AnalysisSession(client, wrap).Analyze("Usage.F")).Verdict == Verdict.Proved &&
    wrapped.Evaluate([int.MaxValue]).ReturnValue == int.MinValue &&
    wrapped.Verify(Property.NoOverflow).Verdict == Verdict.Proved, "incremental DLL change");
Require(summary.Compare(wrapped, Observe.Exception) is { Verdict: Verdict.Refuted, Counterexample.Inputs: [int.MaxValue] }
    && summary.Compare(wrapped, Observe.ExternalState).Verdict == Verdict.Proved, "projection");
var saved = new AnalysisSession(Compile(step.Replace("a = checked", "int old = b; a = checked")
    .Replace("return b", "return old"))).Analyze("Counter.Step");
Require(old.Compare(saved, Observe.ExternalState).Verdict == Verdict.Proved &&
    old.Compare(saved, Observe.Return) is { Verdict: Verdict.Refuted, Counterexample.Cells: [0, 0] },
    "read-before-write mutation");
var same = mixed.Update(client, image);
Require(ReferenceEquals(same.Analyze("Usage.F"), mixed.Analyze("Usage.F")) && same.Reused == 1, "validated reuse");
foreach (var absent in new byte[]?[] { null, [1, 2], Emit(dependency, true), Emit(Compile(step, "Other")),
    Emit(Compile(step.Replace("public static int Step", "private static int Step"), "Library")),
    Emit(Compile(step.Replace("ref int b", "int b"), "Library")),
    Emit(Compile(step.Replace("public static int Step", "static Counter() { } public static int Step"), "Library")) })
{
    var lost = mixed.Update(client, absent).Analyze("Usage.F");
    Require(!lost.Complete && lost.Verify(Property.NoExternalWrite).Verdict == Verdict.Unknown &&
        lost.ExternalWrites == Frequency.Unknown && lost.Compare(summary).Verdict == Verdict.Unknown, "unresolved DLL");
}

var rules = Compile("""
public static class Rules
{
    public static int Sign(int x) => x < 0 ? -1 : 1;
    public static int Clamp(int x) => x < 0 ? 0 : x > 100 ? 100 : x;
    public static int Equivalent(int x) { if (x >= 100) return 100; if (x < 0) return 0; return x; }
    public static int Guard(int x) => x != int.MaxValue && checked(x + 1) > x ? 1 : 0;
    public static int Bound(int x) { int i = 0; while (i < 3) { i = i + 1; } return i; }
    public static int Unbound(int x) { while (x > 0) { x = x - 1; } return x; }
    public static int Sum(int x, int y) => x + y;
    public static int User(int x) => x == 0 ? 0 : Sum(x, x);
    public static int Bad(int x) => int.Parse(x.ToString());
    public static int Stateful(int x) => ++count;
    public static int Float(int x) => (int)(x + 1.0);
    public static int Callback(int x) => ((System.Func<int>)(() => x))();
    public static int Generic<T>(int x) => x;
    public static int Null(int x) => ((string)null).Length;
    public static async System.Threading.Tasks.Task<int> Async(int x) => await System.Threading.Tasks.Task.FromResult(x);
    private static int count;
}
""");
var rulesSource = new AnalysisSession(rules);
var rulesIl = new AnalysisSession(implementation: Emit(rules));
foreach (var session in new[] { rulesSource, rulesIl })
{
    var sign = session.Analyze("Rules.Sign");
    Require(sign.Complete && sign.Evaluate([-1]).ReturnValue == -1, sign.Reason ?? "negative constant");
    var clamp = session.Analyze("Rules.Clamp");
    Require(clamp.Verify(Property.ReturnsInRange, minimum: 0, maximum: 100).Verdict == Verdict.Proved &&
        clamp.Compare(session.Analyze("Rules.Equivalent")).Verdict == Verdict.Proved, clamp.Reason ?? "clamp");
    var guard = session.Analyze("Rules.Guard");
    Require(guard.Throws == Frequency.Never && guard.Evaluate([int.MaxValue]).ReturnValue == 0,
        guard.Reason ?? "short circuit");
    var bounded = session.Analyze("Rules.Bound");
    Require(bounded.Complete && bounded.Evaluate([0]).ReturnValue == 3, bounded.Reason ?? "loop");
    foreach (string name in new[] { "Bad", "Stateful", "Float", "Callback", "Generic", "Null", "Async", "User" })
        Require(!session.Analyze("Rules." + name).Complete, "unsupported " + name);
}
Require(new AnalysisSession(rules, options: new(250)).Analyze("Rules.Unbound").Reason == "Work limit", "loop cap");
Require(!rulesSource.Update(rules, options: new(1)).Analyze("Rules.Clamp").Complete, "limit change");
Require(new AnalysisSession(rules, options: new(TimeLimit: TimeSpan.Zero)).Analyze("Rules.Clamp").Reason == "Time limit",
    "timeout");
try
{
    rulesSource.Analyze("Rules.Clamp", new CancellationToken(true));
    throw new Exception("no cancellation");
}
catch (OperationCanceledException) { }
Console.WriteLine("Passed independent, source/IL/mixed, contracts, mutation, observation, invalidation and limit checks.");

var clampProgram = Compile("""
public static class Range
{
    public static int Safe(int x, int l, int h) => l <= h ? System.Math.Clamp(x, l, h) : 0;
    public static int Unsafe(int x, int l, int h) => System.Math.Clamp(x, l, h);
    public static int Manual(int x, int l, int h) => l > h ? 0 : x < l ? l : x > h ? h : x;
}
""");
var contract = new AnalysisOptions(TrustMathClamp: true);
byte[] clampImage = Emit(clampProgram);
foreach (var test in new[] { new AnalysisSession(clampProgram, options: contract),
    new AnalysisSession(implementation: clampImage, options: contract) })
{
    var safe = test.Analyze("Range.Safe");
    Require(safe.Complete && safe.Dependencies.Any(d => d.Kind == EvidenceKind.TrustedContract) &&
        safe.Compare(test.Analyze("Range.Manual")).Verdict == Verdict.Proved, safe.Reason ?? "trusted clamp");
    Require(!test.Analyze("Range.Unsafe").Complete, "conditional contract");
    bool fromIL = safe.Dependencies.Any(d => d.Kind == EvidenceKind.IL);
    Require(!test.Update(fromIL ? null : clampProgram, fromIL ? clampImage : null, AnalysisOptions.Offline)
        .Analyze("Range.Safe").Complete,
        "trust withdrawn");
}
var shadow = Compile("""
namespace System { public static class Math { public static int Clamp(int v,int l,int h) => 42; } }
public static class Client { public static int Use(int x) => System.Math.Clamp(x, 1, 10); }
""");
foreach (var test in new[] { new AnalysisSession(shadow, options: contract),
    new AnalysisSession(implementation: Emit(shadow), options: contract) })
{
    var actual = test.Analyze("Client.Use");
    Require(actual.Complete && actual.Evaluate([4]).ReturnValue == 42 &&
        actual.Dependencies.All(d => d.Kind != EvidenceKind.TrustedContract), "shadow framework type");
}
Console.WriteLine("Passed conditional contract, revocation and same-name method checks.");

// Two methods can agree on results even when a compiler legitimately drops a dead load.
var dead = Compile("public static class D { public static int Read(ref int a, ref int b) { int old = a; return b; } }");
var d1 = new AnalysisSession(dead).Analyze("D.Read");
var d2 = new AnalysisSession(implementation: Emit(dead)).Analyze("D.Read");
Require(d1.Compare(d2, Observe.Exception | Observe.Return | Observe.ExternalState).Verdict == Verdict.Proved &&
    d1.Compare(d2, Observe.Accesses).Verdict == Verdict.Refuted, "dead read is observation dependent");

var init = Compile("""
using System.Runtime.CompilerServices;
public static class Module
{
    [ModuleInitializer] public static void Setup() { }
    public static int Read(int x) => x;
}
""");
foreach (var test in new[] { new AnalysisSession(init), new AnalysisSession(implementation: Emit(init)) })
    Require(!test.Analyze("Module.Read").Complete, "module initialization");
var error = Compile("public class Error { public static int Read(int x) => unknown; }");
Require(!new AnalysisSession(error).Analyze("Error.Read").Complete, "compile errors");
var setting = Compile("public class C { public static int Add(int x) => x + 1; }");
var uncheckedSession = new AnalysisSession(setting);
Require(uncheckedSession.Analyze("C.Add").Throws == Frequency.Never, "default unchecked");
var checkedSetting = setting.WithOptions(setting.Options.WithOverflowChecks(true));
Require(uncheckedSession.Update(checkedSetting).Analyze("C.Add").Throws == Frequency.May, "compiler setting");
Console.WriteLine("Passed dead-load, module initialization, binding and checked-setting controls.");

Require(old.CheckDisjointAccess([1, 2], old, [3, 2]).Verdict == Verdict.Proved, "shared read only");
Require(old.CheckDisjointAccess([1, 2], old, [2, 3]).Verdict == Verdict.Unknown, "possible conflict");
Require(old.CheckDisjointAccess([1, 1], old, [2, 2]).Verdict == Verdict.Proved, "separate writes");
Require(old.Project(new WriteLimit()) == 1 && summary.Project(new WriteLimit()) == 0, "client domain");
Console.WriteLine("Passed paired footprints and client projection.");

var arithmetic = Compile("""
public static class Arithmetic
{
    public static int Mix(int x, int y) => unchecked(x * 16777619 + y - 3);
    public static int Same(int x, int y) => unchecked(16777618 * x + x - (3 - y));
    public static int Other(int x, int y) => unchecked(16777618 * x + y - 3);
    public static int Both(int x) => Mix(x, x);
    public static int Next(int x) => unchecked(-x);
    public static int Twice(int x) => unchecked(2 * x);
    public static int Assign(int x) { int y = x; y = y * 3; x = x - y; return x; }
    public static int Nonlinear(int x) => x * x;
    public static int Strict(int x) => checked(x * 16777619);
    public static int Guard(int x) => unchecked(2 * x) == 0 ? checked(x - 1) : x;
    public static int Store(ref int x) { x = 1; return x; }
    public static int Hidden(int x) => System.Environment.TickCount * 0;
}
""");
var simple = new AnalysisSession(arithmetic);
var debugMath = arithmetic.WithOptions(arithmetic.Options.WithOptimizationLevel(OptimizationLevel.Debug));
foreach (var test in new[] { simple, new AnalysisSession(implementation: Emit(arithmetic)),
    new AnalysisSession(implementation: Emit(debugMath)) })
{
    var mix = test.AnalyzeAffine("Arithmetic.Mix");
    Require(mix.Complete && mix.Coefficients.SequenceEqual([16777619, 1]) && mix.Constant == -3,
        mix.Reason ?? "affine coefficient");
    Require(mix.Compare(test.AnalyzeAffine("Arithmetic.Same")).Verdict == Verdict.Proved, "normal form");
    Require(ReferenceEquals(mix, test.AnalyzeAffine("Arithmetic.Mix")), "same-snapshot affine hit");
    try
    {
        test.AnalyzeAffine("Arithmetic.Mix", new CancellationToken(true));
        throw new Exception("missed cancellation on cached affine result");
    }
    catch (OperationCanceledException) { }
    var changedExpression = test.AnalyzeAffine("Arithmetic.Other");
    var diff = mix.Compare(changedExpression);
    Require(diff is { Verdict: Verdict.Refuted, Counterexample: { } point } &&
        mix.Evaluate([.. point.Inputs]) != changedExpression.Evaluate([.. point.Inputs]), "unit witness");
    var both = test.AnalyzeAffine("Arithmetic.Both");
    Require(both.CoversAllInt32 == Verdict.Refuted && both.Evaluate([int.MinValue]) == -3, "composition");
    Require(test.AnalyzeAffine("Arithmetic.Next").Evaluate([int.MinValue]) == int.MinValue, "negate min");
    var assigned = test.AnalyzeAffine("Arithmetic.Assign");
    Require(assigned.Complete && assigned.Coefficients.SequenceEqual([-2]), assigned.Reason ?? "private stores");
    var twice = test.AnalyzeAffine("Arithmetic.Twice");
    Require(twice.CoversAllInt32 == Verdict.Refuted && twice.ExcludedValue == 1 && twice.Evaluate([int.MinValue]) == 0, "even factor");
    foreach (var key in new[] { "Nonlinear", "Strict", "Guard", "Store", "Hidden" })
    {
        var rejected = test.AnalyzeAffine("Arithmetic." + key);
        Require(!rejected.Complete && rejected.CoversAllInt32 == Verdict.Unknown &&
            rejected.Compare(mix).Verdict == Verdict.Unknown, "affine cutoff " + key);
    }
    Require(!test.Analyze("Arithmetic.Mix").Complete, "no implicit conversion to ordered constraints");
}
var newArithmetic = Compile(arithmetic.SyntaxTrees.Single().ToString().Replace("16777619", "16777620"));
var edit = simple.Update(newArithmetic).AnalyzeAffine("Arithmetic.Both");
Require(edit.CoversAllInt32 == Verdict.Proved &&
    edit.Compare(new AnalysisSession(newArithmetic).AnalyzeAffine("Arithmetic.Both")).Verdict == Verdict.Proved,
    "affine transitive invalidation");
Require(simple.Update(arithmetic, options: new(1)).AnalyzeAffine("Arithmetic.Both").Reason == "Work limit",
    "affine query budget");
var prices = Compile("public static class Prices { public static int Net(int a, int b) => a * 3 + b; }", "Prices");
var rates = Emit(prices);
var bill = Compile("public static class Bill { public static int Cost(int a) => Prices.Net(a + 1, a * 2); }",
    "Billing", MetadataReference.CreateFromImage(rates));
var pricing = new AnalysisSession(bill, rates);
var cost = pricing.AnalyzeAffine("Bill.Cost");
Require(cost.Complete && cost.Coefficients.SequenceEqual([5]) && cost.Constant == 3 &&
    cost.Dependencies.Select(d => d.Kind).ToHashSet().SetEquals([EvidenceKind.IL, EvidenceKind.Source]),
    cost.Reason ?? "mixed affine call");
var revision = Emit(Compile(prices.SyntaxTrees.Single().ToString().Replace("a * 3", "a * 4"), "Prices"));
var changedCost = pricing.Update(bill, revision).AnalyzeAffine("Bill.Cost");
Require(changedCost.Coefficients.SequenceEqual([6]) && cost.Compare(changedCost).Verdict == Verdict.Refuted &&
    changedCost.Compare(new AnalysisSession(bill, revision).AnalyzeAffine("Bill.Cost")).Verdict == Verdict.Proved,
    "affine IL invalidation");
Require(!pricing.Update(bill).AnalyzeAffine("Bill.Cost").Complete, "withdrawn IL dependency");
Console.WriteLine("Passed modular arithmetic, substitution, mutation and invalidation.");

const string overloads = """
public static class Group
{
    public static int K(int x) => unchecked(x * 3 + 1);
    private static int K(ref int x) { x = checked(x + 1); return x; }
    public static int K(int x, int y) => unchecked(x - y);
    public static int K<T>(int x) => -17;
    public static int K(long x) => 17;
    public static int K() => K(2);
    public static int A(int x) => K(x);
    public static int B(int x) => K(ref x);
    public static int D(int x) => K(x, x);
    public static int Only<T>(int x) => 1;
}
""";
var group = Compile(overloads, "GroupLibrary");
var bySource = new AnalysisSession(group);
foreach (var test in new[] { bySource, new AnalysisSession(implementation: Emit(group)),
    new AnalysisSession(implementation: Emit(group.WithOptions(group.Options.WithOptimizationLevel(OptimizationLevel.Debug)))) })
{
    Require(!test.Analyze("Group.K").Complete && !test.AnalyzeAffine("Group.K").Complete, "ambiguous name");
    Require(!test.Analyze("Group.Only(int)").Complete && !test.AnalyzeAffine("Group.K(ref int,int)").Complete,
        "no match");
    var byReference = test.Analyze("Group.K(ref int)");
    Require(byReference.Complete && byReference.Evaluate([3]).ReturnValue == 4 &&
        byReference.ExternalWrites == Frequency.May && byReference.Evaluate([int.MaxValue]).Overflow,
        byReference.Reason ?? "ref overload");
    Require(test.AnalyzeAffine("Group.K(int)").Evaluate([3]) == 10 &&
        test.AnalyzeAffine("Group.K(int,int)").Evaluate([3, 2]) == 1 &&
        test.AnalyzeAffine("Group.K()").Evaluate([]) == 7, "value overloads");
    Require(test.AnalyzeAffine("Group.A").Evaluate([6]) == 19 &&
        test.AnalyzeAffine("Group.D").Evaluate([6]) == 0, "bound overloads");
    var through = test.Analyze("Group.B");
    Require(through.Throws == Frequency.May && through.ExternalWrites == Frequency.Never &&
        through.Dependencies.Any(d => d.Method == "Group.K(ref int)"), "private overloaded dependency");
}
var replaceGroup = Compile(overloads.Replace("x * 3", "x * 5"), "GroupLibrary");
var reselected = bySource.Update(replaceGroup);
Require(reselected.AnalyzeAffine("Group.A").Evaluate([6]) == 31 &&
    ReferenceEquals(reselected.Analyze("Group.B"), bySource.Analyze("Group.B")), "independent overload edits");
var externalGroup = Compile("public static class Use { public static int A(int x) => Group.K(x); }",
    "UseGroup", MetadataReference.CreateFromImage(Emit(group)));
var groupSession = new AnalysisSession(externalGroup, Emit(group));
Require(groupSession.AnalyzeAffine("Use.A").Evaluate([2]) == 7, "external overloaded call");
var hidden = Compile(overloads.Replace("public static int K(int x)", "private static int K(int x)"), "GroupLibrary");
Require(!groupSession.Update(externalGroup, Emit(hidden)).AnalyzeAffine("Use.A").Complete, "private replacement");
Console.WriteLine("Passed exact signature selection, unresolved overloads and selective invalidation.");

const string original = """
    public static partial class Init { public static int F(int x) => x + 1; }
    public static class Wrapper { public static int G(int x) => Init.F(x); }
    """;
var initBaseline = new AnalysisSession(Compile(original));
Require(initBaseline.Analyze("Wrapper.G").Complete && initBaseline.AnalyzeAffine("Wrapper.G").Complete,
    "ordinary static type");
foreach (var mode in new[] { OptimizationLevel.Debug, OptimizationLevel.Release })
{
    var decimalConstant = Compile(original + "\npublic static partial class Init { const decimal N = 17.5m; }");
    decimalConstant = decimalConstant.WithOptions(decimalConstant.Options.WithOptimizationLevel(mode));
    Require(decimalConstant.Assembly.GetTypeByMetadataName("Init")!.StaticConstructors.IsEmpty,
        "Roslyn fixture must exercise the hidden initializer case");
    var referenceMarked = Compile("[assembly: System.Runtime.CompilerServices.ReferenceAssembly]\n" + original);
    referenceMarked = referenceMarked.WithOptions(referenceMarked.Options.WithOptimizationLevel(mode));
    foreach (var change in new[] { decimalConstant, referenceMarked })
    {
        foreach (var test in new[] { initBaseline.Update(change), new AnalysisSession(change),
            new AnalysisSession(implementation: Emit(change)) })
        foreach (string key in new[] { "Init.F", "Wrapper.G" })
            Require(!test.Analyze(key).Complete && !test.AnalyzeAffine(key).Complete,
                "hidden initializer or reference assembly: " + key);
    }
}
var allowed = Compile(original + "\npublic static partial class Init { const int N = 17; }");
Require(initBaseline.Update(allowed).Analyze("Wrapper.G").Complete &&
    new AnalysisSession(implementation: Emit(allowed)).AnalyzeAffine("Wrapper.G").Complete,
    "metadata literal needs no initialization");
const string escaped = """
    namespace @class.@event { public static class V { public static int Pick(int x) => x + 3; } }
    """;
const string useEscaped = "public static class Entry { public static int G(int x) => @class.@event.V.Pick(x); }";
var escapedImage = Emit(Compile(escaped, "Escaped"));
var together = Compile(escaped + "\n" + useEscaped);
foreach (var test in new[] { new AnalysisSession(together),
    new AnalysisSession(implementation: Emit(together)),
    new AnalysisSession(Compile(useEscaped, "Caller", MetadataReference.CreateFromImage(escapedImage)), escapedImage) })
    Require(test.Analyze("Entry.G").Evaluate([4]).ReturnValue == 7 &&
        test.AnalyzeAffine("Entry.G").Evaluate([4]) == 7, "namespace identity");
Console.WriteLine("Passed synthesized initializer, reference assembly and escaped namespace checks.");

foreach (var test in new[] { new AnalysisSession(source), new AnalysisSession(client, image),
    new AnalysisSession(implementation: Emit(source)) })
{
    Require(test.TryPrepareMethod("Usage.F", out var reason) && reason == null &&
        test.Retained == 0 && test.Computed == 0, reason ?? "only prepare the caller");
    Require(test.Analyze("Usage.F").Compare(summary).Verdict == Verdict.Proved, "prepared binding");
    Require(!test.TryPrepareMethod("Invalid.Method", out var missing) && missing != null, "missing entry");
    using var canceled = new CancellationTokenSource();
    canceled.Cancel();
    try
    {
        test.TryPrepareMethod("Usage.F", out _, canceled.Token);
        throw new Exception("prepared lookup skipped cancellation");
    }
    catch (OperationCanceledException e) when (e.CancellationToken == canceled.Token) { }
}
var callerOnly = new AnalysisSession(client);
Require(callerOnly.TryPrepareMethod("Usage.F", out _) && !callerOnly.Analyze("Usage.F").Complete,
    "binding the caller cannot establish the callee");
var preparedGroup = new AnalysisSession(group);
Require(preparedGroup.TryPrepareMethod("Group.A", out _) &&
    preparedGroup.AnalyzeAffine("Group.A").Evaluate([2]) == 7 &&
    preparedGroup.Update(replaceGroup).AnalyzeAffine("Group.A").Evaluate([2]) == 11, "edited callee");
foreach (var limit in new[] { new AnalysisOptions(0), new AnalysisOptions(TimeLimit: TimeSpan.Zero) })
{
    var limited = new AnalysisSession(group, options: limit);
    string expected = limit.WorkLimit == 0 ? "Work limit" : "Time limit";
    Require(limited.TryPrepareMethod("Group.A", out _) && limited.Analyze("Group.A").Reason == expected &&
        limited.AnalyzeAffine("Group.A").Reason == expected && limited.Retained == 0, "budget after preparation");
}
Console.WriteLine("Passed preparation, canceled lookup, missing callees and budget controls.");

// The caller may overwrite the original array or supply an equal copy.
const string api = """
    namespace One { public static class Api
    {
        public static int Secret(int x) => x + 1;
        private static int Secret(int x, int y) => y;
        public static int Through(int x) => Secret(x);
    }}
    namespace Two { public static class Api { public static int Secret(int x) => x + 9; } }
    namespace 地域.設定 { public static class Api { public static int Secret(int x) => x + 4; } }
    """;
var firstImage = Emit(Compile(api, "Versioned"));
var buffer = firstImage.ToArray();
var firstSession = new AnalysisSession(implementation: buffer);
var firstAnswer = firstSession.Analyze("One.Api.Secret(int)");
var firstFormula = firstSession.AnalyzeAffine("One.Api.Secret(int)");
var sameBytes = firstSession.Update(implementation: buffer.ToArray());
Require(ReferenceEquals(sameBytes.Analyze("One.Api.Secret(int)"), firstAnswer) &&
    ReferenceEquals(sameBytes.AnalyzeAffine("One.Api.Secret(int)"), firstFormula), "equal snapshots");
var changedBytes = Emit(Compile(api.Replace("x + 1", "x + 2"), "Versioned"));
Require(changedBytes.Length == buffer.Length && !changedBytes.SequenceEqual(buffer), "same-length fixture");
changedBytes.CopyTo(buffer, 0);
var overwritten = firstSession.Update(implementation: buffer);
Array.Clear(buffer);
Require(firstSession.Analyze("One.Api.Through").Evaluate([5]).ReturnValue == 6 &&
    sameBytes.AnalyzeAffine("One.Api.Through").Evaluate([5]) == 6 &&
    overwritten.Analyze("One.Api.Secret(int)").Evaluate([5]).ReturnValue == 7 &&
    overwritten.AnalyzeAffine("One.Api.Through").Evaluate([5]) == 7 &&
    overwritten.Analyze("One.Api.Secret(int)").Dependencies.Single().Version != firstAnswer.Dependencies.Single().Version,
    "in-place replacement, old snapshot and evidence");
Require(overwritten.Analyze("Two.Api.Secret").Evaluate([5]).ReturnValue == 14 &&
    overwritten.Analyze("地域.設定.Api.Secret").Evaluate([5]).ReturnValue == 9 &&
    !overwritten.Analyze("one.Api.Secret").Complete && !overwritten.Analyze(".Api.Secret").Complete,
    "qualified metadata names");
Require(!overwritten.Update(implementation: buffer).Analyze("One.Api.Secret(int)").Complete &&
    !overwritten.Update().AnalyzeAffine("One.Api.Secret(int)").Complete, "corrupt or removed image");

var users = Compile("""
    public static class U
    {
        public static int Direct(int x) => One.Api.Secret(x);
        public static int Via(int x) => One.Api.Through(x);
    }
    """, "Consumers", MetadataReference.CreateFromImage(firstImage));
var usersBefore = new AnalysisSession(users, firstImage);
Require(usersBefore.Analyze("U.Direct").Complete && usersBefore.AnalyzeAffine("U.Direct").Complete, "public call");
var nowPrivate = Emit(Compile(api.Replace("public static int Secret", "private static int Secret"), "Versioned"));
foreach (bool viaFirst in new[] { true, false })
{
    var usersAfter = usersBefore.Update(users, nowPrivate);
    foreach (bool via in new[] { viaFirst, !viaFirst })
    {
        string name = via ? "U.Via" : "U.Direct";
        if (via)
            Require(usersAfter.Analyze(name).Dependencies.Any(d => d.Method == "One.Api.Secret(int)"),
                "same target key as the direct external call");
        Require(usersAfter.Analyze(name).Complete == via && usersAfter.AnalyzeAffine(name).Complete == via,
            "internal and external access must be checked separately");
    }
}
Console.WriteLine("Passed image replacement, immutable snapshot and visibility controls.");

sealed class WriteLimit : IExitDomain<int>
{
    public int Abstract(Exit exit) => exit.Accesses.Count(a => a.Write);
    public int Join(int left, int right) => Math.Max(left, right);
}
