# Applying one machine after a multi-row paste

[日本語 and reproduction commands](README.ja.md) · [C# test](Program.cs) · [Product measurements](product/results.txt)

In the factory after #452, tracing each rate's parent by scanning the table repeatedly was more expensive than obtaining pending changes. Computing a temporary set of descendants separately for each snapshot reduced the median time to apply one machine from 112.63 ms to 11.81 ms for 256 machines and 16 products. The two-machine case was slower. Measurements cover the .NET editor, excluding browser rendering.

Reusing only one snapshot's membership wrongly kept a deleted rate or missed an added rate. Both broken versions still passed validation and reported success. The proposed fix in #465 keeps full validation, merge order, pending text and independent history. No evidence crosses edits.
