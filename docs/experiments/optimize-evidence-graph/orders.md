```mermaid
graph LR
    n0["Line.Units"]
    n1["Program.Main(string［］)"]
    n2["Program.Total(System.Collections.Immutable.ImmutableList＜Line＞)"]
    n3["Show(string)"]
    n4["System.Collections.Generic.IEnumerable＜Line＞.Sum"]
    n5["System.Collections.Immutable.ImmutableList.CreateRange"]
    n6["System.Collections.Immutable.ImmutableList＜Line＞.AsEnumerable"]
    n7["System.Collections.Immutable.ImmutableList＜Line＞.RemoveAt"]
    n8["System.Collections.Immutable.ImmutableList＜Line＞.RemoveAt via Immutive.Optimize.Generated.Edit3"]
    n9["System.Collections.Immutable.ImmutableList＜Line＞.SetItem"]
    n10["System.Collections.Immutable.ImmutableList＜Line＞.SetItem via Immutive.Optimize.Generated.Edit2"]
    n11["System.Collections.Immutable.ImmutableList＜Line＞.Sum"]
    n12["System.Collections.Immutable.ImmutableList＜Line＞.Sum via Immutive.Optimize.Generated.Query1"]
    n13["System.Linq.Enumerable.Repeat"]
    n1 -->|call| n3
    n1 -->|use| n5
    n1 -->|use| n7
    n1 -->|intercept| n8
    n1 -->|use| n9
    n1 -->|intercept| n10
    n1 -->|use| n13
    n2 -->|read| n0
    n2 -->|use| n11
    n2 -->|intercept| n12
    n3 -->|read| n0
    n3 -->|call| n2
    n3 -->|use| n4
    n3 -->|use| n6
```
