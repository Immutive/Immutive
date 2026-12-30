# Keep an order proposal with its source revision

[日本語](README.ja.md) · [#423](https://github.com/Immutive/Immutive/issues/423) · [Run output](result.txt)

A proposal checked against one stock allocation can oversell after another order changes. Similarly, a receiver that remembers request IDs can still double an effect or falsely confirm it when the scope of those IDs or the start of retention changes.

## Reproduce

Use a full Git checkout, SDK 11.0.101, .NET 10.0.16 and Microsoft.Data.Sqlite 10.0.16. The measured host was shared Linux x64 on AMD EPYC 9V74. Run from this directory.

```sh
DOTNET_TieredCompilation=0 sh run.sh
```

The project compiles the [order application sources](../../../examples/BusinessDataManagement/) from [the tested main revision](https://github.com/Immutive/Immutive/commit/3442c45ccf1e00c5bd91d6c52c9b7ee181df683b48868d6172a87dbeb559528b). The [script](run.sh) extracts the pinned #439 decisions and contracts from Git into obj/prior. If the history is missing, fetch it with `git fetch origin spike/439-practical-recovery` first. Each run uses a disposable SQLite file and exits nonzero on a failed assertion.

## From orders to persistence

[Orders.cs](Orders.cs) uses SKU 52 with stock 5. For each valid pair of positive quantities A and B, another client saves B once within the remaining stock. The original client then tries A quantities 0 through 6. The independent expectation uses subtraction. Reject a locally invalid quantity, report a conflict even for a valid no-op at an obsolete revision, and distinguish an unchanged order from a write at the current revision.

All 210 cases agreed on proposal validity, the original snapshot, the save outcome and the revision and allocations after a forced read. Omitting rollback lost A on 125 rejections. Of 85 valid local proposals, ignoring the revision would admit 55 stale candidates, including 15 oversells.

A second trace carries one StructuralView draft through a rejection, a competing change, a stale no-op, a reload, an aborted SQL insert, another conflict, a reload and a second stock rejection. Correcting the draft yields A2/B2 at revision 5 after reopening. The UI is outside this test.

In a deliberately incorrect call, a fresh revision attached to an old A4/B1 plan passes the internal Store.Write comparison. The warm cache shows A4/B1 while disk holds A4/B2. A forced read rejects order 2. The regular Ledger passes the actual source version and blocked the stale proposal.

## Receiver guarantees and publication

[Receivers.cs](Receivers.cs) checks a two-unit device effect and an import adding seven, each exactly once. For each business decision, 640 receiver profiles combine six binary promises or actions with retention of 2–6 ticks starting 0–1 tick early. The 60 possible traces per profile combine five initial histories, restart, elapsed time 0–2 ticks and delivery delay 0–1 tick. Each recovery attempt receives a reply.

Of 30,720 admissible histories per decision, the tests found five profiles covering every admissible trace. Both the handwritten assessment and the existing timing check adjusted for early retention agreed with enumeration on all profiles. The results match the no-query option in #372 and the NoAge receive actions in #382, with explicit scope and start-time conditions. Ignoring scope falsely admits five more profiles per decision. B/job can suppress A/job without carrying out the A effect. With four ticks of retention starting one tick early, the second delivery at tick three executes again. Losing the record on restart can duplicate an effect immediately.

For report publication the experiment checks source identities independently of revision and count. Reordering is safe. Different or duplicate identities conflict. Missing evidence, references to the other claim, cycles and empty populations provide no positive evidence.

## Costs and decision

[Measured medians and ranges](README.ja.md#費用と判断) use six alternating pairs after warm-up. The raw output includes per-thread allocations, trace generation and enumeration. Comparing the same Add operation with manual rollback and WithOrder showed equal median allocations. Binding a Store, source revision and proposed Book into a Pending object added 40 B per new plan. Its references stay live while the plan does. SQLite timings varied too much to establish a speedup.

A [follow-up comparison](cost.ja.md) with a readonly struct kept the same validation, original Store, revision and proposed Book. With a shared Store, 2,048 live proposals added about 852 KB for the class and 803 KB for the struct. A single proposal keeping an otherwise unreferenced Store alive held about 13 MB with either representation. Substituting another database with the same order values and revision allowed a write to the wrong destination. Both representations bound the origin and rejected the stale write. The [measurements](cost.txt) include a compiler-only comparison. After preparing the Release build above, run `python3 -B cost.py` with Python 3.12 and the matching .NET reference pack.

Keep WithOrder, Ledger and full validation on reads. Revisit an opaque plan if proposals must outlive the current save operation. No new shared API or generator is justified here. These are finite checks and runtime observations. The #429 timing proof retains its original scope. External behavior, physical failure, purity, general C# implication, long-term memory use, end-to-end build impact and developer time remain unverified. A changed basis, receiver identity, retention origin, implementation or observation must invalidate affected evidence in #361.

## Same revision after a restore

Run `python3 restore.py` here to compile [the restore replay](Restore.cs.in) against the existing project references. [Data](restore.txt) · [Method and costs in Japanese](restore.ja.md).

The documented procedure requires all app instances to stop before restoration. In a deliberate out-of-scope test, a Ledger retained A3/B1 while a synthetic SQLite file was replaced with A2/B2 under the same database ID and revision. Even total stock reserved was equal. Saving A3 reported success and left A2 on disk. Saving A4 instead oversold stock. Across 12 cases the old Ledger diverged from disk seven times. A new identity assigned before switching files rejected all 12 stale attempts. Starting a fresh Store and Ledger after restoration rejected A4 and accepted A3.

Rechecking the revision cost 279.08 µs and rereading both orders and comparing their contents cost 545.77 µs per check (medians of seven batches). A separate preflight check cannot protect a later transaction against intervening changes. Keep the documented stop and reload procedure. The test assumes all SQLite connections are closed during each file replacement. It makes no claim about concurrent file switches, crash recovery or browser storage.
