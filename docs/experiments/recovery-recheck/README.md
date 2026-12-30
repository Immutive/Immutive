# Recheck the evidence behind recovery decisions

[日本語](README.ja.md) · [Results](result.txt)

Run `python3 -B study.py` from this folder in a full clone containing `spike/54-pdd`. The script executes the pinned previous rechecker and compares deterministic two-input tables with independent relation elimination. It also tests the existing site selection code using synthetic responses.

Checking only the previous replies missed five differences. Rechecking a changed independent obligation was cheaper here than rebuilding every reachable pair. Unknown dependencies and malformed tables cannot establish equivalence. No production checks are skipped.

## Changing both the receiver and the question

Run `sh receiver.sh` with the pinned history from `spike/423-business-composition` and `spike/439-practical-recovery`, the .NET 11 SDK and .NET 10 runtime. [Code](Receiver.cs) · [Measurements](receiver.txt)

The #423 receiver can apply an operation zero, one or two times. Retaining the set of possible counts lets the caller ask a different question about those counts. If the receiver implementation, retention assumptions or reachable histories change, recompute the set. A prior pass alone is insufficient. Direct enumeration and the summary share the same receiver, while a separate hand predicate uses the finite domain's timing and delivery assumptions. They agreed on 20,480 questions. Invalid inputs discard the previous result. This assumes fully known settings in the same process. Evidence for a real provider or a new observation outside that set would require separate checks.

For 128 distinct configurations (64 passes and 64 failures), changing one implementation cost 46.72 µs by enumeration, 2.71 µs with the summary and 1.48 µs with the hand condition. The summary table allocated 3,096 bytes initially. Rechecking the hand condition was cheaper in this experiment. No shared cache was added.
