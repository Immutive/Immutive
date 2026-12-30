# Grid selection under custom numeric signs

The [#328 pilot](../README.ja.md) exposed a culture-sensitive integer conversion. This follow-up checks [#451](https://github.com/Immutive/Immutive/issues/451) without changing the pilot scores.

With the .NET 11 SDK, ASP.NET Core 10 runtime, Python Playwright 1.62.0 and Chromium, run the following from this folder. Use separate checkout roots at the [two revisions listed here](README.ja.md#追試), in chronological order.

```sh
python3 replay.py /path/to/before /path/to/after --chromium /usr/bin/chromium
```

Selecting “30 (1)” submits option 10. The original grid kept row 50 with default signs and incorrectly kept row 40 when either sign was “1”. The fixed grid kept only row 50 in all three cases. The replay checks both outcomes. Each local server changes signs after SignalR negotiation. The test covers interactive server filtering only.
