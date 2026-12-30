"""Attach the changed definition path to the existing draft publication, in the trial runtime."""
from pathlib import Path
import shutil,sys
stage=Path(sys.argv[1]).resolve()
if not (stage/'.trial-536').exists() or (stage/'.git').exists(): raise ValueError(stage)
sv=stage/'products/StructuralView/src/StructuralView.Editing'
def edit(file, a, b, n=1):
    p=sv/(file+'.cs')
    s=p.read_text()
    if s.count(a)!=n: raise ValueError((file,a))
    p.write_text(s.replace(a,b))
shutil.copyfile(Path(__file__).with_name('ImpactPoint.cs'),sv/'ImpactPoint.cs')
edit("Draft","internal void Publish()\n    {",'''internal string? LastChange;
    internal string? LastText;
    internal void Forget()
    {
        LastChange = null;
        LastText = null;
    }
    internal void Publish(DefinitionPath? path = null, string? text = null)
    {
        Forget();
        if (!Batching && path != null)
        {
            LastChange = path.Steps switch
            {
                [string root] => root,
                [string group, string child] => string.Concat(group, ".", child),
                [string table, null, string column] => string.Concat(table, ".", column),
                _ => null
            };
            LastText = text;
        }''')
edit("EditField","internal Draft Owner => cursor.Draft;",'''internal Draft Owner => cursor.Draft;
    /// <summary>Current experimental edit stamp.</summary>
    public ImpactPoint Impact => new(cursor.Draft);''')
edit("EditField","(node.Values ??= new())[index] = value;\n        cursor.Draft.Publish();",
    "(node.Values ??= new())[index] = value;\n        cursor.Draft.Publish(path, value as string);")
edit("EditField","cursor.CheckField(id);\n        var node = cursor.Find();","var path = cursor.CheckField(id);\n        var node = cursor.Find();")
edit("EditField","cursor.Prune();\n            cursor.Draft.Publish();","cursor.Prune();\n            cursor.Draft.Publish(path, OriginalValue as string);")
edit("EditSession","public TFields Fields => fields(Root);",'''public TFields Fields => fields(Root);
    /// <summary>Current experimental edit stamp.</summary>
    public ImpactPoint Impact => new(draft);''')
for file in ['EditSession','EditLifecycle']:
    edit(file,'draft.Revision++;','draft.Forget();\n        draft.Revision++;')
edit('EditSession','draft.Revision = revision;','draft.Forget();\n            draft.Revision = revision;')
