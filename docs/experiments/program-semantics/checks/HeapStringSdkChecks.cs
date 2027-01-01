using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapStringSdkChecks
{
    // SDK 10.0.405. Getter signatures 20000E, instance field signatures 060E.
    // 027B560000042A and 027BA70200042A return the stored reference directly.
    internal static void CheckSdk(string sdk)
    {
        Check("DotnetTools/dotnet-format/Microsoft.Build.dll",
            "b7e46fc7e1400fde40e849073e8ee0accf30cb4a7a09dd208f59c5e1124cb2bf",
            "Microsoft.Build.Definition.ProjectOptions", "ToolsVersion", "<ToolsVersion>k__BackingField", 0x06000211);
        Check("Sdks/Microsoft.NET.Sdk/tools/net472/Newtonsoft.Json.dll",
            "71afba71b71feccc0ac3fd965307a9aa26e2c7a956a6afc4245349acbcadef85",
            "Newtonsoft.Json.Serialization.JsonProperty", "PropertyName", "_propertyName", 0x06000723);
        Console.WriteLine("Passed SDK string reference reads in MSBuild and Newtonsoft.Json.");

        void Check(string file, string hash, string owner, string property, string field, int token)
        {
            var image = File.ReadAllBytes(Path.Combine(sdk, file));
            Require(Convert.ToHexStringLower(SHA256.HashData(image)) == hash, "unexpected SDK image " + file);
            string key = $"{owner}.get_{property}(this {owner})", site = key + " IL_0001";
            var getter = new AnalysisSession(implementation: image).AnalyzeHeap(key);
            var paths = getter.AnalyzeReadPaths();
            Require(getter.DefinitionToken == token && getter.ResultType == "string" &&
                paths.Complete && paths.Dependencies.Contains(new(key, hash, EvidenceKind.IL)) &&
                paths.ReturnPath.Argument == 0 && paths.ReturnPath.Fields.SequenceEqual([new(owner, field)]) &&
                paths.Reads is [var read] && read.Site == site && paths.Conditions is [{ ReadsBefore: 0, TargetType: null }] &&
                getter.AnalyzeEffects() is { NoExternalRead: Verdict.Unknown, NoExternalWrite: Verdict.Proved,
                    NoEscape: Verdict.Proved }, paths.Reason ?? key);
            var input = new HeapState().Object(1, owner).String(2).String(3);
            var location = Field(1, field);
            foreach (var value in new[] { Null, Ref(2), Ref(3) })
            {
                var r = getter.Evaluate(input.Field(1, field, value), Ref(1));
                Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == value && r.Allocated.IsEmpty &&
                    r.Effects is [{ Write: false, External: true } access] && access.Location == location &&
                    access.Site == site && access.Value == value && access.DataDependencies.SequenceEqual([location]) &&
                    r.ReturnDependencies.SequenceEqual([location]) && r.ControlDependencies.SequenceEqual([Argument(0)]),
                    r.Reason ?? key);
            }
            Require(getter.Evaluate(input, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true } &&
                getter.Evaluate(input.Field(1, field, Ref(1)), Ref(1)).Outcome == HeapOutcome.Unknown, key);
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
