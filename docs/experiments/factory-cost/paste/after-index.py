"""Reproduce both comparisons after #488, changing only the validation assembly in each."""
from pathlib import Path
import shutil
import subprocess
import tempfile

here = Path(__file__).resolve().parent
before = '72df6faa393058ac3f9c686bb4399bd0838cfff3d9f56b29dfaf36fd364f1657'
after = 'dbb9cf70277bdc07940a824674705cd0ab77c32d1aece65f115984a2396b1fee'
def read(sha, path):
    return subprocess.check_output(['git', 'show', sha + ':products/' + path], cwd=here)

for indexed in (False, True):
    with tempfile.TemporaryDirectory(dir=here.parent) as temp:
        root = Path(temp)
        for file in here.glob('*'):
            if file.suffix in ('.sh', '.csproj', '.py', '.cs'):
                shutil.copy(file, root)
        script = root / 'prepare.py'
        script.write_text(script.read_text().replace('4d4df3a94ef6065d312bbe28e2fd49e9b24a27acf5a02a90a4619a3828c864ba', before))
        candidate = root / 'Validation.cs.in'
        candidate.write_bytes(read(after, 'StructuralView/src/StructuralView.Validation/Validation.cs'))
        flags = []
        if indexed:
            targets = 'Immutive.Optimize.targets'
            (root / targets).write_bytes(read(before, 'Optimize/src/Immutive.Optimize/build/' + targets))
            project = root / 'Paste.csproj'
            project.write_text(project.read_text().replace('</Project>', f'  <Import Project="{targets}" />\n</Project>'))
            flags = ['-p:ImmutiveOptimize=explain', '-p:EmitCompilerGeneratedFiles=true']
        subprocess.run(['bash', 'compare.sh', candidate, *flags], cwd=root, check=True)
        if indexed:
            generated, = (root / 'obj/Release/net10.0/generated').rglob('FactorySimulator.Draft.Editing.g.cs')
            if '// Optimize Rates: selected IndexedRows' not in generated.read_text():
                raise RuntimeError('Expected the indexed code path for Rates.')
