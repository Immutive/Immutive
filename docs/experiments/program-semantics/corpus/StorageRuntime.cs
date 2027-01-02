using System.Diagnostics;
using System.Globalization;
using System.Reflection.PortableExecutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Security.Cryptography;
using System.Text;
using Immutive.SemanticsAnalysis;
using static Immutive.SemanticsAnalysis.Verdict;

internal static class StorageRuntime
{
    private const string Pin = "86eeed259ad6945002738a0e84847ac4b3a151411419af8f90a957f08f823f75";

    internal static void Run(string root, bool guards, bool direct, bool costs, bool demand)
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
        Console.WriteLine(demand ? "image\ttoken\tlimit\tmode\twork\textra\tread\twrite\tbodyRead\tbodyWrite\tconditionalRead\tconditionalWrite\tgaps\tfailed\treason\tproperty\tfield\tkind\treceiver\tpath\ttrueRead\ttrueWrite\tlocalRead\tlocalWrite\toracleOffset\tdecoded\treused"
            : costs ? "image\ttoken\trun\tdirect\tns\tbytes\twork\tresult" : guards
            ? "image\ttoken\tlimit\twork\textra\treason\tproperty\toffset\toperand\tguard\tparameter"
            : "image\ttoken\tlimit\tmode\twork\textra\tread\twrite\treason\tproperty\tfield\tkind\treceiver\tpath");
        foreach (var (file, bytes) in files)
        {
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            int[] tokens = StorageDemandScope.Select(pe.GetMetadataReader());
            string image = Path.GetFileNameWithoutExtension(file);
            if (demand)
            {
                Compare(bytes, image, tokens, pe);
                continue;
            }
            if (costs)
            {
                Measure(bytes, image, tokens);
                continue;
            }
            if (guards)
            {
                foreach (int limit in direct ? new[] { 8, 256, 2000 } : new[] { 256, 2000, 10_000_000 })
                {
                    var session = new StoredILSession(bytes);
                    foreach (int id in tokens)
                    {
                        var s = direct ? null : session.AnalyzeLocalStorageEffects(id, new(limit));
                        var original = (s?.NoRead, s?.NoWrite, s?.NoReadInBody, s?.NoWriteInBody);
                        var check = direct ? session.AnalyzeEntryAccess(id, new(limit)) :
                            s!.Complete ? s.AnalyzeEntryAccess(new(limit - (int)s.Work)) : null;
                        var hit = check?.Required;
                        string reason = s?.Reason ?? check?.Reason ?? "conditional";
                        if ((reason == "conditional") != (hit != null) ||
                            original != (s?.NoRead, s?.NoWrite, s?.NoReadInBody, s?.NoWriteInBody) ||
                            (direct && session.RetainedStorageBodies != 0) ||
                            (check != null && (!ReferenceEquals(s, check.Subject) ||
                             check.CodeModel != StorageCodeModel.StoredIL ||
                             check.UnderCondition != (hit != null ? Proved : Unknown))) ||
                            (hit != null && (hit.Site.MethodToken != id || check!.Dependencies.Length != 1 ||
                                s != null && !s.PossibleSites.Contains(hit.Site))))
                            throw new InvalidDataException("Invalid conditional verdict");
                        string property = hit == null ? "-" : hit.Site.Access == StorageAccess.Read ? "read" : "write";
                        Console.WriteLine($"{image}\t{id:X8}\t{limit}\t{s?.Work ?? 0}\t{check?.Work ?? 0}\t{reason}\t{property}\t{hit?.Site.Offset}\t{hit?.FieldOperand:X8}\t{hit?.Condition}\t{hit?.Parameter}");
                    }
                }
                continue;
            }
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

    private static void Compare(byte[] bytes, string image, int[] tokens, PEReader pe)
    {
        var md = pe.GetMetadataReader();
        StorageCalibration.CheckImplementation(md, image);
        var labels = tokens.ToDictionary(t => t, t => StorageOracle.Label(pe, md,
            (MethodDefinitionHandle)MetadataTokens.EntityHandle(t)));
        foreach (int limit in new[] { 256, 2000 })
        foreach (string mode in new[] { "local", "absence", "full" })
        {
            var session = new StoredILSession(bytes);
            var receivers = session.PrepareStorageReceivers();
            if (!receivers.Complete) throw new InvalidDataException(receivers.Reason);
            foreach (int id in tokens)
            {
                var s = mode switch
                {
                    "local" => session.AnalyzeLocalStorageEffects(id, new(limit)),
                    "absence" => session.AnalyzeStorageAbsence(id, new(limit)),
                    _ => session.AnalyzeStorageEffects(id, new(limit))
                };
                var check = s.Complete ? receivers.CheckFirstAccessAcrossCalls(s, new(limit - (int)s.Work)) : null;
                var hit = check?.Witness;
                var label = labels[id];
                string path = hit == null ? "-" : string.Join(",", hit.Path.Select(v => $"{v.MethodToken:X8}:{v.Offset}"));
                string property = hit == null ? "-" : hit.Site.Access == StorageAccess.Read ? "read" : "write";
                string gaps = s.Complete ? string.Join(",", s.Gaps.Select(g =>
                    $"{g.MethodToken:X8}:{g.Offset}:{g.Kind}:{g.Operand:X8}")) : "-";
                if (hit is { } h && (h.Site.Access == StorageAccess.Write ? s.NoWrite : s.NoRead) == Proved)
                    throw new InvalidDataException("Refuted an exclusion");
                Console.WriteLine($"{image}\t{id:X8}\t{limit}\t{mode}\t{s.Work}\t{check?.Work ?? 0}\t" +
                    $"{check?.NoRead ?? s.NoRead}\t{check?.NoWrite ?? s.NoWrite}\t{s.NoReadInBody}\t{s.NoWriteInBody}\t" +
                    $"{s.NoReadAssumingNoGapReads}\t{s.NoWriteAssumingNoGapWrites}\t{gaps}\t{s.Reason}\t{check?.Reason ?? s.Reason ?? "found"}\t" +
                    $"{property}\t{hit?.FieldToken:X8}\t{hit?.Receiver?.Kind}\t{hit?.ReceiverType:X8}\t{path}\t" +
                    $"{label.Read}\t{label.Write}\t{label.BodyRead}\t{label.BodyWrite}\t{label.Offset}\t{s.ScannedBodies}\t{s.ReusedBodies}");
            }
            Console.Error.WriteLine($"{image}\t{limit}\t{mode}\t{receivers.Work}\t{session.RetainedStorageBodies}");
        }
    }

    // Alternate the order on fresh sessions. Except for the discarded first
    // pass, include the first method of every image. No output inside timing.
    private static void Measure(byte[] bytes, string image, int[] tokens)
    {
        var options = new AnalysisOptions(2000);
        for (int run = 0; run <= 4; run++)
        for (int mode = 0; mode < 2; mode++)
        {
            bool direct = ((mode + run) & 1) == 0;
            var session = new StoredILSession(bytes);
            foreach (int token in tokens)
            {
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                var body = direct ? null : session.AnalyzeLocalStorageEffects(token, options);
                var fact = direct ? session.AnalyzeEntryAccess(token, options) :
                    body!.Complete ? body.AnalyzeEntryAccess(new(2000 - (int)body.Work)) : null;
                long end = Stopwatch.GetTimestamp();
                allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
                long ns = (end - start) * 1_000_000_000 / Stopwatch.Frequency;
                long work = (body?.Work ?? 0) + (fact?.Work ?? 0);
                string code = body?.Reason ?? fact?.Reason ?? "conditional";
                if (run != 0)
                    Console.WriteLine($"{image}\t{token:X8}\t{run}\t{(direct ? 1 : 0)}\t{ns}\t{allocated}\t{work}\t{code}");
            }
            if (direct && session.RetainedStorageBodies != 0)
                throw new InvalidDataException("Unexpected retention after prefix queries");
        }
    }
}
