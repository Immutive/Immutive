# Workflow Lab

[日本語](README.ja.md) · [Immutive.StateMachines](../../products/StateMachines/README.md)

**See what gets committed when a device loses a reply, a batch contains an invalid reading, or two counts leave a report uncertain.** All three examples run in your browser. Use synthetic data only. Keep business records and secrets out of the examples.

## Run locally

Get the full repository and run the following commands from `examples/WorkflowLab` with .NET SDK 10.0.405 and Python 3. The first build restores Blazor WebAssembly dependencies and builds StateMachines from the source in this checkout.

```sh
dotnet publish Browser -c Release -o Browser/bin/site
python3 -m http.server 5131 --bind 127.0.0.1 --directory Browser/bin/site/wwwroot
```

Open [Device control](http://127.0.0.1:5131/?lang=en&sample=device), [Data processing](http://127.0.0.1:5131/?lang=en&sample=data) or [Reporting](http://127.0.0.1:5131/?lang=en&sample=report) locally. Once the site includes these examples, you can also open [Device control](https://immutive.github.io/Immutive/examples/workflow-lab/?lang=en&sample=device), [Data processing](https://immutive.github.io/Immutive/examples/workflow-lab/?lang=en&sample=data) or [Reporting](https://immutive.github.io/Immutive/examples/workflow-lab/?lang=en&sample=report) on Immutive.

Use the controls at the top to switch examples or languages without losing drafts or results. **Reset this example** clears only the selected example. Reloading the page resets all three. Download any CSV files you want to keep first.

## Try the examples

### Device control

1. With target 12 and speed 5, clear **Guard closed** and select **Move**. The axis stays at the origin and the move count stays at zero.
2. Close the guard, select **Simulate a lost reply** and move. The device moves through **0 → 5 → 10 → 12**. Its position is 12, but the confirmed position is still 0. Further moves are blocked.
3. Select **Check device record**. The confirmed position changes to 12 and the move count stays at one.

[AxisSession.cs](AxisSession.cs) binds an `Operation` to an in-memory journal and a simulated actuator. It checks the pending request key and motion against the actuator’s record before calling `Resolve`. Real hardware requires independent safeguards, trustworthy evidence and a journal that survives restarts.

### Data processing

1. Enter 10, 20 and 30 on separate lines. Before the first import you can preview up to three transformed values from the start. Select **Add batch** to commit the sum of the doubled readings, **120**.
2. Replace the input with 5 and -1 on separate lines and import again. The invalid second line keeps both readings out. Correct it to 1 and import. The five readings now total **132**.
3. Select **Reset this example** and **Replace with 100,000 rows**. The input now repeats 0–99 a thousand times. The total is still zero. Select **Add batch** to bring the total to **9,900,000** across 100,000 rows.

[DataSession.cs](DataSession.cs) calls `Step` on the entire batch. Only after a rejection does it apply the same rule row by row to find the cause. Use one nonnegative 32-bit integer per line, written as 1–10 ASCII digits. The running total after scaling cannot exceed 100 million. A single final newline is allowed. Blank rows are rejected. Adding the same batch again counts it again.

### Reporting

1. Keep both source IDs and revisions at 1, with 6 selected out of 10. Change the verified count to 8. The overlap could be anywhere from four to six, so the report cannot be published.
2. Restore the verified count to 10. All **6** selected items must now be verified. Select **Publish report** and check `selected_and_verified` in the CSV. The same revision cannot be published twice.

[ReportSession.cs](ReportSession.cs) uses the same decision for preview and publication. The last published result stays available until another publication succeeds. Publication only writes to memory in this tab. Nothing is sent to an external service.

## Apply it to an existing app

The [browser project](Browser/WorkflowLab.Browser.csproj) uses the same C# rules as the [console examples](../../products/StateMachines/samples/Workflows/README.md). In the [Configuration Editor](../ConfigurationEditor/README.md), a small first step would be to extract the decision to accept a draft into `Step`. Recovering from lost replies when [saving orders](../BusinessDataManagement/README.md) also requires stable request identities and storage guarantees. The app still manages its UI, edit history and database operations.

## Run the checks

```sh
dotnet run --project Checks -c Release
```

[The test program](Checks/Program.cs) verifies the number of moves after a lost reply, preservation of totals after invalid or excessive input, and rejection of old revisions. For reports it enumerates every pair of subsets of populations of size 0–6 and checks exactly when the counts determine a single answer.
