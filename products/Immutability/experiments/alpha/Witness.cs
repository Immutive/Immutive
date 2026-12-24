// Run separately without any analyzer, with the same model declarations.
using System;
using System.Collections.Generic;
using System.Collections.Immutable;

double[] buffer = [1.0];
var report = new Result("A", [new Peak(20, buffer)]);
var frozen = new FrozenResult("A", [new FrozenPeak(20, ImmutableArray.CreateRange(buffer))]);
var owned = new OwnedTrace(buffer);
var curve = new Calibration(ImmutableDictionary<string, double[]>.Empty.Add("STD", buffer));
var live = new TraceView(buffer);
var snapshot = new TraceView(ImmutableArray.CreateRange(buffer));
buffer[0] = 2.0;
if (report.Peaks[0].Spectrum[0] != 2 || curve.Curves["STD"][0] != 2 ||
    frozen.Peaks[0].Spectrum[0] != 1 || owned.At(0) != 1 ||
    live.Values[0] != 2 || snapshot.Values[0] != 1)
    throw new Exception("Alias, copy or interface behavior changed");

var batch = new Batch();
var stock = new Inventory();
var queue = new WorkQueue(new Queue<string>());
var shipment = new Shipment([]);
var packets = new Payload([new byte[] { 0 }]);
var trace = new Chromatogram();
var ledger = new Ledger();
var limits = new Limits();
var counter = new Counter();
batch.Vials.Add("B");
stock.Stock.Add("B", 7);
queue.Samples.Enqueue("B");
shipment.Packages.Add(Guid.Empty);
packets.Frames[0][0] = 1;
trace.Counts[0]++;
limits.Tolerance = 1;
counter.Accepted++;
if (batch.Vials.Count != 1 || stock.Stock["B"] != 7 || queue.Samples.Count != 1 ||
    shipment.Packages.Count != 1 || packets.Frames[0][0] != 1 || trace.Counts[0] != 2 ||
    ledger.Next() == ledger.Next() || limits.Tolerance != 1 || counter.Accepted != 1)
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
