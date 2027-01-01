using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class FrameworkSdkChecks
{
    // SDK 10.0.405, Sdks/Microsoft.NET.Sdk/tools/net472. System.Object is
    // scoped to AssemblyRef 23000001 in each image (mscorlib 4.0.0.0,
    // neutral, b77a5c561934e089, flags 0). Each getter is ldarg.0, ldfld, ret.
    internal static void CheckSdk(string directory)
    {
        Check("NuGet.Packaging", "c19381e45d54611e0949f626f0becae6a4acb3e5e188c4d6c2c01da7012cec20",
            "NupkgMetadataFile", "Version", 0x06000177, "int"); // 04000054
        Check("NuGet.Protocol", "39e47ba7228b0567ffedf1c70ae1802844c341ad944ec7f8d839d8dfcf9c4b4c",
            "Core.Types.SearchFilter", "IncludePrerelease", 0x06000BCE, "bool"); // 04000575
        Check("Newtonsoft.Json", "71afba71b71feccc0ac3fd965307a9aa26e2c7a956a6afc4245349acbcadef85",
            "Serialization.JsonProperty", "Readable", 0x06000737, "bool"); // 040002B2
        Console.WriteLine("Passed net472 SDK getter reads, receiver checks and field ranges in three images.");

        void Check(string assembly, string hash, string type, string property, int token, string result)
        {
            byte[] image = File.ReadAllBytes(Path.Combine(directory, assembly + ".dll"));
            Require(Convert.ToHexStringLower(SHA256.HashData(image)) == hash, "unexpected SDK image " + assembly);
            if (assembly == "Newtonsoft.Json") CheckJson(image);
            string owner = assembly + "." + type, name = $"<{property}>k__BackingField";
            string key = $"{owner}.get_{property}(this {owner})", site = key + " IL_0001";
            var getter = new AnalysisSession(implementation: image).AnalyzeHeap(key);
            var effects = getter.AnalyzeEffects();
            var paths = getter.AnalyzeReadPaths();
            Require(getter.DefinitionToken == token && getter.ResultType == result &&
                getter.RequiredInitializations.IsEmpty && getter.Dependencies.Contains(new(key, hash, EvidenceKind.IL)) &&
                effects is { NoExternalRead: Verdict.Unknown, NoExternalWrite: Verdict.Proved, NoEscape: Verdict.Proved } &&
                effects.PossibleExternalReads.SequenceEqual([new(key, site)]), effects.Reason ?? key);
            Require(paths.Complete && paths.ReturnPath.Argument == 0 &&
                paths.ReturnPath.Fields.SequenceEqual([new(owner, name)]) &&
                paths.Reads is [var read] && read.Site == site && read.Method == key &&
                read.Path.Argument == 0 && read.Path.Fields.SequenceEqual(paths.ReturnPath.Fields) &&
                paths.Conditions is [{ ReadsBefore: 0, TargetType: null } guard] && guard.Site == key &&
                guard.Path.Argument == 0 && guard.Path.Fields.Count == 0 &&
                getter.Evaluate(new(), Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true },
                paths.Reason ?? key);

            var state = new HeapState().Object(1, owner);
            var location = Field(1, name);
            foreach (int n in new[] { int.MinValue, -1, 0, 1, 2, int.MaxValue })
            {
                var r = getter.Evaluate(state.Field(1, name, Int(n)), Ref(1));
                Require(result == "bool" && n is not (0 or 1) ? r.Outcome == HeapOutcome.Unknown :
                    r.Outcome == HeapOutcome.Returned && r.ReturnValue == Int(n) &&
                    r.Effects is [{ Write: false, External: true } access] && access.Site == site &&
                    access.Location == location && access.Value == Int(n) &&
                    access.DataDependencies.SequenceEqual([location]) &&
                    r.ReturnDependencies.SequenceEqual([location]) && r.ControlDependencies.SequenceEqual([Argument(0)]),
                    $"{key} with {n}: {r.Reason}");
            }
        }
    }

    // Expected state changes from MethodDef bodies of the pinned net472 image.
    private static void CheckJson(byte[] image)
    {
        var session = new AnalysisSession(implementation: image);
        const string reader = "Newtonsoft.Json.JsonTextReader";
        var line = Field(1, "_lineNumber");
        var pos = Field(1, "_charPos");
        var start = Field(1, "_lineStartPos");
        var state = new HeapState().Object(1, reader).Field(1, "_lineNumber", Int(int.MaxValue))
            .Field(1, "_charPos", Int(41)).Field(1, "_lineStartPos", Int(-1));
        var next = session.AnalyzeHeap($"{reader}.OnNewLine(this {reader},int)");
        var direct = next.Evaluate(state, Ref(1), Int(7));
        Require(next.DefinitionToken == 0x06000218 && direct.Outcome == HeapOutcome.Returned &&
            direct.After.Field(1, "_lineNumber") == Int(int.MinValue) &&
            direct.After.Field(1, "_lineStartPos") == Int(7) &&
            direct.Effects[^1].DataDependencies.SequenceEqual([Argument(1)]), direct.Reason ?? "OnNewLine");

        var feed = session.AnalyzeHeap($"{reader}.ProcessLineFeed(this {reader})");
        var r = feed.Evaluate(state, Ref(1));
        Require(feed.DefinitionToken == 0x06000244 && feed.AnalyzeEffects().NoExternalWrite == Verdict.Unknown &&
            r.Outcome == HeapOutcome.Returned && r.After.Field(1, "_charPos") == Int(42) &&
            r.After.Field(1, "_lineNumber") == Int(int.MinValue) && r.After.Field(1, "_lineStartPos") == Int(42) &&
            r.Effects.Select(e => (e.Location, e.Write)).SequenceEqual(
                [(pos, false), (pos, true), (pos, false), (line, false), (line, true), (start, true)]) &&
            r.Effects[^1].DataDependencies.SequenceEqual([pos]), r.Reason ?? "ProcessLineFeed");

        const string ns = "Newtonsoft.Json.Serialization.";
        const string proxy = ns + "JsonSerializerProxy";
        var select = session.AnalyzeHeap($"{proxy}.GetInternalSerializer(this {proxy})");
        var both = new HeapState().Object(1, proxy).Object(2, ns + "JsonSerializerInternalReader")
            .Object(3, ns + "JsonSerializerInternalWriter").Field(1, "_serializerWriter", Ref(3));
        foreach (var value in new[] { Ref(2), Null })
        {
            var result = select.Evaluate(both.Field(1, "_serializerReader", value), Ref(1));
            var first = Field(1, "_serializerReader");
            var second = value == Null ? Field(1, "_serializerWriter") : first;
            Require(select.DefinitionToken == 0x06000803 && result.ReturnValue == (value == Null ? Ref(3) : Ref(2)) &&
                result.Effects.Select(e => e.Location).SequenceEqual([first, second]) &&
                result.ReturnDependencies.SequenceEqual([second]), result.Reason ?? "GetInternalSerializer");
        }

        const string binary = "Newtonsoft.Json.Bson.BsonBinaryWriter";
        const string size = $"{binary}.CalculateSize(this {binary},int)";
        var add = session.AnalyzeHeapAssumingInitializedTypes(size);
        var wrap = add.Evaluate(new HeapState().Object(1, binary), Ref(1), Int(int.MaxValue));
        Require(!session.AnalyzeHeap(size).Complete && add.DefinitionToken == 0x06000D75 &&
            add.RequiredInitializations is [{ TypeName: binary }] && wrap.ReturnValue == Int(int.MinValue),
            wrap.Reason ?? size);

        const string writer = "Newtonsoft.Json.Bson.BsonWriter";
        const string obj = "Newtonsoft.Json.Bson.BsonObject";
        const string parent = "Newtonsoft.Json.Bson.BsonToken.<Parent>k__BackingField";
        const string remove = $"{writer}.RemoveParent(this {writer})";
        var pop = session.AnalyzeHeapAssumingInitializedTypes(remove, runtimeTypes: [obj]);
        var stack = new HeapState().Object(1, writer).Object(2, obj).Object(3, obj).Field(2, parent, Ref(3));
        var ok = pop.Evaluate(stack.Field(1, "_parent", Ref(2)), Ref(1));
        var fault = pop.Evaluate(stack.Field(1, "_parent", Null), Ref(1));
        var top = Field(1, "_parent");
        Require(!session.AnalyzeHeap(remove).Complete && pop.DefinitionToken == 0x06000DD6 &&
            pop.RequiredInitializations is [{ TypeName: "Newtonsoft.Json.JsonWriter" }] &&
            ok.Outcome == HeapOutcome.Returned && ok.After.Field(1, "_parent") == Ref(3) &&
            ok.Effects.Select(e => (e.Location, e.Write)).SequenceEqual([(top, false), (Field(2, parent), false), (top, true)]) &&
            fault.Exception == nameof(NullReferenceException) && fault.After.Field(1, "_parent") == Null &&
            fault.Effects is [{ Write: false } read] && read.Location == top, ok.Reason ?? fault.Reason ?? remove);
        Console.WriteLine("Passed five net472 methods with nested writes, dependencies, reference selection, faults and type premises.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
