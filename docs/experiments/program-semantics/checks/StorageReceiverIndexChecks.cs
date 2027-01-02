using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Immutive.SemanticsAnalysis;
using Microsoft.CodeAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageReceiverIndexChecks
{
    private const string Code = """
        namespace Other { abstract class Empty { } class Candidate : Empty { } }
        namespace Sample
        {
            abstract class Root
            {
                protected int n;
                public virtual int Read() => n;
                int Dispatch() => Read();
                void Through(int x) => Put(x);
                void Put(int x) => n = x;
            }
            abstract class Middle : Root { }
            class Open<T> : Root { }
            sealed class Indirect : Middle
            {
                new int n;
                public override int Read() => n;
            }
            sealed class Direct : Root { }
            abstract class Empty { int n; int Missing() => n; }
            abstract class StillAbstract : Empty { }
            class Generic<T> : Empty { }
            class Closed : Generic<int> { }
        }
        """;

    internal static void Run()
    {
        var bytes = StorageInputs.Emit(Code, OptimizationLevel.Release);
        using var pe = new PEReader(new MemoryStream(bytes));
        var md = pe.GetMetadataReader();
        TypeDefinitionHandle Type(string name) => md.TypeDefinitions.Single(h =>
            md.StringComparer.Equals(md.GetTypeDefinition(h).Namespace, "Sample") &&
            md.StringComparer.Equals(md.GetTypeDefinition(h).Name, name));
        int Id(string name, string owner = "Root") => MetadataTokens.GetToken(md.GetTypeDefinition(Type(owner))
            .GetMethods().Single(h => md.StringComparer.Equals(md.GetMethodDefinition(h).Name, name)));
        int field = MetadataTokens.GetToken(md.GetTypeDefinition(Type("Root")).GetFields().Single());
        int first = MetadataTokens.GetToken(Type("Indirect")), second = MetadataTokens.GetToken(Type("Direct"));
        var session = new AnalysisSession(implementation: bytes);
        var index = session.PrepareStorageReceivers();
        int id = Id("Read");
        var read = session.AnalyzeStorageEffects(id);
        Require(first < second && index.Complete && index.Work > 0 && index.Reason == null &&
            index.Version == read.Version && index.CodeModel == StorageCodeModel.ImplementationIL, "prepare");

        // Direct entry to Root.Read bypasses Indirect.Read, including its hidden field.
        void Hit(StorageReceiverIndex table, StorageEffectSummary subject, int receiver)
        {
            var check = table.CheckFirstAccessAcrossCalls(subject);
            Require(table.Complete && subject.Complete && ReferenceEquals(check.Subject, subject) && check.Reason == null &&
                check.NoRead == Refuted && check.NoWrite == Proved && check.Witness is { } w &&
                w.Site == new StorageSite(id, 1, StorageAccess.Read) && w.FieldToken == field &&
                w.Receiver == new StorageReceiver(StorageReceiverKind.ExactObject, receiver) &&
                w.Version == table.Version && w.CodeModel == table.CodeModel && table.CodeModel == subject.CodeModel &&
                subject.CheckFirstAccess().Witness == null && subject.CheckFirstAccessAcrossCalls().Witness == null,
                "direct entry " + check.Reason);
        }

        Hit(index, read, first);
        var through = session.AnalyzeLocalStorageEffects(Id("Through"));
        var write = index.CheckFirstAccessAcrossCalls(through);
        Require(write.Work > 0 && write.NoWrite == Refuted && write.Witness is { } hit && hit.ReceiverType == first &&
            hit.FieldToken == field && hit.Site == new StorageSite(Id("Put"), 2, StorageAccess.Write) &&
            hit.Arguments is [StorageInput.Zero], "receiver across direct call");
        Miss(index, session.AnalyzeStorageEffects(Id("Dispatch")));
        Miss(index, session.AnalyzeStorageEffects(Id("Missing", "Empty")));

        int build = checked((int)index.Work), trace = checked((int)write.Work);
        var limited = session.PrepareStorageReceivers(new(build - 1));
        Require(!limited.Complete && limited.Reason != null, "partial index");
        Miss(limited, read);
        Hit(session.PrepareStorageReceivers(new(build)), read, first);
        Miss(index, through, new(trace - 1));
        Require(index.CheckFirstAccessAcrossCalls(through, new(trace)).NoWrite == Refuted, "trace budget");
        var cancelled = new CancellationToken(true);
        Cancel(() => session.PrepareStorageReceivers(cancellationToken: cancelled));
        Cancel(() => index.CheckFirstAccessAcrossCalls(read, cancellationToken: cancelled));

        var stored = new StoredILSession(bytes);
        var other = stored.PrepareStorageReceivers();
        var cil = stored.AnalyzeStorageEffects(id);
        Require(other.CodeModel == StorageCodeModel.StoredIL && other.Version == index.Version, "stored IL");
        Hit(other, cil, first);
        Miss(index, cil);
        Miss(other, read);
        // Same digest in an independent session lacks the shared immutable snapshot.
        var copy = new AnalysisSession(implementation: bytes).AnalyzeStorageEffects(id);
        Require(copy.Version == index.Version, "identical bytes");
        Miss(index, copy);
        Hit(index, session.Update(implementation: bytes.ToArray()).AnalyzeStorageEffects(id), first);

        var edit = StorageInputs.Emit(Code.Replace("sealed class Indirect", "abstract class Indirect"),
            OptimizationLevel.Release);
        var next = session.Update(implementation: edit);
        var changed = next.AnalyzeStorageEffects(id);
        Require(changed.Version != index.Version, "new version");
        Miss(index, changed);
        Hit(next.PrepareStorageReceivers(), changed, second);
        Hit(index, read, first);
    }

    private static void Miss(StorageReceiverIndex index, StorageEffectSummary subject, AnalysisOptions? options = null)
    {
        var before = (subject.NoRead, subject.NoWrite);
        var check = index.CheckFirstAccessAcrossCalls(subject, options);
        Require(subject.Complete && ReferenceEquals(check.Subject, subject) && check.Witness == null &&
            check.Reason != null && (check.NoRead, check.NoWrite) == before &&
            (subject.NoRead, subject.NoWrite) == before, "unexpected witness or verdict in " + subject.Method);
    }

    private static void Cancel(Action run)
    {
        try { run(); }
        catch (OperationCanceledException) { return; }
        throw new InvalidDataException("Receiver query ignored cancellation");
    }

    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new InvalidDataException(reason);
    }
}
