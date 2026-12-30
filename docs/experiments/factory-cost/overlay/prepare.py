from pathlib import Path
from subprocess import check_output

base = 'c708e0e6abc4820ae434fae2c8305ed5c0670f538edac3cfe6b9925513ba56f5'
path = 'examples/FactorySimulator/'
Path('obj').mkdir(exist_ok=True)
for name in ['Editor.cs', 'Pending.cs', 'GridEdit.cs']:
    sha = '7b1716724e6a84bc68202e7bbcb10bc0d446eb50833581c25de1eef086fae900'
    def version(ref):
        return check_output(['git', 'show', ref + ':' + path + name], text=True)
    source = version(base)
    if source != version(sha):
        raise RuntimeError('Rebuild the control for this revision.')
    if name == 'Editor.cs':
        a = '        ImmutableArray<T> Merge<T>'
        b = 'bool Selected(Draft d, T r) => Includes(d, root, new(table, key(r), ""));'
        if source.count(a) != 1 or source.count(b) != 1:
            raise RuntimeError('Recheck the instrumentation')
        source = source.replace(a, '''        var left = Fast ? Descendants(Wrong == 1 ? after : before, root) : null;
        var right = Fast ? Descendants(Wrong == 2 ? before : after, root) : null;
''' + a).replace(b, '''bool Selected(Draft d, T r) => left == null
                ? Includes(d, root, new(table, key(r), ""))
                : (ReferenceEquals(before, d) ? left : right!).Contains(new(table, key(r), ""));''')
    (Path('obj') / name).write_text(source)
