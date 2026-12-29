# What does the receiver need to see to avoid printing twice?

[日本語](README.ja.md) · [Research #382](https://github.com/Immutive/Immutive/issues/382) · [All conditions](evidence/rules.txt) · [Relaxations and infeasible cases](evidence/failures.txt)

Print one label. The send times out, a query finds no execution, and the caller resends. The original arrives just then. **A receiver that can read the execution record only at query time must skip the old attempt once it has processed the query.** If it can also read the record at delivery, it can execute whichever message arrives first while the record is clear.

We inferred this difference from business predicates, receiver observations, available actions and a communication model. The search never consumes the seven guarantees from [#372](https://github.com/Immutive/Immutive/issues/372) or annotations about which guarantee prevents each failure. No commands go to a device.

## Supplied and inferred rules

The [ordinary C# business code](Business/Goals.cs) is unchanged from #372. The immutable `Print` value counts labels. `Send` adds one, `Safe` requires at most one and `Complete` requires exactly one. In this experiment [Rule.Infer](Rules.cs) takes a view. `QueryOnly` can read the execution record at query time and recognize previously queried attempts when they arrive.

~~~csharp
var job = new Goal<Retry.Print>("Print", new(0),
    Retry.Goals.Send, Retry.Goals.Safe, Retry.Goals.Complete);
var rules = Rule.Infer(job, View.QueryOnly);
foreach (var rule in rules)
    foreach (var line in rule.Conditions())
        Console.WriteLine(line);
~~~

Only one of 441 possible action tables works.

~~~text
Receive && !older => Apply
Receive && older => Skip
Query && !recorded => Retry
Query && recorded => Confirm
~~~

`older` means the incoming attempt number is at or below the greatest attempt number the receiver has processed a query about. `recorded` refers to execution of this logical request. Allowing execution of an old attempt admits a two-label history. The first send is delayed, the query requests a retry, the original executes late and then the retry executes too.

`Apply` executes and records the effect. `Skip` omits it. Both acknowledge an ordinary arrival. Replies to delayed attempts are discarded. A query can confirm completion, request a retry, or ask the caller to keep querying with `Wait`. In general `Retry` is a directive with no assertion of non-execution. In this particular table it occurs only before execution. A vertical bar allows either action.

## Changing the available observations

We compared [four goals](Cases.cs) across six views. Entries count valid tables, including tables permitting several actions for one observation.

| Information available | Print one | Add 7 once | Assign final value 7 | Assign 7 exactly once |
|---|---:|---:|---:|---:|
| Full, previously queried flag and record | 11 | 11 | 81 | 11 |
| QueryOnly, flag and record at query time only | 1 | 1 | 9 | 1 |
| NoAge, record at both endpoints | 3 | 3 | 9 | 3 |
| QueryNoAge, record at query time only | 0 | 0 | 3 | 0 |
| Volatile, Full but restart erases the execution record | 0 | 0 | 81 | 0 |
| Blind, neither | 0 | 0 | 1 | 0 |

If the execution record can disappear, two histories give the same blank record at query time.

- The request never arrived. There were zero executions. Confirming completion loses the job.
- It executed once, the reply vanished, and a restart erased the record. Asking for a retry permits a second execution.

Allowing a wait at this observation permits endless waiting even after recovery. There is no solution even when the highest queried attempt survives. This conclusion is relative to the specified caller, observations and memory.

We [replayed these histories](Comparison/Projection.cs) with [Receipt<T> from #303 and #380](https://github.com/Immutive/Immutive/blob/1386b5d43198abf167a998184d557b1db03ea2c1fde8155a6b163e0fec3c9a78/docs/experiments/derived-observations/Lab/Receipt.cs). A blank record that became set and then blank again, or a reported gap, can match the final answer without establishing continuous agreement. Two assignments of 7 preserve the value but change the execution count. The [independent checks](evidence/projections.txt) give no audit history to the receiver.

## Inference

1. The [finite model](Receiver.cs) enumerates sends for one request, loss, delay, queries, lost replies, retries and delayed delivery after confirmation. Each receiver observation gets the same nonempty set of permitted decisions on every visit. Choices within the set may vary. Hidden fields, the execution count and client state are unavailable to the decision.
2. [Counterexample-guided refinement](Search.cs) starts with all actions. It searches for unsafe values, false confirmations and cycles that can continue after recovery. A failure persists unless at least one observation/action pair on its path is excluded. Branch by dropping one such pair. No branch can forbid network faults or leave a row without a response.
3. Skip tables retaining a known failure and restrictions of already valid tables. A restriction still has a choice per observation and a reliable move per arrival or query. Both safety and completion are universal over the remaining choices, so a restriction cannot introduce a new failure. Bits encode observation/action cells at runtime.
4. [History comparison](Languages.cs) traverses two transition tables together, looking for a shortest history unique to the left. Histories include network events and receiver decisions. In each feasible fixture the returned table admits every history of every valid table. For [printing](evidence/histories.txt), QueryOnly and NoAge are incomparable and Full includes both.
5. To [explain infeasibility](Evidence.cs), exclude a choice when every other decision on a failed path has become mandatory. If this explanation fails, the check does not report success.

## Scope and cost

The caller queries after timeouts and repeats a query if that fails. A retry uses the same logical ID and a new attempt number. One send can be delayed at a time. The receiver advances its highest queried number on processing a query even if the reply vanishes. Correlation of replies to attempts, atomic execution and recording, attempt order and retained numbering are model premises. Split writes, number wraparound, concurrent jobs and implementations with other memory are outside this result.

Safety covers every finite fault prefix. Recovery drains a delayed request first and then precludes further losses, delays and restarts. Every remaining choice must lead to correct completion. There is no fixed history length. Exceeding 4,096 states, 10,000 search tables or 100,000 compared state pairs stops the respective check.

[Measurements](evidence/costs.csv) for Print checked 7 tables in 56.5 µs for QueryOnly and 9 in 115.5 µs for Full. [Re-measuring #372](Baseline/costs.csv) with the matching QQS caller gave 118.7 µs for printing. These are medians of 11 runs. Current times include graph construction and search and exclude cross-checks and output. The earlier model needed seven named promises and their links to failures. This model requires visible inputs and available actions. The earlier search also covered split writes, so the timings cannot establish a speed advantage.

## Reproduction

The recorded run used .NET SDK 10.0.405 and Python 3.12. Run here to print the inferred conditions for printing, then verify all cases.

~~~sh
dotnet run -c Release
DOTNET_TieredCompilation=0 python3 -B verify.py
~~~

C# directly checked 146 tables. The [independent enumeration](oracle.py) constructed individual graphs for 35,952 tables with a different recovery cycle check. All verdicts and the greatest tables for 15 of 24 cases agreed. The run included 202 failure replays and 267 inclusion checks. A separate test compares histories for 6,561 pairs of two-state machines. The [Purity check](Business/purity.txt) uses this checkout's product sources. It accepted the business methods and rejected clock-dependent controls.

`--skip-purity` allows a standalone copy. `--record` refreshes local evidence after the full checks. To measure the earlier version separately, run `python3 -B Baseline/compare.py /path/to/retry-guarantees` with the [pinned directory](https://github.com/Immutive/Immutive/tree/637c24323460b232d8c354e0f9148ba83f178df9db22fabc7fcb54c1a3ab530f/docs/experiments/retry-guarantees).
