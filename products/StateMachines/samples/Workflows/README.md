# Four workflows with one state machine library

[日本語](README.ja.md) · [Library guide](../../README.md)

Edit a plan, simulate an actuator, aggregate readings or publish a report. Each command publishes a CSV and records the accepted change. A rejected change leaves the previous version intact.

## Run

From `products/StateMachines`, use the .NET 10 SDK and the local package produced by the [library build](../../README.md). With only the nupkg, follow the [extraction and restore steps](../../README.md#run-and-install), then add `--no-restore` to each `dotnet run` in the extracted folder. Use a fresh output folder for each example. The examples below use a POSIX shell and unused output folders. The four commands share [the console host](Program.cs). Each has its own C# model, rule and output.

### Edit a grid

[Grid.cs](Grid.cs) selects a job by team and job ID. Job 1 exists in both teams. Set team 20's job 1 to five units, then edit team 10 in version 1.

```sh
dotnet run -c Release --project samples/Workflows -- grid plan new 20 1 5
dotnet run -c Release --project samples/Workflows -- grid plan 1 10 1 4
cat plan/1.csv
```

```text
team,job,units
10,1,4
10,2,3
20,1,5
20,2,2
```

Each team allows 10 units. The plan allows 14 in total. Raising the first row to 5 at version 2 fails because the total would be 15. Retry at version 2 with 3. Only the edited path is copied. Validation and CSV export scan all rows.

### Move an actuator

[Device.cs](Device.cs) accepts a target between 0 and 100, a speed between 1 and 25 units per tick and a closed guard. From rest, request position 12 at speed 5.

```sh
dotnet run -c Release --project samples/Workflows -- device axis new 12 5 closed
cat axis/0.csv
```

```text
tick,position
0,0
1,5
2,10
3,12
```

`open` rejects motion. This is a simulator. A physical device needs independent interlocks at motion time and reliable evidence of execution.

### Import readings

[Import.cs](Import.cs) doubles each reading and accumulates the count and sum. Supply a text file with one nonnegative 32-bit integer per line, using 1–10 ASCII digits. The cumulative sum cannot exceed 100,000,000.

```sh
printf '2\n3\n5\n' > readings.txt
dotnet run -c Release --project samples/Workflows -- import totals new readings.txt
cat totals/0.csv
```

```text
count,scaled_sum
3,20
```

Each page of up to 16,384 lines commits separately. A failure preserves earlier pages. Correct only uncommitted rows and repeat the file with its original numeric starting version. Accepted pages must match exactly. A separate file starts at the current version. The reader processes one page at a time. The journal retains all accepted input and loads it when reopened.

### Publish a report

[Report.cs](Report.cs) takes a population ID, source revision, population size, selected count and verified count. With all 10 selected and six verified, six belong to both sets.

```sh
dotnet run -c Release --project samples/Workflows -- report reports new 42 1 10 10 6
cat reports/0.csv
```

```text
population,revision,size,selected_and_verified
42,1,10,6
```

The source revision must increase. With four selected and six verified, the intersection could range from zero to four. The command refuses to publish. Supply counts that establish a unique result or consult the original rows. The caller must verify that the source actually uses the same population for both counts.

## Retry and recovery

Use `new` once for each empty, dedicated folder. Reopen with a numeric version, including `0` after an initial rejection. The source version identifies the request and names the CSV. For example, replaying `grid plan 0 20 1 5` after the second edit returns the original receipt and keeps version 2 current. A different input for that accepted ID conflicts. Check the reported current version before making another edit.

The journal and outputs require one trusted owner, stable paths and intact files. [Output.cs](Output.cs) flushes a staged file and publishes it under an unused name. Publishing the CSV is the entire effect. The receiver runs synchronously and declares no safe automatic retry. After a lost response, reopen with the same numeric version and arguments. A pending request can be confirmed from its exact published bytes under these assumptions. A missing or inconsistent receipt for a pending request, partial log or unexpected set of CSV names stops execution. Keep the folder intact and reconcile with the authoritative records. Never delete the log to retry.

If publication is uncertain, the CLI stops. An operator can use the library as shown in [CheckFencedOutput](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Workflows/Checks.cs).

1. Open the same journal with the same model, operation and receiver. Call `RequestReview` for the pending key and version. Wait for `NeedsReview`.
2. Independently establish that the file was never published and that no outstanding writer or delayed request can still publish it. A missing file or an unfinished `.part` alone proves neither fact. Without evidence, keep the request pending.
3. Call `Resolve` with the same key and version, `Resolution.NotAppliedAndFenced` and a reference to the verified evidence. After `NotApplied`, the state is unchanged and the version has advanced. Use that new version for a new attempt. For an import, submit only the uncommitted rows after this resolution.

Every closed version requires its CSV unless explicitly fenced, in which case its CSV must be absent. Startup checks all CSV names, including older gaps, and compares the contents of the pending output only. This takes time and space proportional to history. A previous complete log with matching old outputs can evade the continuity check. Keep a separately protected source of freshness when rollback matters. These examples cover process interruption on a local filesystem. Physical power loss, tampering and multiple owners are outside the contract.

## Check the examples

Run this test from `products/StateMachines` in the [source checkout](https://github.com/Immutive/Immutive/tree/main/products/StateMachines).

```sh
dotnet run -c Release --project tests/Workflows
```

[Checks.cs](https://github.com/Immutive/Immutive/blob/main/products/StateMachines/tests/Workflows/Checks.cs) exercises every rule with invalid and conflicting inputs, delayed and lost replies, cancellation, an independent resource, retry deadlines, external failure and manual review. A child process exits forcibly after each output is published. The test reopens the journal and also checks a truncated frame and an old prefix. The bulk test imports one million readings in 62 pages and checks the resulting sum. A second test rejects a negative reading on page two, refuses changes to page one and retries the corrected file twice. Both runs finish with exactly 16,385 readings and a scaled sum of 32,774.
