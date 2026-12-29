# Derive shortest tests for histories of any length from immutable state and C#

[日本語](README.ja.md) · [Research #355](https://github.com/Immutive/Immutive/issues/355)

**One six-step case** for saving and looking up tickets and **one nine-step case** for booking and releasing two seats detect every observable discrepancy within the checked class. The changed C# is checked too. Its future replies must distinguish at most two or three states, respectively. These results require a closed finite computation where a state and an input always determine the same next state and reply.

## What to write and run

In [Ticket](Reference/Ticket.cs), saving always succeeds. A lookup returns whether there was an unconsumed save and clears that flag. Audit flips each time. Reserved is spare. The developer never specifies which fields affect future replies.

~~~csharp
public readonly record struct State(bool Pending, bool Audit, bool Reserved);

public static class Workflow
{
    public static (State Next, bool Reply) Step(State state, bool save)
    {
        bool found = state.Pending;
        return (new State(save, !state.Audit, false), save || found);
    }
}
~~~

[Seats](Reference/Seats.cs) denies reservations when full and cancellations when empty. Both examples start with every field false. A means true (save or reserve), B means false (look up or release). Only the Boolean reply after each operation is observed. A human chooses the meanings of inputs and observations.

Run in this directory in the repository with the .NET 10 SDK. The first command checks both examples. The second checks one candidate file and produces the output shown.

~~~sh
dotnet run -c Release
dotnet run -c Release -- check Ticket Reference/Ticket.cs
~~~

~~~text
census states=2 tables=256 equivalent=1 detected=255 cappedSteps=8 cappedCases=3 freeSteps=6 freeCases=1
Ticket PASS
~~~

Replace `save || found` by `save ^ found` in another file and pass its path to get `Ticket FAIL at BBAA` and exit code 1. The checker reports OUTSIDE for excess width and UNKNOWN for unsupported syntax or dependencies. Neither passes. The [C# runner](Tests.cs) uses [frozen test data](Frozen) and can check completeness and optimality independently of Z3.

## Establishing a bound

| Workflow | Field combinations | Reachable values | Distinct future behaviors | Counts by depth with a finite horizon |
|---|---:|---:|---:|---|
| Ticket | 8 | 4 | 2 | 1, 2, 2, 1 |
| Seats | 8 | 6 | 3 | 1, 2, 3, 3, 3, 1 |

1. The [Roslyn gate](Compile.cs) accepts a readonly record struct of 1–10 positional Booleans, one static method, Boolean locals, logical, equality and conditional expressions, state construction and a reply. It rejects calls, static memory, custom accessors and loops. The inspected tree and a bit codec are compiled together. The same function is used for its bound and tests. Following #315, results never carry across implementations sharing a signature.
2. The experiment uses the [Purity checker from #357](../../../products/Purity/src/Immutive.Purity/Inspection.cs) without changing the product. The full tuple result triggers PURE003, so [each next bit and reply is projected](Purity.cs) with its locals and inspected separately. A mutable static field triggers PURE001. Two different external bodies sharing a signature both give PURE003. See also the [rejection checks](CompilerTests.cs). Purity alone does not bound the state count.
3. [Derivation](Bounds.cs) explores the compiled C# from reset in breadth-first order. The [partition refinement from #334](Observation.cs), reused from [#352](https://github.com/Immutive/Immutive/blob/3ca78757e7950bb27ada70fd017ff515b9baca66e738343d857e107304d7a18d/docs/experiments/conformance/Select/Observation.cs), splits states by differing replies or successor classes until stable. The reset and every transition must preserve the map and reply. Induction then applies to inputs of arbitrary length. Depth counts are separate measurements for horizons three and five.
4. [Z3](solve.py) checks that two states sharing a label have equal replies and equally labelled successors for each input. The exported labels are satisfiable and a smaller partition is impossible. For one state, reset itself establishes the lower bound. See the [reference](evidence/proof.txt) and [changed implementations](evidence/bounds.txt). Z3 receives tables extracted by executing C#. The trusted base includes Roslyn, .NET, the codec and the observation contract. Use trusted local inputs only. There is no sandbox for arbitrary code.

## Finding unknown discrepancies and proving minimality

We minimize total actions, breaking ties by case count, for fixed suites reset before each case. All intermediate replies are checked. Resets are free. This objective excludes adaptive experiments and elapsed time.

| Workflow | Length cap H | All length-H words | Optimum with cap H | Unrestricted optimum and replies |
|---|---:|---|---|---|
| Ticket | 3 | 8 cases, 24 steps | AAB, ABB, BB (8 steps) | [BBAABB → 001110](Frozen/Ticket.free.json) |
| Seats | 5 | 32 cases, 160 steps | AABBB, BAAAA (10 steps) | [BBAAAABBB → 001100110](Frozen/Seats.free.json) |

The [earlier small example](https://github.com/Immutive/Immutive/blob/3ca78757e7950bb27ada70fd017ff515b9baca66e738343d857e107304d7a18d/docs/experiments/conformance/README.md) required 18 steps to cover three-step histories while allowing transitions to vary by depth. Here the C# restrictions ensure the same transition law at every step. This enables both shorter suites and the guarantee for arbitrary lengths.

- **Completeness.** With at most n states per machine the disjoint union has at most 2n states. Refinement starts with a single block. Each additional reply either splits a block or establishes stability. Thus any difference is visible within H = 2n − 1 steps. All inputs are enabled so a shorter witness can be extended to H. A longer case can expose several differences together.
- **Synthesis.** The [counterexample-guided search](solve.py) asks Z3 for any transition table with at most n states that passes a proposed suite but disagrees on some word. Each such table adds a requirement to the next candidate suite. Unreachable rows cover smaller machines. UNSAT for a missed difference establishes completeness.
- **Lower bounds.** Each action and its preceding reset are variables. Even the saved counterexamples alone could not all be caught in k − 1 steps. Any still shorter solution could be padded with single-action cases. A second query rules out fewer cases at cost k. Generation stops at 24 steps or an inconclusive result. Each query has a 20-second limit.
- **Independent check.** The [C# census](Census.cs) found every difference among 255 of 256 and 46,654 of 46,656 labelled tables. The rest are equivalent. It explores pairs of states, calculates the words exposing each wrong table, then solves set cover by dynamic programming. No solution costing at most k steps can contain a word longer than k. This independent check targets the two small examples and supports two or three states with an unrestricted solution costing at most ten steps.

## Held-out changes and blind spots

After the [freeze](https://github.com/Immutive/Immutive/commit/47cc25c9c4b2ecf2eb5b5c12641ecd9465e4179b188fd25ea374b2435e9ca926), a separate contributor who had not seen the tests proposed [six changes](HeldOut.json) from the two reference files. We applied each in isolation. In the [comparison](evidence/evaluation.txt), hand-selected examples (Ticket AB and B, Seats AAAB and B) found 2/6, while generated tests, exhaustive histories and direct comparison each found 6/6. The proofs above are independent of those examples.

[Additional controls](Evaluation.cs) fit a rejection of the third consecutive save into the original three bits. The shortest difference was AAA. The six-step case passed but the bound check stopped at three classes. An extra bit allowed failure on the fourth save. Even all three-step histories missed it, while the bound check found four classes. Following #358 we also checked when the earlier decision survives a change. Extra history irrelevant to the replies passed with 16 combinations, eight reachable values and two classes. An equivalent one-bit implementation passed too.

## Costs and decision

[Measurement](Measure.cs) used Linux x64, Xeon Platinum 8573C, SDK 10.0.405, .NET 10.0.16, Release, tiering off, CPU 2. Times and current-thread allocations are for a correct candidate over a complete suite. Seven warmed batches per process rotated the order over three processes. The figures are [medians of batch means](evidence/summary.csv).

| Method | Ticket ns | Ticket B | Seats ns | Seats B |
|---|---:|---:|---:|---:|
| manual | 30.394 | 0 | 58.943 | 0 |
| assumed | 64.493 | 0 | 114.696 | 0 |
| capped | 78.729 | 0 | 114.068 | 0 |
| all | 213.362 | 0 | 2,811.615 | 0 |
| bound | 2,379.467 | 2,944 | 3,102.113 | 3,328 |
| bound+free | 2,516.731 | 2,944 | 3,387.462 | 3,328 |
| bound+all | 2,706.220 | 2,944 | 5,816.911 | 3,328 |
| direct | 456.613 | 496 | 615.034 | 496 |

manual uses the hand-selected scenarios. assumed, capped and all run the unrestricted shortest suite, capped shortest suite and all H-step words with a pre-established bound. bound recomputes reachability and the partition, then checks the map. bound+free and bound+all include that work each time. direct explores pairs of states of both implementations without a width assumption. Timings vary. See the [clean rerun](evidence/repeat/summary.csv).

Recompilation and purity checking from source took about 20–21 ms after warmup. [Generation including proof replay](evidence/generation.txt) with Z3 4.13.3 took about 0.37 seconds for unrestricted Ticket and 5.24 seconds for unrestricted Seats. The table excludes these costs and the C# census at suite load. It measures the inner checks only.

**Decision.** For these small pure functions, comparing both implementations directly was faster than re-establishing a bound and replaying short tests. It can also give a shortest counterexample. The generated suite records exactly what suffices to replay under the stated assumptions. The guarantee excludes mistakes in the reference itself, unobserved effects, unbounded input domains and asynchronous interruptions. No integration into shipped products.

## Reproduction

Use Python 3.12 and [Z3](https://github.com/Z3Prover/z3) for the complete experiment. Choose an available CPU and a new output directory.

~~~sh
python3 -m venv .venv
. .venv/bin/activate
python3 -m pip install -r requirements.txt
python3 -B verify.py
python3 -B verify.py --measure --cpu 2 --out /tmp/immutive-355-results
python3 -B summarize.py /tmp/immutive-355-results
~~~

[Verification](verify.py) checks the fresh extraction against the frozen file, replays Z3 queries, runs the census, regenerates, checks changes and rejects broken evidence, incomplete tests and injected UNKNOWN. Equally good solutions and intermediate counterexamples can vary. Verification reruns solver constraints. It does not use proof objects checked by an independent theorem prover.
