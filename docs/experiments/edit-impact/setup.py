"""Create non-overlapping disposable copies. All used paths are outside the application checkout."""
from pathlib import Path
import subprocess,sys,shutil

here = Path(__file__).resolve().parent
source = here.parents[2]
old = 'c90cbcbdc0f1307787da4ec457903602adf9c058f2cf7c9b48b5951b0626389f'
if __name__ == '__main__':
    d=Path(sys.argv[1]).resolve()
    if d==source or source in d.parents: raise ValueError('Use an external scratch directory')
    d.mkdir(exist_ok=True)
    with subprocess.Popen(['git','archive',old+':docs/experiments/rule-recheck'],cwd=source,stdout=subprocess.PIPE) as git:
        (d/'prev').mkdir()
        subprocess.run(['tar','-x','-C',d/'prev'],stdin=git.stdout,check=True)
        if git.wait(): raise RuntimeError('Missing #536 commit')
    sys.path.insert(0,str(d/'prev'))
    import build
    for label in ('original','trial'):
        build.stage(source,d/label)
