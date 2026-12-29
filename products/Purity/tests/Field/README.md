# Replaying checkout sources

Run from `products/Purity` in a checkout with the .NET 11 SDK and reference pack.

```sh
dotnet run --project tests/Field -c Release
dotnet run --project tests/Field -c Release -- --package /path/to/Immutive.Purity.0.1.0-alpha.8.nupkg
```

The second form executes the specified package's analyzer and generator. Only use a trusted local build. Compare versions with the same SDK, runtime and checkout. The runner is opt-in because it reads sibling projects and repository samples.

## How the sample is chosen

The product census takes every ordinary authored method with a body in the four listed library projects, including linked files. Constructors, operators, getters, local functions, interface implementations with a distinct Roslyn method kind and generated declarations are outside this count. It compiles the sources in memory with C# 14, the SDK's Roslyn, .NET 11 runtime references, the projects' shared implicit usings and .NET 10 conditional branches. It runs the JSON generator required by StructuralView. This exercise does not reproduce every target framework or invoke other products' analyzers.

A separate business sample takes all static `bool` methods from the three applications' `Model.cs` files. It places the original declarations in a static class without model attributes so they run independently of the surrounding application. The original inputs and bodies remain intact.

The focused subset (`eligible`) selects synchronous static methods on non-generic types without method type parameters. Each parameter and return value must be a by-value primitive number, enum, boolean, character, string or DateTime. Selection uses Roslyn signatures before running Purity. All eligible results appear individually, including unsupported calls and methods that may throw. Groups with no eligible methods remain visible.

## Interpreting results

- `clean` counts methods without a primary diagnosis under PureByDefault. `effect`, `risk` and `unknown` count PURE001, PURE002 and PURE003 respectively. An exception warning does not imply an effect.
- For every eligible method, an additional in-memory revision reads Environment.TickCount before the existing body. Each injection must trigger PURE001 at the new expression. Compilation errors, unexpected diagnostics, missing controls and missed injections fail the run.
- The two cohorts are a small convenience sample. They do not estimate the share of all business logic that is pure. Unverified implementations need separate review before attributing false positives. The injected clock test does not measure other kinds of missed effects.
