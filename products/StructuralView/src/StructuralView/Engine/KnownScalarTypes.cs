namespace Immutive.StructuralView.Engine;

// Compiled into both the runtime and the Roslyn generator. Names are CLR
// metadata names, never C# aliases. Keep this registry independent of target
// framework APIs so the netstandard2.0 analyzer can classify .NET 10 models.
internal static class KnownScalarTypes
{
    internal static bool IsReportValueDefinition(string? metadataName)
        => metadataName == "Immutive.StructuralView.StructureReportValue`1";

    internal static bool Contains(string? metadataName) => metadataName is
        "System.Boolean" or "System.Char" or "System.String" or
        "System.SByte" or "System.Byte" or "System.Int16" or "System.UInt16" or
        "System.Int32" or "System.UInt32" or "System.Int64" or "System.UInt64" or
        "System.IntPtr" or "System.UIntPtr" or "System.Int128" or "System.UInt128" or
        "System.Half" or "System.Single" or "System.Double" or "System.Decimal" or
        "System.Numerics.BigInteger" or "System.Numerics.Complex" or
        "System.DateTime" or "System.DateTimeOffset" or "System.DateOnly" or
        "System.TimeOnly" or "System.TimeSpan" or "System.Guid";
}
