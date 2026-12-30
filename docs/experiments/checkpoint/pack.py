"""Build isolated local feeds from the exact objects under test. No tags or publication."""
import argparse
import io
import os
from pathlib import Path
import subprocess
import tarfile
import tempfile

ROOT = Path(__file__).resolve().parents[3]
CANDIDATE = '034cd6aa5b1e0d0c7f07ac19a2b9d601ef8f23dec679713a5f5e3b62a72d5e1e'
BASE = 'b1f99f7b62787fefa2632f263b2070beb9ee56fdfd35d028c27b6536f8b6a267'
PREFIX = 'b24451ed9a78403365fe7386be5df3423e405460938efaa0bcce6355a0b8d9a9'


def archive(ref, path, work):
    data = subprocess.check_output(['git', 'archive', ref, path], cwd=ROOT)
    with tarfile.open(fileobj=io.BytesIO(data)) as tar:
        tar.extractall(work, filter='data')


def run(*args, cwd):
    subprocess.run(['dotnet', *args], cwd=cwd, check=True, env=dict(os.environ, NuGetAudit='false'))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('output', type=Path)
    parser.add_argument('--baseline', action='store_true')
    args = parser.parse_args()
    feed = args.output.resolve()
    feed.mkdir(parents=True, exist_ok=False)
    ref = BASE if args.baseline else CANDIDATE
    suffix = '1' if args.baseline else '2'
    with tempfile.TemporaryDirectory() as directory:
        work = Path(directory)
        sv = 'products/StructuralView'
        for path in ('src', 'LICENSE', 'Directory.Build.props', 'global.json'):
            archive(ref, sv + '/' + path, work)
        props = work / sv / 'Directory.Build.props'
        text = props.read_text()
        if text.count('<Version>1.1.0</Version>') != 1:
            raise ValueError('Review package versions')
        props.write_text(text.replace('<Version>1.1.0</Version>', f'<Version>1.2.0-local.553.{suffix}</Version>'))
        options = ['-c', 'Release', '-m:1', '--disable-build-servers',
                   '-p:RepositoryCommit=' + ref, f'-p:InvariantsVersion=1.3.0-local.553.{suffix}']
        run('build', 'src/StructuralView.Editing', *options, cwd=work / sv)
        for project in ['Immutive.Invariants', 'StructuralView', 'StructuralView.Validation', 'StructuralView.Editing']:
            run('pack', 'src/' + project, '--no-build', '-o', feed, *options, cwd=work / sv)
        if not args.baseline:
            archive(PREFIX, 'docs/experiments/prefix-index', work)
            run('pack', 'src', '-c', 'Release', '-o', feed, '-m:1', cwd=work / 'docs/experiments/prefix-index')


if __name__ == '__main__':
    main()
