"""Read-only gh api calls for #223. First pin the run metadata, then retain the original ZIPs."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import re
import subprocess
import sys
from zipfile import BadZipFile

REPO = 'Immutive/Immutive'
API = f'repos/{REPO}/actions'
WORKFLOW = '.github/workflows/release-route.yml'
JOBS = ('vc-consumers / verify', 'vc-consumers / framework / windows', 'vc-consumers / compare')


def gh(endpoint):
    return subprocess.check_output(['gh','api','--hostname','github.com','--method','GET',f'{API}/{endpoint}'])


def metadata(run, commit):
    base = f'runs/{run}'
    def get(suffix):
        return json.loads(gh(base + suffix), object_pairs_hook=route.unique)
    def rows(key):
        data = get(f'/{key}?per_page=100')
        require(data['total_count'] == len(data[key]), f'Incomplete {key} listing')
        return data[key]
    info = get('')
    require(info['repository']['full_name'] == REPO and info['id'] == run and info['head_sha'] == commit
            and info['path'] == WORKFLOW and info['head_branch'] == 'main'
            and info['event'] == 'workflow_dispatch' and info['status'] == 'completed'
            and info['conclusion'] == 'success' and info['run_attempt'] == 1,
            'Expected successful first-attempt main release for the pinned commit')
    jobs = []
    all_jobs = rows('jobs')
    for name in (*JOBS, 'publish'):
        job, = [j for j in all_jobs if j['name'] == name]
        require(job['run_id'] == run and job['run_attempt'] == 1 and job['head_sha'] == commit
                and job['status'] == 'completed' and job['conclusion'] == 'success', f'Wrong job: {name}')
        if name in JOBS:
            jobs.append(dict(id=job['id'], name=name, attempt=job['run_attempt'], conclusion=job['conclusion']))
    items = []
    all_archives = rows('artifacts')
    for name in (vc_evidence.LINUX, vc_evidence.WINDOWS):
        entry, = [a for a in all_archives if a['name'] == name]
        require(entry['expired'] is False and entry['workflow_run']['id'] == run
                and entry['workflow_run']['head_sha'] == commit and re.fullmatch(r'sha256:[a-f0-9]{64}', entry['digest']),
                f'Unavailable artifact or missing provenance: {name}')
        items.append(dict(id=entry['id'], name=name, digest=entry['digest']))
    data = dict(repo=REPO, id=run, sha=commit, workflow=WORKFLOW, event=info['event'], attempt=info['run_attempt'],
                conclusion=info['conclusion'], jobs=jobs, artifacts=items)
    return (json.dumps(data, indent=2) + '\n').encode()


def main():
    global vc_evidence, route, require
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('mode', choices=['metadata','archives'])
    parser.add_argument('--repo', type=Path, required=True)
    parser.add_argument('--out', type=Path, required=True)
    parser.add_argument('--run', type=int, required=True)
    parser.add_argument('--commit', required=True)
    parser.add_argument('--source-sha256')
    args = parser.parse_args()
    sys.path.insert(0, str(args.repo.resolve()))
    from eng import vc_evidence, route
    require = route.require
    try:
        require(args.run > 0 and re.fullmatch(route.SHA, args.commit), 'Specify the release run and full commit')
        path = args.out / 'run.json'
        if args.mode == 'metadata':
            require(not args.source_sha256, 'Use --source-sha256 with archives only')
            data = metadata(args.run, args.commit)
            args.out.mkdir(parents=True, exist_ok=False)
            with path.open('xb') as f:
                f.write(data)
            pin = sha256(data).hexdigest()
            vc_evidence.source_record(path, pin, args.run, args.commit)
            print(f'{pin}  {path}')
            return
        require(args.source_sha256 and not path.is_symlink(), 'Provide the digest independently saved at metadata retrieval')
        _, items = vc_evidence.source_record(path, args.source_sha256, args.run, args.commit)
        require(sha256(metadata(args.run, args.commit)).hexdigest() == args.source_sha256,
                'Current Actions records differ from the saved run')
        for name, label in ((vc_evidence.LINUX,'linux'), (vc_evidence.WINDOWS,'windows')):
            archive = items[name]
            dest = args.out / (label + '.zip')
            if not dest.exists():
                payload = gh(f"artifacts/{archive['id']}/zip")
                require('sha256:' + sha256(payload).hexdigest() == archive['digest'], 'Original archive digest mismatch')
                with dest.open('xb') as output:
                    output.write(payload)
            require(not dest.is_symlink(), 'Expected original ZIP file')
            with vc_evidence.archive(dest, archive):
                print(f"{archive['digest']}  {dest}")
    except (ValueError, KeyError, OSError, TypeError, BadZipFile, subprocess.CalledProcessError) as exc:
        parser.error(str(exc))


if __name__ == '__main__':
    main()
