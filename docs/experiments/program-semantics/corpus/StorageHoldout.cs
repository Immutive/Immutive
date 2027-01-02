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
        return Select("validation", root,
            n => !n.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal) &&
                !n.StartsWith("Microsoft.Build", StringComparison.Ordinal) &&
                n is not ("Microsoft.DiaSymReader.dll" or "Humanizer.dll" or "System.CommandLine.dll" or
                    "Microsoft.Extensions.DependencyInjection.dll" or "Microsoft.Extensions.FileSystemGlobbing.dll" or
                    "Microsoft.Extensions.Logging.dll" or "Microsoft.NET.StringTools.dll"),
            16, "a9862dcb2f7bf4b09fdbe29642c9d8e224995981a5ba9155bbb072aa25a11959");
    }

    // Keep each family separate. Pin the complete list, including images
    // without ordinary entry points, before asking for any verdicts.
    internal static IEnumerable<(string Group, string Name, byte[] Bytes)> Families(string root)
    {
        return Select("http", Path.Combine(root, "shared", "Microsoft.AspNetCore.App", "10.0.16"),
            n => n == "Microsoft.AspNetCore.Http.dll" || n.StartsWith("Microsoft.AspNetCore.Http.", StringComparison.Ordinal),
            7, "de747d93607950d5ad4c80629786a974fcdf3ba0a5e21ecfabf57ebfd0675264")
            .Concat(Select("vstest", Path.Combine(root, "sdk", "10.0.405"),
                n => n.StartsWith("Microsoft.TestPlatform.", StringComparison.Ordinal) ||
                    n.StartsWith("Microsoft.VisualStudio.TestPlatform.", StringComparison.Ordinal),
                10, "800996d912bd5226830153303f5ac8b1dd8d34111b2da823d7ca351e61cda2e0"));
    }

    private static IEnumerable<(string Group, string Name, byte[] Bytes)> Select(
        string group, string root, Func<string, bool> include, int count, string expected)
    {
        var files = Directory.EnumerateFiles(root, "*.dll").Select(f => Path.GetFileName(f))
            .Where(include)
            .Order(StringComparer.Ordinal).Select(name =>
                (name, digest: Digest(File.ReadAllBytes(Path.Combine(root, name))))).ToArray();
        var list = string.Concat(files.Select(f => $"{f.digest}  {f.name}\n"));
        if (files.Length != count || Digest(Encoding.UTF8.GetBytes(list)) != expected)
            throw new InvalidDataException("Check the pinned SDK, image selection and file digests");

        foreach (var file in files)
        {
            var (bytes, name) = StorageDemandScope.Load(root, file);
            using var pe = new PEReader(new MemoryStream(bytes, writable: false));
            var md = pe.GetMetadataReader();
            StorageCalibration.CheckImplementation(md, name);
            int n = StorageDemandScope.Select(md).Length;
            Console.Error.WriteLine($"selected {name} {n}");
            if (n > 0) yield return (group, name, bytes);
        }
        static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    }
}
