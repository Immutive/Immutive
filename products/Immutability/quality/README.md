# Immutive.Immutability quality report

[日本語](README.ja.md) · [Setup and decision table](../README.md) · [Measurements and release decision in #16](https://github.com/Immutive/Immutive/issues/16)

## Standalone checks by release

Select a version for the `Immutive.Immutability` diagnostics or a commit for the full SHA-256 values of the tested nupkg and JSON. The table shows the first 12 characters.

| Version | Commit | nupkg SHA-256 | JSON SHA-256 |
|---|---|---|---|
| [1.0.1](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.1/Immutive.Immutability.json) | [`1c888273c1f4`](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.1/release.json) | `b7cd01280642` | `d1f25f9b9f8f` |
| [1.0.0](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.0/Immutive.Immutability.json) | [`5c37f0709277`](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.0/release.json) | `48a96be2e887` | `7f022a77c355` |
| [1.0.0-alpha.1](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.0-alpha.1/Immutive.Immutability.json) | [`b54c2b7ff1df`](https://github.com/Immutive/Immutive/releases/download/immutability/v1.0.0-alpha.1/release.json) | `e3053cdfd6fd` | `1caadd9bb6e5` |

Each release was checked in isolation on SDK 10.0.405 (net10.0) and 11.0.101 (net11.0). For each release and SDK, 142 cases produced the expected 77 warnings (45 IMM001 and 32 IMM002) and 65 cases without warnings. There were zero missed warnings, false positives or incorrect diagnostic IDs. Five case names changed in 1.0.1. Compare the expected and actual results within each version’s `package_diagnostics`.

The attached JSON records checks on the candidate before distribution. These standalone checks did not measure IDE edits, the scope of incremental analysis or latency. Those properties remain unverified for the individual release files.

## v1.0.1

The [1.0.0 compatibility baseline](#v100) still applies. Attributes, diagnostic IDs, default warning levels and host requirements are unchanged. See the attached `Immutive.Immutability.json` for standalone checks by SDK.

- A local namesake could let `AssumeImmutable` hide a framework `List<int>` reached via `extern alias`. [The fix](https://github.com/Immutive/Immutive/issues/73#issuecomment-8089883654) reports IMM001. If warnings fail your build, remove the assumption and store immutable elements in a collection such as `ImmutableArray<int>`.
- With ValueCollections 1.1.0, `ValueLookup` and `ValueMultiSet` clear IMM002 when all type arguments qualify. Mutable builders and array elements give IMM001. Standard `ILookup` remains unverified.

### Edit measurements during development

In the [1,000-type edit comparison](https://github.com/Immutive/Immutive/issues/73#issuecomment-8090280508), diagnostic counts matched expectations across .NET 10 and 11 (8,160 warnings). On shared Linux with .NET 11, p95 added allocation fell from 4.821 to 4.607 MiB and p95 added time rose from 425.33 to 469.84 ms. A time regression remains possible. The 250 ms target was missed. The comparison used the 1.0.0 release and development build `c5c3c78`. Performance of the distributed 1.0.1 package remains unverified. [The decision closing #73](https://github.com/Immutive/Immutive/issues/73) ended plans to repeat the measurement on a dedicated host.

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
