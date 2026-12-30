# Reusing a stock display after an edit

[日本語](README.ja.md)

Changing only the note reuses both the stock total and the position of the first violation. A limit edit needs just a new query. If a quantity edit cannot be tied to a single row, the example rebuilds the index.

## Try it

Use the .NET 10 SDK. The local trial ZIP includes the packages in feed. From source, create that directory with the steps below first.

```sh
dotnet run --project Demo -c Release
dotnet run --project Demo -c Release -- note=check 1=-3 limit=9
```

The three movements are +8, −9 and +5. The final stock is 4, but right after movement 1 the balance is −1. Editing the note prints reuse. Correcting movement 1 to −3 prints rebuild. The new total is 10 with no violation (−1). Lowering the limit to 9 prints query and finds an overrun at position 2. Positions start at zero.

Run without arguments to include pending input and a batch. After `0=?`, editing another movement still prints pending until the first input is fixed. The correction triggers a rebuild.

## What happens automatically

In the [example](Demo/Program.cs), StructuralView maps field slots to IDs and records edits. Capture a mark with `CaptureCheckpoint()` when computing the previous result. After editing, call `GetSingleChangedFieldId(before)` to identify the field. A column ID covers every row in a table. A different draft, conversion failure, batch or multiple edits yields null.

The example explicitly states which calculations depend on the note and limit. PrefixSums finds the first running total outside a range for a fixed sequence of signed integers using the minimum and maximum prefix sums. The final full scan is an independent correctness check. With just three entries a direct scan is cheaper. Display logic cannot authorize a save or guarantee stability of external data.

## Reproducing from source

Use a Git checkout with the three revisions in [pack.py](pack.py), Python 3.12, the .NET 11.0.101 SDK and .NET 10 reference packs and runtime. The script extracts each revision to temporary storage and builds local versions. Pick unused output directories.

```sh
python3 pack.py feed
python3 pack.py --baseline feed-before
dotnet run --project Demo -c Release -p:Baseline=true -p:RestoreSources="$PWD/feed-before"
dotnet run --project Demo -c Release
```

These commands keep packages local. The example requires explicit integration and performs no application source rewriting.

## Checks

We used separate, empty package caches for the [baseline](https://github.com/Immutive/Immutive/tree/b1f99f7b62787fefa2632f263b2070beb9ee56fdfd35d028c27b6536f8b6a267) and the [candidate](https://github.com/Immutive/Immutive/tree/034cd6aa5b1e0d0c7f07ac19a2b9d601ef8f23dec679713a5f5e3b62a72d5e1e) on Linux x64, .NET SDK 11.0.101 and .NET 10.0.16 in Release. The display uses the [PrefixSums trial](https://github.com/Immutive/Immutive/tree/b24451ed9a78403365fe7386be5df3423e405460938efaa0bcce6355a0b8d9a9/docs/experiments/prefix-index).

- Alternating two existing strings in the same note field after 8,192 warmup edits took 1,000.01 B per edit on the baseline and 0.00 B in the candidate with or without checkpoints, averaged over 8,192 edits on the same thread. This includes path reuse from #560. Field and string creation, first use, observers, rendering and time were outside this measurement. The earlier #553 build with the checkpoint API alone had the same cost as the baseline.
- With a checkpoint still alive, both weak references to the editor and model cleared after GC. A separate full scan agreed on the first violation and final stock for all five complete displays out of seven operations. Two operations had pending input. Both the correction and the batch forced full rebuilds.
