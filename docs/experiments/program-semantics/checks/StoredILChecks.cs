using System.Buffers.Binary;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.StorageAccess;
using static Immutive.SemanticsAnalysis.StorageCodeModel;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StoredILChecks
{
    // Microsoft.AspNetCore.App 10.0.16, Microsoft.AspNetCore.Http.Connections.Common.dll.
    private const string Digest = "1fe9656346509310238cc7f909fc58ca8c389d5bccad08822ff564e5934c56cd";
    private const int Get = 0x0600001C, Return = 0x0600001D, GetJsonWriter = 0x0600001E;
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    internal static void Run(byte[] image)
    {
        Require(Hash(image) == Digest, "Unexpected ReadyToRun fixture");
        var ordinary = new AnalysisSession(implementation: image);
        Rejected(ordinary.AnalyzeStorageEffects(GetJsonWriter), ImplementationIL, Digest, "default session");
        Rejected(ordinary.Update(implementation: image).AnalyzeStorageAbsence(GetJsonWriter),
            ImplementationIL, Digest, "ordinary update");
        Require(ordinary.RetainedStorageBodies == 0, "Default session retained ReadyToRun bodies");

        var copy = (byte[])image.Clone();
        var session = new StoredILSession(copy);
        Array.Clear(copy);
        var cancelled = new CancellationToken(true);
        Cancel(() => session.AnalyzeStorageEffects(GetJsonWriter, new(10), cancelled));
        Require(session.RetainedStorageBodies == 0, "Cancelled query retained a body");

        // GetJsonWriter: ldarg.0, ldfld _writer, ret.
        var read = session.AnalyzeStorageEffects(GetJsonWriter, new(10));
        Require(read is { Complete: true, Work: 10, ScannedBodies: 1, Gaps.IsEmpty: true,
            NoRead: Unknown, NoWrite: Proved, PossibleSites: [{ MethodToken: GetJsonWriter, Offset: 1, Access: Read }] },
            read.Reason ?? "GetJsonWriter");
        Witness(read, Read, 6, 0x04000009, new StorageReceiver(StorageReceiverKind.ExactObject, 0x02000004), []);
        Cancel(() => read.CheckFirstAccess(new(6), cancelled));
        var shortfall = session.AnalyzeStorageAbsence(GetJsonWriter, new(9));
        Rejected(shortfall, StoredIL, Digest, "warm budget");
        Require(shortfall is { Work: 10, Reason: "Work limit" } &&
            session.AnalyzeStorageAbsence(GetJsonWriter, new(10)) is { Complete: true, CodeModel: StoredIL,
                Version: Digest, Work: 10, ReusedBodies: 1, NoRead: Unknown, NoWrite: Proved }, "Warm query cost");

        // Return(null) stores null in _cachedInstance before the next ldfld fails.
        var write = session.AnalyzeStorageAbsence(Return, new(17));
        Require(write is { Complete: true, Work: 17, NoRead: Unknown, NoWrite: Unknown,
            PossibleSites: [{ MethodToken: Return, Offset: 1, Access: Write }, { MethodToken: Return, Offset: 7, Access: Read }] }
            && write.Gaps is [var gap] && gap == new StorageGap(Digest, Return, 12, StorageGapKind.ExternalCall, 0x0A000046),
            write.Reason ?? "Return");
        Witness(write, Write, 8, 0x04000008, null, [StorageInput.Null]);

        // Get constructs a writer at IL_000A. Only the full traversal follows this constructor.
        var cut = new StorageGap(Digest, Get, 10, StorageGapKind.UnexpandedCall, 0x0600001B);
        var local = session.AnalyzeLocalStorageEffects(Get);
        var demand = session.AnalyzeStorageAbsence(Get);
        var full = session.AnalyzeStorageEffects(Get);
        Require(local is { Complete: true, CodeModel: StoredIL, Dependencies.Length: 1 } && local.Gaps.Contains(cut) &&
            demand is { Complete: true, CodeModel: StoredIL, Dependencies.Length: 1 } && demand.Gaps.Contains(cut) &&
            full is { Complete: true, CodeModel: StoredIL, Dependencies.Length: 2 } && !full.Gaps.Contains(cut) &&
            session.RetainedStorageBodies == 4, "Stored CIL traversal or cache");

        // File offsets in this digest. COR flags 0x0C, native header RVA 0x107C8, RTR 16.0, 14 sections.
        const int flags = 0x790, rva = 0x7C0, size = 0x7C4, header = 0x7C8, sections = header + 12;
        void Invalid(string name, params (int Offset, int Value)[] changes)
        {
            var altered = (byte[])image.Clone();
            foreach (var (offset, value) in changes)
                BinaryPrimitives.WriteInt32LittleEndian(altered.AsSpan(offset), value);
            string version = Hash(altered);
            var invalid = new StoredILSession(altered);
            image.CopyTo(altered, 0);
            Rejected(invalid.AnalyzeStorageEffects(GetJsonWriter), StoredIL, version, name);
            Require(invalid.RetainedStorageBodies == 0, $"Retained body for {name}");
        }
        Invalid("ILOnly with native directory", (flags, 0x0D));
        Invalid("native entry point", (flags, 0x1C));
        Invalid("embedded MSIL", (header + 8, 0x5B));
        Invalid("component assembly", (header + 8, 0x6B));
        Invalid("unrelated code", (header + 8, 0xCB));
        Invalid("unrecognized flags", (header + 8, 0x14B));
        Invalid("entry point", (flags + 4, 0x06000001));
        Invalid("code manager", (0x7AC, 1));
        Invalid("vtable fixup", (0x7B4, 1));
        Invalid("export jump", (0x7BC, 1));
        Invalid("missing body", (0x40E8, 0));
        Invalid("native method", (0x40EC, 0x00860001));
        Invalid("neither ILOnly nor ReadyToRun", (rva, 0), (size, 0));
        Invalid("unmapped RVA", (rva, int.MaxValue));
        Invalid("signature", (header, 0));
        Invalid("major", (header + 4, 15));
        Invalid("minor", (header + 4, 0x00010010));
        Invalid("short header", (size, 15));
        Invalid("truncated table", (size, 183));
        Invalid("extra byte", (size, 185));
        Invalid("no sections", (size, 16), (sections, 0));
        Invalid("section count", (sections, 13));
        Invalid("table beyond image", (size, 16 + 12 * 4096), (sections, 4096));

        var missing = (byte[])image.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(missing.AsSpan(0x40BE), 0); // MethodDef 1B RVA
        var open = new StoredILSession(missing).AnalyzeStorageEffects(Get);
        Require(open.Complete && open.CodeModel == StoredIL && open.Dependencies.Length == 1 &&
            open.Gaps.Contains(new StorageGap(Hash(missing), Get, 10, StorageGapKind.RuntimeBody, 0x0600001B)) &&
            open.NoRead == Unknown && open.NoWrite == Unknown, "Missing constructor body must remain open");
        Invalid("wrapped table size", (sections, 0x4000000E));
    }

    private static void Witness(StorageEffectSummary s, StorageAccess access, int cost, int field,
        StorageReceiver? receiver, StorageInput[] arguments)
    {
        var before = (s.NoRead, s.NoWrite);
        var limited = s.CheckFirstAccess(new(cost - 1));
        var result = s.CheckFirstAccess(new(cost));
        Require(s.CodeModel == StoredIL && s.Version == Digest && s.RequiresInitializedEnvironment &&
            s.ExecutionAssumptions.Contains("stored CIL", StringComparison.OrdinalIgnoreCase) &&
            limited is { Reason: "Work limit", Witness: null } && (limited.NoRead, limited.NoWrite) == before &&
            result.Work == cost && result.Reason == null && result.Witness is { CodeModel: StoredIL, Version: Digest,
                InstructionOffsets: [0, 1], ArrayParameter: null, ElementIndex: null } w &&
            w.Site == new StorageSite(s.DefinitionToken, 1, access) && w.FieldToken == field &&
            w.Receiver == receiver && w.Arguments.SequenceEqual(arguments) && (s.NoRead, s.NoWrite) == before &&
            (result.NoRead, result.NoWrite) == (access == Read ? (Refuted, Proved) : (Unknown, Refuted)),
            result.Reason ?? $"Stored CIL witness for {s.Method}");
    }

    private static void Rejected(StorageEffectSummary s, StorageCodeModel model, string version, string label) =>
        Require(s.CodeModel == model && s.Version == version && s is { Complete: false, Reason: not null,
            Dependencies.IsEmpty: true, NoReadInBody: Unknown, NoWriteInBody: Unknown, NoRead: Unknown, NoWrite: Unknown } &&
            s.CheckFirstAccess() is { Witness: null, NoRead: Unknown, NoWrite: Unknown }, label);

    private static void Cancel(Action query)
    {
        try { query(); }
        catch (OperationCanceledException) { return; }
        throw new Exception("Cancelled stored CIL query returned");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
