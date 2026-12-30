# Keep using one device while another stops responding

[日本語](README.ja.md) · [Issue #459](https://github.com/Immutive/Immutive/issues/459) · [α5 guarantees](../../README.md)

With a 50 ms delay on the first of eight devices, separate stores cut median time to the first receipt from 60.92 ms for a single batch to 20.97 ms. With 32 responsive devices, a batch finished in 15.11 ms and separate stores took 127.79 ms. Isolate independent operations when waiting for an unrelated device matters.

## Operation and assumptions

The [consumer](Consumer.cs) uses one C# increment rule. [Each independent device](Stores.cs) gets a unique resource ID, current value, SQLite database and independently protected witness. Operations must commute and the receiver must allow concurrency. Treat shared stock or a common limit as one resource. Each resource has a single owner, one unresolved request at most, one external effect per request, stable paths and atomic updates to both files. Simultaneous rollback of both files, physical media, real devices and distributed consensus are outside the experiment.

- Batch sends the ready set through IndependentGroup.Execute once. Split processes two equal chunks serially on the same group. Both send a singleton as one chunk. If the receiver throws, dispatch stops for that chunk and continues with the next.
- Isolated limits concurrency before admission and offloads ExecuteAsync with Task.Run because persistence is synchronous. Eight slots are a test parameter. Task.WhenEach delivers completed outcomes. Simulated communication exceptions and caller cancellation trigger reconciliation. An unresolved durable intent is never discarded.
- If all slots stall, new submissions wait. An uncooperative receiver can keep a call running indefinitely. A blocked reader can delay delivery. Persistence exceptions propagate after draining outstanding operations. Close and reopen to check even results that were never returned. One task per request and a separate store per resource limit this approach to bounded workloads.
- The simulated device applies each send at most once. It offers no replay protection, so uncertain effects go to review. A separate receiver declaration is used only for the retry deadline test.

## Reproduction

[α5 at f46d3a64](https://github.com/Immutive/Immutive/tree/f46d3a6445f20053b64eb31dd025f55f3f19241431bc6253730de5a04e13a7e3/docs/experiments/state-machines) gains one test assembly with access to its existing observation hook. Use a fresh checkout and private package cache from docs/experiments/state-machines. No publishing step is needed.

```sh
mkdir -p artifacts
export NUGET_PACKAGES="$PWD/artifacts/isolation-packages"
dotnet pack src/Immutive.StateMachines -c Release
dotnet build tests/Isolation -c Release
dotnet tests/Isolation/bin/Release/net10.0/Isolation.dll > artifacts/faults.csv
python3 -B tests/Isolation/check.py
DOTNET_TieredCompilation=0 dotnet tests/Isolation/bin/Release/net10.0/Isolation.dll --measure > artifacts/timing.csv
python3 -B tests/Isolation/summarize.py artifacts/timing.csv
```

After [recording these timings](https://github.com/Immutive/Immutive/tree/d6accb2447fe72cf659c33a0b3527737adba480abb723cb855c0d43cd8da156f/docs/experiments/state-machines/tests/Isolation), the fault suite was rerun with an additional interruption after admission. The timing path is unchanged.

Linux 6.18.64, .NET SDK 10.0.405, SQLite 3.46.1, overlayfs, Xeon Platinum 8573C, CPU quota of four cores. Timings are local observations. No physical power loss test was performed.

## Recovery results

The [independent oracle](Program.cs) uses the interrupted chunk and the dispatch order to predict each version, outcome and physical write count. Execution and recovery matched for [63 scenarios](evidence/faults.csv) including throws before and after applying the first or last operation and a lost response after application.

| Condition with 32 devices | Batch | Two chunks of 16 | Isolated |
| --- | ---: | ---: | ---: |
| Pending after a throw at the first device | 32 | 16 | 1 |
| Of those, unattempted later requests | 31 | 15 | 0 |
| Pending after a throw at the last device | 1 | 1 | 1 |
| Confirmed but not returned after a throw at the last device | 31 | 15 | 0 |
| Pending after only losing a response | 1 | 1 | 1 |

- With two devices, interrupt storage after the first admission commit but before dispatch. The first request requires review despite having never been sent. The second requires review in Batch, is absent in Split and completes under Isolated. Cancellation before admission creates neither intent.
- With two separate stores, block either device after applying the effect, complete a second request on the other device, then release the gate or fire the cancellation deadline. The stalled resource returns Busy for overlapping work. A timeout leads to review. Gates establish the order independently of elapsed time.
- [Two process kills](check.py) interrupt the consumer immediately after its first receipt with either peer stalled. Python opens SQLite independently to check the completed and unresolved states. After restarting, external evidence confirms the missing result and both versions reach one with no extra send. Without such evidence, keep the request pending.
- A separate simulated receiver declares six seconds of retention with a five-second maximum delay. After reopening, replay at one second minus one tick is allowed. Exactly one second or a negative elapsed time triggers review. The declaration and clock accuracy are assumed.

## Cost and choice

[All 1,350 receipts](evidence/timing.csv) · [Summary](evidence/summary.csv) · [Aggregation](summarize.py)

One warmup per configuration followed by six rounds with rotated order. All 1, 2, 8 or 32 requests are ready. Only the eight-device scenario adds 50 ms delays at the first or last device. Setup, initialization, creation of stores and validation are excluded. Dispatch, durable commits, tasks and instrumentation are included. Managed allocations use the process-wide delta including runtime activity, excluding native memory. Peak is observed receiver concurrency. Commits count SQLite transactions, independent of physical device write counts.

| Condition | Batch | Split | Isolated |
| --- | ---: | ---: | ---: |
| 32 jobs, all receipts in ms | 15.11 | 23.74 | 127.79 |
| 32 jobs, jobs/s | 2,126 | 1,348 | 251 |
| 32 jobs, commits | 2 | 4 | 64 |
| 32 jobs, managed B/job | 9,887 | 9,896 | 10,238 |
| 8 jobs, first receipt in ms with first delayed | 60.92 | 62.34 | 20.97 |
| 8 jobs, first receipt in ms with last delayed | 62.94 | 10.21 | 15.99 |

The table reports medians across trials. The summary pools individual waits per configuration for p50 and nearest-rank p95. Samples are small and results in one batch are correlated. These are not long-run bounds.

Separate trials (probe=1) immediately send another request to the first responsive device in input order. With the first device delayed, SQLite commit, caller receipt and next admission occurred at 61.95, 61.96 and 62.03 ms for Batch and 24.17, 24.29 and 24.35 ms for Isolated. The first timestamp follows COMMIT. The last marks successful admission just before writing the next intent. Extra writes exclude these trials from throughput comparisons. If only the last device is known to be slow, Split is faster for the first chunk. Remeasure with the target equipment, storage and arrival pattern.
