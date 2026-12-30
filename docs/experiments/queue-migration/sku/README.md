# A single hit can be the wrong item

[日本語](README.ja.md) · [Results](result.txt) · [#467](https://github.com/Immutive/Immutive/issues/467)

## Results

Of 864 catalog queries with known item numbers and subtotals, 136 failed before the fix and none failed afterwards. In 44 cases both versions had hits. In 36 of these both returned a single item with different IDs. Eight queries went from multiple results to one. The first report conflated presence with count. We added the total count to the replay to check this distinction. Sampling 963 inputs to the unchanged Allocation type found no differences. Eleven of 36 separate controls changed under custom signs, including #p120 when the positive sign was p. Search does not promise to accept arbitrary local signs as product codes.

## Reproduction

Run `python3 run.py` and `python3 summarize.py` here with the commits named in the script, Python 3.12, .NET SDK 11.0.101 and the SQLite dependencies. The [driver](Search.cs) derives expected subtotals from direct item lookup and a known reservation. The finite sample assumes that lookup is correct and excludes browser behavior.
