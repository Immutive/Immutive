"""Summarize a verified package comparison, preserving individual reasons and independent populations."""
import csv
from itertools import permutations
import json
from pathlib import Path
import re
from statistics import median
import sys

root = Path(__file__).resolve().parent
folder = Path(sys.argv[1])
def read(name):
    return json.loads((folder / (name + ".json")).read_bytes())
q = read("quality")
b = read("baseline-census")
c = read("census")
perf = read("performance")
if q["version"] != "1.0.0-rc.1" or q["baseline"]["version"] != "1.0.0-beta.9":
    raise ValueError("Unexpected versions")
if b["SourceTextSha256"] != c["SourceTextSha256"] or b["Total"] != c["Total"]:
    raise ValueError("Changed input")
if q["package_sha256"] != perf["versions"]["package"]["package_sha256"] or q["baseline"]["package_sha256"] != perf["versions"]["baseline"]["package_sha256"]:
    raise ValueError("Changed packages")

def index(report):
    result = {tuple(method[k] for k in ("Project", "File", "Line", "Column", "Method")): method
              for method in report["Methods"]}
    if len(result) != report["Total"]:
        raise ValueError("Missing census item")
    return result

before = index(b)
after = index(c)
if before.keys() != after.keys():
    raise ValueError("Changed method population")
diff = [{"before": before[k], "after": after[k]} for k in before if any(before[k][field] != after[k][field] for field in ("Diagnostic", "Reason", "SignatureDetail", "Message"))]
assert all(m["Diagnostic"] in {"clean","PURE001","PURE002","PURE003"} for m in list(before.values()) + list(after.values()))
assert all(sum(m["Diagnostic"] == "PURE003" for m in inputs.values()) == report["Unknown"]
           for inputs, report in ((before, b), (after, c)))
stats = dict(commit=q["commit"],package=q["package_sha256"],baseline=q["baseline"]["package_sha256"],
             source=c["SourceTextSha256"], total=c["Total"], unknown_before=b["Unknown"], unknown_after=c["Unknown"],
             changes=diff, declaration_blockers=c["DeclarationBlockers"], multiple_blockers=c["MultipleBlockers"], controls=q["field"], coverage=q["coverage"], per_runtime={})
for tfm in ["net10.0", "net11.0"]:
    log = (folder / (tfm + ".log")).read_text()
    if "PASS Purity split property edits" not in log or "PASS Purity cancellation and retry" not in log:
        raise ValueError(tfm)
    stats["per_runtime"][tfm] = sum(map(int, re.findall(r"\((\d+) cases\)", log)))
(root / 'census-summary.json').write_text(json.dumps(stats,indent=2,ensure_ascii=False)+"\n")
with (root / 'methods.csv').open("w",encoding="utf-8-sig",newline="") as stream:
    out = csv.writer(stream, lineterminator="\n")
    out.writerow(["Project","File","Line","Column","Method","ReturnType","beta.9","rc.1","PriorReason","Reason","Message","Blockers"])
    for key in sorted(before):
        m=after[key]
        out.writerow([*key,m["Result"],before[key]["Diagnostic"],m["Diagnostic"],before[key]["Reason"],m["Reason"],m["Message"],"|".join(m["Blockers"] or [])])

arms = ("control","baseline","package")
lines = ["# 未導入、beta.9、rc.1 の比較", "",
         "同じ構成の再ビルドを全 6 順列で実行した。時間は秒。初回は復元後の 1 回を別に記す。差は各組の比の中央値。ピーク RSS は各ビルドの最大常駐メモリ。", "",
         "| 呼び出し元 | 版 | 初回 | 再ビルド | 未導入比 | beta.9 比 | CPU 秒 | RSS MiB |",
         "| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |"]
for wk in perf["workloads"]:
    summary = wk["summary"]
    if sorted(tuple(x["order"]) for x in wk["samples"]) != sorted(permutations(arms)):
        raise ValueError("Unbalanced build order")
    for arm, tag in zip(arms,["未導入","beta.9","rc.1"]):
        def ratio(denominator):
            if arm == denominator:
                return "基準"
            r=median(x[arm]["elapsed_ns"]/x[denominator]["elapsed_ns"] for x in wk["samples"])
            return f"{(r-1)*100:+.2f}%"
        lines.append("| %s | %s | %.3f | %.3f | %s | %s | %.3f | %.1f |" % (
            wk['callers'] or "LegacyOrders",tag,wk["initial_build"][arm]["elapsed_ns"]/1e9,
            summary["elapsed_ns"][arm]["median"]/1e9,ratio("control"),ratio("baseline"),
            summary["cpu_ns"][arm]["median"]/1e9,summary["max_rss_kib"][arm]["median"]/1024))
lines += ["", "受注例ではすべての条件で Immutability 1.1.0 の同一 DLL を使用した。既定の属性を両版の Purity が認識する条件にそろえた。", ""]
(root / "builds.ja.md").write_text("\n".join(lines), encoding="utf-8")
print(stats['total'],stats['unknown_after'],len(diff),stats['coverage'],stats['per_runtime'])
print("\n".join(lines[6:15]))

edit_lines=['# Roslyn の文書診断と全体診断','',
      '最初に対象の文書を診断し、その後に全体の診断を取得した。初回は1回。編集の列は各条件の中央値で、時間はミリ秒、割り当ては KiB。ビルドの経過時間や IDE の応答時間とは異なる。','',
      '| 呼び出し元 | 版 | 初回文書 | 初回全体 | 編集文書 | 編集全体 | 編集文書の割り当て | 編集全体の割り当て |',
      '| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: |']
for wk in perf["workloads"]:
    for arm,version in [('baseline','beta.9'),('package','rc.1')]:
        doc=wk['roslyn'][arm]
        edits=doc['edits']
        times=['document_ms','subsequent_build_ms']
        values=[doc['initial'][k] for k in times]+[median(e[k] for e in edits) for k in times]
        values+=[median(e[k] for e in edits)/1024 for k in ['document_allocated_bytes','subsequent_build_allocated_bytes']]
        edit_lines.append('| %s | %s | %s |' % (wk['callers'] or 'LegacyOrders',version,' | '.join(f'{v:.2f}' for v in values)))
(root/'editing.ja.md').write_text('\n'.join(edit_lines)+'\n')
print('\n'.join(edit_lines[-6:]))
