using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;

// Reproduce the preselected dotnet-format group. No selector uses a verdict.
internal static class StorageHoldout
{
    internal static IEnumerable<(string Group, string Name, byte[] Bytes)> Images(string sdk)
    {
        string root = Path.Combine(sdk, "DotnetTools", "dotnet-format");
        var files = Directory.EnumerateFiles(root, "*.dll").Select(f => Path.GetFileName(f))
            .Where(n => !n.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal) &&
                !n.StartsWith("Microsoft.Build", StringComparison.Ordinal) &&
                n is not ("Microsoft.DiaSymReader.dll" or "Humanizer.dll" or "System.CommandLine.dll" or
                    "Microsoft.Extensions.DependencyInjection.dll" or "Microsoft.Extensions.FileSystemGlobbing.dll" or
                    "Microsoft.Extensions.Logging.dll" or "Microsoft.NET.StringTools.dll"))
            .Order(StringComparer.Ordinal).Select(name =>
                (name, digest: Digest(File.ReadAllBytes(Path.Combine(root, name))))).ToArray();
        var list = string.Concat(files.Select(f => $"{f.digest}  {f.name}\n"));
        if (files.Length != 16 || Digest(Encoding.UTF8.GetBytes(list)) !=
            "a9862dcb2f7bf4b09fdbe29642c9d8e224995981a5ba9155bbb072aa25a11959")
            throw new InvalidDataException("Check the pinned SDK, image selection and file digests");

        foreach (var file in files)
        {
            var (bytes, name) = StorageDemandScope.Load(root, file);
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, name);
            int n = StorageDemandScope.Select(md).Length;
            Console.Error.WriteLine($"selected {name} {n}");
            if (n > 0) yield return ("validation", name, bytes);
        }
        static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
}
