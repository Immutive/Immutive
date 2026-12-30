# Which rules run again when a limit changes?

[日本語](README.ja.md)

This local experiment for #536 includes a research generator and runtime. Keep them in this kit. Use the .NET 10 SDK in the extracted folder. The kit disables NuGet package sources locally.

```sh
dotnet run -c Release --project Demo
dotnet run -c Release --project Demo -- 11 10 20
```

The first example starts with quantity 5, stock 10 and limit 20. Only the limit changes to 4. Rules 0, 1 and 2 check the respective ranges. Rules 3 and 4 check quantity against stock and the limit. Each audit row includes requests, skips and failures.

- first evaluates all five rules.
- next skips 0, 1 and 3. It evaluates 2 and 4. Rule 4 rejects the request.
- repeat reuses all five decisions and still reports rule 4.

The second example changes the quantity to 11. It skips 1 and 2 and reports rule 3. The arguments select quantity, stock and limit.

This standalone demo includes counters and is unsuitable for timing. See Recheck-536.html, Results and [the study](https://github.com/Immutive/Immutive/issues/536) for the six applications and limitations.
