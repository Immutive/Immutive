# Immutive.Immutability quality report

[日本語](README.ja.md) · [Setup and decision table](../README.md) · [Measurements and release decision in #16](https://github.com/Immutive/Immutive/issues/16)

## v1.1.0

The [migration checks](https://github.com/Immutive/Immutive/issues/484) compare application attributes, opt-in checks, mutable values from a dependency and copies. The 1.0.1 diagnostic contract still applies. [Package checks](../eng/verify_package.py) use clean caches on .NET SDK 10.0.405 and 11.0.101. They compare IDs, severity, identifier locations and paths for 77 warnings across 142 cases on each SDK. The default and fully qualified examples each expect two additional warnings.

[Upgrade consumers first](../README.md#upgrade-from-101). Handwritten declarations in a DLL that match the preview’s names and attribute usage are indistinguishable. Arbitrary getter behavior, runtime enforcement and editor response times are outside this check.

## v1.1.0-beta.1

**Check new models without changing the meaning of existing attributes.** The [migration example](../README.md#upgrade-from-101) uses an alias for `Immutive.Immutability.ModelContracts`. An ordinary import of the original namespace or a static import of `ImmutableAttribute` leaves the application's names in scope.

- [Fourteen compilations](../tests/Contracts/DefaultContracts.cs) exercise the default, opt-outs and conflicts, partial and generated types, ordinary, static and global name collisions, a referenced model and the older preview markers.
- [Clean package checks](../eng/verify_package.py) expect the 1.0.1 results on each SDK (77 warnings across 142 cases), plus two warnings in the guide example and two in the separate generic and alias example.
- Upgrade consumers before producers. Older analyzers cannot recognize an exclusion emitted under the new name. A dependency with exactly the same attributes and usage metadata as the preview cannot be distinguished from it. Such a declaration still blocks trust. See [the compatibility review](https://github.com/Immutive/Immutive/issues/445).
- This is a development build. The following alpha results describe the earlier interface. Runtime enforcement and IDE latency are outside these checks.

## v1.1.0-alpha.1

**This is a local candidate.** Check new models without annotating each one. Assembly-level `[ImmutableByDefault]` enables the checks and type-level `[Mutable]` excludes an editing type as a root. The [1.0.0 compatibility baseline](#v100) still applies to existing diagnostics.

**Why alpha?** A project that builds against 1.0.1 can fail with CS0104 after only a package update. The two generated attribute names can collide with imports even before you enable the checks. [Qualify the existing names](../README.md#upgrade-from-101) to try this version. Before stabilizing the API, verify that the same source compiles unchanged and that Immutability and Purity agree on the selected types. See [the compatibility review](https://github.com/Immutive/Immutive/issues/441).

- [Default checks](../tests/Contracts/DefaultContracts.cs) cover nine compilations using the same analyzer, including enabling and removing the default, nested and partial types, generated code, a separate DLL, lookalike attributes, mutable inputs and conflicts.
- [Package checks](../eng/verify_package.py) use C# 14 and empty caches on SDK 10.0.405 and 11.0.101. The 142 existing cases expect 77 warnings per SDK, including the same diagnostic IDs, severity, paths and identifier locations as the 1.0.1 package. Two additional builds are counted separately.
- The guide's five types give two IMM001 warnings for an array and a stored draft. With the default removed and the older attributes qualified, an alias for a mutable generic element inside `ImmutableArray` still gives IMM001. An unverified model gives IMM002. A copy containing only integers passes.
- Runtime enforcement and IDE latency are outside the guarantee. Earlier measurements below apply to their respective versions.

## v1.0.1

The [1.0.0 compatibility baseline](#v100) still applies. Attributes, diagnostic IDs, default warning levels and host requirements are unchanged. See the attached `Immutive.Immutability.json` for standalone checks by SDK.

- A local namesake could let `AssumeImmutable` hide a framework `List<int>` reached via `extern alias`. [The fix](https://github.com/Immutive/Immutive/issues/73#issuecomment-8089883654) reports IMM001. If warnings fail your build, remove the assumption and store immutable elements in a collection such as `ImmutableArray<int>`.
- With ValueCollections 1.1.0, `ValueLookup` and `ValueMultiSet` clear IMM002 when all type arguments qualify. Mutable builders and array elements give IMM001. Standard `ILookup` remains unverified.
- In the [1,000-type edit comparison](https://github.com/Immutive/Immutive/issues/73#issuecomment-8090280508), diagnostic counts matched expectations across .NET 10 and 11 (8,160 warnings). On shared Linux with .NET 11, p95 added allocation fell from 4.821 to 4.607 MiB and p95 added time rose from 425.33 to 469.84 ms. A time regression remains possible. The 250 ms target was missed. The [follow-up](https://github.com/Immutive/Immutive/issues/73) closed without a dedicated-host rerun after a separate editor study. IDE latency is outside the guarantee.

## v1.0.0

Check all three assets for [Immutive.Immutability 1.0.0](https://github.com/Immutive/Immutive/releases/tag/immutability/v1.0.0) against the SHA-256 values in the release notes. `release.json` records the source commit and the hashes of the package and quality report. In `Immutive.Immutability.json`, see `package_diagnostics` for expected and observed standalone results by SDK and case.

See the [pre-release evaluation](https://github.com/Immutive/Immutive/issues/16#issuecomment-8030464526) and [distribution checks](https://github.com/Immutive/Immutive/issues/16) separately. The RC measurements below apply only to that build.

## v1.0.0-rc.1

[RC results and reproduction conditions](https://github.com/Immutive/Immutive/issues/16#issuecomment-8029922258). This private rehearsal used the 34,654-byte Linux build at `a438825` with SHA-256 `5f1a83cb229fe9ba800f9cc09bc77e1e4bc58351583ee252a12a0bbb546640c4`.

- The two SDKs produced the expected 154 warnings across 284 standalone cases and 312 across 400 ValueCollections cases.
- The [practical models](../experiments/alpha/qualification.ja.md) produced findings for all 19 witnessed mutable types and none for the 32 expected stable types. All five unknowns produced IMM002.
- Full reanalysis of 1,000 types took an extra 109.88 / 104.32 ms at p95 on SDK 10 / 11. The p95 allocation deltas were +5.12 / +5.04 MiB over 60 pairs per SDK.

## v1 contract

**When to use it** — Teams can check stored state in C# models and fail builds on unverified state. A read-only view over an array still allows changes through aliases. Copy the data at construction, use immutable elements and review [assumptions](../README.md#declaring-an-assumption) and dependencies.

| Decision | Rationale |
|---|---|
| Scope | Generate internal attributes in `Immutive.Immutability` per compilation. Teams can opt in without a runtime dependency or checking their entire codebase. A same-name attribute from another assembly confers no trust. |
| Diagnostics | One warning at most on the declared type name. Mutable state wins (IMM001), then unverified state (IMM002), otherwise no warning. A path through members and type arguments identifies one cause to fix first. |
| Trust | `[Immutable]` takes precedence. Only use `[AssumeImmutable]` for a reviewed contract. Trust never passes to derived types or implementing classes. Arrays, known mutable types and generic arguments including those of enclosing types remain checked. The framework collection check includes the public key token. Consumers remain responsible for dependency provenance. |
| Compatibility | Use the published 1.0.0 nupkg and its diagnostic cases as the v1 baseline. Preserve attribute names, arguments and targets, diagnostic IDs, default severities, priority, identifier location, meaning of paths and minimum host. Reserve intentional breaking changes for a major version. Document cases and migration when corrections affect warnings. Message wording and tie order can vary. |

### 1.0.1 — mutable collections through an extern alias

In 1.0.0 a local `System.Collections.Generic.List<T>` could hide the framework type from the analyzer. With `extern alias Framework`, storing a `Framework::System.Collections.Generic.List<int>` could then produce IMM002 or no warning if the framework list was marked with `AssumeImmutable`. Version 1.0.1 reports IMM001 in both cases. The [alias tests](../tests/Contracts/CollectionContracts.cs) also cover the local type and an unsigned dependency with the same name.

If this warning appears, copy the values into an `ImmutableList<int>` before storing them and remove the assumption about the mutable list.

## Evidence and reproduction

| Check | Cases and expectations | Evidence |
|---|---|---|
| Diagnostics and edits | Records, structs, inheritance, refs, arrays, collections, external assemblies, edits and cancellation. Match IDs, locations and paths. | [Contracts](../tests/Contracts) |
| Traversal | Shorter revisits take no extra slot. Inspect up to 4,096 types at depths 0–63. Type 4,097 and depth 64 are unverified. Distinguish cycles from expanding generics. | [Boundary cases](../tests/Contracts/CollectionContracts.cs) |
| Adoption | Empty caches and local restores on SDK 10.0.405 and 11.0.101, bilingual examples, stricter severity, repairs, standalone and ValueCollections consumers | [Package checks](../eng/verify_package.py) |
| Hosts | Linux and Windows with C# 14. Roslyn 4.14 with C# 13, CS9057 on 4.13. Unsaved edits on specific VS 2022 17.14 and VS Code configurations, including separate checks for conflicting diagnostic IDs | [Host probes](../experiments/hosts/README.ja.md) |
| Adoption tradeoffs | Staffing, orders, inventory, configuration and history. Separate witnessed mutations, stable values, unknowns and assumptions. | [Comparison](../experiments/alpha/compare.py) |
| Performance | Compare build time, RSS, generated bytes, reanalysis time and allocations with hand-written markers | [Measurements](../experiments/performance/README.ja.md) |
| Packaging | Two builds on the same host, SDK and commit, Source Link, embedded sources, ZIP and DLL differences | [Reproduction](../experiments/reproducibility/README.ja.md) |

Run `python3 products/Immutability/eng/ci.py` from the repository root. The [integrated HTML and JSON](../../../assurance/README.md) describe package contents. For measured diagnostics use `quality/Immutive.Immutability.json` from the [private rehearsal](../../../docs/release-route.md) for the same package hash.

**Limits** — A writable internal cache can trigger warnings. The rules do not prove the behavior of getters, deferred calculations, external state, ownership or thread safety. Other editor combinations, very large multi-project solutions and error rates on arbitrary code remain unverified.
