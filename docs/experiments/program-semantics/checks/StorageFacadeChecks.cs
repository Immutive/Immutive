using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageFacadeChecks
{
    internal static void Scope()
    {
        var original = StorageInputs.Emit("""
            class Box { public int netstandard, mscorlib; public int Read() => netstandard; }
            struct Value { public int n; public int Other() => n; }
            ref struct StackOnly { public int n; public int Restricted() => n; }
            """, Microsoft.CodeAnalysis.OptimizationLevel.Release);
        using var pe = new PEReader(new MemoryStream(original));
        var md = pe.GetMetadataReader();
        var reference = md.GetAssemblyReference(md.AssemblyReferences.Single());
        int start = pe.PEHeaders.MetadataStartOffset;
        int row = start + md.GetTableMetadataOffset(TableIndex.AssemblyRef);
        int blob = start + md.GetHeapMetadataOffset(HeapIndex.Blob) + MetadataTokens.GetHeapOffset(reference.PublicKeyOrToken);
        if (md.GetTableRowSize(TableIndex.AssemblyRef) != 20 || original[blob] != 8)
            throw new InvalidDataException("Unexpected AssemblyRef layout");
        // Reuse the field's string heap entry as the facade name in a copy.
        var copy = (byte[])original.Clone();
        var name = md.FieldDefinitions.Select(h => md.GetFieldDefinition(h).Name)
            .Single(h => md.StringComparer.Equals(h, "netstandard"));
        BinaryPrimitives.WriteUInt64LittleEndian(copy.AsSpan(row), 2);
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(row + 14), checked((ushort)MetadataTokens.GetHeapOffset(name)));
        Convert.FromHexString("cc7b13ffcd2ddd51").CopyTo(copy, blob + 1);
        var session = new AnalysisSession(implementation: original);
        var facade = session.Update(implementation: copy);
        int Id(string method) => MetadataTokens.GetToken(md.MethodDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetMethodDefinition(h).Name, method)));
        const string read = "Box.Read(this Box)";
        if (!session.AnalyzeHeap(read).Complete || facade.AnalyzeHeap(read).Complete ||
            facade.AnalyzeStorageAbsence(Id("Read")).CheckFirstAccess() is not
                { NoRead: Refuted, Witness.CodeModel: StorageCodeModel.ImplementationIL } ||
            session.AnalyzeStorageAbsence(Id("Other")).CheckFirstAccess().NoRead != Refuted ||
            facade.AnalyzeStorageAbsence(Id("Other")).CheckFirstAccess().Witness != null)
            throw new InvalidDataException("Facade support must be local to the Object root of storage queries");

        // Only a prepared receiver search recognizes these additional ValueType
        // references. Preserve the original unprepared and general heap checks.
        var desktop = (byte[])copy.Clone();
        var mscorlib = md.FieldDefinitions.Select(h => md.GetFieldDefinition(h).Name)
            .Single(h => md.StringComparer.Equals(h, "mscorlib"));
        BinaryPrimitives.WriteUInt64LittleEndian(desktop.AsSpan(row), 4);
        BinaryPrimitives.WriteUInt16LittleEndian(desktop.AsSpan(row + 14), checked((ushort)MetadataTokens.GetHeapOffset(mscorlib)));
        Convert.FromHexString("b77a5c561934e089").CopyTo(desktop, blob + 1);
        foreach (var bytes in new[] { copy, desktop })
        {
            var test = new AnalysisSession(implementation: bytes);
            var index = test.PrepareStorageReceivers();
            var value = test.AnalyzeLocalStorageEffects(Id("Other"));
            var restricted = test.AnalyzeLocalStorageEffects(Id("Restricted"));
            if (!index.Complete || !value.Complete || !restricted.Complete ||
                value.CheckFirstAccessAcrossCalls().Witness != null ||
                index.CheckFirstAccessAcrossCalls(value) is not
                    { NoRead: Refuted, Witness.Receiver.Kind: StorageReceiverKind.LocalAddress } ||
                index.CheckFirstAccessAcrossCalls(restricted).Witness != null)
                throw new InvalidDataException("Unexpected prepared value receiver");
            foreach (int offset in new[] { row, row + 2, row + 4, row + 6, row + 8, blob + 1 })
            {
                var invalid = (byte[])bytes.Clone();
                invalid[offset] ^= 1;
                var edited = test.Update(implementation: invalid);
                var other = edited.AnalyzeLocalStorageEffects(Id("Other"));
                if (!other.Complete || edited.PrepareStorageReceivers().CheckFirstAccessAcrossCalls(other).Witness != null)
                    throw new InvalidDataException($"Accepted another ValueType identity at {offset}");
            }
        }
    }

    internal static void Run(byte[] image)
    {
        // Microsoft.TestPlatform.CrossPlatEngine.dll, SDK 10.0.405.
        const int method = 0x06000048; // TestRequestHandler.WaitForRequestSenderConnection(int)
        const string digest = "2677eee497d5ab5a681d6284a43a0b9955570ce257101a9dea816c1fd8306b95";
        if (Convert.ToHexStringLower(SHA256.HashData(image)) != digest)
            throw new InvalidDataException("Unexpected TestPlatform image");
        if (new AnalysisSession(implementation: image).AnalyzeStorageAbsence(method).Complete)
            throw new InvalidDataException("Facade recognition changed the default image model");

        var summary = new StoredILSession(image).AnalyzeStorageAbsence(method, new(14));
        var result = summary.CheckFirstAccess(new(8));
        if (!summary.Complete || summary.Work != 14 || summary.NoRead != Unknown ||
            summary.CheckFirstAccess(new(7)) is not { Witness: null, Reason: "Work limit" } ||
            result.NoRead != Refuted || result.NoWrite != Unknown || result.Work != 8 ||
            result.Witness is not { Version: digest, CodeModel: StorageCodeModel.StoredIL,
                InstructionOffsets: [0, 1], Receiver: { Kind: StorageReceiverKind.ExactObject, TypeToken: 0x0200000D },
                Arguments: [StorageInput.Zero], FieldToken: 0x04000013 })
            throw new InvalidDataException(result.Reason ?? summary.Reason ?? "Unverified facade witness");

        // AssemblyRef 1 uses two-byte heap indexes. Change exactly one
        // feature at a time and require the same IL to stay open.
        const int assembly = 392738;
        void Reject(int offset, byte different)
        {
            var changed = (byte[])image.Clone();
            if (changed[offset] == different) throw new InvalidDataException("Ineffective mutation");
            changed[offset] = different;
            var other = new StoredILSession(changed).AnalyzeStorageAbsence(method, new(14));
            if (!other.Complete || other.Version == digest || other.NoRead != Unknown ||
                other.CheckFirstAccess(new(8)) is not
                    { Reason: "Unresolved direct-entry base type", Witness: null, NoRead: Unknown })
                throw new InvalidDataException($"Unexpected platform binding after changing byte {offset}");
        }
        Reject(assembly, 1); // major
        Reject(assembly + 2, 1); // minor
        Reject(assembly + 4, 1); // build
        Reject(assembly + 6, 1); // revision
        Reject(assembly + 8, 1); // full public key
        Reject(assembly + 9, 1); // retargetable
        Reject(assembly + 8, 0x10); // extra flags
        Reject(assembly + 16, 1); // culture
        Reject(510274, 0); // first byte of the token
        Reject(408681, (byte)'N'); // assembly name
        Reject(418574, (byte)'s'); // namespace
        Reject(438968, (byte)'o'); // type name
    }
}
