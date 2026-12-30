# Keep rejected readings off the invoice

[日本語](STEPS.ja.md) · [#470](https://github.com/Immutive/Immutive/issues/470) · [Original billing experiment #478](README.md)

The [consumer](Step.cs) passes price changes and one- or two-row corrections through the same `StateMachine<Bill, Edit>.Step`. A rejected [reading](Input.cs) keeps the previous bill. Changing the price shares the readings. The state invariant requires a nonnegative price and 4,096 readings.

## Results

[Output and package SHA-256 digests](steps.txt). Both StateMachines alone and the configuration with all five products plus Optimize rejected 64 of 512 operations. The final quantity was 1,516,624 at 5.1 per unit, totaling 7,734,782.4. Each amount matched the decimal bits from [the full-array reference in #478](Program.cs). A separate array replay checked every retained row and price across all 513 versions after the final edit. In addition to the 64 rejections, an invalid second row and a negative price proposal each returned the identical original object.

The combined build stores rows in ValueCollections, edits a draft through StructuralView and checks the 0–9,999 range with Invariants. Immutability checks Reading and Purity checks the multiplication. Optimize reported 192 reuses, 288 incremental updates, 32 full scans and zero bypasses. This test does not establish purity of the entire transition, correctness for arbitrary inputs, persistence or performance.

In an isolated standalone build, changing the adjacent-row rejection to `Decision<Bill>.Accept(bill with { Rows = rows })` incorrectly kept only the first edit. The check caught it with `Partial update leaked`.

## Reproduction

Use Linux x64, .NET SDK 10.0.405, Python 3, Git, tar and access to restore dependencies. Run `dotnet pack src/Immutive.StateMachines -c Release` in the [pinned #481 product](https://github.com/Immutive/Immutive/tree/4df04164d85bd814c40b3ea1b7193d40797cac9af387b91788b475610e8170c9/products/StateMachines). In a fresh checkout of this branch, enter docs/experiments/optimize-billing. Both commits used by the [setup script](prepare-steps.sh) must be available locally.

```sh
sh prepare-steps.sh /path/to/Immutive.StateMachines.0.1.0-rc.1.nupkg
```

The [checks](check-steps.py) use a private cache and verify both package digests and the loaded StateMachines DLL. Optimize was rebuilt from the source revision specified in #478. Its archive bytes can differ from the earlier benchmark build.

The [initial run at 249108d](https://github.com/Immutive/Immutive/blob/f39dea3781a8bcab2119fec6455ec2fdf1b3938728e34b15839a432e814b2302/docs/experiments/optimize-billing/steps.txt) and the run at 4df0416 used separate package caches because both carry the same candidate version.
