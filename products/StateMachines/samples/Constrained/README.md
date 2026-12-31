# Keep bookings within capacity

[日本語](README.ja.md) · [Library guide](../../README.md)

One of two seats is already booked. The next booking fills the screening and the display shows zero free seats. A second booking fails with `SeatLimit`, leaves version 1 intact and issues no command. A cancellation frees one seat.

## Run

Only this sample needs [Immutive.Invariants 1.5.0](https://github.com/Immutive/Immutive/releases/tag/invariants/v1.5.0). Put both the Invariants and StateMachines packages in the same folder and replace `/path/to/packages` with its path. Run these commands with the .NET 10 SDK from the StateMachines directory or the root of the extracted StateMachines package.

```sh
dotnet restore samples/Constrained --source /path/to/packages
dotnet run -c Release --no-restore --project samples/Constrained
```

```text
Book v1 OK
Free seats 0
Book v1 SeatLimit
Cancel v2 OK
Free seats 1
3 states, 6 steps, Satisfied
Closed counter, capacity Satisfied, service Violated on Book
```

## Check which requests must succeed

[Screening.cs](Screening.cs) defines the seat limit once. Invariants generates `Create` for the initial state and `TryCreate` for proposed changes. [Program.cs](Program.cs) uses the same transition for `Handle` and `Explore`. The record compares by value, so a cancellation can return to a state already explored.

The model covers `Book` and `Cancel` at each of three seat counts. A counter that rejects every request still stays within capacity. `EveryStep` checks acceptance, the resulting seat count and the display command against availability before each request. The first `Book` exposes the closed counter. The sample prints commands and tracks aggregate seats only.
