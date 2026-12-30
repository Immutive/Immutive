"""Generate local variants of previously checked, pinned sources in a scratch build."""
import difflib
from pathlib import Path
import shutil

lab = Path(__file__).resolve().parent
src = Path('src')
src.mkdir()
for name in ('AverageOnly.cs', 'Program.cs'):
    shutil.copy(lab / name, src)
shutil.copy(lab / 'Lab.csproj.in', src / 'Lab.csproj')

def lines(name):
    return Path(name + '.cs').read_text(encoding='utf-8-sig').splitlines(keepends=True)

def write(name, data):
    (src / (name + '.cs')).write_text(''.join(data))

def diff(app, variant, before, after):
    changes = list(difflib.unified_diff(before, ''.join(after).splitlines(keepends=True), n=0))[2:]
    print(app, variant, sum(x.startswith('+') for x in changes),
          sum(x.startswith('-') for x in changes), sep=',')

print('app,variant,insert,delete')
for file in Path('.').glob('*.cs'):
    if file.stem not in ('PublisherDiagnostics', 'ForecastReadingsMovingAverage', 'Extensions'):
        shutil.copy(file, src)

# Limit the Blazor extensions class to the date iterator and money display.
ext = lines('Extensions')
write('Extensions', ['namespace Energy.App.Standalone.Extensions;\npublic static class Extensions\n{\n',
                     *ext[232:243], *ext[260:264], '}\n'])

for variant in ['Current', 'Integer', 'Real', 'Both', 'Manual']:
    name = 'PublisherDiagnostics'
    before = lines(name)
    data = before.copy()
    include_real = variant in ('Real', 'Both', 'Manual')
    include_int = variant in ('Integer', 'Both', 'Manual')
    for include, declaration, getter, update, window, field, result, arg in [
        (include_real, 16, 71, 135, 'DoubleWindow', '_latencies', '_ms', 'double'),
        (include_int, 17, 82, 138, 'Int32Window', '_notifications', '_countMean', 'int'),
    ]:
        if not include:
            continue
        wtype = f'AverageOnly<{arg}>' if variant == 'Manual' else 'Immutive.RollingStatistics.' + window
        read = '' if variant == 'Manual' else '.Mean'
        data[declaration-1] = (f'        private readonly {wtype} {field} = new(AverageOver);\n'
                               f'        private double {result};\n')
        data[getter-1] = f'                    return {result};\n'
        prior = data[update-1]
        indent = prior[:len(prior)-len(prior.lstrip())]
        value = prior.split(', ')[1].split(')')[0]
        data[update-1] = f'{indent}{result} = {field}.Push({value}){read};\n'
    if include_real and include_int:
        del data[162:171]  # Remove now-unused queue helper.
        del data[3:5]      # Remove now-unused imports.
    diff('diagnostics', variant, before, data)
    # Only the type name is changed to allow side by side compilation.
    write(name + variant, ['// Modified locally for a comparison. See ../opc.LICENSE.\n',
                           ''.join(data).replace(name, name + variant)])

for variant in ['Current', 'Real', 'Manual']:
    name = 'ForecastReadingsMovingAverage'
    before = lines(name)
    data = before.copy()
    if variant != 'Current':
        wtype = 'AverageOnly<double>' if variant == 'Manual' else 'Immutive.RollingStatistics.DoubleWindow'
        read = '' if variant == 'Manual' else '.Mean'
        data[6] = ''
        data[72] = (f'        var window = new {wtype}(hhWindowSize);\n'
                    '        double mean = 0;\n'
                    f'        foreach (double x in firstWindowReadings) mean = window.Push(x){read};\n')
        data[78] = data[78].replace('movingStats.Mean', 'mean')
        data[85] = data[85].replace('movingStats.Push', 'mean = window.Push').replace(';', read + ';')
    diff('energy', variant, before, data)
    # The compiler erases the call in the timed build. No changes to the daily path.
    data[78] += '            Program.Capture(movingAverage);\n'
    text = ''.join(data).replace(' ' + name, ' ' + name + variant)
    write(name + variant, ['// Modified locally for a comparison. See ../energy.LICENSE.\n', text])

template = (lab / 'Replay.cs.in').read_text()
write('Replay', [template.replace('VARIANT', name)
                 for name in ('Current', 'Integer', 'Real', 'Both', 'Manual')])
