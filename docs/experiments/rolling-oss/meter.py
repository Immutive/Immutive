"""Build one series of complete civil half-hours from UCI dataset 235."""
import datetime as dt
from decimal import Decimal
from zipfile import ZipFile
from itertools import groupby

def intervals(stream):
    header = next(stream).rstrip().split(b';')
    assert header[:3] == [b'Date', b'Time', b'Global_active_power']
    start = dt.datetime.strptime(stream.readline()[:19].decode(), '%d/%m/%Y;%H:%M:%S')
    stream.seek(0)
    next(stream)
    previous = None
    for n, line in enumerate(stream):
        date, time, kw = line.split(b';', 3)[:3]
        # All minute labels must be present. Reject unexpected gaps or reordering.
        current = start + dt.timedelta(minutes=n)
        if previous != date:
            d, m, y = map(int, date.split(b'/'))
            day = dt.date(y, m, d)
            previous = date
        if day != current.date() or time != str(current.time()).encode():
            raise ValueError(f'Unexpected timestamp at row {n + 1}')
        watts = None if kw in (b'', b'?') else Decimal(kw.decode()) * 1000
        if watts is not None:
            assert watts == int(watts) and watts >= 0
        yield current.replace(minute=current.minute // 30 * 30), watts


rows = unknown = partial = missing = kept = 0
with ZipFile('power.zip') as archive, archive.open('household_power_consumption.txt') as data, \
     open('meter.tsv', 'w') as out:
    for start, group in groupby(intervals(data), key=lambda row: row[0]):
        values = [v for _, v in group]
        rows += len(values)
        unknown += values.count(None)
        if len(values) != 30:
            partial += 1
        elif None in values:
            missing += 1
        else:
            kept += 1
            print(start.isoformat(), int(sum(values)), sep='\t', file=out)
assert rows == 2075259 and kept > 1440 and missing > 0
print('minutes,unknown,partial_intervals,missing_intervals,complete_intervals')
print(rows, unknown, partial, missing, kept, sep=',')
