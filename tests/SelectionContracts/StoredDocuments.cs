using Immutive.StructuralView;

// 生成・手書き・Reflection と Native AOT で、入力を読む前に同じ文書を検査する。
// Validate the same documents before reading data across generation, manual schemas, reflection and Native AOT.
internal static class StoredDocuments
{
    internal static void Check<T>(StructureSchema<T> schema, StructureSchema<T> selected)
    {
        var selection = selected.SaveSelection();
        var definition = schema.ExportStructure(t => t.Name);
        var json = definition.ToJson();
        // 別のオブジェクトに version、value などが繰り返し現れるのは正常。
        // Separate objects can each have a property called version or value.
        if (schema.RestoreSelection(selection).SaveSelection() != selection ||
            schema.RestoreSelectionParts(selected.ExportSelection()).SaveSelection() != selection ||
            definition.Compare(StructureDefinitionSnapshot.FromJson(json)).Count != 0)
            throw new InvalidOperationException("正しい定義または選択を復元できません。");

        foreach (var invalid in Duplicates(selection, "version", "2", "8")
            .Concat(Duplicates(selection, "payload", "\"7\"", "\"8\"")))
        {
            try { schema.RestoreSelection(invalid); }
            catch (StructureSelectionRestoreException e) when (e is
                { ParamName: "json", Errors: [{ SelectionIndex: null, SchemaId: null, FieldId: null }] }) { continue; }
            throw new InvalidOperationException("重複したプロパティを含む選択を受け付けました。");
        }
        foreach (var invalid in Duplicates(json, "version", "2", "8")
            .Concat(Duplicates(json, "target", "1", "0")))
        {
            try { StructureDefinitionSnapshot.FromJson(invalid); }
            catch (ArgumentException e) when (e.ParamName == "json") { continue; }
            throw new InvalidOperationException("重複したプロパティを含む定義を受け付けました。");
        }
    }

    private static IEnumerable<string> Duplicates(string json, string name, string value, string other)
    {
        var property = $"\"{name}\":";
        int index = json.IndexOf(property + value, StringComparison.Ordinal);
        if (index < 0) throw new InvalidOperationException($"検査対象の {name} がありません。");
        yield return json.Insert(index, property + value + ",");
        yield return json.Insert(index, property + other + ",");
        yield return json.Insert(index + property.Length + value.Length, "," + property + other);
        yield return json.Insert(index, $"\"\\u{(int)name[0]:x4}{name[1..]}\":{other},");
    }
}
