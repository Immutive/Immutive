using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.HeapLocation;
using static Immutive.SemanticsAnalysis.HeapValue;

internal static class HeapFriendSdkChecks
{
    // SDK 10.0.405 dotnet-format, hashes checked by HeapImageSdkChecks.
    // Grant 0C00000A names the full caller key. TypeRef 0100023A reaches
    // internal GreenNode (020002B6). Neither getter calls into that image.
    internal static void CheckSdk(byte[] caller, byte[] lib)
    {
        const string ns = "Microsoft.CodeAnalysis.CSharp.Syntax.InternalSyntax.";
        const string identity = ", Version=5.9.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35";
        var syntax = new TypeInitialization("Microsoft.CodeAnalysis.CSharp" + identity, ns + "CSharpSyntaxNode",
            Convert.ToHexStringLower(SHA256.HashData(caller)));
        var green = new TypeInitialization("Microsoft.CodeAnalysis" + identity, "Microsoft.CodeAnalysis.GreenNode",
            Convert.ToHexStringLower(SHA256.HashData(lib)));
        var token = syntax with { TypeName = ns + "SyntaxToken" };
        var paired = new AnalysisSession(implementation: caller, heapDependency: lib);
        var alone = new AnalysisSession(implementation: caller);

        // 027BBC1900042A and 027B2C1A00042A. Only the second return type
        // adds an initializer (06005F98) to 06005B37 and 06001AE1.
        Check("NameColonSyntax", "Name", "name", "IdentifierNameSyntax", 0x06005E4F, [syntax, green]);
        Check("TypeArgumentListSyntax", "LessThanToken", "lessThanToken", "SyntaxToken", 0x06006098,
            [syntax, token, green]);
        Console.WriteLine("Passed SDK internal syntax reads and initialization evidence from both images.");

        void Check(string type, string property, string field, string result, int method, TypeInitialization[] expected)
        {
            string owner = ns + type, key = $"{owner}.get_{property}(this {owner})";
            string site = key + " IL_0001";
            var s = paired.AnalyzeHeapAssumingInitializedTypes(key);
            var effects = s.AnalyzeEffects();
            var methods = effects.Dependencies.Where(d => d.Kind == EvidenceKind.IL);
            Require(s.DefinitionToken == method && s.ResultType == ns + result && s.Parameters.SequenceEqual([owner]) &&
                effects.RequiredInitializations.SequenceEqual(expected) &&
                effects.Dependencies.Contains(new(green.TypeName, green.Version, EvidenceKind.ImplementationType)) &&
                expected.All(t => effects.Dependencies.Contains(new(t.TypeName + ".cctor", t.Version,
                    EvidenceKind.AssumedInitialization))) &&
                methods.SequenceEqual([new(key, syntax.Version, EvidenceKind.IL)]) &&
                effects is { Complete: true, NoExternalRead: Verdict.Unknown, NoExternalWrite: Verdict.Proved,
                    NoEscape: Verdict.Proved } &&
                effects.PossibleExternalReads.SequenceEqual([new(key, site)]), effects.Reason ?? key);
            foreach (var missing in new[] { paired.AnalyzeHeap(key), alone.AnalyzeHeapAssumingInitializedTypes(key) })
                Require(!missing.Complete && missing.AnalyzeEffects().NoExternalWrite == Verdict.Unknown,
                    "missing premise " + key);

            var state = new HeapState().Object(1, owner).Object(2, ns + result);
            var location = Field(1, field);
            Require(s.Evaluate(state, Null) is { Exception: nameof(NullReferenceException), Effects.IsEmpty: true }, key);
            foreach (var value in new[] { Null, Ref(2) })
            {
                var r = s.Evaluate(state.Field(1, field, value), Ref(1));
                Require(r.Outcome == HeapOutcome.Returned && r.ReturnValue == value &&
                    r.Effects is [{ Write: false, External: true } read] && read.Location == location &&
                    read.Site == site && read.Value == value && read.DataDependencies.SequenceEqual([location]) &&
                    r.ReturnDependencies.SequenceEqual([location]) && r.ControlDependencies.SequenceEqual([Argument(0)]),
                    r.Reason ?? key);
            }
        }
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
