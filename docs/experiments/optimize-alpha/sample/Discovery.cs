using System.Reflection;
using System.Runtime.Loader;
using Immutive.Optimize;

internal static class Discovery
{
    // Inspect trusted local assemblies only. Do not invoke candidate methods.
    public static int Show(string file, string name)
    {
        try
        {
            var assembly=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(file));
            var type=assembly.GetType(name,throwOnError:true)!;
            if (!type.IsPublic || type.IsGenericType || type.IsNested)
            {
                Console.Error.WriteLine("Choose a public, non-generic top-level type.");
                return 2;
            }

            var selected=new SortedSet<string>(StringComparer.Ordinal);
            var methods=type.GetMethods(BindingFlags.Public|BindingFlags.Static|BindingFlags.DeclaredOnly);
            foreach (var method in methods)
            {
                var kind=Optimizer.Inspect(method);
                if (kind is not (OptimizationKind.FirstSegment or OptimizationKind.InvariantNumber)) continue;
                Console.WriteLine($"{kind,-17} {method}");
                selected.Add($"{type.FullName}.{method.Name}");
            }
            Console.WriteLine($"{selected.Count} candidate names among {methods.Length} public static methods");
            if (selected.Count == 0)
            {
                Console.WriteLine("No verified body. Keep the original calls.");
                return 0;
            }
            Console.WriteLine("A matching body alone does not indicate whether a call was optimized.");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or TypeLoadException or BadImageFormatException or ArgumentException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Check the assembly, type and dependencies. {ex.Message}");
            return 2;
        }
    }
}
