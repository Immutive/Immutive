from collections import Counter, defaultdict
import csv, sys
def read(path):
    with open(path, encoding="utf-8", newline="") as rows:
        yield from csv.DictReader(rows, delimiter="\t")
questions = defaultdict(list)
positions = {}
for row in read(sys.argv[1]):
    image = row["image"]
    site = (image, row["caller"], row["offset"])
    value = (row["kind"], row["operand"], row["family"], row["form"], row["opcode"])
    assert positions.setdefault(site, value) == value
    questions[image,row["root"]].append(site)
if len(sys.argv) > 2:
    expected = {(row["image"], row["token"]) for row in read(sys.argv[2])
                if row["limit"] == "2000" and row["flat-write-reason"] == "gap"}
    assert len(expected) == 22183 and expected == questions.keys()
    print("Matched all 22183 roots against --storage-demand")
assert len(questions) == 22183
def group(sites):
    return "".join(sorted({positions[x][2] for x in sites}))
for name in sorted({k[0] for k in questions} | {"*"}):
    entries = [v for k,v in questions.items() if name in ("*", k[0])]
    freq = Counter(p for q in entries for p in q)
    families = Counter(group(q) for q in entries)
    sizes = Counter(len(q) for q in entries)
    # Counterfactual only. Even one operand can have different dynamic targets.
    single = sum(len({(positions[p][0],positions[p][1],positions[p][4]) for p in q})==1 for q in entries)
    print(name, len(entries), freq.total(), len(freq), sizes[1], single, *(families[f] for f in "LVXO"),
          sum(n for k,n in families.items() if len(k)>1))
    if name == "*":
        print("all combinations", families)
        for family in "LVXO":
            keys = [p for p in freq if positions[p][2]==family]
            print(family, "positions", len(keys), "uses", sum(freq[p] for p in keys),
                  "questions", sum(n for k,n in families.items() if family in k),
                  "sole site", sum(len(q)==1 and group(q)==family for q in entries),
                  "forms", Counter(positions[p][3] for p in keys))
        print("shared", sum(n>1 for n in freq.values()), "max uses", max(freq.values()))
        print("most frequent", [(k,n,sum(q==[k] for q in entries)) for k,n in freq.most_common(4)])
        print("single position cases served", Counter(q[0] for q in entries if len(q)==1).most_common(4))
singletons = [q[0] for q in questions.values() if len(q)==1]
for family in "LVXO":
    singles = [k for k in singletons if positions[k][2]==family]
    print("single", family, "distinct sites", len(set(singles)),
          "by form & opcode", Counter(positions[k][3:] for k in singles))
print("one owner with local generic type and call/newobj",
      Counter(k[0] for k in singletons if positions[k][2:4]==("L","MemberRef.TypeSpec.TypeDef")
              and positions[k][4] in ("Call","Newobj")))
print("one MethodSpec.MethodDef direct",
      Counter(k[0] for k in singletons if positions[k][2:4]==("L","MethodSpec.MethodDef")))
