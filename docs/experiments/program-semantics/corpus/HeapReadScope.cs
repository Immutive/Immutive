using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using Immutive.SemanticsAnalysis;

internal sealed class HeapReadScope
{
    private int translated, ordinary, conditional, fields;

    // Use the post-link population, including the six unchanged images.
    internal void Check(string image, HeapSummary method)
    {
        translated++;
        var answer = method.AnalyzeReadPaths();
        Console.Error.WriteLine($"read-path\t{image}\t{method.DefinitionToken:X8}\t{method.Method}\t" +
            $"{answer.Reason ?? "complete"}\t{answer.Work}");
        if (!answer.Complete) return;
        if (method.RequiredInitializations.IsEmpty) ordinary++;
        else conditional++;
        if (!answer.Reads.IsEmpty) fields++;
    }

    internal void Report(bool instances)
    {
        Console.Error.WriteLine($"translated={translated}\tpaths={ordinary}\tconditional-paths={conditional}\twith-reads={fields}");
        if ((translated, ordinary, conditional, fields) != (instances ? (81, 3, 13, 1) : (28, 0, 3, 1)))
            throw new InvalidOperationException("Review read path coverage on SDK 10.0.405");
    }

    // Independent decoder for the observed SDK bodies. Compare the
    // physical FieldDefs and offsets with both the path and each prefix.
    internal static IReadOnlyList<HeapField> Getter(MetadataReader md, MethodBodyBlock body, HeapSummary method)
    {
        var answer = method.AnalyzeReadPaths();
        var il = body.GetILReader();
        var fields = new List<HeapField>();
        if (!answer.Complete || !answer.RequiredInitializations.SequenceEqual(method.RequiredInitializations) ||
            answer.ReturnPath.Argument != 0 || answer.Reads.Length is not (1 or 2) ||
            answer.Conditions.Length != answer.Reads.Length || il.ReadByte() != 0x02)
            throw new InvalidOperationException(answer.Reason ?? method.Method);
        for (int i = 0; i < answer.Reads.Length; i++)
        {
            var check = answer.Conditions[i];
            var read = answer.Reads[i];
            string site = method.Method + $" IL_{il.Offset:x4}";
            if (check.Path.Argument != 0 || !check.Path.Fields.SequenceEqual(fields) || check.ReadsBefore != i ||
                check.Exception != nameof(NullReferenceException) || check.Method != method.Method ||
                check.Site != (i == 0 ? method.Method : site) || il.ReadByte() != 0x7B)
                throw new InvalidOperationException("Check before read: " + site);
            var field = md.GetFieldDefinition((FieldDefinitionHandle)MetadataTokens.EntityHandle(il.ReadInt32()));
            var owner = md.GetTypeDefinition(field.GetDeclaringType());
            fields.Add(new(md.GetString(owner.Namespace) + "." + md.GetString(owner.Name), md.GetString(field.Name)));
            if (read.Method != method.Method || read.Site != site || read.Path.Argument != 0 ||
                !read.Path.Fields.SequenceEqual(fields))
                throw new InvalidOperationException("Wrong storage: " + site);
        }
        if (il.ReadByte() != 0x2A || il.RemainingBytes != 0 || !answer.ReturnPath.Fields.SequenceEqual(fields))
            throw new InvalidOperationException("Expected final field: " + method.Method);
        return fields;
    }
}
