---
name: immutive-rollingstatistics
description: Choose a rolling window and interpret exceptional results with Immutive.RollingStatistics.
---

Use `Int32Window` for whole counts or `DoubleWindow` for binary64 samples. Test the first push and eviction. Sample variance is NaN at count one. A NaN input takes a slot and affects results until eviction. Keep ordered inputs for replay.

[Usage and limits](../../README.md) · [日本語](../../README.ja.md)
