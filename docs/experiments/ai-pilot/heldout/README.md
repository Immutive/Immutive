# Forty trials on held-out order and factory tasks

[日本語](README.ja.md) · [Measurements](trials.csv) · [Summary](summary.txt)

## Findings

Five fresh conversations per task and arm used standard C#, FluentValidation, Immutive.Invariants or Invariants with an optional comparison tool. All 40 passed at first submission, after a rule change and after one guided repair. The ceiling prevents a claim of superiority or equivalence.

## Independent observations and counterexamples

The injected client fault was detected in all 40 trials. Save arguments or calls revealed 2,820 discrepancies, status alone 400. An independently written follow-up checked the repaired binaries 407,500 times with no failures. Two additional artificial faults escaped the primary oracle and were detected by targeted probes. Replays and fault injection do not add independent trials.

## Runtime costs

See the per-task medians in [summary.txt](summary.txt). Timing includes four thousand warm-up calls followed by nine measured batches of four thousand calls each, alternating successful and rejected proposals. Reported ns and managed bytes per call exclude warm-up and real storage. Implementations differed in validation, object lifetime and parsing.

## Amendments and limits

One compiler setup failure was replaced by a fresh trial of the same assignment. Two mistaken expected results in the factory oracle were corrected and all 160 stages replayed. Six retained trials started before the last amendment. Conversations shared a host and model defaults. Tokens, exact model version, reasoning effort, billed cost and human time are unknown. Run `python3 summarize.py` to recompute aggregates. Tasks, submissions and judges remain private. The measurements alone cannot independently verify the verdicts.
