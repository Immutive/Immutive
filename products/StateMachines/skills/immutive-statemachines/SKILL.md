---
name: immutive-statemachines
description: Process events and dispatch commands safely with Immutive.StateMachines.
---

Check `Handle` results for rejection before dispatch. Read `Current` once for a consistent state and version. Commit order does not guarantee delivery order. Test rejection without a version change and ensure replay cannot repeat an external effect.

[Usage and limits](../../README.md) · [日本語](../../README.ja.md)
