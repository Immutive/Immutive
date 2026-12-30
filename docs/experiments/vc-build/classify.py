"""#223 offline PoC. Compare one pinned release bundle with independent local and Actions inputs."""
import argparse
from hashlib import sha256
from io import BytesIO
import json
from pathlib import Path
import re
import sys
from tempfile import TemporaryDirectory
from xml.etree.ElementTree import ParseError
from zipfile import BadZipFile, ZipFile

# Pass a checkout containing the reviewed readers, not code supplied by an input.
def readers(repo):
    global assess, route, release_route, vc_evidence, vc_coverage, vc_hashes, vc_parity, probe, require
    sys.path.insert(0, str(repo.resolve()))
    from assurance import assess
    from eng import route, release_route, vc_evidence, vc_coverage, vc_hashes, vc_parity
    from products.ValueCollections.eng.quality import probe
    require = route.require


def read(path):
    require(path.is_file() and not path.is_symlink(), 'Missing or linked input')
    return json.loads(path.read_bytes(), object_pairs_hook=route.unique)


def target(args):
    folder, revision, version = args.bundle, args.commit, args.version
    release_route.verify(folder, args.manifest_sha256, route.VC, version, 'github-release', revision, [])
    manifest = assess.pinned(folder / 'release.json', args.manifest_sha256)
    name = vc_hashes.PACKAGE
    package = folder / 'packages' / f'{name}.{version}.nupkg'
    inventory = folder / 'quality' / (name + '.json')
    # Fixed #235 inventory rules. Expected hashes are from the externally pinned
    # manifest, never from the inventory or package being evaluated.
    rules = dict(schema=1, kind='candidate-v1', package=name, version=version, commit=revision,
                 stage='candidate', package_sha256=manifest['sha256'][package.name],
                 source_sha256=manifest['quality'][inventory.name], profile='inventory-v1',
                 revision='r1', required_checks=['package_identity','assemblies_present','dependency_scope'],
                 metrics={}, history_sha256=None, reproduce='Read the pinned candidate inventory and nupkg.')
    with TemporaryDirectory() as work:
        path = Path(work) / 'rules.json'
        encoded = json.dumps(rules, sort_keys=True).encode()
        path.write_bytes(encoded)
        checked = assess.assess(path, sha256(encoded).hexdigest(), inventory, package)
    require(checked['comparison'] is None, 'Unexpected inventory measurements')
    return package, checked['evidence']


def source_summary(count, coverage):
    hand = {name: coverage['components'][name]['handwritten'] for name in ('runtime','analyzer')}
    return dict(source_job_tests=count, report_sha256=coverage['report_sha256'],
                framework=coverage['measurement']['target_framework'], handwritten=hand)


def local(folder, expected):
    row = read(folder / 'verification.json')
    require(row['mode'] == 'full' and row['status'] == 'passed' and row['working_tree_dirty'] is False
            and row['source_link'] == row['commit'] and row['package'] == vc_hashes.PACKAGE
            and {'test','coverage','package assets','Source Link','package consumer'} <= set(row['steps'])
            and len({'pack','release package'}.intersection(row['steps'])) == 1, 'Incomplete local full validation')
    contents = vc_hashes.collect(folder, 'linux', row['commit'])
    vc_hashes.validate(contents, 'linux')
    require(contents['version'] == row['version'] and contents['hashes']['package'] == row['package_sha256'],
            'Local package does not match verification')
    keys = ('package','version','commit','package_sha256')
    identity = {k: row[k] for k in keys}
    mismatch = [k for k in keys if expected[k] != identity[k]]
    # Adapt the one run named by validate.py to the existing TRX and coverage
    # readers in memory. This is local input, never an original Actions ZIP.
    pattern = r'test-results/run-[\w-]+/tests\.trx'
    trx_path = row['test_results'].removeprefix('artifacts/')
    require(re.fullmatch(pattern, trx_path), 'Unexpected local TRX path')
    trx = folder / trx_path
    require(not trx.parent.is_symlink() and not trx.parent.parent.is_symlink(), 'Linked run directory')
    with ZipFile(BytesIO(), 'w') as archive:
        for path in [trx, *trx.parent.rglob('coverage.cobertura.xml')]:
            require(path.is_file() and path.resolve() == path.absolute(), 'Missing or linked TRX/XML')
            archive.writestr(path.relative_to(folder).as_posix(), path.read_bytes())
        count, xml = vc_evidence.count(archive, row['test_results'], row['tests'], pattern)
        coverage = vc_coverage.verify(archive, xml, row, read(folder / 'coverage-summary.json'))
    baseline = Path(row['api_baseline']).name if 'API baseline' in row['steps'] else None
    return dict(identity=identity, status='separate-build' if mismatch else 'same-bytes-local',
                mismatch=mismatch, source_only=source_summary(count, coverage),
                local_consumer='passed', local_baseline_name_as_recorded=baseline)


def actions(args, package):
    inputs = args.run, args.source, args.source_sha256, args.linux, args.windows
    if all(x is None for x in inputs):
        return dict(status='unverified', reason='No independently pinned first-attempt run and original OS archives')
    require(all(x is not None for x in inputs), 'Incomplete original run inputs')
    match = vc_evidence.verify(args.source, args.source_sha256, args.run, args.commit, args.version,
                               package, args.linux, args.windows, coverage=True)
    require(match['workflow'] == '.github/workflows/release-route.yml', 'Expected release-route evidence')
    _, artifacts = vc_evidence.source_record(args.source, args.source_sha256, args.run, args.commit)
    with vc_evidence.archive(args.linux, artifacts[vc_evidence.LINUX]) as archive:
        verification = vc_evidence.read(archive, 'verification.json')
        parity = vc_evidence.read(archive, 'parity.json')
        samples = vc_evidence.read(archive, 'quality-probe.json')
    require({'release package','API baseline','package consumer'} <= set(verification['steps'])
            and 'pack' not in verification['steps'] and parity['baseline'] == vc_parity.BASELINE
            and Path(verification['api_baseline']).name == vc_hashes.PACKAGE + '.1.0.0.nupkg',
            'Expected the release input and pinned 1.0.0 baseline')
    metrics = probe.summarize(samples['samples'])
    require(vc_coverage.same(metrics, samples['metrics']), 'Probe summary differs from its paired samples')
    require(match['package_sha256'] == sha256(package.read_bytes()).hexdigest(), 'Different package')
    return dict(status='matched-input', run=match['run'], attempt=match['attempt'], job_tests=match['job_tests'],
                linux_source=source_summary(match['job_tests']['linux'], match['linux_source_coverage']),
                windows_job_framework='net48', recorded_consumers='net10.0', baseline='1.0.0',
                recorded_trim_aot=['linux-x64','win-x64'], array_copy_metrics=metrics)


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--repo', type=Path, required=True)
    p.add_argument('--bundle', type=Path, required=True)
    for option in ('version','commit','manifest-sha256'):
        p.add_argument('--' + option, required=True)
    p.add_argument('--local', type=Path, action='append', default=[])
    p.add_argument('--experiment', type=Path, action='append', default=[])
    p.add_argument('--run', type=int)
    p.add_argument('--source-sha256')
    for option in ('source','linux','windows'):
        p.add_argument('--' + option, type=Path)
    args = p.parse_args()
    readers(args.repo)
    try:
        package, inventory = target(args)
        expected = inventory['package']
        local_rows = [local(folder, expected) for folder in args.local]
        matched = actions(args, package)
        require(sha256(package.read_bytes()).hexdigest() == expected['package_sha256'], 'Package changed')
        excluded = [dict(file=path.name, sha256=sha256(path.read_bytes()).hexdigest(),
                         reason='Development experiment outside the pinned release job') for path in args.experiment]
        print(json.dumps(dict(target=expected, manifest_sha256=args.manifest_sha256,
                              inventory=inventory['evaluations'], release_job=matched, local_only=local_rows,
                              excluded=excluded, publication_verified=False), indent=2, allow_nan=False))
    except (ValueError, KeyError, TypeError, OSError, BadZipFile, ParseError, AttributeError) as exc:
        p.error(str(exc))


if __name__ == '__main__':
    main()
