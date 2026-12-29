[日本語](README.ja.md) · [Research #333](https://github.com/Immutive/Immutive/issues/333) · [Contract](contract.ja.md) · [Checks](evidence/checks.txt)

# Write the stock refresh and order change once

Stock is 40, other orders hold 10, and this order holds 8. Asking for 31 stops before writing. Changing the quantity to 30 succeeds. One procedure served both synchronous and asynchronous execution even when acquiring, using and releasing the two resources could all suspend.

```csharp
var editor = new Editor();
var store = new Store();
editor.Edit(31);
var first = Workflow.Save(editor, store, default);              // InsufficientStock
editor.Edit(30);
var second = await Workflow.SaveAsync(editor, store, default);  // Saved
```

## What does the author write?

[Order rules](Demo/Order.cs) check quantity, stock version, draft revision and the correspondence between a request and its receipt. Here is the entire [workflow](Demo/Workflow.cs).

```csharp
public static partial class Workflow
{
    [DeriveAsync]
    public static Verdict Save(Editor editor, Store store, CancellationToken token)
    {
        if (!editor.TryBegin(token, out var intent, out var stop)) return stop;
        try
        {
            Snapshot snapshot;
            using (var reader = store.OpenRead(token))
            {
                snapshot = reader.Read(token);
            }
            if (!editor.Plan(intent, snapshot, token, out var change, out stop)) return stop;
            using (var writer = store.OpenWrite(token))
            {
                if (!editor.TryDispatch(change, token, out stop)) return stop;
                var receipt = writer.Commit(change, token);
                return editor.Complete(change, receipt);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested && !editor.Dispatched)
        {
            return editor.Cancelled();
        }
        finally { editor.End(); }
    }
}
```

[The generator](Generator/DeriveAsync.cs) keeps the synchronous method and emits `ValueTask<Verdict> SaveAsync(...)`. The [port provider](Demo/Store.cs) supplies the asynchronous implementations and marks four synchronous methods with `[Suspend]`. The generated method awaits acquisition and use and converts both using blocks into await using. Callers choose an entry point.

Two sets of acquisition, use and release make six await sites. Inside a write, a commit can finish while the client is still waiting for the receipt. The [test transport](Demo/Delay.cs) controls those moments separately, yielding seven places to inject delays.

## Which values need protection?

1. Capture the quantity and draft revision when starting. Release the reader before checking the snapshot against the confirmed version. A draft change from 30 to 12 and back to 30 still changes the revision.
2. Check revision and cancellation again after acquiring the writer, just before dispatch. An edit up to this point stops the write. A later edit becomes the next draft. Editing 30 to 12 after dispatch leaves 30 confirmed and 12 in the draft.
3. The store checks the expected version and updates atomically. After a conflict the user can explicitly accept a fresh snapshot and retry without losing the draft.
4. A lost reply or cancellation after commit requires reconciliation. Stop further writes and check the request and version carried by the receipt. If an exception escapes after dispatch without a definitive response, reconcile first. The UI stays busy through cleanup.

One editor processes serialized events. Another order can change the store version. At most one request can be uncertain. The store can look up its last successful request and cannot commit independently after release. Real database atomicity, restart recovery and concurrent UI writes require additional contracts.

## What can types catch?

[The suite](Demo/Checks.cs) tests all 128 combinations of seven possible delays plus a synchronous path. At each boundary it injects one of cancellation, competition, editing or re-entry. This gives 10,836 scenarios across the three implementations. With exceptions, boundaries, lost replies and recovery, the total is **11,025 scenarios and 235,242 assertions**. Literal expectations check decisions, confirmed quantity and version, draft, store, external request counts and order, and lease lifetime. Multiple simultaneous interruptions and arbitrary inputs are outside this coverage.

| Injected fault | Detection |
|---|---|
| Omit a named failure, use a quantity as an ID | C# CS8509 and CS1503. Warnings are errors with a local exception for CS8524 on unnamed enum values |
| Dispatch twice on a lease, copy a lease | Generator SYA001 and SYA002 |
| Omit a public asynchronous counterpart | Generator SYA003 |
| Drop the snapshot before the next decision, report success without passing on the receipt | Generator SYA004 |
| Omit the draft check after acquiring the writer | Compiles. An edit during acquisition exposes it |
| Ignore cancellation only in the asynchronous acknowledgement | Compiles. The post-commit cancellation scenario exposes it |

The generator accepts static partial classes in the global namespace, sibling using blocks and one direct operation per lease. It checks parameter and result types, direct lease use and result hand-off. It cannot establish arbitrary helper semantics, equivalence of the implementations or general ownership. The test port checks rental generations at runtime for copies outside the generated workflow.

## Comparison with handwriting

[Hand](Demo/Hand.cs) writes both workflows independently. [Shared](Demo/Shared.cs) reuses two ordinary C# drivers with generic parameters and interfaces. Derived starts with one concrete workflow. All use the same order rules, port, resources and inputs. Shared already suffices for workflows that fit its protocol. Derived keeps decisions and lifetimes in a concrete method.

| Mode | Derived / hand | Repeat | Shared / hand | Repeat | Allocation per call for each |
|---|---:|---:|---:|---:|---:|
| sync | 0.954× | 1.005× | 0.990× | 1.001× | 0 B |
| inline | 1.037× | 0.986× | 0.994× | 0.967× | 0 B |
| read | 1.021× | 0.956× | 1.001× | 0.975× | 392 B |
| both | 0.983× | 0.972× | 1.004× | 1.016× | 392 B |
| all | 0.946× | 0.976× | 0.949× | 0.979× | 392 B |

[Summary](evidence/summary.ja.md) · [Raw data](evidence/samples.csv) · [Clean export repeat](evidence/repeat/summary.ja.md) · [Repeat data](evidence/repeat/samples.csv). Sync runs synchronously. Inline completes immediately. Read delays only the read. Both delays read and write. All delays every boundary including acquisition, release and acknowledgement. Both runs met the preselected median time ratio of at most 1.10 with no extra allocation. Inter-process variation precludes a claim of consistent speedup.

- [JIT comparison](evidence/jit.txt) found 849 bytes for Save, 184 for the asynchronous entry and 3,945 for MoveNext. All three pairs of CoreCLR diffable disassemblies matched after normalizing only the declaring class names. This comparison excludes literal machine bytes with runtime addresses.
- In all mode the derived total holding time relative to hand was 0.878 and 0.984 across runs. We measured each rental from just after acquiring the ArrayPool buffer until just before return. Elapsed time includes acquisition waits and instrumentation.
- Whole workflow files took 52 lines and 1,371 characters for hand vs 28 and 654 for derived. Counts exclude blank lines and whitespace characters and include comments, attributes and type declarations. Common order rules took 112 lines. Derived additionally requires the 185-line generator and four port attributes. Shared took 79 lines for its interfaces and drivers. Less application code still incurs infrastructure costs.
- [Measurement](Demo/Measure.cs) used Linux x64, Xeon Platinum 8573C, SDK 10.0.405 and runtime 10.0.16, Release, tiering disabled, pinned to CPU 2. Three processes per run, 10,000 warm-ups per combination, nine shuffled rounds. Successful saves alternate 29 and 30. Each batch uses 80,000 calls for sync and inline, 32,000 for read and both, 20,000 for all. Ratios are medians of paired ratios within each process and round.
- Each incomplete ValueTask resumes on the same thread. Allocations use that thread's GC byte counter. We isolated execution overhead from network latency and thread scheduling. Exception performance, startup and build times are unmeasured.

## Decision and reproduction

The single procedure worked for this shape. The application and port still supply rules about what has happened and how to recover. [Comparing implementations with matching types](https://github.com/Immutive/Immutive/issues/340) is a separate research question. No product or package changed.

Use Python 3.10+ and the SDK above in this directory. No external packages are required. Checks build temporary copies. Use a new directory for measurements.

```sh
python3 -B verify.py
python3 -B verify.py --measure --output /tmp/immutive-333-run
python3 -B summarize.py evidence/samples.csv
python3 -B jit.py
dotnet build Demo -c Release
```

Append an available CPU such as `--cpu 2` to the second command on Linux for pinning. The fourth needs CoreCLR JIT disassembly support. The final build leaves the generated method under `Demo/obj/generated`.
