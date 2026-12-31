using System.Globalization;
using System.Text;
using Immutive.StateMachines;
using Immutive.StateMachines.Recovery;

namespace Workflows;

// In these applications publishing the CSV *is* the entire external effect.
// The files and journal have a single trusted owner and must be retained together.
internal sealed class Output<T>(string folder, Func<T, string> render) : IReceiver<T> where T : notnull
{
    public ReceiverContract Contract => new(ReplaySafety.None);
    internal static string Id(long version) => version.ToString(CultureInfo.InvariantCulture);
    private string FileName(long version) => Path.Combine(folder, Id(version) + ".csv");

    public EffectOutcome Apply(RequestKey key, T effect, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        long version = long.Parse(key.RequestId, NumberStyles.None, CultureInfo.InvariantCulture);
        if (Id(version) != key.RequestId) throw new InvalidDataException("Unexpected request ID.");
        string path = FileName(version);
        using (var file = new FileStream(path + ".part", FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            file.Write(Encoding.UTF8.GetBytes(render(effect)));
            file.Flush(flushToDisk: true);
        }
        File.Move(path + ".part", path);
        return EffectOutcome.Confirmed;
    }

    internal ResolutionEvidence? Inspect<S, I>(OperationJournal<S, I, T> journal)
        where S : notnull where I : notnull
    {
        long version = journal.Current.Version;
        // A fenced attempt consumes a version without publishing. Check the entire
        // set so a late CSV or a stale prefix behind several gaps cannot go unnoticed.
        var outputs = Directory.EnumerateFiles(folder, "*.csv")
            .Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        for (long prior = 0; prior < version; prior++)
        {
            string id = Id(prior);
            var proof = journal.FindResolution(id);
            if (proof != null && (proof.Version != prior || proof.Key != new RequestKey(journal.ResourceId, id)))
                throw new InvalidDataException("Resolution does not identify this version.");
            bool expected = proof?.Outcome != Resolution.NotAppliedAndFenced;
            if (outputs.Remove(id + ".csv") != expected)
                throw new InvalidDataException($"Publication disagrees with recorded outcome at {id}.");
        }
        string path = FileName(version);
        bool published = outputs.Remove(Path.GetFileName(path));
        if (outputs.Count != 0 || (journal.Pending == null && published))
            throw new InvalidDataException("Unexpected output. Stop and check the authoritative copy.");
        if (journal.Pending is not { } request) return null;
        if (request.Version != version || request.Key != new RequestKey(journal.ResourceId, Id(version)) ||
            !published || !File.ReadAllBytes(path).AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(render(request.Effect))))
            throw new InvalidDataException("Missing or mismatched receipt. Leave the request pending for review.");
        return new(request.Key, version, Resolution.Applied, Path.GetFileName(path));
    }
}
