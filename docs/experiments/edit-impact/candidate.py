"""Cross-check #543 in an independent copy, retaining the main proofs for the identical app sources."""
import subprocess,sys,shutil
from pathlib import Path
from setup import source,here
rev='0496d6f8a06399b779c09ac0e1ff8aff3daf0b9deae1443f93a0c20667b2c956'
d=Path(sys.argv[1]).resolve()
base=d/'candidate'
base.mkdir()
with subprocess.Popen(['git','archive',rev,'examples','design','products'],cwd=source,stdout=subprocess.PIPE) as git:
    subprocess.run(['tar','-x','-C',base],stdin=git.stdout,check=True)
    if git.wait(): raise RuntimeError('Fetch #543 at the recorded SHA')
for name in ['examples','products/Immutability/src','products/Purity/src','products/StructuralView/src/StructuralView.Editing']:
    subprocess.run(['git','diff','--exit-code',rev,'HEAD','--',name],cwd=source,check=True)
(base/'.trial-536').write_text(str(source))
subprocess.run([sys.executable,'-B',here/'bridge.py',base],check=True)
