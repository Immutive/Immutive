# Inspect the behavior of C# and implementation assemblies

[日本語](README.ja.md) · [Research issue #626](https://github.com/Immutive/Immutive/issues/626)

Passing one variable to two reference parameters can change the return value. Use one summary to check the result and whether the caller writes outside its frame. Immutive.SemanticsAnalysis is a working name for this unpublished research library.

[Check the exported summaries against independent specifications](report.ja.md#p4p7実装が返した要約の検査) with the optional Z3 test. The library itself uses no solver.

[Check writes when virtual targets are unknown](#check-effects-with-unresolved-calls)

## Example

Use .NET SDK 10.0.405, reference the [library project](src/Immutive.SemanticsAnalysis.csproj) and the SDK Roslyn assemblies as in the [independent consumer](checks/Checks.csproj). Let `compilation` be a successfully bound C# compilation with these methods.

```csharp
static class Counter
{
    public static int Step(ref int a, ref int b) { a = checked(a + 1); return b; }
}
static class Usage
{
    public static int F(int x) => Counter.Step(ref x, ref x);
}
```

```csharp
using Immutive.SemanticsAnalysis;

var session = new AnalysisSession(compilation);
var f = session.Analyze("Usage.F");
if (!f.Complete) { Console.WriteLine(f.Reason); return; }
Console.WriteLine(f.ExternalWrites); // Never
Console.WriteLine(f.Throws);         // May
Console.WriteLine(f.Evaluate([41]).ReturnValue); // 42
var safe = f.Verify(Property.ReturnsInputPlus,
    new Precondition(0, int.MinValue, int.MaxValue - 1), offset: 1);
Console.WriteLine(safe.Verdict); // Proved
var failure = f.Verify(Property.NoOverflow);
Console.WriteLine(failure.Counterexample!.Inputs[0]); // 2147483647

var step = session.Analyze("Counter.Step");
Console.WriteLine(step.Evaluate([41, 41], cells: [0, 0]).ReturnValue); // 42
Console.WriteLine(step.Evaluate([41, 41], cells: [0, 1]).ReturnValue); // 41
```

`Evaluate` reads the derived relation at a point. For multiple refs, supply one ID per argument. Equal IDs designate one location and must have equal initial values. A conflicting assignment throws. If aliasing is unknown, use `Verify` over all partitions. Parameter indices start at zero in signature order.

For unchecked sums and constant multiples, inspect the coefficients and constant across every wrap. Add `public static int Twice(int x) => unchecked(2 * x);` to `Usage` above.

```csharp
var twice = session.AnalyzeAffine("Usage.Twice");
if (!twice.Complete) { Console.WriteLine(twice.Reason); return; }
Console.WriteLine(twice.Evaluate([int.MinValue])); // 0
Console.WriteLine(twice.CoversAllInt32); // Refuted
```

The result is always even, so some Int32 values cannot occur. `AnalyzeAffine` handles straight-line value computations and their direct calls. Checked arithmetic, conditional branches and operations through references yield unknown for this query.

For overloads, supply the exact parameter list, such as `Counter.Step(ref int,ref int)`. An ambiguous name alone yields unknown. Use `()` for an exact zero-parameter method. Only ordinary static, non-generic methods qualify.

Use metadata names, omitting C# identifier escapes such as `@`. Reference assemblies and methods with unresolved type initialization yield unknown. Even a decimal constant in another partial declaration may introduce a type initializer.

## Bit operations and checked arithmetic

Add this method to `Counter` **before** creating the compilation and session. It returns the lowest set bit and clears it in the caller's cell.

```csharp
public static ulong Take(ref ulong bits)
{
    ulong bit = bits & unchecked(0UL - bits);
    bits &= bits - 1;
    return bit;
}
```

```csharp
var take = session.AnalyzeWords("Counter.Take(ref ulong)");
if (!take.Complete) { Console.WriteLine(take.Reason); return; }
var sample = take.Evaluate<ulong>([12]);
Console.WriteLine(sample.ReturnValue); // 4
Console.WriteLine(sample.After[0]);    // 8
```

With zero input, the second subtraction throws before the write if overflow checking is enabled. Otherwise the method stores and returns zero. Use `sample.Overflow` to distinguish the outcomes. `Evaluate<long>` would be a type error here. Match the method's exact type.

`AnalyzeWords` accepts one of `int`, `uint`, `long` or `ulong` throughout the signature, including references. It tracks addition, subtraction, bitwise operations, comparisons, forward branches and direct calls within that type. Mixed signatures, multiplication, backward branches and unsupported conversions yield unknown. The query has its own cache and uses the same session budgets. `TryPrepareMethod` prepares the original Int32 queries only.

Shifts support `<<`, `>>` and `>>>` with a constant C# int count, or a variable count in int methods. C# uses the low five or six bits of the count. For IL the count must be provably in range. An arithmetic right shift rounds down, so `-33 >> 5` gives `-2`. [Shift rules and a UTF-16 replacement (Japanese)](shifts.ja.md).

For division and remainder, the divisor must reduce to a positive power-of-two constant in the expression graph. Signed division rounds toward zero. For example, `-33 / 32` gives `-1`, and `-33 % 32` gives `-1`. Other divisors can yield unknown, including zero and negative constants. [Scope and independent verification (Japanese)](division.ja.md).

`WordSummary.Nodes` stores an ordered expression graph. Each exit specifies the reference partition and a conjunction of tests. Some guards may be unsatisfiable. Do not count raw exits to infer frequency. `After` gives the final state for references and the original input for a private value parameter. See the [independent validation](words.ja.md).

## Comparisons and counterexamples

Compare `take` above with `checkedTake` from the same source with overflow checking enabled. For a possible but avoidable event, inspect both an example and a non-example.

```csharp
var checkedTake = new AnalysisSession(compilation.WithOptions(
    compilation.Options.WithOverflowChecks(true))).AnalyzeWords("Counter.Take(ref ulong)");
var overflow = checkedTake.Classify(WordEvent.Overflow);
Console.WriteLine(overflow.Frequency); // May
var change = take.Compare(checkedTake);
if (change.Counterexample is { } input)
{
    Console.WriteLine(input.InputBits[0]);                     // 0
    Console.WriteLine(input.Replay<ulong>(checkedTake).Overflow); // True
}
var odd = new WordDomain([new WordMask(0, 1, 1)]);
Console.WriteLine(take.Compare(checkedTake, domain: odd).Verdict); // Proved
```

A mask selects values with `(input & Mask) == Bits`. Omit cell IDs to quantify over all valid alias partitions. The default observations include return, exception, final external state and the ordered external reads and writes. Select a subset with `Observe`. Inspect `Reason` on `Unknown`. The result retains the domain and the exact summaries it concerns. [Semantics and measurements (Japanese)](decisions.ja.md).

## Find inputs that allow a substitution

Select one argument to express the condition in. The result covers precisely the values for which the selected observations agree for every choice of the other arguments and valid reference sharing.

```csharp
var allowed = take.SubstitutionCondition(checkedTake, parameter: 0);
if (!allowed.Complete) { Console.WriteLine(allowed.Reason); return; }
Console.WriteLine(allowed.Count);         // 18446744073709551615
Console.WriteLine(allowed.Accepts(0UL));  // False
Console.WriteLine(allowed.Accepts(12UL)); // True
```

Here every nonzero input qualifies. Observing only the final external state also admits zero. Obtain both summaries again after an implementation or settings change. [Alignment and incremental checks (Japanese)](conditions.ja.md).

## When prior type initialization is known

Ordinary queries remain inconclusive when type initialization could affect entry. If the declaring type has already completed initialization successfully, an IL-only session can analyze the body of a leaf under that explicit assumption.

Here `image` contains the bytes of `DotnetTools/dotnet-format/Microsoft.Build.dll` from SDK 10.0.405.

```csharp
var il = new AnalysisSession(implementation: image);
var leaf = il.AnalyzeWordsAfterInitialization("Microsoft.Build.Evaluation.IntrinsicFunctions.Add(long,long)");
if (!leaf.Complete) { Console.WriteLine(leaf.Reason); return; }
Console.WriteLine(leaf.RequiredInitialization);
var writes = leaf.Classify(WordEvent.ExternalWrite);
Console.WriteLine(writes.Frequency);
```

This query assumes prior success. It cannot establish reachability or account for initialization effects and failures. Check the obligations for both sides in `Evidence.RequiredInitializations` before using a result to suppress a diagnostic or allow a rewrite. [Specification, controls and coverage (Japanese)](initialization.ja.md).

## Check termination for each input

Let `compilation` contain this class, with unchecked arithmetic for the counter. An arithmetic right shift preserves the sign, so negative values never reach zero.

```csharp
static class Loops
{
    public static int Shift(int x)
    {
        int n = 0;
        while (0 != (x >>= 1)) { n++; }
        return n;
    }
}
```

```csharp
var ends = new AnalysisSession(compilation).AnalyzeTermination("Loops.Shift");
if (!ends.Complete) throw new InvalidOperationException(ends.Reason);
Console.WriteLine(ends.Classify(4));                       // Return
Console.WriteLine(ends.Classify(-1));                      // Diverge
Console.WriteLine(ends.Count(TerminationKind.Diverge));    // 2147483648
Console.WriteLine(ends.BackwardJumpBound);                 // 30
```

`AnalyzeTermination` distinguishes a normal return, an overflow exception and divergence for static int methods with one by-value int parameter. Calls, unresolved initialization and a nonempty evaluation stack at a backward jump are unsupported. On budget exhaustion `Complete` is false and classification and counting are unavailable.

`Condition(kind)` tests membership in an outcome set. Use its `TryGetExample(out int input)` to obtain a sample. `BackwardJumpBound` bounds backward jumps in the analyzed representation for finite executions. It is null if no execution terminates or analysis is incomplete. It measures neither time nor source-level iterations. Return values require a separate query. [Scope and independent checks (Japanese)](termination.ja.md).

## Find every integer that satisfies a rule

Consider a compilation containing this method.

```csharp
static class Orders
{
    public static bool Registered(long id) => id > 0;
}
```

```csharp
var rule = new AnalysisSession(compilation).AnalyzePredicate("Orders.Registered(long)");
if (!rule.Complete) { Console.WriteLine(rule.Reason); return; }
Console.WriteLine(rule.Count(PredicateOutcome.True));          // 9223372036854775807
Console.WriteLine(rule.Classify(0L));                          // False
var accepts = rule.Condition(PredicateOutcome.True);
Console.WriteLine(accepts.Contains(1L));                       // True
Console.WriteLine(rule.Count(PredicateOutcome.Overflow));      // 0
```

`AnalyzePredicate` accepts acyclic static Boolean methods with one by-value `int`, `uint`, `long` or `ulong` argument and no calls. It honors short-circuit evaluation and separates true, false and overflow. Use the exact input type in `accepts.TryGetExample(out long example)`. Counts use `UInt128` to represent up to 2^64 inputs. An incomplete result exposes no conditions.

The IL-only query `AnalyzePredicateAfterInitialization` assumes successful initialization of the declaring type before entry. Pass along `RequiredInitialization` when sharing conditions or samples. [Checks against Invariants and the SDK (Japanese)](predicates.ja.md).

## Check effects with unresolved calls

Find out whether a method can write before a virtual call and which candidate implementations would rule out writes throughout the call. This query observes explicit field, array and indirect accesses in trusted sequential IL after successful initialization of the environment. Allocation and implicit runtime work are outside its scope. Compile the following into `Input.dll`.

```csharp
public abstract class Base { public abstract int M(); }
public sealed class Zero : Base { public override int M() => 0; }
public sealed class Reader : Base { public int X; public override int M() => X; }
public sealed class Writer : Base { public int X; public override int M() => ++X; }
public sealed class Relay(Base target) : Base { public override int M() => target.M(); }
public static class C
{
    public static int Select(Base b) => b.M();
    public static int Count(int[] a) => a.Length;
}
```

Use a separate .NET 10 console project with implicit usings enabled. The sample uses definition tokens from the same image. Each method name is unique within its type in the global namespace here.

```csharp
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;

byte[] image = File.ReadAllBytes("Input.dll");
using var pe = new PEReader(new MemoryStream(image, writable: false));
var md = pe.GetMetadataReader();
int Id(string type, string name)
{
    var t = md.TypeDefinitions.Select(md.GetTypeDefinition)
        .Single(x => x.Namespace.IsNil && md.StringComparer.Equals(x.Name, type));
    return MetadataTokens.GetToken(t.GetMethods().Single(h =>
        md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name)));
}

var session = new AnalysisSession(implementation: image);
var call = session.AnalyzeStorageEffects(Id("C", "Select"));
if (!call.Complete)
{
    Console.WriteLine(call.Reason);
    return;
}
Console.WriteLine(call.ExecutionAssumptions);
Console.WriteLine($"{call.NoWriteInBody} {call.NoWriteBeforeGap} {call.NoWrite}");
var gap = call.Gaps.Single();
var zero = session.AnalyzeStorageEffects(Id("Zero", "M"));
var reader = session.AnalyzeStorageEffects(Id("Reader", "M"));
var condition = call.AssumingTargets(
    new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
    {
        [gap] = [zero, reader]
    });
Console.WriteLine($"{condition.NoReadWhenCovered} {condition.NoWriteWhenCovered}");
```

After the execution assumptions, the program prints `Proved Proved Unknown`. The caller's own instructions and the prefix before the first unresolved transfer are free of writes. The whole execution remains open. The next line reads `Unknown Proved`. If the bodies of Zero and Reader cover every invocation, we can rule out writes even though we cannot rule out reads. Adding Writer makes the second answer unknown as well.

A `Complete` summary may still list unresolved transfers in `Gaps`. Check coverage separately. The condition stays in `RequiredTargets` and the original result remains unchanged. Budget exhaustion yields `Unknown` with a `Reason`. For a body-only query use `AnalyzeLocalStorageEffects` from the outset. This changes where the prefix can end. [Scope and checks in Japanese](heap.ja.md#未解決の呼出しを残して作用を調べる)

To find which calls still need a contract, extend the example with partial coverage through Relay.

```csharp
var relay = session.AnalyzeStorageEffects(Id("Relay", "M"));
var inner = relay.Gaps.Single();
var graph = new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
{
    [gap] = [zero, relay]
};
var partial = call.ComposeTargets(graph);
Console.WriteLine($"{partial.RemainingGaps.Length} {partial.NoWriteWhenCovered} {partial.NoWriteAssumingNoRemainingWrites}");
graph[inner] = [reader, relay];
var linked = call.ComposeTargets(graph);
Console.WriteLine($"{linked.RemainingGaps.Length} {linked.NoWriteWhenCovered} {linked.NoWrite}");
```

The first line, `1 Unknown Proved`, leaves a transfer inside Relay open. In addition to coverage, ruling out writes requires a no-write contract there. The next line, `0 Proved Unknown`, rules out writes if Reader and Relay cover every inner invocation as well. Termination and actual coverage remain unverified. The previous answer is unchanged.

`AssumingTargets` requires a single layer for every position. `ComposeTargets` follows a partial mapping within one image and consumes only reached entries. Use full site equality for keys. Omitted sites stay open. Empty candidate sets at visited sites are rejected. With a tight budget, check `Complete` before inspecting sites and alternatives. [Conditions and checks in Japanese](heap.ja.md#転送の条件を部分的に合成する)

### When only whole-execution reads and writes matter

Use `session.AnalyzeStorageAbsence(Id("C", "Select"), new(256))` for the initial query to limit traversal to what can affect `NoRead` and `NoWrite`. Both are `Unknown` here. These two verdicts agree with `AnalyzeStorageEffects` at the same work limit. Elapsed time limits and cancellation are separate.

Known calls may remain as `UnexpandedCall`. The prefix, assumptions, completion status and cost can change. Use `AnalyzeStorageEffects` to examine those details. [Budget boundaries and comparison in Japanese](heap.ja.md#全体の読書きだけを一回の走査で調べる)

### Identify calls that must have returned before a write in the caller

Add this method to `C` and rebuild the input image.

```csharp
public static void Save(Base b, int[] a) => a[0] = b.M();
```

Use the session above to inspect the write.

```csharp
var save = session.AnalyzeLocalStorageEffects(Id("C", "Save"));
var flow = save.AnalyzeBodyFlow(new(256));
if (flow.Write.NoAccessBeforeCall == Verdict.Proved)
    foreach (var site in flow.Write.FirstReturns)
        Console.WriteLine($"IL_{site.Offset:X4}");
```

A successful array write here requires a normal return from `b.M()`. The list contains that one call site. Writes inside the callee before a throw are a separate question. If several positions are listed, at least one must have returned. An empty list proves absence in this activation. An unknown condition exposes no list. [Scope and cost in Japanese](heap.ja.md#呼出し元の操作に必要な正常復帰を位置で調べる)

### Find one input that leads to a successful read

Continue the example with the array length query. Allocate 256 units for both steps and spend only the remaining work on the counterexample search.

```csharp
const int limit = 256;
var count = session.AnalyzeStorageAbsence(Id("C", "Count"), new(limit));
if (count.Complete && count.Work < limit)
{
    var first = count.CheckFirstAccess(new(limit - (int)count.Work));
    Console.WriteLine($"{first.NoRead} {first.NoWrite} {first.Witness?.Site.Offset}");
}
```

With a Release build this prints `Refuted Proved 1`. Passing a one-element array makes the length read succeed at IL offset 1. `Witness` records the input and instruction offsets for direct entry. Reachability from an application remains open. If the search fails, the original verdicts stand and `Reason` explains why. Reported work is `count.Work + first.Work`. On exhaustion, it includes the last rejected charge. [Evidence and checks in Japanese](heap.ja.md#最初の操作が成功する入力から不在を反証する)

Whenever the ordinary traversal completes under a work limit, the lighter query preserves the in-body verdicts and any witness found with the remaining budget. Check `count.Reason` if the summary is incomplete. The summary stays available if the search exhausts its budget. [Scope and comparison in Japanese](heap.ja.md#保留する位置の二重転記を省いて反例の予算を残す)

The same query refutes the absence of reads in `static int? First(int[] a, int i) => a[i];`. Pass a one-element array and zero. The read succeeds before the method builds the nullable result. [Type and budget conditions in Japanese](heap.ja.md#戻り型の検査と反例の入力構成を分ける)

Use `first.Witness?.Arguments` in signature order. For example, `void Put(int? x) { item = x; throw null; }` writes before throwing. The witness supplies `StorageInput.DefaultValue`, the unboxed zero-initialized value of the declared parameter type. A constructed reference type such as `List<int>` gets `StorageInput.Null`. [Argument rules in Japanese](heap.ja.md#値渡し引数の初期値と参照を区別する)

To replay a witness, inspect `first.Witness?.Receiver`. A witness with a null receiver denotes a static method. For `ExactObject`, supply a non-null instance of the exact class. For `LocalAddress`, pass the managed address of a dedicated zero-initialized struct local without calling a constructor or boxing. Use `Receiver?.Kind` to distinguish these cases. Both have a `ReceiverType` token. [Receiver conditions in Japanese](heap.ja.md#直接入口の受け手と保存場所を区別する)

### Trace the first access across a call

Add `public static int LengthOf(int[] a) => Count(a);` to `C` above and rebuild. The body of `LengthOf` has no read. Passing its actual array to `Count` gives a successful read inside the call.

```csharp
var wrapper = session.AnalyzeLocalStorageEffects(Id("C", "LengthOf"));
var trace = wrapper.CheckFirstAccessAcrossCalls(new(256));
Console.WriteLine($"{wrapper.NoReadInBody} {trace.NoRead}");
if (trace.Witness is { } hit)
    foreach (var step in hit.Path)
        Console.WriteLine($"{step.MethodToken:X8} IL_{step.Offset:X4}");
```

The first line is `Proved Refuted`. The path includes instructions in the callee. Receiver and arguments describe the entry. If the search fails, inspect `Reason` and `StoppedAt`. The whole-execution verdicts then stay unchanged. [Assumptions and scope in Japanese](heap.ja.md#実引数を渡して呼出しをまたぐ反例を求める)

### Try an inherited body with a concrete receiver

Add the following types to `Input.dll`. The question concerns direct entry into the body of `Document.Read`, even when a descendant overrides it.

```csharp
public abstract class Document
{
    protected int revision;
    public virtual int Read() => revision;
}
public sealed class Invoice : Document { public override int Read() => 0; }
```

Prepare receivers once in the same session.

```csharp
var receivers = session.PrepareStorageReceivers();
var read = session.AnalyzeLocalStorageEffects(Id("Document", "Read"));
var attempt = receivers.CheckFirstAccessAcrossCalls(read, new(256));
Console.WriteLine($"{attempt.NoRead} {attempt.Witness?.ReceiverType:X8}");
```

This prints `Refuted` and the selected TypeDef token for `Invoice`. A virtual call may select a different body. Reuse the index for other summaries of the same snapshot. Check `receivers.Work` for preparation cost and `receivers.Reason` for an incomplete preparation. [Scope and reuse in Japanese](heap.ja.md#直接入口の受け手を画像単位で準備する)

### Ask what suffices for the first access

For `C.Count` above, find the parameter that must hold a non-null array for the length read.

```csharp
var entry = session.AnalyzeEntryAccess(Id("C", "Count"), new(8));
if (entry.Required is { } access)
    Console.WriteLine($"{entry.UnderCondition} {access.Condition} {access.Parameter} {access.Site.Access}");
else
    Console.WriteLine(entry.Reason);
```

The result is `Proved NonNullArray 0 Read`. Every valid direct entry with a non-null array at parameter zero first reads its length. The implication alone leaves existence open. Use `CheckFirstAccess` to try a concrete input. If you have an existing summary, `count.AnalyzeEntryAccess()` asks the same conditional question. [Premises, witnesses and budget in Japanese](heap.ja.md#入力の存在とは別に最初の操作を保証する)

### Find a candidate on a generic type

Add these types to `Input.dll`. The overload taking a long writes to a field. The one taking an int only reads it.

```csharp
public sealed class Shelf<T>(T item)
{
    private T value = item;
    public T Pick(int index) => value;
    public T Pick(long index) => value = default!;
}
public static class Catalog
{
    public static string First(Shelf<string> shelf) => shelf.Pick(0);
}
```

Use the same session to ask which declaration matches the call in `First`.

```csharp
var firstItem = session.AnalyzeStorageEffects(Id("Catalog", "First"));
var position = firstItem.Gaps.Single();
var lookup = firstItem.FindLocalTarget(position);
if (lookup.CandidateToken is int token)
{
    var pick = session.AnalyzeStorageEffects(token);
    var result = firstItem.AssumingTargets(
        new Dictionary<StorageGap, ImmutableArray<StorageEffectSummary>>
        {
            [position] = [pick]
        });
    Console.WriteLine($"{result.NoWrite} {result.NoWriteWhenCovered}");
}
else
    Console.WriteLine(lookup.Reason);
```

The output is `Unknown Proved`. The declaration matches `Pick(int)`. The no-write guarantee needs that body to cover every visit under the stated execution assumptions. Binding, type constraints and reachability are still open. For arbitrary inputs, check `firstItem.Complete` before using `Gaps` and select the exact site. A missing candidate leaves the transfer unresolved. [Matching rules and limits in Japanese](heap.ja.md#総称型の宣言から合成の候補を求める)

### Inspect CIL stored in a ReadyToRun image

Keep the original bytes. The default session rejects these images. To ask about the CIL alone, use a `StoredILSession`. The following entry is specific to the [pinned HTTP image](checks/StoredILChecks.cs).

```csharp
var stored = new StoredILSession(image);
var body = stored.AnalyzeStorageAbsence(0x0600001E, new(10));
var check = body.CheckFirstAccess(new(6));
Console.WriteLine($"{body.CodeModel} {check.NoRead} {check.NoWrite} {check.Witness?.Site.Offset}");
```

The result is `StoredIL Refuted Proved 1`. The witness reads a field before returning. The model makes no claim about native code, runtime code selection or fallback. Use the same code model and image when composing summaries. [Scope and comparison in Japanese](heap.ja.md#格納された-cil-のみを明示して調べる)

## Select a method by signature

Inspect a method with overloads for a cell and an array. Here `image` contains the implementation assembly compiled from this source. The analyzer never runs the methods or their initializers.

```csharp
namespace N;
public sealed class Cell { public int Value; }
public static class Op
{
    public static int Put(Cell c, int value) { c.Value = value; return c.Value; }
    public static int Put(int[] a, int value) { a[0] = value; return a[0]; }
}
```

```csharp
using Immutive.SemanticsAnalysis;

var session = new AnalysisSession(implementation: image);
Console.WriteLine(session.AnalyzeHeap("N.Op.Put").Complete);  // False
const string target = "N.Op.Put(N.Cell,int)";
var binding = session.BindHeapMethod(target);
if (!binding.Complete) { Console.WriteLine(binding.Reason); return; }
var put = session.AnalyzeHeap(target);
if (!put.Complete) { Console.WriteLine(put.Reason); return; }
Console.WriteLine(put.DefinitionToken == binding.DefinitionToken); // True
var input = new HeapState().Object(1, "N.Cell").Field(1, "Value", HeapValue.Int(0));
var result = put.Evaluate(input, HeapValue.Ref(1), HeapValue.Int(42));
if (result.Outcome != HeapOutcome.Returned) { Console.WriteLine(result.Outcome); return; }
Console.WriteLine(result.After.Field(1, "Value"));  // 42
```

`BindHeapMethod` identifies a declaration in the implementation image. A token is local to one image, so pair it with `Version`. `AnalyzeHeap` accepts the same selector for source. Specify `int`, `ref int`, `int[]` or namespace-qualified class names on ordinary static methods. Use `()` for zero arguments. There is no inference or implicit conversion. A successful summary’s `Method` and dependencies include parameter types even for a bare name.

If the declaring type has an initializer and its prior success is independently guaranteed, use `AnalyzeHeapAfterInitialization(target)` in an IL-only session. Supply static storage at that point and preserve `RequiredInitialization` when using the result. This assumption does not cover other types or module initializers. See [binding and initialization](heap.ja.md#宣言の選択と型初期化の前提).

## Select a receiver

Use a separate compilation with these declarations. Mark the receiver with `this` in the selector and supply it at argument zero. The static method takes the same value slots.

```csharp
class Counter
{
    public int Value;
    public int Set(int n) { Value = n; return Value; }
    public static int Set(Counter unused, int n) => n;
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var session = new AnalysisSession(compilation);
var set = session.AnalyzeHeap("Counter.Set(this Counter,int)");
var other = session.AnalyzeHeap("Counter.Set(Counter,int)");
if (!set.Complete || !other.Complete) return;
var state = new HeapState().Object(1, "Counter").Field(1, "Value", Int(0));
var answer = set.Evaluate(state, Ref(1), Int(7));
Console.WriteLine(set.IsInstance);                                     // True
Console.WriteLine(answer.After.Int32Field(1, "Value"));                // 7
Console.WriteLine(set.Evaluate(state, Null, Int(7)).Exception);         // NullReferenceException
Console.WriteLine(other.Evaluate(state, Null, Int(7)).Outcome);         // Returned
```

A direct instance entry checks the receiver for null after the arguments have been supplied. Analyze the caller to include effects and exceptions during argument evaluation. The IL reader accepts `callvirt` only with a statically identified nonvirtual target. See [evaluation order and SDK results](heap.ja.md#非仮想インスタンス呼出し).

## Distinguish inherited fields

Use a separate compilation with these two classes. The receiver has two fields named Value. The inherited getter reads the one declared by Parent.

```csharp
class Parent
{
    public int Value;
    public int Read => Value;
}
class Child : Parent
{
    public new int Value;
    public int Sum => Read + Value;
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var session = new AnalysisSession(compilation);
var sum = session.AnalyzeHeap("Child.get_Sum(this Child)");
if (!sum.Complete) { Console.WriteLine(sum.Reason); return; }
var state = new HeapState().Object(1, "Child")
    .Field(1, "Parent.Value", Int(10)).Field(1, "Value", Int(3));
var result = sum.Evaluate(state, Ref(1));
Console.WriteLine(result.ReturnValue);   // 13
foreach (var access in result.Effects)
    Console.WriteLine(access.Location.Name);  // Parent.Value, Value
```

Use simple names for fields declared on the runtime type. Always qualify inherited fields with the full declaring type, even without hiding. A point evaluation can use derived classes checked in the linked summary, with non-generic inheritance. Parameterless nonvirtual instance getters use their actual bodies. [Auto-properties](#read-the-current-value-of-an-auto-property) require storage identified by Roslyn. Constructing derived objects remains unsupported. [Assumptions and checks](heap.ja.md#継承と非仮想プロパティ)

## Read an inherited field across two implementation DLLs

Use the bytes of SDK 10.0.405's `DotnetTools/dotnet-format/Microsoft.CodeAnalysis.CSharp.dll` and `Microsoft.CodeAnalysis.dll` as `csharp` and `common`. Ask whether getting a syntax node's parent can write external state. Then identify the returned object and the field it came from.

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: csharp, heapDependency: common);
const string owner = "Microsoft.CodeAnalysis.CSharp.CSharpSyntaxNode";
const string block = "Microsoft.CodeAnalysis.CSharp.Syntax.BlockSyntax";
var parent = il.AnalyzeHeapOn($"{owner}.get_Parent(this {owner})", block);
if (!parent.Complete) { Console.WriteLine(parent.Reason); return; }

Console.WriteLine(parent.AnalyzeEffects().NoExternalWrite); // Proved
var state = new HeapState().Object(1, block).Object(2, block)
    .Field(1, "Microsoft.CodeAnalysis.SyntaxNode._parent", Ref(2));
var r = parent.Evaluate(state, Ref(1));
if (r.Outcome != HeapOutcome.Returned) { Console.WriteLine(r.Outcome); return; }
Console.WriteLine(r.ReturnValue == Ref(2)); // True
Console.WriteLine(r.ReturnDependencies[0].Name); // Microsoft.CodeAnalysis.SyntaxNode._parent
```

The IL session checks the public base class and the public nonvirtual getter in the second image. No search of the host or execution of the target is involved. A missing implementation, ambiguous class name or incompatible signature leaves this query unresolved. Pass both images again to `Update`. Replacing either invalidates the linked IL summaries. [Assumptions and SDK results](heap.ja.md#別の実装画像を結合する)

## Find the return path and first possible fault before choosing a heap

Use the same two DLLs. The method that finds a field declaration follows two parent references. Ask which storage supplies the result and how many reads succeed before a fault, without enumerating objects or aliases.

```csharp
using Immutive.SemanticsAnalysis;

var il = new AnalysisSession(implementation: csharp, heapDependency: common);
const string ns = "Microsoft.CodeAnalysis.CSharp.";
var method = il.AnalyzeHeapAssumingInitializedTypes(
    ns + "Symbols.SourceMemberFieldSymbolFromDeclarator.GetFieldDeclaration(" +
    ns + "CSharpSyntaxNode)");
var paths = method.AnalyzeReadPaths();
if (!paths.Complete) { Console.WriteLine(paths.Reason); return; }
foreach (var type in paths.RequiredInitializations)
    Console.WriteLine(type.TypeName);
Console.WriteLine(paths.ReturnPath.Argument); // 0
foreach (var field in paths.ReturnPath.Fields)
    Console.WriteLine($"{field.DeclaringType}.{field.Name}");
foreach (var check in paths.Conditions)
    Console.WriteLine($"{check.ReadsBefore} {check.Exception} {check.TargetType}");
```

Assume successful prior initialization of `Symbol`. On normal return the result is argument zero followed by `SyntaxNode._parent` twice. Test conditions in order. A null `TargetType` requires a non-null value. A named target permits null or a value assignable to that type. On the first failed check, take the first `ReadsBefore` entries of `Reads`. A null parent allows one read before the next call fails. This query covers straight-line projections and their composition. [Assumptions and measurements](heap.ja.md#未知のヒープで読取り経路を求める)

## Inspect a getter that relies on an internal base class

Use the same two images to read the name in a name-colon syntax node. Its base class GreenNode is internal to the other assembly. The analyzer checks the dependency’s `InternalsVisibleTo` grant to the caller. The point evaluation assumes successful prior initialization of both printed types.

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: csharp, heapDependency: common);
const string prefix = "Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax.";
const string owner = prefix + "NameColonSyntax";
var name = il.AnalyzeHeapAssumingInitializedTypes($"{owner}.get_Name(this {owner})");
if (!name.Complete) { Console.WriteLine(name.Reason); return; }
foreach (var type in name.RequiredInitializations)
    Console.WriteLine(type.TypeName);
var input = new HeapState().Object(1, owner).Object(2, prefix + "IdentifierNameSyntax")
    .Field(1, "name", Ref(2));
Console.WriteLine(name.Evaluate(input, Ref(1)).ReturnValue == Ref(2)); // True
```

The grant must specify the simple name for two unsigned images or the simple name and full public key of the caller. Private members stay inaccessible. Trust in the input images and successful initialization remain assumptions. [Supported forms and checks](heap.ja.md#内部型とアクセス許可)

## Follow an object stored through an abstract type

Use the same two DLLs to inspect `QualifiedNameSyntax.Right`. The declared return type is the abstract class `SimpleNameSyntax`. In this input the stored reference points to an `IdentifierNameSyntax`. Supply the concrete class needed for point evaluation through `runtimeTypes`.

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: csharp, heapDependency: common);
const string ns = "Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax.";
const string owner = ns + "QualifiedNameSyntax";
const string leaf = ns + "IdentifierNameSyntax";
var right = il.AnalyzeHeapAssumingInitializedTypes(
    $"{owner}.get_Right(this {owner})", runtimeTypes: [leaf]);
if (!right.Complete) { Console.WriteLine(right.Reason); return; }
foreach (var type in right.RequiredInitializations)
    Console.WriteLine(type.TypeName);

var state = new HeapState().Object(1, owner).Object(2, leaf).Field(1, "right", Ref(2));
var point = right.Evaluate(state, Ref(1));
if (!point.Complete) { Console.WriteLine(point.Reason); return; }
Console.WriteLine(point.ReturnValue == Ref(2)); // True
```

Assume successful initialization of the printed types. Specify extra concrete classes from the primary implementation. This supplies type evidence without excluding other objects. Extra classes and their ancestors can introduce more initialization premises. Missing evidence leaves a query unresolved. The exact receiver restriction of `AnalyzeHeapOn` still applies. [Checks and reuse](heap.ja.md#実行時型の根拠を追加する)

## Trace a position passed to another method

Use the bytes of SDK 10.0.405’s `Sdks/Microsoft.NET.Sdk/tools/net472/Newtonsoft.Json.dll` as `json`. `ProcessLineFeed` advances the position and calls `OnNewLine`. Inspect the resulting line start and the origin of that value in the same result.

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: json);
const string type = "Newtonsoft.Json.JsonTextReader";
var feed = il.AnalyzeHeap($"{type}.ProcessLineFeed(this {type})");
var state = new HeapState().Object(1, type)
    .Field(1, "_charPos", Int(41)).Field(1, "_lineNumber", Int(7));
var result = feed.Evaluate(state, Ref(1));
if (result.Outcome != HeapOutcome.Returned)
{
    Console.WriteLine(result.Reason ?? result.Exception);
    return;
}
Console.WriteLine(result.After.Int32Field(1, "_lineStartPos")); // 42
Console.WriteLine(result.After.Int32Field(1, "_lineNumber"));   // 8
Console.WriteLine(result.Effects[^1].DataDependencies.Single().Name); // _charPos
```

The implementation IL reads the updated position and passes it to the callee. This assumes a well-typed input and standard full-trust execution. Only selected core types from a specific `mscorlib` reference are supported. This leaves whole-library behavior and equivalence across runtimes open. [Binding and measurements](heap.ja.md#標準型の参照先と全画像のプロパティ)

## Find the field that supplied a string

Use the same `json` image to track the property name. Declare identity 2 as a string with `String(2)` and store its reference in the field.

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var session = new AnalysisSession(implementation: json);
const string owner = "Newtonsoft.Json.Serialization.JsonProperty";
var name = session.AnalyzeHeap($"{owner}.get_PropertyName(this {owner})");
var state = new HeapState().Object(1, owner).String(2)
    .Field(1, "_propertyName", Ref(2));
var result = name.Evaluate(state, Ref(1));
if (!result.Complete) { Console.WriteLine(result.Reason); return; }
Console.WriteLine(result.ReturnValue == Ref(2)); // True
Console.WriteLine(result.ReturnDependencies.Single().Name); // _propertyName
```

Use `string` in method signatures. Two different objects can contain the same text. The model supports C# string comparisons against null. Content comparisons and string literals remain unresolved. [Checks and assumptions](heap.ja.md#文字列の参照を追跡する)

## Inspect an inherited method before choosing a concrete receiver

Use the bytes of SDK 10.0.405’s `DotnetTools/dotnet-format/Microsoft.CodeAnalysis.dll` as `common`. Identify the field returned by a nonvirtual getter declared on an abstract class. Then check its value on two concrete receivers.

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

const string region = "Microsoft.Cci.ExceptionHandlerRegion";
const string key = region + ".get_TryStartOffset(this " + region + ")";
var session = new AnalysisSession(implementation: common);
var declaration = session.AnalyzeHeap(key);
var path = declaration.AnalyzeReadPaths();
if (!path.Complete) { Console.WriteLine(path.Reason); return; }
Console.WriteLine(path.ReturnPath.Fields.Single().Name); // <TryStartOffset>k__BackingField

const string first = region + "Finally", second = region + "Fault";
const string field = region + ".<TryStartOffset>k__BackingField";
var state = new HeapState().Object(1, first).Object(2, second)
    .Field(1, field, Int(7)).Field(2, field, Int(23));
var withTypes = session.AnalyzeHeap(key, runtimeTypes: [first, second]);
Console.WriteLine(withTypes.Evaluate(state, Ref(1)).ReturnValue == Int(7));  // True
Console.WriteLine(withTypes.Evaluate(state, Ref(2)).ReturnValue == Int(23)); // True
```

`AnalyzeHeap` describes the declaration named by the selector. A translation gives no evidence that a concrete subtype exists. An abstract object or insufficient runtime evidence leaves point evaluation unresolved. Use `AnalyzeHeapOn` to restrict the receiver to one exact class. [Declarations and inputs](heap.ja.md#抽象クラスの非仮想宣言を解析する)

## Read the current value of an auto-property

This standalone example finds the storage for `Count` via its read path. The initializer assigns 99. The input models a later state in which the value is 17.

```csharp
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

var tree = CSharpSyntaxTree.ParseText("class Item { public int Count { get; set; } = 99; }");
var source = CSharpCompilation.Create("Items", [tree],
    [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var getter = new AnalysisSession(source).AnalyzeHeap("Item.get_Count(this Item)");
var paths = getter.AnalyzeReadPaths();
if (!paths.Complete) throw new InvalidOperationException(paths.Reason);
var field = paths.ReturnPath.Fields.Single();
var input = new HeapState().Object(1, "Item").Field(1, field.Name, Int(17));
var result = getter.Evaluate(input, Ref(1));
Console.WriteLine(result.ReturnValue == Int(17)); // True
Console.WriteLine(getter.Evaluate(input, Null).Exception); // NullReferenceException
```

Here `field.Name` suffices because the runtime type declares the field. Qualify inherited fields with the declaring type. Reading the getter does not replay the initializer. Missing storage leaves the value unknown. [Scope and checks](heap.ja.md#ソースの自動実装プロパティを読む)

## Trace the origin of a numeric result

Find the fields read by `Plot.Left` and the number of reads before a null fault. Getting the path requires neither the numeric value nor an example heap.

```csharp
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using static Immutive.SemanticsAnalysis.HeapValue;

var tree = CSharpSyntaxTree.ParseText("""
    class Range { public double Start { get; } }
    class Plot { public Range Window; public double Left => Window.Start; }
    """);
var source = CSharpCompilation.Create("Charts", [tree],
    [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
var left = new AnalysisSession(source).AnalyzeHeap("Plot.get_Left(this Plot)");
var paths = left.AnalyzeReadPaths();
if (!paths.Complete) throw new InvalidOperationException(paths.Reason);
Console.WriteLine(left.ResultType);                         // double
Console.WriteLine(paths.Reads.Length);                      // 2
Console.WriteLine(paths.Conditions.Last().ReadsBefore);     // 1
Console.WriteLine(left.AnalyzeEffects().NoExternalWrite);   // Proved
var input = new HeapState().Object(1, "Plot").Field(1, "Window", Null);
Console.WriteLine(left.Evaluate(input, Ref(1)).Exception);  // NullReferenceException
var valid = input.Object(2, "Range").Field(1, "Window", Ref(2));
Console.WriteLine(left.Evaluate(valid, Ref(1)).Outcome);    // Unknown
```

`paths.ReturnPath` identifies the source of the value. Point evaluation returns Unknown when a concrete `double` is needed. Identical paths establish neither a comparison result nor identical NaN bits. [Assumptions and scope](heap.ja.md#数値を解釈せず格納場所をたどる)

## Find the first virtual target

Set `sdk` to the .NET SDK 10.0.405 directory. The DLLs are read as data.

```csharp
using Immutive.SemanticsAnalysis;

var folder = Path.Combine(sdk, "DotnetTools", "dotnet-format");
var session = new AnalysisSession(
    implementation: File.ReadAllBytes(Path.Combine(folder, "Microsoft.CodeAnalysis.CSharp.dll")),
    heapDependency: File.ReadAllBytes(Path.Combine(folder, "Microsoft.CodeAnalysis.dll")));
const string ns = "Microsoft.CodeAnalysis.CSharp.Syntax.";
const string receiver = ns + "BreakStatementSyntax";
const string entry = receiver + ".WithName(this " + receiver + "," + ns + "IdentifierNameSyntax)";
var call = session.BindFirstVirtualCall(entry);
if (call.Complete)
{
    Console.WriteLine(call.Declaration);
    Console.WriteLine(call.Target);
    Console.WriteLine($"IL_{call.CallOffset:X4} -> IL_{call.ContinuationOffset:X4}");
}
else Console.WriteLine(call.Reason);
```

For a non-null receiver the call at `IL_0002` selects the `BreakStatementSyntax` implementation of the slot declared by `StatementSyntax`. Normal control would resume at `IL_0007`. `Complete` covers [target selection](heap.ja.md#最初の仮想呼出しを束縛する) only. Effects and termination remain open.

## Track a reference inside the first call’s result

Reuse `session`, `entry` and `receiver` above. Apply one summary to two heaps to check whether a cached reference is copied into the returned value.

```csharp
var prefix = session.AnalyzeFirstCall(entry);
if (prefix.Complete)
{
    var source = prefix.ReturnSource.Fields[0];
    Console.WriteLine($"{source.Name} -> {prefix.ResultField?.Name}");
    var state = new HeapState().Object(1, receiver).Object(2, receiver);
    var input = state.Field(1, source.Name, HeapValue.Ref(2));
    var hit = prefix.Evaluate(input, HeapValue.Ref(1));
    Console.WriteLine($"{hit.Outcome} {hit.Reference} {hit.Accesses.Length} {hit.After == input}");
    var empty = state.Field(1, source.Name, HeapValue.Null);
    var miss = prefix.Evaluate(empty, HeapValue.Ref(1));
    Console.WriteLine($"{miss.Outcome} {miss.Accesses.Length}");
}
else Console.WriteLine(prefix.Reason);
```

When `attributeLists` points to #2, `_node` also points to #2. There is one read and the external heap is unchanged. An empty cache gives `Unknown` after one read. The [guarantee](heap.ja.md#仮想呼出しが返した値の内部参照を調べる) ends when the first call returns. Reachability of these typed examples in real syntax trees is open.

## Trace the next calls assuming normal return

With `session` and `entry` above, find two call targets and the origins of values left on the stack. Inspect any type initialization assumptions explicitly.

```csharp
var sequence = session.BindCallSequence(entry, 2);
if (!sequence.Complete)
{
    Console.WriteLine(sequence.Reason);
    sequence = session.BindCallSequenceAssumingInitializedTypes(entry, 2);
}
if (sequence.Complete)
{
    foreach (var required in sequence.RequiredInitializations)
        Console.WriteLine($"assume initialized {required.TypeName}");
    foreach (var step in sequence.Calls)
        Console.WriteLine($"IL_{step.CallOffset:X4} {step.Target}");
    foreach (var item in sequence.Stack)
        Console.WriteLine(item.Argument is int i ? $"arg {i}" : $"call {item.CallIndex}");
}
else Console.WriteLine(sequence.Reason);
```

Assuming prior initialization of `SyntaxToken`, `IL_0002` selects the attribute list getter and `IL_0008` selects the `break` token getter. Normal return from both leaves argument zero and then both call results on the stack. The [structural guarantee](heap.ja.md#正常復帰を仮定して呼出し列をたどる) is conditional on reaching each step.

## Analyze a named override with a switch table

Reuse `session` and `ns`. Specify the concrete internal node and inspect its `GetSlot` body. Check the reported initialization assumptions separately at the caller.

```csharp
const string internalSyntax = ns + "InternalSyntax.";
const string node = internalSyntax + "BreakStatementSyntax";
const string selector = node + ".GetSlot(this " + node + ",int)";
var slot = session.AnalyzeHeapOverrideAssumingInitializedTypes(selector);
if (slot.Complete)
{
    foreach (var item in slot.RequiredInitializations) Console.WriteLine(item.TypeName);
    var state = new HeapState().Object(1, node).Object(2, internalSyntax + "SyntaxToken")
        .Field(1, "breakKeyword", HeapValue.Ref(2));
    var selected = slot.Evaluate(state, HeapValue.Ref(1), HeapValue.Int(1));
    var outside = slot.Evaluate(state, HeapValue.Ref(1), HeapValue.Int(-1));
    Console.WriteLine($"{selected.Outcome} {selected.ReturnValue} {selected.Effects.Length}");
    Console.WriteLine($"{outside.Outcome} {outside.ReturnValue} {outside.Effects.Length}");
    Console.WriteLine(slot.AnalyzeEffects().NoExternalWrite);
}
else Console.WriteLine(slot.Reason);
```

Index 1 reads `breakKeyword` once and returns #2. Index −1 returns null without reading a field. The absence of external writes holds independently of these input examples under the stated assumptions. Establish [which body is selected](heap.ja.md#封印された型の実装と分岐表を調べる) separately at each call site.

## Inspect a base declaration in another image

Use `session` and `ns` above to inspect an inherited nonvirtual getter. Name the declaring class in the selector and supply the exact runtime class separately.

```csharp
const string syntaxNode = "Microsoft.CodeAnalysis.SyntaxNode";
const string concrete = ns + "ClassDeclarationSyntax";
const string inner = ns + "InternalSyntax.ClassDeclarationSyntax";
var green = session.AnalyzeHeapOnAssumingInitializedTypes(
    syntaxNode + ".get_Green(this " + syntaxNode + ")", concrete, runtimeTypes: [inner]);
var path = green.AnalyzeReadPaths();
if (path.Complete)
{
    foreach (var item in path.RequiredInitializations) Console.WriteLine(item.TypeName);
    var field = path.ReturnPath.Fields.Single();
    var address = field.DeclaringType + "." + field.Name;
    var heap = new HeapState().Object(1, concrete).Object(2, inner);
    foreach (var value in new[] { HeapValue.Null, HeapValue.Ref(2) })
    {
        var snapshot = heap.Field(1, address, value);
        var read = green.Evaluate(snapshot, HeapValue.Ref(1));
        Console.WriteLine($"{read.Outcome} {read.ReturnValue} {read.Effects.Length}");
    }
}
else Console.WriteLine(path.Reason);
```

The additional runtime type requires successful initialization of the two types printed. Both inputs read the base field once and return null or the same #2. The [read guarantee](heap.ja.md#別の実装画像にある基底クラスの宣言を調べる) leaves the next virtual target and the reachability of these inputs open.

## Inspect initialization premises across calls

Supply the bytes of SDK 10.0.405's `DotnetTools/dotnet-format/Microsoft.CodeAnalysis.CSharp.dll` as `image`. The absence of external writes covers the method body under the hypothesis that all four listed types were successfully initialized before entry.

```csharp
using Immutive.SemanticsAnalysis;

var il = new AnalysisSession(implementation: image);
const string type = "Microsoft.CodeAnalysis.CSharp.SyntheticBoundNodeFactory";
var check = il.AnalyzeHeapAssumingInitializedTypes($"{type}.CheckCurrentType(this {type})");
if (!check.Complete) { Console.WriteLine(check.Reason); return; }
Console.WriteLine(check.RequiredInitializations.Length);   // 4
foreach (var required in check.RequiredInitializations)
    Console.WriteLine(required.TypeName);
Console.WriteLine(check.AnalyzeEffects().NoExternalWrite); // Proved
```
The default `AnalyzeHeap` rejects unresolved initialization. This IL-only query collects sufficient assumptions including signatures, ancestors and calls on untaken branches. It does not establish initializer success, effects or joint feasibility. Check the type, assembly and version on each side of a comparison. The singular `RequiredInitialization` throws for multiple types. [Checks and limits](heap.ja.md#複数の型の初期化を仮定する)

## Query a getter on an abstract class with a concrete receiver

Use the bytes of the same SDK 10.0.405 `Microsoft.CodeAnalysis.CSharp.dll` as `image`. The abstract class `BoundNode` declares the getter. Check the low error bit on an instance of `BoundDefaultLiteral`.

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: image);
const string owner = "Microsoft.CodeAnalysis.CSharp.BoundNode";
const string leaf = "Microsoft.CodeAnalysis.CSharp.BoundDefaultLiteral";
var errors = il.AnalyzeHeapOn($"{owner}.get_HasErrors(this {owner})", leaf);
if (!errors.Complete) { Console.WriteLine(errors.Reason); return; }
var state = new HeapState().Object(1, leaf).Field(1, owner + "._attributes", Int(-3));
var result = errors.Evaluate(state, Ref(1));
if (!result.Complete) { Console.WriteLine(result.Reason); return; }
Console.WriteLine(result.ReturnValue);                     // 1
Console.WriteLine(result.ReturnDependencies[0].Name);      // Microsoft.CodeAnalysis.CSharp.BoundNode._attributes
Console.WriteLine(errors.AnalyzeEffects().NoExternalWrite); // Proved
```

Select one exact runtime class for non-null receivers in an IL-only session. A different class gives an unknown result. A null invocation throws in the model. Supply enum values extended according to storage width and signedness. Boolean values are 0 or 1. Whether the object can be constructed in this state is a separate question. [Assumptions and checks (Japanese)](heap.ja.md#具体的な受け手とビットの読取り)

## Follow reference conversions

Use the same SDK implementation image to analyze a method that unwraps a chain of conversions. Ask about external writes and escape before choosing an input. Then supply a concrete heap with one conversion to identify the returned reference.

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var il = new AnalysisSession(implementation: image);
const string collection = "Microsoft.CodeAnalysis.CSharp.BoundCollectionExpression";
const string conversion = "Microsoft.CodeAnalysis.CSharp.BoundConversion";
var unwrap = il.AnalyzeHeap($"{collection}.GetUnconvertedCollectionCreation(this {collection})");
if (!unwrap.Complete) { Console.WriteLine(unwrap.Reason); return; }

var effects = unwrap.AnalyzeEffects();
Console.WriteLine(effects.NoExternalWrite); // Proved
Console.WriteLine(effects.NoEscape); // Proved

const string first = "<CollectionCreation>k__BackingField";
const string next = "<Operand>k__BackingField";
var state = new HeapState().Object(1, collection).Object(2, conversion)
    .Field(1, first, Ref(2)).Field(2, next, Ref(1));
var result = unwrap.Evaluate(state, Ref(1));
Console.WriteLine(result.ReturnValue); // #1
Console.WriteLine(result.ReturnDependencies.Single().Name); // <Operand>k__BackingField
```

For supported classes in one image, an incompatible non-null reference produces null with `isinst` and an InvalidCastException with `castclass`. Both preserve null. Missing class evidence yields an unknown result. The effect guarantees alone do not establish termination. [Cost and checks (Japanese)](heap.ja.md#参照変換と作用)

## Inspect a heap update that survives an exception

When the second argument is null, the first box still holds the incremented value. Use a separate compilation containing these declarations. The example assumes valid, fixed bindings, ordinary fields, sequential execution and sufficient resources.

```csharp
sealed class Box { public int Value; }
static class Counter
{
    public static bool Check(int x) => checked(x + 1) > 0;
    public static int Step(Box a, Box b)
    {
        a.Value = checked(a.Value + 1);
        return b.Value;
    }
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var step = new AnalysisSession(compilation).AnalyzeHeap("Counter.Step");
if (!step.Complete) { Console.WriteLine(step.Reason); return; }
var heap = new HeapState().Object(1, "Box").Field(1, "Value", Int(41));
var result = step.Evaluate(heap, Ref(1), Null);
if (!result.Complete) { Console.WriteLine(result.Reason); return; }
Console.WriteLine(result.Exception);                    // NullReferenceException
Console.WriteLine(result.After.Field(1, "Value"));      // 42
Console.WriteLine(result.Effects.Length);               // 2
var alias = step.Evaluate(heap, Ref(1), Ref(1));
if (!alias.Complete) { Console.WriteLine(alias.Reason); return; }
var field = HeapLocation.Field(1, "Value");
Console.WriteLine(alias.ReturnDependencies.Single() == field); // True
var domain = new HeapDomain(heap, [Ref(1), Ref(1)], field);
var safe = step.InferPrecondition(HeapProperty.NoException, domain);
if (!safe.Complete) { Console.WriteLine(safe.Reason); return; }
Console.WriteLine(safe.Count);                          // 4294967295
Console.WriteLine(safe.Counterexample);                 // 2147483647
```

Use a positive ID per object, including shared children and cycles. Declare objects before linking them. Supply every entry field read before its first write. For arrays, use `heap.Array(2, 41, 42)` and `Ref(2)`. `Effects` records successful accesses in order. `External` means static storage or an object present at entry. `Escaped` lists fresh IDs reachable at exit from the returned reference, statics or entry objects. The ordered value reads, the origins of the returned data and the inputs checked on the way to this exit can differ.

`HeapDomain` varies one Int32 location over all its values, keeping the graph and other inputs fixed. Use `step.SubstitutionCondition(other, domain, Observe.Exception | Observe.ExternalState)` to compare exception types and final external storage. A complete condition is necessary and sufficient within this domain. `domain.Replay(step, value)` reads the summary at a witness. If the query is incomplete, inspect `Reason`. Read `After` on return or throw.

`Model` distinguishes the C# specification reading, implementation IL and mixed calls. In `a.Value = checked(b.Value + 1)` with null `a` and maximal `b.Value`, the C# model fails on the destination. The tested IL overflows first. The supported fragment covers ordinary static and nonvirtual instance methods, direct calls, plain classes, static and instance fields, zero-initialized allocations and one-dimensional Int32 arrays. Unresolved initializers and symbolic array indices remain unsupported. See [semantics and checks](heap.ja.md).

## Check for effects without choosing an entry heap

Use the same `Counter.Step` summary to check whether a new object can escape, before choosing the arguments or their sharing.

```csharp
var effects = step.AnalyzeEffects();
if (!effects.Complete) { Console.WriteLine(effects.Reason); return; }
Console.WriteLine(effects.NoEscape);          // Proved
Console.WriteLine(effects.NoExternalWrite);   // Unknown
foreach (var write in effects.PossibleExternalWrites)
    Console.WriteLine($"{write.Method} {write.Site}");
```

An empty set rules out the effect on every admissible input. A candidate may be unreachable. Use `Evaluate` as above to check an individual input. The analysis includes effects before exceptions. Implicit array bounds checks count as control dependencies and are excluded from explicit reads. To replay a `ref int` entry, evaluate a caller that binds the cell. A store that publishes a new object remains a candidate even if a later store detaches it. Incomplete queries hide partial site sets. See the [semantics](heap.ja.md#入口のヒープを指定せずに作用を調べる) and [OSS measurements](corpus/oss.ja.md).

## Reuse an effect result after an edit

Start with the compilation from the example above. Supply the complete edited compilation as `editedCompilation`. Resolve the entry again. If you get the very same transformer back, a completed effect query on that transformer still applies under its original assumptions.

```csharp
var session = new AnalysisSession(compilation);
var old = session.AnalyzeHeap("Counter.Step");
var facts = old.AnalyzeEffects();

var next = session.Update(editedCompilation);
var current = next.AnalyzeHeap("Counter.Step");
var currentFacts = facts.Complete && ReferenceEquals(facts.Subject, current)
    ? facts : current.AnalyzeEffects();
Console.WriteLine(currentFacts.NoExternalWrite);
```

Keep the initialization and execution assumptions. For other queries, check any additional inputs, such as the entry heap and observation choices. A failed lookup or an exhausted budget cannot authorize a stale guarantee. See [reuse conditions and measurements](heap.ja.md#編集後に再利用できる保証).

## Restrict inputs with an integer predicate

Can `Step` overflow when `Check` returns true? Reuse the `domain` above with both arguments pointing to the same box. Then select the inputs on which the predicate itself overflows.

```csharp
var rule = new AnalysisSession(compilation).AnalyzePredicate("Counter.Check(int)");
var allowed = step.InferPrecondition(HeapProperty.NoException, domain,
    filter: new HeapInputFilter(rule));
if (!allowed.Complete) { Console.WriteLine(allowed.Reason); return; }
Console.WriteLine(allowed.DomainCount);  // 2147483647
Console.WriteLine(allowed.Count);        // 2147483647
Console.WriteLine(allowed.IsVacuous);    // False
Console.WriteLine(allowed.Verdict);      // Proved
var overflow = step.InferPrecondition(HeapProperty.NoException, domain,
    filter: new HeapInputFilter(rule, PredicateOutcome.Overflow));
if (!overflow.Complete) { Console.WriteLine(overflow.Reason); return; }
Console.WriteLine(overflow.Verdict);        // Refuted
Console.WriteLine(overflow.Counterexample); // 2147483647
```

`DomainCount` counts admitted integers. `Count` counts those satisfying the query. With zero admitted values the universal verdict is `Proved` and `IsVacuous` is true. `False` and `Overflow` are distinct sets. The predicate selects entry values. Its execution and exceptions stay outside the effects of `Step`. The initialization requirements in `Filter.Predicate` still apply. The same filter works with alternative argument lists and `SubstitutionCondition`.

## Preserve correlations between arguments

Continue the Step example. The caller supplies two possible argument lists. Each uses two distinct boxes, so both executions return 41. The first field can end up as either 41 or 42. Only one field changes per execution.

```csharp
var two = heap.Object(2, "Box").Field(2, "Value", Int(41));
var inputs = new HeapAlternatives(two, [[Ref(1), Ref(2)], [Ref(2), Ref(1)]]);
var joined = step.EvaluateAlternatives(inputs);
if (!joined.Complete) { Console.WriteLine(joined.Reason); return; }
Console.WriteLine(joined.Writes(field));                // Sometimes
Console.WriteLine(string.Join(",", joined.PostValues(field)!.Order())); // 41,42
Console.WriteLine(joined.Cases.All(r => r.ReturnValue == Int(41)));     // True

var edge = two.Field(2, "Value", Int(int.MaxValue));
var choices = new HeapAlternatives(edge, [[Ref(1), Ref(1)], [Ref(2), Ref(1)]]);
var q = step.InferPrecondition(HeapProperty.NoException, choices, field);
if (!q.Complete) { Console.WriteLine(q.Reason); return; }
Console.WriteLine(q.All.Count);                         // 0
Console.WriteLine(q.Any.Count);                         // 4294967295
if (q.Counterexample is { } bad)
    Console.WriteLine(bad.Replay(step).Exception);        // OverflowException
```

Use `Cases` to see which writes and results belong together. `Reads` and `Writes` count external locations across runs, including exceptions and proven cycles. `PostValues` collects integer values at finite exits. Pass `HeapOutcome.Threw` to select exceptional exits. An empty set means no matching exits, and null means the requested values are unavailable.

The second query varies the first field over all Int32 values. The second tuple always overflows. `All` therefore accepts no integer. `Any` accepts every integer except the maximum because the first tuple works. A `Witness` demonstrates one success, a `Counterexample` one failure. Both include the original case index and a concrete integer. Use `step.SubstitutionCondition(other, choices, field, Observe.Exception)` to compare exception types on the same tuples. A single incomplete case prevents a conclusion about the full set.

## Trace a reference stored by a constructor

Use a separate compilation for this example. The constructor borrows the same cell and saves its current integer value. With null input the second argument throws. The C# model already allocated a default instance, which never escapes. For the compiled IL the failure precedes newobj, so the allocation count is zero.

```csharp
sealed class Cell { public int Value; }
sealed class Snapshot
{
    public readonly Cell Owner;
    public readonly int Saved;
    public Snapshot(Cell owner, int saved)
    {
        Owner = owner;
        Saved = saved;
    }
}
static class Capture
{
    public static Snapshot Read(Cell c) => new Snapshot(c, c.Value);
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var read = new AnalysisSession(compilation).AnalyzeHeap("Capture.Read");
var memory = new HeapState().Object(1, "Cell").Field(1, "Value", Int(41));
var taken = read.Evaluate(memory, Ref(1));
if (taken.Outcome != HeapOutcome.Returned)
{
    Console.WriteLine(taken.Reason ?? taken.Exception);
    return;
}
int snapshot = taken.Escaped.Single();
Console.WriteLine(taken.After.ReferenceField(snapshot, "Owner") == Ref(1)); // True
Console.WriteLine(taken.After.Int32Field(snapshot, "Saved"));              // 41
var origin = taken.Effects.Last().DataDependencies.Single();
Console.WriteLine(origin == HeapLocation.Field(1, "Value"));              // True
var failed = read.Evaluate(memory, Null);
Console.WriteLine(failed.Exception);                                      // NullReferenceException
Console.WriteLine(failed.Allocated.Length);                               // 1
Console.WriteLine(failed.Escaped.Length);                                 // 0
```

The constructor must call the parameterless System.Object constructor and can then copy value parameters into its own fields. Readonly fields and repeated stores are supported. The successful stores are local effects even when the returned object escapes. A helper call, a field initializer or a write through another receiver can prevent translation. Use `Reason` to inspect a rejected operation.

## Check whether returning a copy changes sharing

Use a separate compilation with these two implementations. Both publish the first of two equal-valued boxes. Shared returns the published box. Split returns a different one. A caller can distinguish them with `ReferenceEquals(result, p.Child)`.

```csharp
sealed class Box
{
    public int Value;
    public Box Child;
    public Box(int value) { Value = value; }
}
static class Build
{
    public static Box Shared(Box p)
    {
        int x = checked(p.Value + 1);
        var a = new Box(x);
        var b = new Box(x);
        p.Child = a;
        return a;
    }
    public static Box Split(Box p)
    {
        int x = checked(p.Value + 1);
        var a = new Box(x);
        var b = new Box(x);
        p.Child = a;
        return b;
    }
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var session = new AnalysisSession(compilation);
var left = session.AnalyzeHeap("Build.Shared");
var right = session.AnalyzeHeap("Build.Split");
var input = new HeapState().Object(1, "Box")
    .Field(1, "Value", Int(41)).Field(1, "Child", Null);
var both = Observe.Return | Observe.ExternalState;
Console.WriteLine(left.CompareAt(right, input, [Ref(1)], Observe.Return).Verdict);        // Proved
Console.WriteLine(left.CompareAt(right, input, [Ref(1)], Observe.ExternalState).Verdict); // Proved
var joined = left.CompareAt(right, input, [Ref(1)], both);
if (!joined.Complete) { Console.WriteLine(joined.Reason); return; }
Console.WriteLine(joined.Verdict);                              // Refuted
var domain = new HeapDomain(input, [Ref(1)], HeapLocation.Field(1, "Value"));
var condition = left.SubstitutionCondition(right, domain, both);
if (!condition.Complete) { Console.WriteLine(condition.Reason); return; }
Console.WriteLine(condition.Count);                             // 1
Console.WriteLine(condition.Accepts(int.MaxValue));             // True
```

`CompareAt` checks one input. Read `Difference`, `Left` and `Right` on a refutation. On agreement, `FreshMapping` pairs the observed new IDs from left to right. Matching requires a common schema for types and fields, including those of newly allocated objects. Entry identities stay fixed. The test above needs one correspondence that works for both observations. Only the overflow input avoids the difference because both methods throw before allocating.

Use `compareAllocations: true` to require the same ordered allocations as well. With `observations: 0` this checks only the type sequence and count. `Observe.Accesses` compares successful read and write locations in order, including local objects. It omits intermediate values. Unobserved temporary objects do not affect a return-only query.

## Distinguish a cycle from an unfinished analysis

Use a new compilation containing this traversal. It returns on a null link. A link back to the same node repeats the same read indefinitely under the sequential model with unbounded call stack. This is a statement about that model. A real CLR stack can run out.

```csharp
sealed class Node { public Node Child; }
static class Walk
{
    public static int End(Node n)
    {
        if (n == null) return 0;
        return End(n.Child);
    }
}
```

```csharp
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapValue;

var walk = new AnalysisSession(compilation).AnalyzeHeap("Walk.End");
if (!walk.Complete) { Console.WriteLine(walk.Reason); return; }
var graph = new HeapState().Object(1, "Node").Field(1, "Child", Ref(1));
var loop = walk.Evaluate(graph, Ref(1));
Console.WriteLine(loop.Outcome);                        // Diverged
Console.WriteLine(loop.CycleStart);                     // 0
Console.WriteLine(loop.Effects.Length);                 // 1
var end = walk.Evaluate(graph.Field(1, "Child", Null), Ref(1));
Console.WriteLine(end.Outcome);                         // Returned
Console.WriteLine(end.ReturnValue);                     // 0
```

Check `Outcome` first. Only `Returned` and `Threw` have a final state. For `Diverged`, the effects before `CycleStart` occur once, and the suffix repeats. An empty suffix is a silent cycle. A work limit yields `Unknown`, even if the traversal has visited the same object with a different argument or heap. The analysis supports direct self-tail calls with a reference argument and no byref parameters, and fixed tests in branches and `while` loops. A loop over array elements can report the indices read, the controlling inputs and any writes before an exception. The [SDK checks](heap.ja.md#実装-dll-の配列探索) compare two Roslyn searches to a linear scan on sorted data. No sortedness is inferred. General recursion, branches depending on a symbolic integer and symbolic cycles remain unsupported.

## Guarantees and limitations

Supported operations center on static int methods, int and ref int parameters, local integers, translations by constants, signed comparisons, branches, short circuiting and direct calls. Assume well-formed compiler output, loadable types and fixed accessible bindings, valid identical or byte-disjoint cells, no interference and adequate resources. Exclude hidden initialization, interception and runtime rewriting. Unresolved calls, unsupported exception handlers, non-tail recursion and exhausted budgets produce an explanation. Cancellation throws `OperationCanceledException`. Never use `Unknown` as permission.

- Use `new AnalysisSession(implementation: image)` for IL or `new AnalysisSession(compilation, image)` for calls from source into one public implementation DLL. Analysis never loads or runs the subject.
- `Exits` gives alias partitions, difference constraints, normal values or overflow, post-state, external accesses and source or IL locations. Check `Dependencies` for provenance and versions. The optional `TrustMathClamp` contract still requires ordered bounds.
- `Compare(other, Observe.Return | Observe.Exception | Observe.ExternalState)` excludes access history. The default includes it. `Project` folds exits into a custom domain. The [example](checks/Program.cs) bounds writes.
- `AnalysisOptions.Interactive` allows 2,000 units and 100 ms. The default `Offline` allows 50,000 units. Timeouts are cooperative and can overshoot during Roslyn calls. Use one consumer per session. Pass the entire next snapshot to `Update` for on-demand revalidation.

If the first query is too slow, call `session.TryPrepareMethod("Usage.F", out var reason, cancellationToken)` on a host worker before querying. This preparatory step uses caller cancellation and runs outside the query budget. Success means the entry method was translated. Check the result of `Analyze` or `AnalyzeAffine` for unresolved callees and properties. Retrying with the same budget can time out again. Never run preparation and queries concurrently on one session.

During `Update`, an exact byte match allows reuse of the private implementation snapshot. Supply all inputs on each update and keep them stable throughout the operation. Arrays may be reused after the call. [Reanalysis measurements](corpus/report.ja.md#同じ実装画像を渡したときの費用) cover unchanged DLLs.

## Checks

Run `dotnet run --project checks -c Release` here. On Linux with libz3.so.4, run `python3 checks/check_model.py` to check an independent specification model. The library has no runtime dependency on Z3. The [research report in Japanese](report.ja.md) describes the checks and limits.
