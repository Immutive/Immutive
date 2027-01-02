using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Immutive.SemanticsAnalysis;

/// <summary>Optional direct-entry inputs for one immutable session image.
/// Chooses one concrete descendant, never a set of dispatch targets.
/// Preparation work is separate from each subsequent witness search.</summary>
public sealed class StorageReceiverIndex
{
    public StorageCodeModel CodeModel { get; }
    public string Version { get; }
    public bool Complete => Reason == null;
    public long Work { get; }
    public string? Reason { get; }

    // Identity only. Keeping the index alone must not pin the PE or the cache.
    private readonly StorageSnapshot? snapshot;
    private readonly Dictionary<TypeDefinitionHandle, StorageReceiver>? choices;

    internal StorageReceiverIndex(StorageQuery query, AnalysisOptions options, CancellationToken token)
    {
        Version = query.Version;
        CodeModel = query.Model;
        var budget = new AnalysisBudget(options, token);
        try
        {
            budget.Charge();
            if (query.Module == null) throw new Unsupported(query.Error ?? "Expected implementation IL");
            var result = query.Module.StorageReceivers(budget);
            budget.Charge(0);
            snapshot = query.Module.StorageIdentity;
            choices = result;
        }
        catch (Exception e) when (e is Unsupported or BadImageFormatException or OverflowException or ArgumentException)
        {
            token.ThrowIfCancellationRequested();
            Reason = e.Message;
        }
        Work = budget.Work;
    }

    /// <summary>Try the specified body with a prepared receiver. The subject must
    /// share the exact immutable image and code model. A failed preparation or
    /// mismatched subject leaves both absence verdicts intact.</summary>
    public StorageTraceCheck CheckFirstAccessAcrossCalls(StorageEffectSummary subject, AnalysisOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(subject);
        return new(subject, options ?? subject.SearchOptions, cancellationToken, this);
    }

    internal StorageReceiver? Lookup(StorageEffectSummary subject, TypeDefinitionHandle owner)
    {
        if (choices == null) throw new Unsupported(Reason!);
        if (subject.CodeModel != CodeModel || !ReferenceEquals(subject.StorageIdentity, snapshot))
            throw new Unsupported("Receiver index belongs to another storage snapshot");
        return choices.TryGetValue(owner, out var receiver) ? receiver : null;
    }
}

// One marker per captured module. Byte-identical Update shares that module.
internal sealed class StorageSnapshot { }

internal sealed partial class IlModule
{
    internal StorageSnapshot StorageIdentity { get; } = new();

    internal Dictionary<TypeDefinitionHandle, StorageReceiver> StorageReceivers(AnalysisBudget budget)
    {
        using var pe = new PEReader(image);
        var md = pe.GetMetadataReader();
        CheckImplementation(md, "Storage receiver index");
        var choices = new Dictionary<TypeDefinitionHandle, StorageReceiver>();
        var visited = new HashSet<TypeDefinitionHandle>();
        foreach (var handle in md.TypeDefinitions)
        {
            budget.Charge();
            var type = md.GetTypeDefinition(handle);
            if (!OrdinaryReceiverType(type) || type.Attributes.HasFlag(TypeAttributes.Abstract)) continue;
            int token = MetadataTokens.GetToken(handle);
            var parent = type.BaseType;
            if (HeapReader.StorageValueType(md, parent))
            {
                // This is a candidate only. EntryReceiver still checks the
                // struct attributes, including IsByRefLike, at the actual use.
                choices.Add(handle, new(StorageReceiverKind.LocalAddress, token));
                continue;
            }

            // The first ordinary descendant in metadata order wins. Above an
            // already visited class every remaining suffix is identical. Never
            // walk through a generic, imported or explicitly laid out class.
            while (!parent.IsNil && parent.Kind == HandleKind.TypeDefinition)
            {
                budget.Charge();
                var ancestor = (TypeDefinitionHandle)parent;
                if (!visited.Add(ancestor)) break;
                var candidate = md.GetTypeDefinition(ancestor);
                if (!OrdinaryReceiverType(candidate)) break;
                if (candidate.Attributes.HasFlag(TypeAttributes.Abstract))
                    choices.Add(ancestor, new(StorageReceiverKind.ExactObject, token));
                parent = candidate.BaseType;
            }
        }
        return choices;
    }

    private static bool OrdinaryReceiverType(TypeDefinition t) => t.GetGenericParameters().Count == 0 &&
        (t.Attributes & (TypeAttributes.Interface | TypeAttributes.Import | TypeAttributes.ExplicitLayout)) == 0;
}
