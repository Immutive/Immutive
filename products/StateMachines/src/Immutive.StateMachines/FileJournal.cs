using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace Immutive.StateMachines.Recovery;

public sealed partial class OperationJournal<TState, TInput, TEffect>
    where TState : notnull where TInput : notnull where TEffect : notnull
{
    private sealed record Header(string Format, string Resource, string StateType, string InputType,
        string EffectType, TState Initial);

    /// <summary>Create an exclusive local journal. An existing path is never overwritten.</summary>
    /// <remarks>
    /// Dispose the journal to release the file. Use one stable path per resource on a trusted local
    /// filesystem. Each append includes a disk flush. JSON records must fit in 16 MiB and round-trip
    /// with value equality. The host must protect the file against replacement and rollback.
    /// </remarks>
    public static OperationJournal<TState, TInput, TEffect> CreateFile(
        string path, string resourceId, TState initial) => Attach(path, resourceId, initial, create: true);

    /// <summary>Open an existing local journal and validate the header and entire record sequence.</summary>
    /// <remarks>
    /// The format, model type identities, resource and starting value must match. A partial or corrupt
    /// frame stops recovery. The journal never repairs or truncates the file. Checksums cannot detect
    /// removal of whole trailing frames, a stale snapshot or deliberate rewriting.
    /// </remarks>
    public static OperationJournal<TState, TInput, TEffect> OpenFile(
        string path, string resourceId, TState initial) => Attach(path, resourceId, initial, create: false);

    private static OperationJournal<TState, TInput, TEffect> Attach(
        string path, string resourceId, TState initial, bool create)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceId);
        ArgumentNullException.ThrowIfNull(initial);

        var header = new Header("Immutive.StateMachines/1", resourceId,
            typeof(TState).AssemblyQualifiedName!, typeof(TInput).AssemblyQualifiedName!,
            typeof(TEffect).AssemblyQualifiedName!, initial);
        // Fail on unsupported models before creating the file.
        byte[] encoded = Frames.Encode(header);
        var options = new FileStreamOptions
        {
            Mode = create ? FileMode.CreateNew : FileMode.Open,
            Access = FileAccess.ReadWrite,
            Share = FileShare.None
        };
        if (create && !OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        var stream = JournalLease.Open(path, options);
        try
        {
            if (create) Frames.Append(stream, encoded);
            else if (Frames.Read<Header>(stream) != header)
                throw new InvalidDataException("Journal format, resource, model types or initial state do not match.");

            // Construction consumes the log synchronously, leaving the stream at the append position.
            var journal = new OperationJournal<TState, TInput, TEffect>(resourceId, initial,
                entry =>
                {
                    var body = Frames.Encode(entry);
                    Frames.CheckResolutionSize(entry, body.Length);
                    Frames.Append(stream, body);
                },
                Frames.Remaining<JournalEntry<TState, TInput, TEffect>>(stream)) { close = stream.Dispose };
            // A previous owner may have died after a complete write reached the OS but before its
            // flush returned. Flush validated records before using them for dispatch or confirmation.
            if (!create) stream.Flush(flushToDisk: true);
            return journal;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }
}

// Linux hosts can disable the runtime's implicit FileShare locks independently.
// Hold an explicit, non-blocking flock until the stream is closed or the owner exits.
internal static class JournalLease
{
    internal static FileStream Open(string path, FileStreamOptions options)
    {
        var stream = new FileStream(path, options);
        try
        {
            const int exclusive = 2, noWait = 4;
            if (OperatingSystem.IsLinux() && LockFile(stream.SafeFileHandle, exclusive | noWait) != 0)
                throw new IOException("Cannot obtain exclusive journal ownership.");
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "flock")]
    private static extern int LockFile(Microsoft.Win32.SafeHandles.SafeFileHandle file, int operation);
}

// Each frame is a little-endian byte count, a UTF-8 JSON payload, then its SHA-256 checksum.
internal static class Frames
{
    private const int MaximumBytes = 16 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Strict) { IncludeFields = true };

    internal static byte[] Encode<T>(T value) where T : notnull
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(value, Json);
        if (payload.Length > MaximumBytes) throw new InvalidDataException("Journal record exceeds 16 MiB.");
        if (!EqualityComparer<T>.Default.Equals(value, Decode<T>(payload)))
            throw new InvalidDataException("Journal value changed during JSON round-trip.");
        return payload;
    }

    // A final receipt repeats the request key in the evidence. Check this before the
    // intent becomes durable. Both storage adapters encode at least the whole plan.
    // Small plans fit even if the entire plan were duplicated plus 4 KiB of metadata.
    internal static void CheckResolutionSize<S, I, E>(in JournalEntry<S, I, E> plan, int encodedBytes)
        where S : notnull where I : notnull where E : notnull
    {
        if (plan.Status != ExecutionStatus.Uncertain || encodedBytes <= (MaximumBytes - 4096) / 2) return;
        var proof = new ResolutionEvidence(plan.Key, plan.Version, Resolution.NotAppliedAndFenced,
            new string('x', 1024));
        // Both outcome and status are single-digit JSON numbers for either resolution.
        Encode(plan with { Status = ExecutionStatus.NotApplied, Evidence = proof });
    }

    internal static T Decode<T>(byte[] payload) where T : notnull
    {
        try
        {
            return JsonSerializer.Deserialize<T>(payload, Json)
                ?? throw new InvalidDataException("Unexpected null journal record.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Incompatible journal JSON.", ex);
        }
    }

    internal static void Append(FileStream stream, byte[] payload)
    {
        Span<byte> length = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(length, payload.Length);
        Span<byte> checksum = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(payload, checksum);
        stream.Write(length);
        stream.Write(payload);
        stream.Write(checksum);
        stream.Flush(flushToDisk: true);
    }

    internal static IEnumerable<T> Remaining<T>(FileStream stream) where T : notnull
    {
        long end = stream.Length;
        while (stream.Position < end) yield return Read<T>(stream);
    }

    internal static T Read<T>(FileStream stream) where T : notnull
    {
        long position = stream.Position;
        Span<byte> length = stackalloc byte[sizeof(int)];
        Span<byte> expected = stackalloc byte[SHA256.HashSizeInBytes];
        Span<byte> actual = stackalloc byte[SHA256.HashSizeInBytes];
        try
        {
            stream.ReadExactly(length);
            int size = BinaryPrimitives.ReadInt32LittleEndian(length);
            if (size is <= 0 or > MaximumBytes)
                throw new InvalidDataException($"Invalid journal length at byte {position}.");
            byte[] payload = new byte[size];
            stream.ReadExactly(payload);
            stream.ReadExactly(expected);
            SHA256.HashData(payload, actual);
            if (!actual.SequenceEqual(expected))
                throw new InvalidDataException($"Journal checksum mismatch at byte {position}.");
            return Decode<T>(payload);
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException($"Incomplete journal record at byte {position}.", ex);
        }
    }
}
