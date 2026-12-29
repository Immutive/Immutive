# Immutive.Optimize 0.1.0-alpha.2

[日本語](README.ja.md)

Find candidate calls in an existing .NET 10 application, including calls into NuGet libraries. For a small set of known implementations, compare two ways of doing the work on live calls. Application speedups are not guaranteed. This build is for local evaluation.

## Try it

Unzip the kit and use the .NET 10 SDK, C# 14 and Release mode. From source, first run `dotnet pack Runtime -c Release -o packages`.

```sh
dotnet run -c Release --project sample -- --trace
dotnet run -c Release --project sample -- --off
dotnet run -c Release --project sample -- --cost
```

The first two print `Invoice 0042`, amount `1,200.50` and serial numbers 1 → 4096. Compare time and allocation for first lines and amounts. A single site sees repeated amounts, 64 rotating values, then repeats again. On stderr, `use` means selected and `pass` means declined. Choices can vary. `--cost` shows cumulative elapsed time and allocations as the same amount is processed from the first call onwards.

## Add to an app

Add the folder containing the local nupkg as a NuGet source. Reference the package in the project compiling the calls. Ensure the app also has access to the runtime DLL. This example assumes the sample's existing ReceiptTools reference.

```xml
<ItemGroup>
  <PackageReference Include="Immutive.Optimize" Version="0.1.0-alpha.2" PrivateAssets="all" />
</ItemGroup>
```

```csharp
using ReceiptTools;

string title = "Invoice 0042\r\nnotes".Title();
decimal amount = Receipt.Amount("1200.50");
```

No attributes or target list are needed. Discovery covers direct calls and some extension methods in this compilation. It leaves calls inside existing DLLs and other projects, expression trees, method groups, query syntax and dynamic calls alone.

## Inspect and disable

- `dotnet build -c Release -p:EmitCompilerGeneratedFiles=true` lists candidate IDs, file names and lines in `OptimizedCalls.g.cs` under `obj/Release/net10.0/generated`. Origins are source for this compilation, reference for a dependency, and framework for supported .NET APIs.
- Set `IMMUTIVE_OPTIMIZE_REPORT=1` before launch for per-thread summaries on stderr at exit, or `trace` for decisions too. Only sites exceeding 64 calls appear. eligible counts calls reaching the selector, skip counts guard failures, use / pass count decisions, and reset counts withdrawals due to consecutive misses. These exclude calls routed straight to the original and do not count cache hits. Reasons include disabled, unsupported-body, guard, sampling, measured and forced. No inputs are logged.
- Rebuild with `-p:ImmutiveOptimize=off` to suppress generation. Set `IMMUTIVE_OPTIMIZE_MODE=off` at launch or `AppContext.SetSwitch("Immutive.Optimize.Disable", true)` before first use to disable automatic optimization at runtime. Generated branches remain. For experiments, `force` skips timing selection for eligible candidates.
- The alpha.1 target list and `Optimizer.Bind` use a separate manual path without timing selection. An unmatched explicit target produces IMOPT001. `Optimizer.Inspect` and the sample's `--inspect PATH TYPE` classify implementations. Use trusted DLLs only. `GetStatus` shows the classification observed through a bound delegate. Use reports for decisions.

## Scope and costs

- Most candidates are ordinary static methods with one string parameter on non-generic top-level types. Only recognized branches, arguments and callees in loaded IL qualify. These include reading the first part of a Split on a fixed set of one or two characters and invariant int, long, double or decimal Parse wrappers, including some constant NumberStyles. Eligibility can change with the build.
- Direct .NET calls include selected numeric Parse overloads, short BigInteger inputs, powers of ten with exponents 0–28 and limited DateTime.TryParseExact formats. Culture-sensitive fast paths require InvariantCulture. Unmatched inputs retain the original behavior.
- The first 64 calls at each site on each physical thread use the original. Then successful operations are timed in blocks of 32 per arm with alternating order. Selection requires savings above both 20% and 15 ns per call in at least five of seven pairs. No call is replayed for comparison. Recheck after 32,768 calls, earlier on 32 consecutive numeric reuse misses. Sampling uses the candidate even if it eventually loses.
- Numeric reuse retains at most one successful input up to 128 UTF-16 code units and its result per physical thread and result type. It compares owner identity and ordinal string content. `Optimizer.ClearCurrentThread()` clears these entries for the calling thread. Avoid sensitive inputs. Allow also for state per warmed site and for diagnostic counters until exit when enabled.
- Assumes ordinary .NET 10 JIT and stable assemblies. Hot Reload, rewriting tools, competing interceptors, AOT and trimming are outside scope. Avoid caller-sensitive code as stacks change. Inspection, sampling, routing overhead and biased inputs can cause slowdowns. Compare the actual application with and without the package on representative inputs. The kit includes no third-party DLLs.
