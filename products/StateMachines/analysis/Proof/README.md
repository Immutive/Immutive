# Why replay has a strict deadline

[日本語](README.ja.md)

An outage lasting two days can defeat a receiver that remembers request IDs for only one day. Even with instant delivery, the first effect is recorded at hour 0, its reply is lost and the retry at hour 48 can cause a second effect.

## Reproduce

Use Python 3.10 or later and the Z3 executable (tested with 5.5.0). From the product root, check the recorded decisions or pass a newly exported table.

```sh
python3 -B analysis/Proof/check.py --z3 z3 --csv analysis/Proof/window.csv
```

See [the recorded output](results.txt). The driver stops on a timeout, an unexpected answer, an infeasible row or a mismatch. The solver is used only for this independent analysis.

## Model

[delivery.smt2](delivery.smt2) models one immutable key and payload. The first authorization is at time zero. A retry is authorized at elapsed time E, with E inside the inclusive retry window W. D bounds the whole interval from each clock reading to the receiver's atomic effect, including pauses, any intervening journal write and transit. Both copies may arrive, in either order. The receiver durably records the key together with the effect on first arrival and forgets the key exactly R ticks later. Ticks are 100 ns. The model assumes a common time scale with no elapsed-time undercount across restarts. Times above the duration limit are represented by mathematical integers in arrival calculations.

The first arrival can be as early as zero and the last as late as E + D. To avoid any duplicate across all such arrivals, require

```text
0 <= E <= W
E < R - D
```

The subtraction fits a signed 64-bit duration for all modeled inputs. When the strict comparison fails within the retry window, choosing deliveries at zero and E + D witnesses a duplicate. At R = 3, E = 2, D = 1 the key has already expired on the second arrival. The minimum retention for the entire retry window is W + D + 1 ticks, which can exceed the largest representable finite duration.

## Evidence and limits

[claims.smt2](claims.smt2) checks that both arrival orders are feasible and that a duplicate with the guard is unsatisfiable. A separate query considers two arbitrary ordered authorization times, including two retries. It rules out a gap of R or more even if the earlier send arrives later. The same bound therefore covers every pair in a finite sequence with a common origin and deadline. The script also checks concrete counterexamples for equality, late original delivery, a two-day retry, arithmetic overflow if durations are added and a pause excluded from the delay budget. A retry outside W may be rejected solely by policy.

For every CSV row the driver asks whether the timing inputs are feasible, then whether the policy window is exceeded or **any** pair of allowed arrivals can duplicate the effect. This second query uses the arrival relation directly. It does not assert the proposed guard. The exported decision must permit replay exactly when the second query is unsatisfiable.

The proof concerns the timing relation. The comparison with compiled .NET code covers only the supplied finite rows. Real clock behavior, actual device durability, missing acknowledgements, eventual completion and the rest of the host implementation are outside this proof. A delay budget limited to the network leaves a concrete counterexample. At E = 1, D = 0 and R = 2, pausing for one tick before sending makes the retry arrive exactly at expiry.
