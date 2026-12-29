# Find missing business decisions before writing an implementation

[日本語](README.ja.md) · [Research #364](https://github.com/Immutive/Immutive/issues/364) · [All paths](evidence/traces.txt)

“Print a label and retry if the printer stops responding.” Two systems could display the same pending status while one sends the label again and the other queries the printer. This experiment shows both paths allowed by the contract so a developer can decide which command to send before writing either implementation.

## Where the difference becomes visible

The [five C# examples](Examples) pair a weak rule with one extra condition. The last column records a human decision for each fixture. Each strengthened rule admits exactly one outcome per enabled state and request.

| Example | Requests | Observations under the weak contract | Extra rule |
|---|---|---|---|
| [Seats](Examples/Seats.cs) | Start with two free seats and book twice | Accept or decline the second booking | Sell the last seat |
| [Inventory](Examples/Stock.cs) | Replace a hold of 8 with lines of 13 and 18, then look it up | Both decline, but 8 or 0 remain on hold | Keep the old hold on rejection |
| [Device control](Examples/Printer.cs) | Print → timeout → retry | Both pending, either resend the label or query status | Query status on retry |
| [Data processing](Examples/Imports.cs) | Import the same 7 units twice → close → read | Same replies until read, then 7 or 14 | Mark the first delivery as seen |
| [Daily report](Examples/Reports.cs) | Count 3 more units at exactly the next midnight against 12 | 12 or 15 | Exclude the next midnight |

As in the [shared inventory example](../../../docs/design-principles.md), other orders hold 10 of 40 units. A replacement of 13 and 17 succeeds. The search also found a path losing that new hold of 30. The five weak contracts produced six reachable inputs with choices. Three differences were immediate and three appeared later. The shortest continuation exposing a lost marker after the first import was three requests long, another import followed by close and read.

## Writing the rules

In [Printer.cs](Examples/Printer.cs), `Define` fixes the initial state, candidate values and precondition. The C# expression `weak` takes the current state, request, next state, reply and command and tells whether that combination is allowed. Add a single condition to settle the retry command.

~~~csharp
yield return Define("printer.strict", weak.And((s, q, next, reply, send) =>
    q != Request.Retry || send == Command.ReadStatus));
~~~

Only `ReadStatus` remains possible at step three of `Print → Timeout → Retry`. No device receives a command. Late acknowledgements, recovery after a failed query, actual print count and eventual completion are outside the guarantee.

Each domain has one set of values, a precondition, a weak postcondition and a strengthening. The incorrect and contradictory seat variants and two additional reporting cases bring the total to 14 contracts. The [runner](verify.py) adds five independent expected examples and one permitted tie. Search uses the C# predicates and no domain-specific search strategy.

## Reading the results

- **No outcome**. Requiring the last seat both to be sold and to be retained leaves the second booking unanswered. There is no outcome in the declared domain for this enabled request. Also check for omissions in that domain.
- **Unique and wrong**. Keeping the last seat is deterministic on all four reachable enabled inputs. It violates the independent example that two successive bookings should succeed. Uniqueness alone can also miss an overly restrictive precondition.
- **Intentional choice**. A viewer can see whether A or B comes first in a tie. Only this exact pair has a permission. The checker makes no judgment about which policy is desirable.
- **Internal freedom**. Six inputs leave the report cache bit open with equal sets of possible future observations. Exposing latency or hit counts would require another comparison.
- **Inconclusive**. Empty enabled input sets, unsupported expressions, Z3 unknown or timeout and exhausted search budgets have distinct failure paths and prevent a successful run.

In the [recorded paths](evidence/traces.txt), `shared` precedes the fork. `left` and `right` receive the same requests. Seat requests use True to book and False to cancel. Import reply −1 acknowledges a request. Command None means no command. The paths witness possibilities in a relation. Existence of two complete implementations needs separate evidence.

## Checks and cost

1. [Contract.cs](Contract.cs) reads typed expression trees and enumerates candidates with the same expressions compiled as C# delegates. Trusted fixtures use int, bool, int-backed enums and flat readonly record structs holding those types. Operators include comparisons, logic, conditionals and wrapping signed 32-bit addition and subtraction. Arbitrary calls, captures and checked addition are rejected.
2. [Z3](solver.py) derives enabled pairs and transitions from expressions and domains. Separate queries check absence of an outcome, distinct outcomes on identical inputs and different replies or commands. All 87 enabled pairs and 99 transitions across the 14 contracts, including unreachable rows, and all three projections agreed with C#.
3. [Access paths](inspect_contract.py) use breadth-first search from the initial state. Reports cover reachable enabled inputs. For equal replies and commands, [future comparison](traces.py) searches pairs of sets of possible states breadth first for a shortest observation sequence permitted by only one side. It reconstructs and checks a path on each side. Access and continuation are individually shortest. There is no minimization of the entire suite.
4. Disabled and enabled without an outcome are distinct terminal observations. The comparison covers finite sequences of arbitrary length over requests, replies and commands. Exhausting all subset pairs establishes equivalence in this scope. The limits are 4,096 expanded pairs per comparison and five seconds per Z3 check. [289 small systems](test_traces.py) were compared to independent enumeration. [Additional checks](test_contract.py) cover unreachable inputs, vacuity, simulated timeout, disagreements and terminal steps.

[Measurements](evidence/timings.csv) are per contract on this machine. C# enumeration averaged about 0.13–6.87 µs per scan over 1,000 warm scans reusing list capacity, excluding compilation. Building the Z3 formulas, enumerating solutions and cross-checking in Python took about 20–95 ms as the median of three runs. Reachability and trace comparison took about 4–56 µs as the median of 101 runs. These stages do different work. Enumeration suffices for these small domains. Z3 supplies an additional check. Unbounded inputs and production throughput were outside this comparison.

The [independent Dafny model](Dafny/Seats.dfy) requires separate mathematical integer seat rules, two implementations and lemmas. It proves both implementations satisfy the weak rule and disagree exactly on booking the last seat. [Eight obligations verified](Dafny/results.txt). Two negative controls failed at the expected postconditions for weak uniqueness and conformance of the wrong implementation to the strict rule. Including startup, the main file took 5.6 seconds and each negative control about five seconds. Correspondence with C# and the business intent itself remain unproved.

## Reproduction

Run from this directory. The recorded run used .NET SDK 10.0.405, Python 3.12 and the Linux x64 release of Dafny 4.11.0 with bundled Z3 4.12.1. Python uses Z3 4.13.3. Substitute the path to the Dafny executable.

~~~sh
python3 -m venv .venv
. .venv/bin/activate
python3 -m pip install -r requirements.txt
export DAFNY=/path/to/dafny
export DOTNET_TieredCompilation=0
python3 -B verify.py
~~~

This runs 13 Python tests, the C# checks including rejection cases, all 14 cross-checks, comparison with the saved paths and both positive and negative Dafny checks. Expect `14 contracts cross-checked, all expected decisions reproduced.` Use `--skip-dafny` for only the finite checks. Use `--record` to replace paths, timings and the Dafny log after all checks. The spike changes no product, CI or public API.
