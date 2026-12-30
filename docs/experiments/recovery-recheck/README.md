# Recheck the evidence behind recovery decisions

[日本語](README.ja.md) · [Results](result.txt)

Run `python3 -B study.py` from this folder in a full clone containing `spike/54-pdd`. The script executes the pinned previous rechecker and compares deterministic two-input tables with independent relation elimination. It also tests the existing site selection code using synthetic responses.

Checking only the previous replies missed five differences. Rechecking a changed independent obligation was cheaper here than rebuilding every reachable pair. Unknown dependencies and malformed tables cannot establish equivalence. No production checks are skipped.
