"""python3 report.py /tmp/trials425 /tmp/ledger425.log [--statement /tmp/trades] --out /tmp/Optimize.html"""
import argparse
import ast
import csv
import json
import re
import statistics
from pathlib import Path

cli = argparse.ArgumentParser(description=__doc__)
cli.add_argument("trials", type=Path)
cli.add_argument("ledger", type=Path)
cli.add_argument("--statement", type=Path, help="Output directory of statement/run.py")
cli.add_argument("--paired", type=Path, help="concurrent NLedger comparison")
cli.add_argument("--control", type=Path, help="concurrent NLedger plain vs plain")
cli.add_argument("--paired-statement", type=Path, help="concurrent statement timings.csv")
cli.add_argument("--out", type=Path, required=True)
args = cli.parse_args()


def samples(mode):
    with (args.trials / f"{mode}.csv").open(encoding="utf-8") as stream:
        return {(r["case"], r["phase"], r["path"]): r for r in csv.DictReader(stream)}


plain, auto, force = map(samples, ["plain", "adaptive", "force"])
sites = {}
for case, phase, path in plain:
    if path != "site":
        continue
    rows = [plain[case, phase, path], auto[case, phase, path], force[case, phase, path], plain[case, phase, "hand"]]
    if len({(r["n"], r["checksum"]) for r in rows}) != 1:
        raise ValueError(f"Inconsistent results for {case}/{phase}")
    sites.setdefault(case, {})[phase] = dict(n=int(rows[0]["n"]), rows=[
        [float(r["median_ns"]), float(r["median_bytes"])] for r in rows])

# Diagnostics are collected in separate processes, outside the paired timings.
event = re.compile(r"IMOPT [\w-]+:([\w.#]+) eligible=(\d+) skip=(\d+) use=(\d+) pass=(\d+) reset=(\d+) mode=auto(?: reason=[\w-]+)?")
diagnostics = {}
keys = {"Statement.Amount":"source", "Statement.FirstLine":"lines", "Billing.Invoice.Total":"project",
        "QuantConnect.Parse.Decimal":"nuget-decimal", "QuantConnect.Parse.Double":"nuget-double"}
log = args.trials/"adaptive.log"
if log.exists():
    for row in event.findall(log.read_text()):
        diagnostics[keys[row[0].split("#")[0]]] = row
reports = []
for line in args.ledger.read_text(encoding="utf-8").splitlines():
    if m := re.fullmatch(r"start (balance|register) n=(\d+)(?: --head (\d+))?", line):
        reports.append(dict(task=m[1], n=int(m[2]), head=int(m[3] or 0), events=[]))
    elif m := re.fullmatch(r"(balance|register) (\d+) stdout=(\d+)B sha256=([0-9a-f]{64})", line):
        reports[-1].update(size=int(m[3]), sha=m[4])
    elif m := re.fullmatch(r"(plain|package) median=([\d.]+)ms peakRSS=([\d.]+)MiB pairs\(ms,MiB\)=(.*)", line):
        times = [p[0] for p in ast.literal_eval(m[4])]
        reports[-1][m[1]] = [float(m[2]), float(m[3]), len(times)]
        if m[1]=="plain":
            baseline=times
        else:
            reports[-1]["wins"]=sum(y<x for x,y in zip(baseline,times,strict=True))
    elif m := event.fullmatch(line):
        reports[-1]["events"].append(m.groups())
if not sites or not reports or any("sha" not in r or r["plain"][2] != r["package"][2] for r in reports):
    raise ValueError("Expected completed trials and paired NLedger results")

# Switching execution order cannot cancel all drift on a shared machine.
# Show the pairwise ratios separately from the serial, per-arm medians.
def differences(a, b):
    changes = [100*(y/x-1) for x,y in zip(a,b,strict=True)]
    return [statistics.median(changes), sum(c<0 for c in changes), len(changes), min(changes), max(changes)]

for path, label in [(args.paired,"parallel"), (args.control,"control")]:
    if not path:
        continue
    for line in path.read_text().splitlines():
        if m := re.fullmatch(r"(balance|register) (\d+) stdout=(\d+)B sha256=([0-9a-f]{64})", line):
            point = next(r for r in reports if r["task"]==m[1] and r["n"]==int(m[2]) and r["sha"]==m[4])
        elif "pairs(ms,MiB)=" in line:
            samples_ms = [v[0] for v in ast.literal_eval(line.split("pairs(ms,MiB)=")[1])]
            if line.startswith("plain "):
                first = samples_ms
            else:
                point[label] = differences(first,samples_ms)

for file, key in [("pinned.txt","cpu"), ("pinned-control.txt","cpuControl")]:
    path = args.ledger.parent/file
    if not path.exists():
        continue
    lines = path.read_text().splitlines()
    cpu = [ast.literal_eval(line.split("samples=")[1]) for line in lines if "samples=" in line]
    digest = next(line.split("sha256=")[1] for line in lines if "sha256=" in line)
    next(r for r in reports if r["sha"]==digest)[key] = differences(*cpu)

statements = {}
if args.statement:
    timings = list(csv.DictReader((args.statement / "timings.csv").read_text().splitlines()))
    for dataset in ("repeat", "varied"):
        def read(suffix):
            return (args.statement / f"{dataset}.{suffix}").read_text(encoding="utf-8")

        pairs = {}
        for row in timings:
            if row["dataset"] == dataset:
                pair = pairs.setdefault(row["round"], {})
                if row["mode"] in pair:
                    raise ValueError(f"Repeated timing for {dataset}")
                pair[row["mode"]] = float(row["elapsed_ms"])
        report = read("plain.report.csv")
        if not pairs or any(set(p) != {"plain", "auto"} for p in pairs.values()) or report != read("auto.report.csv"):
            raise ValueError(f"Incomplete pairs or mismatched output in {dataset}")
        rows = list(csv.DictReader(report.splitlines()))
        statements[dataset] = dict(
            count=sum(int(x["fills"]) for x in rows), sample=rows[:3], rounds=len(pairs),
            results=[[statistics.median(p[k] for p in pairs.values()),
                      sum(p[k] < p[other] for p in pairs.values())] for k, other in (("plain", "auto"), ("auto", "plain"))],
            events=event.findall(read("auto.log")))

if args.paired_statement:
    rows = list(csv.DictReader(args.paired_statement.read_text().splitlines()))
    for dataset, point in statements.items():
        def elapsed(mode):
            return [float(r["elapsed_ms"]) for r in rows if r["mode"]==mode and r["dataset"]==dataset]
        point["parallel"] = differences(elapsed("plain"),elapsed("auto"))

cost = {}
if (args.trials/"cost.csv").is_file():
    with (args.trials/"cost.csv").open() as stream:
        for row in csv.DictReader(stream):
            cost.setdefault(row["calls"], {})[row["mode"]] = [float(row["median_us"])/1000, int(row["median_bytes"])]

html = r'''<!doctype html>
<html lang="ja"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>最適化は、いつ効くのか？ | Immutive.Optimize</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#f4f5f1;color:#1b3445;font:15px/1.7 system-ui,sans-serif;font-variant-numeric:tabular-nums}
main{max-width:920px;margin:auto;padding:26px 18px}header,.row{display:flex;align-items:center;justify-content:space-between;gap:10px;flex-wrap:wrap}
header{font-weight:750;letter-spacing:.04em;color:#086558}h1{margin:18px 0 0;font-size:clamp(24px,4vw,36px);letter-spacing:-.03em}
section{margin:22px 0;padding:23px 28px;border:1px solid #dae1db;border-radius:18px;background:white}
h2{font-size:21px;margin:0 0 10px}b{color:#096a57}small,details,footer,.meta{font-size:13px;color:#516674}
select,button{font:inherit;color:inherit;background:white;border:1px solid #bccac9;border-radius:9px;padding:8px 11px;cursor:pointer}
select{max-width:100%}button:hover,select:hover{border-color:#006557}button[aria-pressed=true]{background:#145849;color:white;border-color:#145849}
#phases{display:grid;grid-template-columns:repeat(4,1fr);gap:6px}p{margin:9px 0}code{font-size:1em;color:#0a655a;overflow-wrap:anywhere}
.summary{font-size:18px;font-weight:700;color:#006657;background:#e5f5ef;border-radius:8px;padding:10px 14px;margin:12px 0 4px}
.loss{color:#93411d;background:#fff0e4}table{width:100%;border-collapse:collapse}th,td{text-align:right;border-bottom:1px solid #e5e9e5;padding:9px 5px}
th{font-size:14px}th:first-child{text-align:left}td:nth-child(2){width:40%}i{display:block;background:#95a9b6;border-radius:3px;height:12px}
tbody tr:nth-child(2){color:#006657;font-weight:750}tr:nth-child(2) i{background:#008371}tr:nth-child(3) i{background:#a391c9}tr:nth-child(4) i{background:#5483b2}
details{border-top:1px solid #e4e8e5;padding-top:8px;margin-top:14px}summary{cursor:pointer;font-weight:700}#diag,#decisions,#sample{overflow-wrap:anywhere}footer{padding:0 5px}
@media(max-width:620px){main{padding:14px 9px}section{padding:16px 12px}#phases{grid-template-columns:1fr 1fr}h2{font-size:19px;margin:0}
button,select{font-size:14px}select{width:100%}th,td{font-size:13px;padding:8px 2px}td:nth-child(2){width:21%}.summary{font-size:16px}}
</style>
<main>
<header>Immutive.Optimize <small>0.1.0-alpha.2　/　#425</small></header>
<h1>最適化は、いつ効くのか？</h1>
<p>同じ C# をパッケージの有無で比較。下の数値はすべて .NET 10 Release の実測ログから読み込んでいます。</p>
<section>
<div class="row"><h2><b>01</b>　呼び出し 1 回のコスト</h2><select id="site" aria-label="呼び出し箇所"></select></div>
<p><code id="code"></code></p>
<div id="phases" role="group" aria-label="入力の変化">
<button data-phase="repeat">1　同じ値</button><button data-phase="cycle64">2　64 種類</button>
<button data-phase="repeat2">3　同じ値に戻る</button><button data-phase="equal64">4　同じ値・別参照</button></div>
<p id="explain"></p>
<div class="summary" id="micro" aria-live="polite"></div>
<table><thead><tr><th>方式</th><th></th><th>時間 ns/回</th><th>割当 B/回</th></tr></thead><tbody id="siteRows"></tbody></table>
<p id="method"></p><p id="siteDecision" class="meta"></p>
<p class="meta" id="sampling"></p>
<details><summary>自動で選ぶ仕組みと比較条件</summary>
<p>「通常」はパッケージなし。「自動」は対象にできる呼び出しだけを、通常の処理と候補に振り分けます。同じ呼び出しを二重に実行することはありません。「強制」は安全条件を満たす範囲で常に候補を使い、「手書き」はパッケージなしの専用実装です。</p>
<p>各スレッドで最初の 64 回は元の処理を呼びます。その後、自動では 32 回ずつ 7 組比較します。1 回あたりの短縮が 20% と 15 ns の両方を超える組が 5 組以上あれば採用。32,768 回後、または採用した数値の再利用で 32 回連続してキャッシュを外すと再判定します。入力が変わった直後には前の判断が残ります。</p>
<p>この実験は単一スレッドで段階的コンパイルを無効にしています。入力は事前に作成。割当はそのスレッドで測った値で、保持メモリや起動コストは含みません。</p>
</details></section>
<section>
<div class="row"><h2><b>02</b>　NLedger を丸ごと実行</h2><select id="task" aria-label="仕訳件数と処理"></select></div>
<p id="command"></p>
<div class="summary" id="macro" aria-live="polite"></div>
<table><thead><tr><th>方式</th><th></th><th>実時間 ms</th><th>ピーク RSS<br>MiB</th></tr></thead><tbody id="cliRows"></tbody></table>
<p id="conditions"></p><p id="sensitivity"></p>
<p class="meta">28 日に分けた合成の複式仕訳を使い、プロセス起動、読み込み、集計、出力から終了までを計測。RSS はランタイムを含むプロセスの常駐メモリです。上の単体実験とは処理も測定範囲も異なります。小さな差は実行環境によって逆転し得ます。</p>
<details><summary>出力の照合と自動判定の記録</summary><div id="diag"></div></details>
</section>
<section id="statement" hidden>
<div class="row"><h2><b>03</b>　実験用の取引日報</h2><select id="dataset" aria-label="価格の並び方"><option value="repeat">同じ価格が 25 件続く</option><option value="varied">毎回価格が変わる</option></select></div>
<p id="batch"></p>
<p>日付を読み取り、<code>QuantConnect.Parse.Decimal</code> で価格を変換し、取引番号から担当チームを取り出します。日付とチームごとに取引件数と売買代金を集計します。</p>
<div class="summary" id="total" aria-live="polite"></div>
<table><thead><tr><th>方式</th><th></th><th>実時間 ms</th><th>速かった組数</th></tr></thead><tbody id="batchRows"></tbody></table>
<p id="batchCheck"></p><p class="meta" id="paired"></p>
<details><summary>日報の先頭 3 行と判定の記録</summary><div id="sample"></div><div id="decisions"></div></details>
</section>
<section hidden id="startup">
<div class="row"><h2><b>04</b>　何回呼ぶと元が取れる？</h2><select id="calls" aria-label="累積の呼び出し回数"></select></div>
<p>別プロジェクトの <code>Receipt.Amount("1200.50")</code> に同じ金額を渡す例です。最初の 64 回は元の処理を通り、65 回目に実装の検査が始まります。</p>
<div class="summary" id="cumulative" aria-live="polite"></div>
<table><thead><tr><th>方式</th><th></th><th>累積 ms</th><th>累積割当 B</th></tr></thead><tbody id="costRows"></tbody></table>
<p class="meta">呼び出し開始から指定回数までの中央値です。パッケージを参照して生成を止めた版と自動版を、新しいプロセスで各 7 回測りました。プロセス起動時間を除き、ループ内の初期化・検査・選択を含みます。他の処理での回収回数は変わります。</p>
</section>
<footer>金額・先頭行は実験用コードと QuantConnect.Common 2.5.18356。NLedger は本体・CLI・Python 拡張の C# を変更せず SDK 10 で再ビルド。NLedger の Python 処理は実行していません。各方式で同じ入力の結果を照合しました。</footer>
</main>
<script>
const [sites,reports,statements,diagnostics,cost]=__DATA__;
const $=id=>document.getElementById(id), fmt=x=>x.toLocaleString("ja-JP",{maximumFractionDigits:2});
const names={
 source:["同じプロジェクト","Statement.Amount(text)"],
 project:["別プロジェクト","Billing.Invoice.Total(text)"],
 "nuget-decimal":["NuGet · decimal","QuantConnect.Parse.Decimal(text)"],
 "nuget-double":["NuGet · double","QuantConnect.Parse.Double(text)"],
 lines:["先頭行の切り出し","Statement.FirstLine(text)"]
};
function compare(target,rows,labels){
 const max=Math.max(...rows.map(r=>r[0]),.01);
 $(target+"Rows").innerHTML=rows.map(([t,b],i)=>'<tr><th>'+labels[i]+'</th><td><i style="width:'+100*t/max+'%"></i></td><td>'+fmt(t)+'</td><td>'+fmt(b)+'</td></tr>').join("");
 const box=$({site:"micro",cli:"macro",batch:"total",cost:"cumulative"}[target]), pct=100*(rows[1][0]/rows[0][0]-1);
 box.className="summary"+(pct>0?" loss":"");
 box.textContent=(target==="cost"?"生成停止に対する自動版の時間　":target==="site"?"通常版に対する自動版の時間　":"交互起動での差（追試で変動）　")+(pct===0?"同じ":fmt(Math.abs(pct))+"% "+(pct>0?"増加":"短縮"));
}
for(const key of Object.keys(sites))$("site").add(new Option(names[key][0],key));
$("site").value="nuget-decimal";
let phase="repeat";
const steps=document.querySelectorAll("[data-phase]");
function showSite(){
 const key=$("site").value, {rows,n}=sites[key][phase], line=key==="lines";
 for(const b of steps)b.setAttribute("aria-pressed",b.dataset.phase===phase);
 $("code").textContent=names[key][1]+"　←　"+(line?"\"Ref 00\\r\\ntrail\\nmore\"":"\"123400.75\"");
 $("explain").textContent=({repeat:"同じ文字列インスタンスを繰り返し渡します。",cycle64:"64 種類を順に渡し、直前と同じ値が続かないようにします。",
 repeat2:"64 種類を巡回した後、最初の文字列だけを再び渡します。",equal64:"内容は同じで、参照だけが違う 64 個の文字列を順に渡します。"})[phase];
 compare("site",rows,["通常","自動","強制","手書き"]);
 $("method").textContent=line?"候補と手書きは、全文を分割せず最初の改行までを切り出します。同じ入力が続かなくても使えます。":
 "候補は 128 文字以下の数値文字列で直前の変換結果を再利用します。手書きはこの実験専用に直前の 1 件を記憶します。";
 const d=diagnostics[key];
 $("siteDecision").textContent=d?"別の診断実行での全段階合計　採用 "+d[3]+" 回、見送り "+d[4]+" 回、早期の再判定 "+d[5]+" 回。":"";
 $("sampling").textContent="4 段階を同じ呼び出し箇所で順番に測定。"+(n===2752512?"方式の実行順を入れ替えて各 3 プロセスで測定。各段階で 131,072 回 × 7 組の中央値を取り、さらに 3 プロセスの中央値を表示しています。":n===3072?"1,024 回 × 3 組の短い動作確認です。":n===917504?"131,072 回 × 7 組の中央値。":fmt(n)+" 回を複数組に分けて測定。");
}
for(const b of steps)b.onclick=()=>{phase=b.dataset.phase;showSite()};
$("site").onchange=showSite;showSite();
reports.forEach((r,i)=>$("task").add(new Option(fmt(r.n)+" 件・"+(r.task==="balance"?"残高集計":"明細表示"),i)));
function sensitivity(r){
 if(!r.parallel)return "";
 const change=x=>(x[0]>0?"+":"")+fmt(x[0])+"%";
 return "同時に起動した追試では、各組の時間差の割合の中央値が "+change(r.parallel)+"（自動が速かったのは "+r.parallel[2]+" 組中 "+r.parallel[1]+" 組）。"+
 (r.control?"通常版同士でも組ごとの差は "+fmt(r.control[3])+"% から "+fmt(r.control[4])+"% でした。":"")+" 実行順やマシンの負荷によって差が変わります。";
}
const large=reports.findIndex(r=>r.parallel);
if(large>=0)$("task").selectedIndex=large;
function showTask(){
 const r=reports[$("task").value];
 $("command").textContent="nledger -f entries.dat "+(r.head?"--head "+r.head+" ":"")+r.task+"　"+(r.head?"先頭 "+fmt(Math.min(r.n,r.head))+" 件を表示":"全件を処理");
 compare("cli",[r.plain,r.package],["通常","自動"]);
 $("conditions").textContent="通常・自動を交互に "+r.plain[2]+" 組実行した中央値。自動版が速かったのは "+r.wins+" 組。標準出力 "+fmt(r.size)+" B は順序を含めて一致しました。";
 $("sensitivity").textContent=sensitivity(r);
 if(r.cpu&&r.cpuControl)$("sensitivity").textContent+=" 同じ仮想 CPU を共有した別の追試では、各組の CPU 時間の変化率の中央値は "+fmt(r.cpu[0])+"%（自動が短いのは "+r.cpu[2]+" 組中 "+r.cpu[1]+" 組）。通常版同士でも "+fmt(r.cpuControl[3])+"% から "+fmt(r.cpuControl[4])+"% まで揺れました。アプリ全体の短縮は未確定です。";
 $("diag").textContent="標準出力の SHA-256　"+r.sha;
 decisions("diag",r.events);
}
function decisions(id,events){
 function note(s){const p=document.createElement("p");p.textContent=s;$(id).append(p)}
 if(events.length)note("別の診断実行での集計です。採用と見送りは判断した回数で、キャッシュのヒット数を表すものではありません。");
 for(const [name,eligible,skip,use,pass,reset] of events)note(name+"　対象 "+eligible+" / 対象外 "+skip+" / 採用 "+use+" / 見送り "+pass+" / 再判定要求 "+reset);
}
$("task").onchange=showTask;showTask();
function showBatch(){
 const r=statements[$("dataset").value];
 $("batch").textContent="この実験のために作った日報アプリです。"+fmt(r.count)+" 件の合成取引を CSV から処理します。5 日分・6 チーム・120 種類の価格を設定し、価格の並び方を変えました。";
 compare("batch",r.results,["通常","自動"]);
 $("paired").textContent="起動から出力・終了までを、順番を入れ替えて "+r.rounds+" 組測定。時間は中央値、組数は各組で相手より速かった回数です。両方式の出力は、金額を整数のセントで別途集計した日報と一致しました。";
 $("batchCheck").textContent=sensitivity(r);
 $("sample").replaceChildren();
 for(const row of r.sample){const p=document.createElement("p");p.textContent=row.date+"　"+row.desk+"　"+fmt(+row.fills)+" 件　"+row.turnover+" USD";$("sample").append(p)}
 $("decisions").replaceChildren();decisions("decisions",r.events);
}
if(statements.repeat){$("statement").hidden=false;$("dataset").onchange=showBatch;showBatch()}
function showCost(){
 const r=cost[$("calls").value];
 compare("cost",[r.off,r.auto],["生成停止","自動"]);
}
if(cost["65"]){
 $("startup").hidden=false;
 for(const n of Object.keys(cost))$("calls").add(new Option(fmt(+n)+" 回",n));
 $("calls").value="65";$("calls").onchange=showCost;showCost();
}
</script></html>'''
args.out.write_text(html.replace("__DATA__", json.dumps([sites, reports, statements, diagnostics, cost]).replace("<", "\\u003c")), encoding="utf-8")
