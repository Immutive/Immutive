using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

bool review = args is [_, _, _, _, "--assume"];
if (!review && (args.Length is not (3 or 4) || args is [_, _, _, "--assume"]))
{
    Console.Error.WriteLine("CheckBody <trusted implementation.dll> <namespace.Type> <method> [expected SHA-256 [--assume]]");
    return 2;
}
try
{
    using var file = File.OpenRead(args[0]);
    if (file.Length is <= 0 or > 64 * 1024 * 1024) throw new InvalidDataException("Expected a DLL up to 64 MiB.");
    byte[] bytes = new byte[file.Length];
    file.ReadExactly(bytes);
    var sha256 = Convert.ToHexString(SHA256.HashData(bytes));
    bool mismatch = args.Length >= 4 && !sha256.Equals(args[3], StringComparison.OrdinalIgnoreCase);
    if (review)
    {
        string? declaration = null;
        var status = mismatch ? "digest-mismatch" :
            LeafBody.Review(ImmutableArray.Create(bytes), args[1], args[2], out declaration);
        if (declaration == null)
        {
            Console.Error.WriteLine(status);
            return 1;
        }
        Console.WriteLine($"// Reviewed implementation SHA-256 {sha256}");
        Console.WriteLine(declaration);
        return 0;
    }
    string result = mismatch ? "digest-mismatch" : LeafBody.Inspect(ImmutableArray.Create(bytes), args[1], args[2]);
    Console.WriteLine(JsonSerializer.Serialize(new { sha256, type = args[1], method = args[2], result }));
    return result == "within-subset" ? 0 : 1;
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or BadImageFormatException
    or InvalidDataException or ArgumentException or InvalidOperationException)
{
    Console.Error.WriteLine(error.Message);
    return 2;
}
