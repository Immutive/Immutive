"""Time each stage in its own .NET process. Not part of product acceptance."""
import csv
import json
import os
from pathlib import Path
from hashlib import sha256
from statistics import median
import subprocess
import sys

arms=['empty','bind','rc1','split','rc2']
workloads=['8','orders']
root=Path(__file__).resolve().parent

def summarize(runs):
    values=[]
    for item in runs:
        initial=item['initial']
        assert len(item['hot'])==6
        expected=2 if item['example']=='orders' and item['stage'] not in ('empty','bind') else 0
        assert all(not x['clock'] and x['diagnostics']==expected for x in [initial]+item['hot'])
        values.append(dict(example=item['example'],stage=item['stage'],rep=item['rep'],position=item['position'],
            setup=item['setupMs'],generator=item['genMs'],compiler_check=item['compilerMs'],
            first_document=initial['document_ms'],first_remaining=initial['subsequent_build_ms'],
            first_total=initial['document_ms']+initial['subsequent_build_ms'],
            first_process_jit=initial['documentJit']['Ms']+initial['fullJit']['Ms'],
            first_process_il=initial['documentJit']['Bytes']+initial['fullJit']['Bytes'],
            first_alloc_kib=(initial['document_allocated_bytes']+initial['subsequent_build_allocated_bytes'])/1024,
            hot_document=median(x['document_ms'] for x in item['hot']),
            hot_remaining=median(x['subsequent_build_ms'] for x in item['hot']),
            hot_total=median(x['document_ms']+x['subsequent_build_ms'] for x in item['hot']),
            hot_alloc_kib=median((x['document_allocated_bytes']+x['subsequent_build_allocated_bytes'])/1024 for x in item['hot'])))
    with (root/'stages.csv').open('w',newline='') as out:
        w=csv.DictWriter(out,fieldnames=list(values[0]),lineterminator='\n')
        w.writeheader()
        w.writerows(values)
    lines=['# 文書診断と続く全体診断をプロセスごとに比較','',
           '時間は ms、IL はバイト、割り当ては KiB。5 プロセスの中央値。初回計は文書診断と続く全体診断の合計をプロセスごとに求めてから中央値を計算した。反復は編集を戻した 6 回のプロセス内中央値を使った。JIT は全スレッドの累積差で、実時間の内訳にはできない。','',
           '|例|条件|準備|生成|コンパイル診断|初回文書|初回残り|初回計|JIT|IL|初回割当|反復文書|反復残り|反復計|反復割当|',
           '|:--|:--|'+'--:|'*13]
    assert len(values)==50
    for example in workloads:
        for arm in arms:
            group=[row for row in values if row['example']==example and row['stage']==arm]
            assert sorted(row['position'] for row in group)==list(range(len(arms)))
            assert sorted(row['rep'] for row in group)==list(range(len(arms)))
            stats=[median(row[k] for row in group) for k in list(values[0])[4:]]
            lines.append(f"|{example}|{arm}|"+'|'.join(f'{v:.2f}' for v in stats)+'|')
    (root/'stages.ja.md').write_text('\n'.join(lines)+'\n')
    print('\n'.join(lines[-10:]))

def measure(dest):
    runs=[]
    env=dict(os.environ,DOTNET_PROCESSOR_COUNT='2')
    for rep in range(len(arms)):
        for example in workloads[::1 if rep%2==0 else -1]:
            for pos,stage in enumerate(arms[rep:]+arms[:rep]):
                full=stage not in ('empty','bind')
                home=dest/(stage if full else 'rc1')
                checksum=sha256((home/'Immutive.Purity.Analyzers.dll').read_bytes()).hexdigest()
                raw=subprocess.check_output(['dotnet',home/'Performance.dll',example+'/package',
                                              'full' if full else stage],cwd=dest,env=env)
                data=json.loads(raw)
                runs.append(dict(example=example,stage=stage,rep=rep,position=pos,sha256=checksum,**data))
                print(rep,example,stage,round(data['initial']['document_ms'],2),flush=True)
    return runs

if __name__=='__main__':
    traces=root/'traces.json'
    if sys.argv[1:]!=['--summarize']:
        data=measure(Path(sys.argv[1]).resolve())
        traces.write_text(json.dumps(data,ensure_ascii=False,indent=1)+'\n')
    summarize(json.loads(traces.read_bytes()))
