[日本語](README.ja.md) · [Research #332](https://github.com/Immutive/Immutive/issues/332) · [Contract](contract.ja.md) · [Checks](evidence/checks.txt)

# Write the reservation change once and save it synchronously or asynchronously

For **one scoped lease and one send**, the generated C# took the same allocation per operation as the handwritten implementation. There are 40 units in stock, other orders reserve 10, and this order reserves 8. Asking for 31 stops before dispatch. Asking for 30 succeeds. Losing the reply after commit requires reconciliation.

```csharp
var editor = new Editor();
var store = new Store();
editor.Edit(31);
var first = Workflow.Save(editor, store, default);        // InsufficientStock
editor.Edit(30);
var second = await Workflow.SaveAsync(editor, store, default); // Saved
```

## What do we write once?

The [order rules](Demo/Order.cs) decide whether to stop or issue a typed command, and how the outcome updates the editor. This is the complete [workflow](Demo/Workflow.cs).

```csharp
public static partial class Workflow
{
    [DeriveAsync]
    public static Verdict Save(Editor editor, Store store, CancellationToken token)
    {
        var step = editor.Begin(token);
        if (!step.TrySend(out var command)) return step.Verdict;
        try
        {
            using var lease = store.Rent();
            var reply = lease.Send(command, token);
            return editor.Complete(command, reply);
        }
        finally
        {
            editor.Interrupted(command);
        }
    }
}
```

[The generator](Generator/DeriveAsync.cs) keeps the synchronous method and adds `ValueTask<Verdict> SaveAsync(...)`. Both rent synchronously. The generated method uses `await using var lease = store.Rent()` and `var reply = await lease.SendAsync(command, token)`. The caller chooses an entry point. There is no blocking on asynchronous work or thread offloading.

[The port](Demo/Store.cs) provides both implementations of the external operation. The generator accepts a limited subset in a static partial class in the global namespace. One using declaration, a single direct Send, and a return that passes on the reply are required. Arbitrary C# workflows are outside its scope.

## Three sources of inspiration

- [Koka effects and handlers](https://github.com/koka-lang/koka/blob/d370c014eb875fa8c6aaf269a6eedf6fbb21b6d2/readme.md#L21-L33) inspired separating requests from their execution. We declare `Command`, `Receipt` and the caller's `Verdict` explicitly. Inferring effects or exceptions of arbitrary callees remains outside the experiment.
- [Rust Drop](https://github.com/rust-lang/book/blob/0dc9b6b273e51160f839868c1b8287a4e4221cec/src/ch15-03-drop.md#L1-L16) inspired tying cleanup to the owner's scope. Following the [cancellation caveat](https://github.com/tokio-rs/website/blob/71cdb3858fbb943843e8cf0e8baf547fe22180f7/content/tokio/tutorial/select.md#L52-L68), stopping a wait does not establish that a write was cancelled. C# structs can be copied. There is no general borrow checker.
- [Elm update and Cmd](https://github.com/evancz/guide.elm-lang.org/blob/3069ee9175d86ca281a8872b6b671eb7a6b1433e/book/effects/http.md#L38-L69) inspired representing immutable state and requests as values. `Model.Decide` and `Model.Update` decide, and `Editor` publishes the current state. Marking the operation active before dispatch guards against inline re-entry. The guard remains until cleanup finishes.

## Which mistakes can we detect?

[The checks](Demo/Checks.cs) made 732 assertions across three implementations and three completion modes. Editing 30 to 12 while a save is pending leaves 30 confirmed and 12 in the draft. Each receipt carries its request. Checking both ID and quantity detects an old receipt paired with a current request.

| Mistake or event | Detection or response |
|---|---|
| Omit a named failure in the switch, pass a quantity as an ID | CS8509 and CS1503. Warnings are errors with a local exception for unnamed enum values, CS8524 |
| Send twice, copy the lease into another local | Generator diagnostics SYA001 and SYA002 |
| Omit the public asynchronous counterpart, report success without passing on the reply | Generator diagnostics SYA003 and SYA004 |
| The async port claims success without writing | Compiles. A test detects the incorrect answer on a pre-send failure |
| Use a copy from a previous rental | The owner checks the rental generation at runtime |
| Failure or cancellation before dispatch, lost reply or cancellation after commit | Retry or cancelled before dispatch. Reconcile before resending after an uncertain outcome |
| Unexpected exception | Propagate it, reconcile if still uncertain, and keep confirmed state on a cleanup error |

Checking the hand-off cannot force the receiver to interpret the reply correctly or the caller to consume the final verdict. The compiler handles cleanup through using and await using. A separate test delays asynchronous disposal and checks that the caller cannot finish early.

The reconciliation contract assumes one editor, one store, serialized actions, at most one uncertain write and no autonomous writes after release. The store retains the last successful request. Restart safety, multiple writers and durable storage need additional guarantees such as persistent operation IDs and version checks.

## How close is the result to handwriting?

[Hand](Demo/Hand.cs) writes both paths independently. [Shared](Demo/Execution.cs) reuses a pair of ordinary C# drivers through type parameters and interfaces. Derived generates the asynchronous workflow from the synchronous method above. All use identical rules, port, resources and inputs. We measure differences in execution strategy.

| Mode | Derived / hand | Repeat | Shared / hand | Repeat | Allocation per call for each |
|---|---:|---:|---:|---:|---:|
| sync | 0.991× | 0.996× | 1.001× | 0.991× | 0 B |
| inline | 0.998× | 0.957× | 0.998× | 0.938× | 0 B |
| paused | 0.998× | 0.991× | 1.094× | 1.032× | 224 B |

[First summary](evidence/summary.ja.md) · [Raw data](evidence/samples.csv) · [Clean export repeat](evidence/repeat/summary.ja.md) · [Repeat raw data](evidence/repeat/samples.csv). Both runs met the preselected threshold of a median time ratio at most 1.10 with no extra allocation. In the first run the shared suspended path ranged from 1.014 to 1.143 across process medians. The derived inline resource holding time ratio varied from 1.130 to 0.882 between runs. We infer no consistent speedup or identical holding times.

[The JIT comparison](evidence/jit.txt) found 372 bytes for Save, 158 for the async entry and 1,827 for MoveNext. All three pairs of CoreCLR diffable disassemblies matched after normalizing the owner class names. The comparison does not cover literal machine bytes with runtime addresses.

- Linux x64, Xeon Platinum 8573C, SDK 10.0.405, runtime 10.0.16, Release, tiering disabled, pinned to CPU 2. Three new processes per run, 20,000 warm-up calls per combination, then nine shuffled rounds. Each ratio is the median of matched ratios against hand in the same process and round.
- [The harness](Demo/Measure.cs) alternates successful writes of 29 and 30. Each batch runs 160,000 calls for sync and inline, 60,000 for paused. Inline uses an already completed ValueTask. Paused observes an incomplete operation and then resumes it on the same thread. Scheduling and network delay are excluded. Task delays cleanup in a functional test. The measurements do not rank Task against ValueTask.
- Allocated bytes are counted on the measurement thread. Holding time starts just after renting from ArrayPool and ends just before returning the buffer. Instrumentation applies to all variants. Builds, cold starts, exception-path timings and real database latency are outside scope.

## Decision and reproduction

For a single send, the shared driver already centralizes domain rules. The generator also lets the author write the execution sequence once and catches some additional mistakes at the use site. Adopting a general API requires weighing the maintenance cost and restrictions. [Multiple suspension points](https://github.com/Immutive/Immutive/issues/333) are a separate research question. No product or release was changed.

Use Python 3.10+ and the SDK above in this directory. The generator uses the SDK's Roslyn binaries. Verification builds in a temporary directory. Supply a new output directory when saving measurements.

```sh
python3 -B verify.py
python3 -B verify.py --measure --output /tmp/immutive-332-run
python3 -B summarize.py evidence/samples.csv
python3 -B jit.py
```

On Linux, append an available CPU such as `--cpu 2` to the second command to pin the measurement. The last command requires CoreCLR JIT disassembly support. To inspect the generated C# locally, run `dotnet build Demo -c Release` and look under `Demo/obj/generated`.
