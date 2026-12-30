"""Local tests of the download plumbing. gh never runs, all responses are synthetic."""
import contextlib
from copy import deepcopy
from hashlib import sha256
from io import BytesIO, StringIO
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
from unittest.mock import patch
from zipfile import ZipFile

import acquire as a

repo = Path(sys.argv[1]).resolve()
sys.path.insert(0, str(repo))
from eng import route, vc_evidence

a.vc_evidence, a.route, a.require = vc_evidence, route, route.require
commit = 'c' * 64
run = 578
responses = {'runs/578': dict(repository=dict(full_name=a.REPO), id=run, head_sha=commit,
                               path=a.WORKFLOW, head_branch='main', event='workflow_dispatch',
                               status='completed', conclusion='success', run_attempt=1)}
jobs = [dict(id=i+1, name=name, run_id=run, run_attempt=1, head_sha=commit, status='completed', conclusion='success')
        for i, name in enumerate((*a.JOBS, 'publish'))]
responses['runs/578/jobs?per_page=100'] = dict(total_count=len(jobs), jobs=jobs)
files = []
for ident, name in enumerate((vc_evidence.LINUX,vc_evidence.WINDOWS), 10):
    stream = BytesIO()
    with ZipFile(stream,'w') as z:
        z.writestr('test-only.txt', name)
    raw = stream.getvalue()
    responses[f'artifacts/{ident}/zip'] = raw
    files.append(dict(id=ident, name=name, expired=False, workflow_run=dict(id=run,head_sha=commit),
                      digest='sha256:'+sha256(raw).hexdigest()))
responses['runs/578/artifacts?per_page=100'] = dict(total_count=2, artifacts=files)


def fake_get(argv):
    assert argv[:6] == ['gh','api','--hostname','github.com','--method','GET']
    value = responses[argv[6].removeprefix(a.API + '/')]
    return value if isinstance(value,bytes) else json.dumps(value).encode()


def call(args, fails=False):
    with patch.object(sys,'argv',['acquire.py',*args]), contextlib.redirect_stdout(StringIO()) as out, \
            contextlib.redirect_stderr(StringIO()) as errors:
        try:
            a.main()
        except SystemExit as exc:
            if not fails or exc.code != 2:
                raise AssertionError(errors.getvalue()) from exc
            return errors.getvalue().split('error: ')[-1].strip()
    if fails:
        raise AssertionError('Unexpected success')
    return out.getvalue()


with TemporaryDirectory() as temp, patch.object(a.subprocess, 'check_output', fake_get):
    path = Path(temp)/'sample'
    argv = ['--repo',str(repo),'--out',str(path),'--run',str(run),'--commit',commit]
    pin = call(['metadata',*argv]).split()[0]
    assert sha256((path/'run.json').read_bytes()).hexdigest() == pin
    args = ['archives',*argv,'--source-sha256',pin]
    saved = deepcopy(responses)
    for reason, row, key, value in [
        ('attempt',responses['runs/578'],'run_attempt',2),
        ('mismatched commit',responses['runs/578'],'head_sha','b'*64),
        ('job failure',jobs[1],'conclusion','failure'),
        ('partial API page',responses['runs/578/jobs?per_page=100'],'total_count',101),
        ('other run',files[0]['workflow_run'],'id',99),
        ('expired ZIP',files[1],'expired',True),
        ('changed ID',files[1],'id',999),
        ('damaged ZIP',responses,'artifacts/10/zip',b'not valid zip')]:
        old = row[key]
        row[key] = value
        print('Refused',reason,call(args,True))
        row[key] = old
        assert not (path/'linux.zip').exists()
    assert responses == saved
    result = call(args)
    assert call(args) == result
    assert all((path/name).read_bytes() == responses[f'artifacts/{n}/zip']
               for name,n in [('linux.zip',10),('windows.zip',11)])
    print('PASS two original synthetic ZIPs and safe repeat')
