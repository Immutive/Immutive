# Checking the business decisions at build time

[日本語](README.ja.md)

The four immutable state models passed the Immutability check. **Purity could not verify any of the four typed decisions.** It reported an unsupported generic result. Inserting a clock read still produced a specific diagnostic in each function.

## Reproduce

Use the .NET 10 SDK and Python 3.10 or later. Run from the experiment root after packing. The analyzer sources must be present in an Immutive checkout. For the ZIP, point `--repo` at that checkout.

```sh
python3 -B analysis/Static/check.py
python3 -B analysis/Static/check.py --repo /path/to/Immutive
```

By default the script extracts the DLL from `packages/Immutive.StateMachines.0.1.0-alpha.3.nupkg`. Use `--package` to supply another path. It compiles the checkout's two analyzers and marker generators directly against the SDK's Roslyn assemblies in a temporary directory. No restore or installation of analyzer packages is involved. The check uses `ImmutableByDefault`, `PureByDefault` and checked arithmetic.

## Reading the result

[Recorded run](result.txt) with .NET SDK 10.0.405, net10.0 reference pack 10.0.16 and [analyzer sources at 15a604d](https://github.com/Immutive/Immutive/tree/15a604db1313cf9eb01b7252069ca1c417c5c9f87576cb3779da937ae7ed73d7/products). A successful script exit means the expected diagnostics and comparisons were reproduced. The original [business file](../../samples/Operations/Business.cs) is unchanged.

| Input | Observation |
| --- | --- |
| State, command and effect records | Immutability reported no mutable or unknown members. |
| Four `Decide` methods | 4 × PURE003. The result type `Decision<S,E>` is unverified. |
| Insert `Environment.TickCount` in each original method | 4 × PURE001. The clock diagnostic takes priority over PURE003. |
| Add a nullable byte array to each of the four state types | 5 × IMM001. The fifth path goes through `SaveOrder.Value.Buffer`. |
| Temporary value-tuple projection | No errors under the default policy. Treating exception and trust notices as errors reveals 4 × PURE002 for checked arithmetic. A possible exception is not a demonstrated overflow. |

The script copies the four methods for analysis, replacing their result type and factory calls with value tuple constructors. This isolates a result-type limitation observed in [#401](https://github.com/Immutive/Immutive/issues/401). The original rules still supply all predicates, calculations and effect expressions. [Compare.cs](Compare.cs) runs the copied methods and the package's `Step` on the same 271 inputs. The source or proposed state, reason and accepted effect matched in 37 acceptances and 234 rejections. This comparison covers these inputs only. The projection omits factory validation and cannot certify the original implementation. The checks exclude stores, devices, the scheduler and physical effects.
