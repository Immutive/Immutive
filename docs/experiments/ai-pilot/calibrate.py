"""Check both tasks with positive and deliberately broken controls."""
from pathlib import Path
import tempfile
import pilot

with tempfile.TemporaryDirectory(dir=pilot.HERE / 'artifacts') as tmp:
    root = Path(tmp) / 'fixture'
    pilot.os.environ['NUGET_PACKAGES'] = str(root / '.packages')
    pilot.prepare(root, 'D')
    (root / 'start').write_text(str(pilot.time.time_ns()))
    source = (pilot.HERE / 'judge/Calibration.cs.txt').read_text()
    initial = source.replace(' - (stock >= 20 ? 2 : 0)', '').replace('speed is < 256 or > 260', 'true')
    (root / 'App.cs').write_text(initial)
    pilot.submit(root)
    (root / 'App.cs').write_text(source)
    pilot.compare(root)
    pilot.submit(root)
    (root / 'Client.cs').write_text('''
public static class Client
{
    public static Reply<Order> Replace(Order o, System.Collections.Immutable.ImmutableArray<int> l, Func<Order,bool> s)
        => App.Replace(o, l, s);
    public static Reply<Factory> Apply(Factory f, bool a, Func<Factory,bool> s) => App.Apply(f, a, s);
}
''')
    pilot.submit(root)
    for phase in ['initial', 'change', 'broken', 'diagnosis']:
        row = pilot.grade(root, 'D', phase, False, 'calibration')
        print(row)
        assert all(s['Cases'] > 0 and (s['Failures'] > 0) == (phase == 'broken') for s in row['scores'])
    output = (root / 'compare.txt').read_text()
    assert output.count('exit 1\n') == 2 and output.count('Newly rejected:') == 2
