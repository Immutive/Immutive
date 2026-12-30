"""Exercise same-version attribution and refusal paths offline. Only scratch copies are touched."""
import argparse
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import shutil

import classify as c

p = argparse.ArgumentParser(description=__doc__)
for name in ('repo','bundle','local'):
    p.add_argument('--'+name, type=Path, required=True)
for name in ('version','commit','manifest-sha256'):
    p.add_argument('--'+name, required=True)
a = p.parse_args()
c.readers(a.repo)


def refuses(action, expected):
    try:
        action()
    except ValueError as err:
        if expected not in str(err):
            raise
        print('Refused', expected)
        return
    raise AssertionError('Unexpected success')


package, record = c.target(a)
identity = record['package']
local = c.local(a.local, identity)
assert local['identity']['version'] == a.version and local['status'] == 'separate-build'
assert 'package_sha256' in local['mismatch'] and local['source_only']['source_job_tests'] > 0
assert record['publication_verified'] is False and record['measurements']['metrics'] == []
print('PASS same version, distinct bytes',local['mismatch'])
same = c.local(a.local, local['identity'])
assert same['status'] == 'same-bytes-local' and not same['mismatch']
altered = dict(local['identity'], package_sha256='0'*64)
assert c.local(a.local, altered)['mismatch'] == ['package_sha256']
print('PASS same commit with differing digest still excluded')
for name in ('run','source','source_sha256','linux','windows'):
    setattr(a,name,None)
assert c.actions(a,package)['status'] == 'unverified'
a.run = 1
refuses(lambda:c.actions(a,package),'Incomplete original run inputs')
a.manifest_sha256 = '0'*64
refuses(lambda:c.target(a),'Manifest differs from the workflow digest')
with TemporaryDirectory() as tmp:
    work = Path(tmp)
    verification = c.read(a.local / 'verification.json')
    for file in [a.local / 'coverage-summary.json', *a.local.glob('*.nupkg')]:
        shutil.copyfile(file,work/file.name)
    run = Path(verification['test_results'].removeprefix('artifacts/')).parent
    shutil.copytree(a.local/run, work/run)
    def inject(row):
        (work/'verification.json').write_text(json.dumps(row),encoding='utf-8')
        return lambda:c.local(work,identity)
    refuses(inject(dict(verification,mode='check')), 'Incomplete local full validation')
    refuses(inject(dict(verification,working_tree_dirty=True)), 'Incomplete local full validation')
    refuses(inject(dict(verification,package_sha256=identity['package_sha256'])), 'Local package does not match')
    counters = dict(verification['tests'],total='0')
    refuses(inject(dict(verification,tests=counters)), 'TRX summary differs')
    summary = c.read(work/'coverage-summary.json')
    summary['components']['analyzer']['handwritten']['lines']['covered'] = 0
    (work/'coverage-summary.json').write_text(json.dumps(summary),encoding='utf-8')
    refuses(inject(verification), 'Coverage summary differs')
print('PASS source test and coverage checks, no build, publication or remote operations')
