# Wait for the first and last result

[日本語](README.ja.md) · [Package and prerequisites](../../README.md)

Run from the trial root after preparing the local package. The optional final directory passed to the benchmark selects the storage volume. Each run creates its own temporary directory there.

```sh
mkdir -p artifacts
dotnet build tests/GroupCost -c Release
DOTNET_TieredCompilation=0 dotnet tests/GroupCost/bin/Release/net10.0/GroupCost.dll --measure artifacts > artifacts/group-cost.csv
python3 -B tests/GroupCost/summarize.py artifacts/group-cost.csv
```

Omitting `--measure artifacts` runs the correctness checks once per strategy without emitting measurements.

- Every burst starts with all jobs ready. Each job increments one independent counter, using the same request ID on distinct resources. The synchronous receiver confirms every call. In the final scenario its last call sleeps for 50 ms. This approximates one slow dependency.
- `serial` calls each bound operation separately. `all` passes a whole burst to one group call. `split` returns results after each smaller chunk. The caller sees each result when its call returns. All members of a chunk have the same wait. No artificial collection delay is included.
- Measurements cover dispatch, synchronous SQLite commits and return values. They include result arrays allocated by the API. They exclude request and chunk construction, opening stores, creating observation buffers, post-run assertions and reporting. All strategies use the same storage implementation with fresh files. Commit callbacks and receiver order checks run on every strategy.
- One warmup per case precedes 42 trials with rotating execution order. `burst_ms` and `first_ms` are median times for the last and first result in each burst. Job p50 and nearest-rank p95 pool all caller waits across trials. Results in one batch are correlated. At one job per burst, p95 is the 40th ordered value of 42 observations.
- Throughput is the median of jobs divided by elapsed seconds per burst. Paired speedup is the median ratio of serial time to strategy time for matching trials. `managed_B_per_job` measures managed allocations on the calling thread. Native SQLite and filesystem buffers are excluded.
