# Development guide

## Product contract

- Root namespace and runtime package: `Immutive.ValueCollections`.
- Value collection interfaces extend the matching .NET immutable interfaces where applicable, and add explicit value equality. Preserve the standard operation contracts.
- Equality, comparer identity, ordering, nullability, exceptions, snapshot persistence, and public diagnostics are public API. Do not infer comparer equivalence from sampled behavior.
- Collection structures are immutable; element objects are not deep-cloned. Builders must never change previously built snapshots.
- Prefer types, nullable annotations, and standard compiler checks. Add an analyzer only for a specific misuse that standard checks cannot detect, with positive and negative tests.

## Work and verification

- Keep changes focused and use the current README and linked specifications as the source of product behavior.
- Run the repository validation entry point before proposing changes. Use focused tests during development and the full required checks before completion.
- Reuse contract tests, fixed-seed reference models, and small exhaustive cases. Record seeds and minimized failures. Do not use wall-clock assertions for correctness.
- Measure line and branch coverage of handwritten product code separately. Aim for 100%; report exclusions and untested behavior honestly.
- Use focused property and mutation tests when they improve defect detection. Evaluate formal verification for complex custom algorithms.
- Test the actual packed NuGet package, executable examples, and analyzer diagnostics. Compilation alone does not prove source-overload or behavioral compatibility.
- Compare construction, lookup, updates, equality, hashing, builders, allocations, and retained snapshots when changing storage. State complexity assumptions.
- Improve the harness when a real failure, missed defect, confusing step, or unnecessary cost reveals an opportunity. Keep commands reproducible and failures actionable.

## Completion gates

- Before declaring a milestone complete, reconcile the acceptance criteria in its issue against the actual merged tree and evidence. Distinguish implemented, tested, documented, merged, and published; a successful workflow alone does not complete the milestone.
- For release readiness, review open issues/PRs, current API and complexity specifications, both language documents, XML and packaged skill, executable consumers, compatibility baseline, and publication benchmark evidence. Record explicit exceptions and unverified scope in the milestone issue.
- Publication benchmark tables and CSV must identify the measured product tree and run. Recompute ratios from shared data, verify both languages, and refresh after performance-relevant changes. Historical measurements must be labeled as such.
- When a user identifies a missed acceptance criterion, record the cause and add a proportionate automated guard where feasible; otherwise add a concrete review gate. Update issue #7's current-state section before reporting completion.

## Documentation

- Committed documentation describes the current implementation at that commit. Update the affected English/Japanese documentation, English XML comments, and executable examples in the same PR as the code.
- Replace outdated explanations; do not append dated corrections or alternative historical specifications.
- Keep design history, rejected alternatives, decision rationale, and work logs in GitHub issues and PRs. Use short links or notes when needed for understanding.
- Put necessary current constraints in concise dedicated sections. Do not mix long historical explanations or general disclaimers into usage instructions.
- Keep `AGENTS.md` a short entry point. Do not duplicate complete specifications or introduce an AI-SDLC tracking framework.

## Repository and publication

- Do not import prior Git history, repository-specific URLs, private feeds, release records, or old build outputs. Use clean builds and inspect package metadata and Source Link.
- Work commits use `P-tan` and the GitHub-provided noreply address for author and committer; inspect both before pushing.
- Use Apache-2.0 and retain required copyright and third-party license notices in source and packages.
- Version tags or reviewed main release requests publish validated packages as GitHub Release assets. Development packages and release dry-runs are CI artifacts. Follow the [release procedure](docs/en/releasing.md); do not create a release or rewrite repository history as an incidental verification step.
- Keep the netstandard2.0 and net10.0 contracts consistent. Preserve nullable analysis and validate real Framework execution separately from compiling against older reference assemblies. See [supported environments](docs/en/compatibility.md).
- Record current progress and unresolved work in [the migration issue](https://github.com/Immutive/ValueCollections/issues/7). Never report unexecuted checks as passed.
