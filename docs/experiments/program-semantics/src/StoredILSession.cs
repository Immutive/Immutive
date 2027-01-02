using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>The selected observation. Neither option models generated machine code.</summary>
public enum StorageCodeModel { ImplementationIL, StoredIL }

/// <summary>Query only the CIL bodies stored in one trusted implementation.
/// Accepts ordinary IL and a subset of ReadyToRun images. No claim that a
/// runtime selects these bodies or that native implementations agree.
/// The initialized-environment assumptions of AnalyzeStorageEffects apply.</summary>
public sealed class StoredILSession
{
    private readonly StorageQuery query;

    public StoredILSession(byte[] implementation)
    {
        ArgumentNullException.ThrowIfNull(implementation);
        var (image, error, version) = IlModule.StoredIL(implementation);
        query = new(image, error, version, StorageCodeModel.StoredIL);
    }

    public int RetainedStorageBodies => query.Module?.StorageBodyCount ?? 0;

    /// <inheritdoc cref="AnalysisSession.PrepareStorageReceivers"/>
    public StorageReceiverIndex PrepareStorageReceivers(AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new(query, options ?? AnalysisOptions.Offline, cancellationToken);

    /// <inheritdoc cref="AnalysisSession.AnalyzeEntryAccess"/>
    public StorageEntryCheck AnalyzeEntryAccess(int definitionToken, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        new(query, definitionToken, options ?? AnalysisOptions.Offline, cancellationToken);

    /// <inheritdoc cref="AnalysisSession.AnalyzeStorageEffects"/>
    public StorageEffectSummary AnalyzeStorageEffects(int definitionToken, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        query.Analyze(definitionToken, options ?? AnalysisOptions.Offline, cancellationToken, StorageTraversal.Known);

    /// <inheritdoc cref="AnalysisSession.AnalyzeStorageAbsence"/>
    public StorageEffectSummary AnalyzeStorageAbsence(int definitionToken, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        query.Analyze(definitionToken, options ?? AnalysisOptions.Offline, cancellationToken, StorageTraversal.Absence);

    /// <inheritdoc cref="AnalysisSession.AnalyzeLocalStorageEffects"/>
    public StorageEffectSummary AnalyzeLocalStorageEffects(int definitionToken, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default) =>
        query.Analyze(definitionToken, options ?? AnalysisOptions.Offline, cancellationToken, StorageTraversal.Local);
}

internal readonly record struct StorageQuery(IlModule? Module, string? Error, string Version, StorageCodeModel Model)
{
    internal StorageEffectSummary Analyze(int definitionToken, AnalysisOptions options,
        CancellationToken cancellationToken, StorageTraversal traversal)
    {
        var budget = new AnalysisBudget(options, cancellationToken);
        try
        {
            budget.Charge();
            if (Module == null) throw new Unsupported(Error ?? "Expected an implementation IL image without source");
            return Module.StorageEffects(definitionToken, budget, traversal, options, Model);
        }
        catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException or ArgumentException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return new(definitionToken, Version, e.Message, budget.Work, Model);
        }
    }
}

internal sealed partial class IlModule
{
    // Format filter for trusted .NET 10 images, not a verifier. See
    // dotnet/runtime v10.0.0 src/coreclr/inc/readytorun.h. No native
    // section is consulted to infer operations. DecodeStorage still
    // checks each reached MethodDef and reads its actual IL body.
    private static bool HasStoredILContainer(PEReader pe, CorHeader header)
    {
        if ((header.Flags & ~CorFlags.StrongNameSigned) != CorFlags.ILLibrary ||
            header.EntryPointTokenOrRelativeVirtualAddress != 0 || header.VtableFixupsDirectory.Size != 0 ||
            header.ExportAddressTableJumpsDirectory.Size != 0 || header.CodeManagerTableDirectory.Size != 0)
            return false;
        var dir = header.ManagedNativeHeaderDirectory;
        const int prefix = 16, entry = 12;
        if (dir.RelativeVirtualAddress <= 0 || dir.Size < prefix + entry || (dir.Size - prefix) % entry != 0)
            return false;
        var block = pe.GetSectionData(dir.RelativeVirtualAddress);
        if (block.Length < dir.Size) return false;
        var reader = block.GetReader(0, prefix);
        if (reader.ReadUInt32() != 0x00525452 || reader.ReadUInt16() != 16 || reader.ReadUInt16() != 0)
            return false;
        // Exclude embedded MSIL, components, unrelated code and unknown flags.
        const uint allowedFlags = 0x01 | 0x02 | 0x04 | 0x08 | 0x40;
        return (reader.ReadUInt32() & ~allowedFlags) == 0 &&
            reader.ReadUInt32() == (dir.Size - prefix) / entry;
    }
}
