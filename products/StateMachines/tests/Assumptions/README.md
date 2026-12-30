# When a second request must wait

[日本語](README.ja.md)

Two requests compete for one unit. If A's reply is lost, B must wait even after a restart. Run from the StateMachines directory with .NET 10.

```sh
dotnet pack src/Immutive.StateMachines -c Release
dotnet run --project tests/Assumptions -c Release
```

- **Admission.** The independent model reserves the unit for the first submission. For each of A and B, submit with confirmation, lose the request, lose the reply or resume. Add restart and expiry. All 10,000 length-four histories over these ten commands compare receipts, local state, version, pending ID and status, sends, physical effects and record count after each step.
- **Retry.** In ticks, vary window 0–3, maximum delay 0–2, retention 1–6, elapsed time −1–5 and the timely recovery assumption. Enumerate both arrival times independently, including overtaking. An arrival gap reaching retention allows a duplicate. Compare these expectations with the analysis and actual dispatch decisions after a lost reply. Of 1,008 cases, 240 retry and 768 require review. The simulated receiver applies calls immediately. The delay ranges describe the oracle.
- **Counterexample.** A custom store gives a second owner an empty prefix while A is pending. Both owners dispense a unit under different IDs. Reopening the conflicting log detects the problem too late. The full log under exclusive ownership returns Busy for B.

These finite checks cover one synchronous, single-effect rule. They assume atomic deduplication by resource and request ID. They do not establish that a device honors this contract, that recovery happens on time, or that different resources are independent. The [five-job study](https://github.com/Immutive/Immutive/issues/401) reduced 32,768 states to 36 by enforcing a fixed admission order across five jobs with eight local states each. This test leaves both admission orders possible. A one-pending-request limit per resource does not imply a global ordering.
