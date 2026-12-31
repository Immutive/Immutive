# Handle events and check the commands they issue

[日本語](README.ja.md) · [Library guide](../../README.md)

[Program.cs](Program.cs) runs each transition with `Start` and checks that same definition with `Explore`. Both examples simulate responses. No document is sent or equipment operated.

## Run

From the StateMachines directory or the root of the extracted package, use the .NET 10 SDK. Replace `/path/to/packages` with the folder containing the nupkg.

```sh
dotnet restore samples/Commands --source /path/to/packages
dotnet run -c Release --no-restore --project samples/Commands
```

## Publish a report

[Reports.cs](Reports.cs) accepts an edit and an approval without issuing commands. The publish request returns one command at version 3. The caller can enumerate it directly. A matching delivery event advances the report to `Published` at version 4.

The check remembers the approved text until an edit or withdrawal. The limit of 32 counts pairs of state and memory. For the supplied events, every command contains the approved text and every reachable state has a path to publication. The caller supplies the delivery event. The path alone cannot establish that the command was issued or that a reply will arrive.

## Interrupt a start

[DriveControl.cs](DriveControl.cs) accepts an emergency while a start is pending. A late start reply leaves the stop in progress. The machine returns commands to each caller. Applications control the order of external execution and need independent safety controls at the device. A delayed start command can restart the device after a stop. Send `Stopped` only after the device has applied the stop and invalidated starts up through that ticket. A start can still run before the stop takes effect. There is no immediate stop guarantee.

Repeated emergencies advance the trip number. Exploration reaches `Stopping` but stops at 16 states. The stop ticket check returns `Inconclusive` because there are unexplored transitions.
