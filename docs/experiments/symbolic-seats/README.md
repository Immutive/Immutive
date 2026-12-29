# Verify two-seat bookings without enumerating revision numbers

[日本語](README.ja.md) · [Research #360](https://github.com/Immutive/Immutive/issues/360)

**Three states suffice for booking and cancellation replies. The shortest fixed suite is one nine-step case.** Including the 32-bit revision, 12,884,901,888 different values are reachable. In the original implementation the revision never affects future replies. The state bound is checked again on changed code. Separately, Z3 proves a contract covering both free seats and revisions without executing the business function on test inputs.

## Write the transition once

The [C# example](Examples/Seats.cs) starts with two free seats and revision zero. A reserves, B releases. Every command advances the revision, including denials, wrapping from the maximum to the minimum signed value.

~~~csharp
public readonly record struct State(int Free, int Revision);

public static class Workflow
{
    public static (State Next, bool Reply) Step(State state, bool reserve)
    {
        bool allowed = reserve ? state.Free > 0 : state.Free < 2;
        int change = reserve ? -1 : 1;
        int free = allowed ? state.Free + change : state.Free;
        int revision = unchecked(state.Revision + 1);
        return (new State(free, revision), allowed);
    }
}
~~~

Run here with .NET 10 SDK and Python 3.12. Z3 4.13.3 is a development-time dependency.

~~~sh
python3 -m venv .venv
. .venv/bin/activate
python3 -m pip install -r requirements.txt
~~~

In order, the three commands prove an independent business contract, compare a candidate directly with the reference, and run the frozen suite after checking the state bound. Pass another file to change the candidate while keeping the reference.

~~~sh
dotnet build -c Release
python3 -B experiment.py prove Examples/Seats.cs
python3 -B experiment.py compare Examples/Seats.cs
python3 -B experiment.py test Examples/Seats.cs
~~~

~~~text
PROVED seat contract, all valid states and both commands
EQUAL (all fields)
...
PASS all reply histories, width 3
~~~

Change `state.Free > 0` to `state.Free > 1` in the candidate. The prove command returns a counterexample with one seat left and test reports FAIL. UNKNOWN (inconclusive), OUTSIDE (bound exceeded) and UNPROVED (comparison proof failed) also return a nonzero status. An unsuccessful proof alone does not establish a reachable discrepancy.

## What can be proved without running tests?

**Business contract.** A human supplies [independent obligations](symbolic.py). Adding the requested adjustment to the number of free seats in mathematical arithmetic must yield a result between zero and two exactly when the operation succeeds. Success stores the result, refusal preserves the previous count. Every command completes without an exception and advances the revision by one modulo 2³². Reset is valid. Z3 rules out a violating input for either command from any valid state. The next state is valid, so induction covers every finite history. The prove command uses neither a reference file nor a test suite and never calls the candidate function.

**Behavioral equivalence.** The compare command checks matching replies and successors from equal valid states. If that fails, it tries equal free seats and independent revisions, preserving only seats and replies. Two implementations sharing an error can still be equivalent. Omitting the revision update preserved reply equivalence but violated the business contract.

**Dafny.** The [independent model](Dafny/Seats.dfy) uses requires, ensures, loop invariants and a termination measure. We also [translated the extracted C# expressions](Dafny/from_ir.py) into the same contract and loop over arbitrary histories. Both verified with four successful checks reported by Dafny 4.11.0 and bundled Z3 4.12.1. The [incorrect denial of the last seat](Dafny/from_ir.txt) failed the strong contract and passed a weaker one covering just seat bounds and the revision rule. The Dafny transfer handles the additions, subtractions, negations, comparisons, Booleans and conditionals used here, modeling wrapping via mathematical integers and modulo.

The proof removes the need to execute all histories to establish these specific properties. The choice of requirements, preservation of meaning during translation and integration with real systems still need independent validation. The translation remains trusted even with Dafny.

## Deriving states and proving test minimality

1. [Roslyn](Extract.cs) uses the same syntax tree for the executable and [type-checked expressions](Frozen/ir.json). The [Z3 encoding](symbolic.py) uses signed 32-bit bit vectors with 33-bit intermediate sums and differences to check overflow. It preserves short-circuiting, conditional evaluation and exception order.
2. [Inference](quotient.py) starts at reset, asking for new possible values of each field. It keeps up to four values per field, widening to the full integer domain on overflow of that budget. It checks reset, absence of exceptions and closure under both actions. The result is zero, one or two free seats with any revision. In general the inferred region may include unreachable values.
3. All values initially share a class. Whenever a reply or successor class can differ inside a class, add a word observing that difference. In the [certificate](Frozen/partition.json), the last replies to A and AA distinguish reset, the state after A and the state after AA. These three reachable representatives give a lower bound. Universal checks of each reply and successor give the matching upper bound. Extra values in the region never establish a lower bound on their own.
4. The [synthesizer](solve.py) and [independent C# census](Census.cs) come from [#355](https://github.com/Immutive/Immutive/issues/355). With at most three states per implementation, the disjoint union has at most six states. Starting from one class, each extra step either splits a class or establishes stability. Any difference must appear within five steps. Exhaustive replay with intermediate checks uses 32 cases and 160 actions. Z3 searches for tables that pass the proposed suite yet differ on another word, adding each counterexample as a requirement.
5. The [unrestricted shortest suite](Frozen/free.json) is **BBAAAABBB → 001100110**. Each case starts from reset and checks every reply. Even the saved counterexamples cannot all be caught in eight steps. Any shorter solution could be padded to eight with single-action cases. With a [five-step cap](Frozen/capped.json) the optimum is two cases totaling ten actions. We minimize total actions, then case count. This excludes adaptive tests and elapsed time. A separate enumeration of all 46,656 labelled tables detected all 46,654 non-equivalent tables and confirmed the optimum by set cover.

## Counterexamples and scope

After the [freeze](https://github.com/Immutive/Immutive/commit/e12196491ae8159bf5b72f84f788e02934272b1fbba19f227136a0ca2b920d34), a separate contributor who had not seen the suite selected [four changes](heldout.json) from the reference C#. Both the nine steps and the contract caught all four. [Checks](evidence/checks.txt) also reduce the revision to one, two or four bits for the original and the four changes. Symbolic and exhaustive results agree on minimal transition tables in all 15 examples with 6, 12 or 48 reachable states. Another 1,470 executions check arithmetic boundaries, short-circuiting and division faults against .NET.

- Denying bookings at revision 12 first differs at step 13, after twelve B commands followed by A. The nine-step suite alone passes. With a refinement budget of 64, at least four reachable classes were certified.
- Denying bookings only at int.MaxValue first differs at step **2,147,483,648**. Automatic refinement returned UNKNOWN at the 16-split limit. The contract found a counterexample. We proved that B at two free seats only advances the revision and that earlier revisions follow the original law. We used induction for the long prefix and replayed the final command in C#.
- A [separate proof](cycles.py) uses human-supplied families of witnesses. For target free count f and revision r, repeat B for the unsigned representative of r − 3 − f modulo 2³², then issue AAA and f releases. At most one of the three attempts can hit the exceptional revision, so the seats first fill. All 3 × 2³² states are reachable in the reference and both changes.
- BB distinguishes different seat counts and leaves both sides at two. If revisions differ, repeat B until only one side reaches the exceptional revision and use A to distinguish them. [Z3 checked the obligations](evidence/cycles.txt). Both revision-dependent variants require **12,884,901,888 states**, losing the three-state reduction.

The fragment has a fixed two-int immutable record, a Boolean action, local variables and a static method over allowed expressions. External calls, hidden state and casts are refused. As illustrated by the concurrent [#362](https://github.com/Immutive/Immutive/issues/362), a purity assumption about an external body leaves its values and possible exceptions unspecified. No such assumptions are admitted here. Possible exceptions, timeouts and unsupported constructs cannot pass. Roslyn, the runtime, the encodings and the solvers are trusted. Use trusted local source files. Real bookings, persistence and concurrency are outside this experiment.

## Costs and decision

[Measurements](measure.py) use the equivalent rewrite `state.Free != 0` on Linux x64, Xeon Platinum 8573C, CPU 2, SDK 10.0.405, .NET 10.0.16, Release, tiering off. Times are medians of five warm runs in each of three processes per method. [Peak resident memory](evidence/summary.csv) is the median whole-process high-water mark, including startup, so it cannot isolate allocations by the check.

| Method | ms | Python and Z3 KiB | .NET KiB |
|---|---:|---:|---:|
| contract | 14.128 | 63,024 | 107,716 |
| direct | 6.311 | 61,156 | 107,716 |
| bound+suite | 91.629 | 63,168 | 107,804 |
| suite | 0.019 | 61,156 | 107,680 |
| small | 0.803 | 61,156 | 107,952 |

contract proves the independent rules. direct compares both implementations. bound+suite infers and rechecks the bound, then runs nine steps. suite trusts the bound and executes only those steps. small enumerates 48 states with a four-bit revision, a different input. Rows executing C# include interprocess communication. Times exclude candidate compilation and expression construction (about 21–28 ms), test synthesis and suite validation. See the [clean rerun](evidence/repeat/summary.csv).

Here, direct comparison was fast when both implementations were available. An independent contract also checks business intent. A minimal suite records sufficient replay steps when a bound can be established separately.

## Full reproduction

Unpack the [official Linux release of Dafny 4.11.0](https://github.com/dafny-lang/dafny/releases/tag/v4.11.0). Adjust the executable path, CPU and fresh output directories.

~~~sh
export DAFNY=/path/to/dafny/dafny
python3 -B verify.py
python3 -B verify.py --out /tmp/immutive-360 --measure-cpu 2
python3 -B experiment.py generate /tmp/immutive-360-new
~~~

The [verification driver](verify.py) checks frozen evidence, replays C#, runs both Dafny checks, regenerates the suites and checks failure exit codes. Regeneration may choose different intermediate witnesses or equally good tests. The proofs must validate and the optimal cost must agree.

Follow-up experiments address [ambiguity in the contract](https://github.com/Immutive/Immutive/issues/364) and [automation of the repetition proof](https://github.com/Immutive/Immutive/issues/365).
