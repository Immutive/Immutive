"""Compare application implementation changes with both versions of the migration."""
from pathlib import Path
from subprocess import check_output

ROOT = Path(__file__).resolve().parents[3]
BASE = 'f29bc331be91b3ae9111fe5ab8b65f1356b0a7705e4d85396596041a31ab3fa9'
TRIALS = {
    'ConfigurationEditor': '66746011248873d4498870c267e254fb260bc8afa94557d20e06bac2f33952ab',
    'BusinessDataManagement': '041615384452f1ff8e73ed6115f74a64f6d4a4a2e2d4c0f41dc90573d545851c',
    'FactorySimulator': 'dfb07d56b9ed7dac665fbb7b8c1fc323861e0e294484bf42f8731f4f044e4880',
}


def git(*args):
    return check_output(['git', *args], cwd=ROOT, text=True)


def sizes(ref, file):
    text = git('show', f'{ref}:{file}')
    lines = [s for s in text.splitlines() if s.strip() and not s.lstrip().startswith('//')]
    return len(lines), sum(len(''.join(s.split())) for s in lines)


print('application,trial,added,removed,net_lines,net_nonblank_noncomment,net_nonspace_chars,net_chars_excluding_project')
for name, step in TRIALS.items():
    for label, ref in [('Step', step), ('History', 'HEAD')]:
        diff = git('diff', '--numstat', BASE, ref, '--', 'examples/' + name)
        added = removed = lines = chars = source = 0
        for change in diff.splitlines():
            a, d, path = change.split('\t')
            if not path.endswith(('.cs', '.csproj', '.razor')) or path.endswith('/Checks.cs'):
                continue
            added += int(a)
            removed += int(d)
            old, new = sizes(BASE, path), sizes(ref, path)
            lines += new[0] - old[0]
            chars += new[1] - old[1]
            if not path.endswith('.csproj'):
                source += new[1] - old[1]
        print(name, label, added, removed, added - removed, lines, chars, source, sep=',')
