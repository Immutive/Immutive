using System.Collections.Immutable;

namespace Immutive.ValueCollections.Benchmarks;

internal static class Smoke
{
    public static void Run()
    {
        int cases = 0;
        foreach (int n in new[] { 32, 4096 })
        {
            foreach (var storage in Enum.GetValues<ValueDictionaryStorage>())
            {
                var w = new DictionaryWorkload(n, storage);
                string context = $"Dictionary/{storage}/N={n}";
                Check(Inputs.DictionaryEqual(w.Standard, w.Value), context + "/construct");
                Check(Inputs.DictionaryEqual(w.Standard, w.ValueBuilderConstruct()), context + "/builder construct");
                Check(Inputs.SumLookups(w.Standard, w.Probes) == Inputs.SumLookups(w.Value, w.Probes), context + "/lookup");
                Check(Inputs.DictionaryEqual(w.StandardUpdate(), w.ValueUpdate()), context + "/single update");
                var expected = w.StandardBatch();
                Check(Inputs.DictionaryEqual(expected, w.ValueBatch()), context + "/builder edit");
                Check(Inputs.DictionaryEqual(expected, w.ValueRepeated()), context + "/repeated edit");
                Check(w.Input.All(pair => w.Standard[pair.Key] == pair.Value && w.Value[pair.Key] == pair.Value), context + "/source preserved");
                var builder = w.Value.ToBuilder();
                var previous = builder.Build();
                builder.SetItems(w.Edits);
                Check(Inputs.DictionaryEqual(expected, builder.Build()), context + "/reuse builder");
                Check(Inputs.DictionaryEqual(w.Standard, previous), context + "/previous snapshot preserved");
                cases++;
            }

            foreach (var storage in Enum.GetValues<ValueSetStorage>())
            {
                var w = new SetWorkload(n, storage);
                string context = $"Set/{storage}/N={n}";
                Check(w.Standard.SetEquals(w.Value) && w.Value.Count == n, context + "/construct");
                Check(w.Standard.SetEquals(w.ValueBuilderConstruct()), context + "/builder construct");
                Check(Inputs.CountHits(w.Standard, w.Probes) == Inputs.ProbeCount / 2, context + "/standard lookup");
                Check(Inputs.CountHits(w.Value, w.Probes) == Inputs.ProbeCount / 2, context + "/value lookup");
                Check(w.StandardUpdate().SetEquals(w.ValueUpdate()), context + "/single update");
                Check(w.StandardBatch().SetEquals(w.ValueBatch()), context + "/builder edit");
                Check(w.StandardBatch().SetEquals(w.ValueRepeated()), context + "/repeated edit");
                Check(w.Value.Count == n && w.Standard.Count == n && w.Edits.All(x => !w.Value.Contains(x) && !w.Standard.Contains(x)), context + "/source preserved");
                cases++;
            }

            var sequence = new SequenceWorkload(n);
            Check(sequence.StandardArray.SequenceEqual(sequence.ValueArray), $"Array/N={n}/construct");
            Check(sequence.StandardList.SequenceEqual(sequence.ValueList), $"List/N={n}/construct");
            Check(sequence.StandardArray.SequenceEqual(sequence.ValueArrayBuilderConstruct()), $"Array/N={n}/builder construct");
            Check(sequence.StandardList.SequenceEqual(sequence.ValueListBuilderConstruct()), $"List/N={n}/builder construct");
            Check(sequence.ArrayIndex() == sequence.ValueArrayIndex(), $"Array/N={n}/index");
            Check(sequence.ListIndex() == sequence.ValueListIndex(), $"List/N={n}/index");
            Check(sequence.StandardArray.SetItem(n / 2, -1).SequenceEqual(sequence.ValueArray.SetItem(n / 2, -1)), $"Array/N={n}/single update");
            Check(sequence.StandardList.SetItem(n / 2, -1).SequenceEqual(sequence.ValueList.SetItem(n / 2, -1)), $"List/N={n}/single update");
            foreach (var storage in Enum.GetValues<ValueListStorage>())
            {
                var expected = (IEnumerable<int>)sequence.StandardBatch(storage);
                Check(expected.SequenceEqual(sequence.ValueBatch(storage)), $"Sequence/{storage}/N={n}/builder edit");
                Check(expected.SequenceEqual(sequence.ValueRepeated(storage)), $"Sequence/{storage}/N={n}/repeated edit");
                cases++;
            }
            Check(sequence.ValueArray.SequenceEqual(sequence.Input) && sequence.ValueList.SequenceEqual(sequence.Input), $"Sequence/N={n}/source preserved");
        }

        foreach (var kind in Enum.GetValues<ContentKind>())
        {
            var w = new ContentWorkload(kind);
            var a = w.CreateValue();
            var b = w.CreateValue();
            Check(!ReferenceEquals(a, b) && a.Equals(b), $"Content/{kind}/independent equality");
            Check(w.StandardEquals(w.CreateStandard(), w.CreateStandard()), $"Content/{kind}/standard equality");
            int first = a.GetHashCode();
            Check(first == a.GetHashCode() && first == b.GetHashCode(), $"Content/{kind}/first and cached hash");
            cases++;
        }

        var ordered = new OrderedDictionaryWorkload();
        Check(ordered.Standard.SequenceEqual(ordered.Value), "Ordered/construct");
        Check(ordered.Standard.SequenceEqual(ordered.ValueBuilderConstruct()), "Ordered/builder construct");
        Check(Inputs.SumLookups(ordered.Standard, ordered.Probes) == Inputs.SumLookups(ordered.Value, ordered.Probes), "Ordered/lookup");
        Check(ordered.StandardIndex() == ordered.ValueIndex(), "Ordered/index");
        Check(ordered.StandardEnumerate() == ordered.ValueEnumerate(), "Ordered/enumeration");
        Check(ordered.StandardReplace().SequenceEqual(ordered.ValueReplace()), "Ordered/replace");
        Check(ordered.ValueReplace()[ordered.Edits[0].Key] == ordered.Edits[0].Value, "Ordered/changed value");
        var inserted = ordered.ValueInsert();
        Check(ordered.StandardInsert().SequenceEqual(inserted) && inserted.Count == OrderedDictionaryWorkload.Count + 1 &&
            inserted.GetAt(OrderedDictionaryWorkload.Count / 2).Key == Inputs.Key(OrderedDictionaryWorkload.Count), "Ordered/insert");
        var removed = ordered.ValueRemove();
        Check(ordered.StandardRemove().SequenceEqual(removed) && removed.Count == OrderedDictionaryWorkload.Count - 1 &&
            !removed.ContainsKey(ordered.Value.GetAt(OrderedDictionaryWorkload.Count / 2).Key), "Ordered/remove");
        var orderedExpected = ordered.StandardBatch();
        Check(orderedExpected.SequenceEqual(ordered.ValueRepeated()), "Ordered/repeated edit");
        Check(orderedExpected.SequenceEqual(ordered.ValueBatch()), "Ordered/builder edit");
        Check(ordered.Standard.SequenceEqual(ordered.Input) && ordered.Value.SequenceEqual(ordered.Input), "Ordered/source preserved");
        var orderedBuilder = new ValueOrderedDictionaryBuilder<int, int>(ordered.Value);
        var orderedPrevious = orderedBuilder.Build();
        foreach (var pair in ordered.Edits) orderedBuilder[pair.Key] = pair.Value;
        Check(orderedExpected.SequenceEqual(orderedBuilder.Build()), "Ordered/reuse builder");
        Check(orderedPrevious.SequenceEqual(ordered.Input), "Ordered/previous snapshot preserved");
        cases++;

        var specialized = new SpecializedWorkload();
        Check(specialized.DequeBatch().Equals(specialized.DequeRepeated()), "Deque/builder edit");
        Check(specialized.MultiMapConstruct().Equals(specialized.MultiMapBuilderConstruct()), "MultiMap/builder construct");
        Check(specialized.MultiMapBatch().Equals(specialized.MultiMapRepeated()), "MultiMap/builder edit");
        Check(specialized.PriorityConstruct().Equals(specialized.PriorityBuilderConstruct()), "PriorityQueue/builder construct");
        Check(specialized.PriorityBatch().Equals(specialized.PriorityRepeated()), "PriorityQueue/builder edit");
        Check(specialized.StandardStack.SequenceEqual(specialized.Stack), "Stack/top-first construction");
        Check(specialized.StandardStack.Push(-1).SequenceEqual(specialized.Stack.Push(-1)), "Stack/push");
        Check(specialized.StandardStack.Pop().SequenceEqual(specialized.Stack.Pop()), "Stack/pop");
        Check(specialized.StandardQueue.SequenceEqual(specialized.Queue), "Queue/FIFO construction");
        Check(specialized.StandardQueue.Enqueue(-1).SequenceEqual(specialized.Queue.Enqueue(-1)), "Queue/enqueue");
        Check(specialized.StandardQueue.Dequeue().SequenceEqual(specialized.Queue.Dequeue()), "Queue/dequeue");
        cases += 5;
        Console.WriteLine($"Benchmark workload smoke passed: {cases} cases; seed={Inputs.Seed}. No performance assertions or timing results.");
    }

    private static void Check(bool condition, string context)
    {
        if (!condition) throw new InvalidOperationException("Benchmark workload mismatch: " + context);
    }
}
