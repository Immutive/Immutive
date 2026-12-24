// Run separately without any analyzer, with the same model declarations.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;

double[] buffer = [1.0];
var report = new Result("A", [new Team(20, buffer)]);
var frozen = new FrozenResult("A", [new FrozenTeam(20, ImmutableArray.CreateRange(buffer))]);
var owned = new OwnedHours(buffer);
var staff = new StaffRoster(ImmutableDictionary<string, double[]>.Empty.Add("Mon", buffer));
var live = new ShiftView(buffer);
var snapshot = new ShiftView(ImmutableArray.CreateRange(buffer));
buffer[0] = 2.0;
if (report.Teams[0].Capacity[0] != 2 || staff.Shifts["Mon"][0] != 2 ||
    frozen.Teams[0].Capacity[0] != 1 || owned.At(0) != 1 ||
    live.Values[0] != 2 || snapshot.Values[0] != 1)
    throw new Exception("Alias, copy or interface behavior changed");

var batch = new Batch();
var stock = new Inventory();
var queue = new WorkQueue(new Queue<string>());
var shipment = new Shipment([]);
var packets = new Payload([new byte[] { 0 }]);
var stats = new DailyTraffic();
var ledger = new Ledger();
var limits = new Limits();
var counter = new Counter();
batch.Tasks.Add("B");
stock.Stock.Add("B", 7);
queue.Tickets.Enqueue("B");
shipment.Packages.Add(Guid.Empty);
packets.Frames[0][0] = 1;
stats.Counts[0]++;
limits.Allowance = 1;
counter.Accepted++;
if (batch.Tasks.Count != 1 || stock.Stock["B"] != 7 || queue.Tickets.Count != 1 ||
    shipment.Packages.Count != 1 || packets.Frames[0][0] != 1 || stats.Counts[0] != 2 ||
    ledger.Next() == ledger.Next() || limits.Allowance != 1 || counter.Accepted != 1)
    throw new Exception("Mutation was not observable");

// Check the unmodified storage contracts in the inherited stock and order examples.
var prices = new Dictionary<string, decimal> { ["A"] = 100m };
var catalog = new OrderExample.Stock(prices, new(), new());
prices["A"] = 125m;
var lines = new List<OrderExample.Line> { new(1, 100m, 1) };
var order = new OrderExample.Order(new(0m), lines);
var frozenOrder = new OrderExample.Order(new(0m), lines.ToImmutableArray());
lines.Clear();
if (catalog.Prices["A"] != 125m || order.Lines.Count != 0 || frozenOrder.Lines.Count != 1)
    throw new Exception("Unexpected behavior of the inherited examples");

[AttributeUsage(AttributeTargets.Class)]
sealed class ImmutableAttribute : Attribute { }
