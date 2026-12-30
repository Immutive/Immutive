[日本語](README.ja.md) · [Research #440](https://github.com/Immutive/Immutive/issues/440)

# How much work can types and rules eliminate?

Change electricity from 30 to 40 yen per kWh. The factory still produces 48,000 units a day and electricity cost per unit changes from 0.075 to 0.1 yen. Changing line speed requires a new production calculation. We generated this distinction and compared it with a manual implementation inside the existing editor. More evidence enabled more shortcuts. Whether they saved time depended on the workload.

## What you write and what gets generated

Keep the [formula](Math/Formulas.cs) in a `static partial class Formulas`. For repeated solves with fixed coefficients, retain an immutable `ValueArray<double>`. In the [driver](Math/Program.cs), `first` holds a 64×64 matrix and each vector in `rhs` has length 64. The caller owns a generated session.

```csharp
// Math/Formulas.cs
public static Vector<double> Solve(ValueArray<double> a, int n, DenseVector b) =>
    DenseMatrix.OfColumnMajor(n,n,a).Solve(b);
```

```csharp
// Math/Program.cs
var auto = new Formulas.Auto();
var firstAnswer  = auto.Solve(first, 64, rhs[0]);
var secondAnswer = auto.Solve(first, 64, rhs[1]);
```

The second call reuses the LU factorization and returns a fresh solution for the new right-hand side. The caller leaves factorization and storage to the session. Of eight examples, two qualify by default (solve and linear interpolation). A third qualifies with `verifyArrays: true` and a promise of no writes during the call. Mutable coefficients require a private copy and a full bitwise comparison. Immutable coefficients permit a reference check. A different immutable instance triggers a new factorization even if its contents match.

| Target | Automatic decisions | Prior knowledge built into the spike |
|---|---|---|
| [Math.NET](Math/Generator/Recipes.cs) | Roslyn checks member symbols, argument shape and types to choose reuse or direct calls per formula | [Hand-authored LU and spline routines](Math/Plans.cs), MathNet.Numerics 5.0.0, stable environment. Managed single-threaded LU of order 1–256, interpolation with 2–65,536 points |
| [ValueCollections](Product/Program.cs) | C# interceptors redirect six ordinary set calls. Runtime types, comparers and counts select the algorithm | [Specialized paths](Product/Relations.cs) for default comparisons on `ValueSortedSet<int>`. Arrays may have duplicates. Unknown enumerables and custom comparers retain the original implementation |
| [Factory](Factory/Generator/FactoryPlan.cs) and [editor](FactoryEditor/Program.cs) | Walk existing formulas and constructor projections to derive six production inputs, the validation-only product table, price check and unit cost. Connect two existing editor call sites | Reviewed versions of Model.cs and Calculation.cs with immutable rows. Fresh step objects and array on return. Specific rules for skipping validation and matching rates |
| [Invoice](Delta/Invoice.cs) | Run the actual Purity analyzer and check LINQ symbols, update origin and sum bounds to choose full scan, replay or single edit | [Roslyn host](Delta/Derive.cs) compiles a fixed source pattern with a `[Pure]` points function, `ValueList<int>`, known `SetItem` and `Sum` |

## Comparison

Selected [measurements](results.txt). Time in µs per operation, allocated bytes in plain → automatic → hand-written order. The independent manual implementations know the particular input and comparison policy.

| Case | Plain | Automatic | Hand | Allocated B |
|---|---:|---:|---:|---:|
| LU, mutable, default | 156.09 | 142.90 | 9.01 | 67,632 → 67,632 → 608 |
| LU, mutable, checked each call | 148.52 | 10.96 | 13.48 | 67,632 → 608 → 608 |
| LU, immutable, changing right-hand side | 184.30 | 7.54 | 8.66 | 67,664 → 608 → 608 |
| 8–9 keys in a set of 4,096 | 154.92 | 0.802 | 0.675 | 78,024 → 0 → 0 |
| Factory price, calculation only | 17.50 | 0.213 | 0.197 | 9,112 → 208 → 208 |
| Price including history, validation and preview | 47.80 | 17.58 | 17.75 | 18,636 → 9,732 → 9,732 |
| One edit in a million rows after the first scan | 98,636 | 1.050 | 0.829 | 1,032 → 960 → 960 |

- Price edits with full validation cost 5.27 µs for the calculation. Checking only the changed field reduced this to 0.213 µs. In 32 mixed edits, rebuilding an equal rate table after a speed change limited identity reuse to 12 hits. Checking ID, machine, product code and exact speed bits including scale raised that to 24. Eight speed changes required recomputation. Checks included invalid input, undo and redo. Web rendering was excluded.
- The million-row case retains one list and one sum. It evaluates two contributions per edit. Tree height still affects indexing and updates. In a separate 2,048-edit test there were 1,955 patches and 94 scans including the first. Any prefix of int scores fits in long given the maximum count. With long scores, a prefix might overflow. The experiment withdrew the rewrite and preserved the exception. Mutable external rates or purity diagnostics lead to the original path.
- Changing coefficients every time took LU from 172.25 to 185.68 µs. Forcing tree probes for 32,768 items with duplicates took 630 to 3,350 µs. A count guard delegated to the original hash path in a separate run (532 to 615 µs, manual pre-sized hash 287 µs). Manual mutable array paths assume no writes during the operation. A valid shortcut can still lose.

## Reproduce

Tested with .NET SDK 10.0.405, runtime 10.0.16, Linux x64, Python 3 and NuGet restore. The first two lines alone create a local Japanese replay. Open it and choose “次の操作” to follow production and cost. Adapt or omit `taskset -c 1` for other machines.

```bash
cd docs/experiments/optimize-contracts
python3 -B report.py results.txt replay.html
set -e
for p in Delta Math Product Factory FactoryEditor
do
  dotnet build "$p" -c Release -m:1 -p:EnableSourceControlManagerQueries=false -p:EnableSourceLink=false
  dotnet "$p/bin/Release/net10.0/$p.dll" --check
done
dotnet Delta/bin/Release/net10.0/Delta.dll --show --check
for p in Delta Math Product Factory FactoryEditor
do
  DOTNET_TieredCompilation=0 taskset -c 1 dotnet "$p/bin/Release/net10.0/$p.dll"
done > my-results.txt
python3 -B report.py my-results.txt mine.html
```

[Measurements](Measure.cs) use one warm-up followed by seven batches in varying order. Fast paths repeat the same input sequence. RUN fields give case, mode, operations per batch, median ns/op, median allocated B/op on the current thread, a result digest and seven timings. Small differences on a shared machine are inconclusive. Fresh sessions are measured after JIT, usually with inputs prepared. Allocation and retained memory differ. Sessions are single-threaded and retain at most one entry per site. Initial invoice analysis, compilation and JIT took 4.775 s separately.

Generated C# totaled 685 B for Delta, 2,542 B for Math, 2,729 B for Product, 1,828 B for Factory and 2,554 B for FactoryEditor (including the factory code). This excludes shared routines and existing generators. See each project's `obj/Release/net10.0/generated` for build-time output. Rebuild Factory with `-p:FactoryReview=false` and run `Factory.dll --expect-raw` to check withdrawal.

First builds in a new directory took 63.28 / 22.03 / 17.46 / 78.44 / 24.92 s in the order above. These single wall-clock observations include restore from a local NuGet cache and reuse dependencies built earlier in the sequence. They do not isolate the generators’ overhead.

General optimization of arbitrary NuGet internals and whole applications remains untested. Next, carry changed row identities from the editor to avoid rechecking equal rate tables and test when to skip storage if setup will cost more than it saves.
