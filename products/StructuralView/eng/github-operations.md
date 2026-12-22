# Hand off work through GitHub

[日本語](github-operations.ja.md) · [Development commands](README.md) · [Roadmap #16](https://github.com/Immutive/StructuralView/issues/16)

Start with `python eng/dev.py resume --github` to find the latest GitHub release, main, open work and next steps after a handoff. Git stores the rules and checks. Record current progress, decisions and evidence once on GitHub.

## When to check

| When | What the maintainer does |
|---|---|
| Starting, resuming after context compression or taking over | Run `resume --github` and review [AGENTS.md](../AGENTS.md). Identify local changes, other PRs, pending decisions and released functionality. |
| Triaging or changing scope | Reuse an issue and its criteria when possible. Supply its parent, classification, milestone and next action. Update affected records and the reason when decisions change. |
| Opening or updating a PR | Connect each criterion to a test, outcome and limits. Run `check pr NUMBER` before integration and inspect the diff and reviews. |
| Merging or ending an experiment | Link the result from the issue. Check CI on main and any published revision. Verify transfers and keep pending decisions visible. |
| Reporting completion | Run `check handoff`. Resolve findings in scope and record unrelated work on its own issue. Report remaining checks, reasons and decisions together. |
| Considering a release | Use `check github --release NUMBER` to review outstanding work in the milestone. Decide support, migration and publication separately. |

Offline, use `resume` for local context and mark GitHub status as unknown until you can refresh it. Before writing, read the latest body and preserve concurrent changes. Read the result back.

## Make the issue discoverable

Use the [issue template](../.github/ISSUE_TEMPLATE/work.md). The numbers below illustrate the syntax.

```text
Parent #171

Next device Check the totals in both views after pasting two rows from Excel.

- [ ] `EXCEL` Reorder rows and check totals 36 and 32 against the original keys.
```

- Start each field on its own line. Wrap each acceptance ID in backticks. Start with an uppercase letter and use uppercase letters, digits, underscores or hyphens. Retain the ID when rewording a criterion. Give independent outcomes separate IDs.
- Use `Next` with `work`, `decision`, `device`, `reader` or `hold` followed by the specific next step. For a hold, describe the reason and add a separate line starting with `Revisit` and a trigger.
- Give each open issue a [classification label](github_policy.json) and an open milestone. Group work by objective when the release is undecided. PRs can inherit classification through the issue link.
- Following parents must lead to #16. List each direct child in #16 between `<!-- sv:roadmap -->` and `<!-- /sv:roadmap -->`, for example `- #171 Editing scope`. Link other children from their parent bodies too. Remove closed items from the current list and keep the outcome in the history. Historical mentions do not count as current entries.

## Transfer the same ID

[Issue #190](https://github.com/Immutive/StructuralView/issues/190) moved screen reader checks to #191 and the list editing decision to #171. Add the criterion to the destination first. Keep the original unchecked.

```text
- [ ] `E17` → #171 Decide how to identify duplicate values before choosing the initial scope.
```

A transfer must end at the same ID on an open issue or at a completed criterion with evidence. The checker detects cycles, lost IDs and incomplete work left on closed destinations. Keep device checks pending until observed on the intended hardware.

## Connect PRs to outcomes

In the [PR template](../.github/pull_request_template.md), use one reference line per issue, one evidence line and one remaining work line. Place details below them.

```text
Refs #171 E17 E36
Evidence Tested generation with and without keys. See results below.
Remaining Device checks continue in #191.
```

Prefer `Refs`. Use `Closes` only after checking or transferring every criterion, resolving child issues and deciding to close. Use `Remaining none` when done. For an unmerged experiment, add `Decision` followed by the reason and when to reconsider.

After merging, add `Result #NUMBER outcome and remaining work` to each affected issue body. At closure, include one line with `Evidence #MERGED_PR_NUMBER` or `Evidence https://...`. Include evidence when some checks are done and other criteria still require a device. Link PRs or comments for the revision, inputs, commands, results and limits.

## What the checker can establish

The [audit](github_audit.py) retrieves every page of issues, PRs and milestones through GitHub CLI and checks the records in number order. It uses individual states. The [policy](github_policy.json) sets the first number subject to the new history rules. Earlier closed PRs need an issue reference. Earlier closed issues retain checks on outstanding transfers. All open items are in scope.

[Actions](../.github/workflows/governance.yml) runs the main branch checker on issue, PR and milestone changes, at release preparation, weekly and on demand. Start with warnings for tracking mistakes. Retrieval failures remain errors. Review false positives before promoting rules to required checks. Reviewers judge meaning, physical results, adoption and release decisions. The checker cannot infer every task in prose or validate the contents of linked evidence. It makes no changes.
