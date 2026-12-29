using System.Collections.Immutable;
using System.Reflection;
using Microsoft.CodeAnalysis;

internal static class Legacy
{
    // Reuse the source emitted by the actual Immutability generator. Editing
    // measures Purity alone, while the build always includes Immutability.
    internal static string Marker(string folder)
    {
        var path = Directory.GetFiles(Path.Combine(folder, "obj/generated"), "Immutive.ImmutableAttribute.g.cs",
            SearchOption.AllDirectories).Single();
        return "global using System;\n" + File.ReadAllText(path);
    }

    internal static void Validate(ImmutableArray<Diagnostic> diagnostics, SyntaxTree tree, bool clock)
    {
        // Both packages must verify the tuple assignment and preserve the
        // constructor's quantity check with the same default severity.
        var total = diagnostics.Single(d => d.Location.GetLineSpan().StartLinePosition.Line == 17);
        var constructor = diagnostics.Single(d => d.Location.GetLineSpan().StartLinePosition.Line == 21);
        if (diagnostics.Length != 2 || diagnostics.Any(d => d.Location.SourceTree != tree) ||
            (constructor.Id, constructor.Severity) != ("PURE002", DiagnosticSeverity.Info) ||
            (total.Id, total.Severity, tree.GetText().ToString(total.Location.SourceSpan)) !=
            (clock ? ("PURE001", DiagnosticSeverity.Error, "System.Environment.TickCount") :
                     ("PURE002", DiagnosticSeverity.Info, "Price * Quantity")))
            throw new InvalidOperationException("Unexpected LegacyOrders diagnostics: " + string.Join(", ", diagnostics));
    }

    internal static void Verify(string binary)
    {
        var assembly = Assembly.LoadFrom(binary);
        var line = assembly.GetType("LegacyOrders.Line", throwOnError: true)!;
        var order = assembly.GetType("LegacyOrders.Order", throwOnError: true)!;
        var item = Activator.CreateInstance(line, 1, 2.50m, 3);
        var original = Activator.CreateInstance(order, "dock", null);
        var replacement = order.GetMethod("Replace")!.Invoke(original, [null]);
        if (line.GetProperty("Total")!.GetValue(item) is not 7.50m ||
            order.GetMethod("ShippingLabel")!.Invoke(replacement, null) is not "dock" ||
            ReferenceEquals(original, replacement))
            throw new InvalidOperationException("Unexpected LegacyOrders result");
        try
        {
            Activator.CreateInstance(line, 1, 2.50m, 0);
            throw new InvalidOperationException("Expected quantity check");
        }
        catch (TargetInvocationException e) when (e.InnerException is ArgumentOutOfRangeException { ParamName: "quantity" })
        {
            Console.WriteLine("7.50,dock,ArgumentOutOfRangeException(quantity)");
        }
    }
}
