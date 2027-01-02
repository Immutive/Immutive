using System.Diagnostics;
using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Reflection.Metadata;
using System.Security.Cryptography;
using System.Text;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageRuntime
{
    private const string Pin = "86eeed259ad6945002738a0e84847ac4b3a151411419af8f90a957f08f823f75";

    internal static void Run(string root)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var folder = Path.Combine(root, "shared", "Microsoft.NETCore.App", "10.0.16");
        var files = Directory.GetFiles(folder, "*.dll").Select(file => Path.GetFileName(file))
            .Where(n => n == "System.Collections.dll" || n.StartsWith("System.Collections.", StringComparison.Ordinal)
                || n.StartsWith("System.Text.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .Select(n => (Name: n, Bytes: File.ReadAllBytes(Path.Combine(folder, n)))).ToArray();
        static string Digest(byte[] b) => Convert.ToHexStringLower(SHA256.HashData(b));
        string list = string.Concat(files.Select(f => $"{Digest(f.Bytes)}  {f.Name}\n"));
        if (files.Length != 11 || Digest(Encoding.UTF8.GetBytes(list)) != Pin)
            throw new InvalidDataException("Different runtime images");
        Console.WriteLine("image\ttoken\tlimit\tmode\twork\textra\tread\twrite\treason\tproperty\tfield\tkind\treceiver\tpath");
        foreach (var (file, bytes) in files)
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            int[] tokens = StorageDemandScope.Select(pe.GetMetadataReader());
            string image = Path.GetFileNameWithoutExtension(file);
            foreach (int n in new[] { 256, 2000 })
            {
                var session = new StoredILSession(bytes);
                long start = Stopwatch.GetTimestamp(), allocated = GC.GetAllocatedBytesForCurrentThread();
                var index = session.PrepareStorageReceivers();
                var elapsed = Stopwatch.GetElapsedTime(start);
                long cost = GC.GetAllocatedBytesForCurrentThread() - allocated;
                Console.Error.WriteLine($"{image}\t{n}\t{tokens.Length}\t{index.Work}\t{index.Reason ?? "complete"}\t{cost}\t{elapsed.TotalMilliseconds:F4}");
                foreach (int id in tokens)
                {
                    var s = session.AnalyzeLocalStorageEffects(id, new(n));
                    if (s.CodeModel != StorageCodeModel.StoredIL || s.Version != index.Version)
                        throw new InvalidDataException("Different model or image");
                    var remaining = new AnalysisOptions(n - (int)s.Work);
                    var local = s.Complete ? s.CheckFirstAccess(remaining) : null;
                    var call = s.Complete ? s.CheckFirstAccessAcrossCalls(remaining) : null;
                    var prepared = s.Complete ? index.CheckFirstAccessAcrossCalls(s, remaining) : null;
                    if (local?.Witness is { } w && (call?.Witness is not { } c || w.Site != c.Site ||
                        w.Receiver != c.Receiver || w.FieldToken != c.FieldToken || !w.Arguments.SequenceEqual(c.Arguments) ||
                        !c.Path.SequenceEqual(w.InstructionOffsets.Select(pc => new StorageInstruction(id, pc)))))
                        throw new InvalidDataException("Lost local witness");
                    if (call?.Witness is { } first && index.Complete &&
                        (prepared?.Witness is not { } p || first.Site != p.Site || first.FieldToken != p.FieldToken ||
                        first.Receiver != p.Receiver || !first.Arguments.SequenceEqual(p.Arguments) || !first.Path.SequenceEqual(p.Path)))
                        throw new InvalidDataException("Lost call witness");

                    // A successful local search must also have an identical call path.
                    Row("local", local?.Work, local?.NoRead, local?.NoWrite, local?.Reason,
                        local?.Witness == null ? null : call!.Witness);
                    Row("call", call?.Work, call?.NoRead, call?.NoWrite, call?.Reason, call?.Witness);
                    Row("prepared", prepared?.Work, prepared?.NoRead, prepared?.NoWrite, prepared?.Reason, prepared?.Witness);

                    void Row(string mode, long? extra, Verdict? read, Verdict? write, string? failure, StorageTraceWitness? hit)
                    {
                        string reason = s.Reason ?? failure ?? "found";
                        string property = hit == null ? "-" : hit.Site.Access == StorageAccess.Read ? "read" : "write";
                        if (hit != null && (hit.CodeModel != s.CodeModel || hit.Version != s.Version ||
                            hit.Path[0] != new StorageInstruction(id, 0) || hit.Path[^1] != new StorageInstruction(hit.Site.MethodToken, hit.Site.Offset)))
                            throw new InvalidDataException("Witness identity");
                        if ((read ?? Unknown) != (property == "read" ? Refuted : s.NoRead) ||
                            (write ?? Unknown) != (property == "write" ? Refuted : s.NoWrite))
                            throw new InvalidDataException("Changed proof");
                        string path = hit == null ? "-" : string.Join(",", hit.Path.Select(v => $"{v.MethodToken:X8}:{v.Offset}"));
                        Console.WriteLine($"{image}\t{id:X8}\t{n}\t{mode}\t{s.Work}\t{extra ?? 0}\t{read ?? Unknown}\t{write ?? Unknown}\t{reason}\t{property}\t{hit?.FieldToken:X8}\t{hit?.Receiver?.Kind}\t{hit?.ReceiverType:X8}\t{path}");
                    }
                }
            }
        }
    }
}
