# What the save argument reveals

[日本語](boundary.ja.md) · [#328 pilot](README.ja.md)

This [post-hoc check](Boundary.cs) applies the same inputs to the frozen changed submissions A–D and the existing repair of D (explicit). The original implementations, trials and scores are unchanged. These calls do not add independent AI trials or establish an advantage for any group.

From the [initial](prompt/initial.md) and [changed](prompt/change.md) requirements, 254, 262, 0261 and 720 must attempt one save of 254, 262, 261 and 720 respectively. Reject 257, 0256 and 259 before saving. Select either side, keeping the unselected committed speed (256 or 260) and draft (bad or 007). For valid inputs, inject success, conflict or IOException and require the original state on failure. That gives 30 calls per setting. Use InvariantCulture and three synthetic variants with positive sign 2 or 02, or negative sign 2.

[Observed](boundary.csv) over 120 calls per implementation, A, B, C and repaired D had zero mismatches. In D, status alone detected 18 (6 false accepts, 12 false rejects), the complete reply 24, and including save count, argument and input preservation 36. The columns are cumulative. With positive sign 02, D saved 0256 as 56. For 0261 it offered 61, but a conflict or exception still returned the original state. Omitting the save argument missed 12 such failures.

For #361, account for the parsing environment and scope of observation. Passing the baseline cases does not establish behavior with other signs or coverage of the save argument. Recheck affected paths and leave unobserved behavior unconfirmed. These finite calls do not cover all cultures or real storage.

## Replay

Reuse the graded net10.0 assemblies from the [archived trial](README.ja.md#保存した提出物で追試する), including the repair. The file app used SDK 11.0.101.

```sh
dotnet run --file Boundary.cs > artifacts/boundary.csv && diff -u boundary.csv artifacts/boundary.csv
```
