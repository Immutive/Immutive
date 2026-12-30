// Run the inline logic with an isolated minimal DOM. Check against both raw census files.
'use strict';
const fs = require('node:fs'), path = require('node:path'), vm = require('node:vm'), assert = require('node:assert/strict');
const output = process.argv[2], verified = process.argv[3] || path.join(path.dirname(output),'verified');
const html = fs.readFileSync(output === '-' ? 0 : output, 'utf8');
const read = name => JSON.parse(fs.readFileSync(path.join(verified,name+'.json'),'utf8'));
const prev = read('baseline-census'), now = read('census'), quality = read('quality'), perf = read('performance');
function key(m){ return JSON.stringify([m.Project,m.File,m.Line,m.Column,m.Method,m.Result]); }
const pair = new Map(prev.Methods.map(m => [key(m),m]));
const old = m => pair.get(key(m));
const all=now.Methods;
assert.equal(html.match(/<script\b/g).length,2);
assert(!/<(?:iframe|object|form|embed|link|img|script[^>]*\bsrc)=?\b/i.test(html));
assert(html.includes('default-src \'none\''));
for(const entry of [quality.baseline,quality]){
  for(const k of ['commit','package_sha256','version'])assert(html.includes(entry[k]));
}
assert(html.includes((100*quality.field.verified/quality.field.total).toFixed(2)+'%'));
for(const w of perf.workloads){
  for(const arm of ['control','baseline','package']){
    for(const sample of w.samples)assert(html.includes((sample[arm].elapsed_ns/1e9).toFixed(3)));
  }
}
class Element {
  constructor(){this.value='';this.textContent='';this.children=[];this.listeners={}}
  insertCell(){const cell = new Element();this.children.push(cell);return cell}
  append(...nodes){this.children.push(...nodes)}
  replaceChildren(...nodes){this.children=nodes}
  addEventListener(name,callback){this.listeners[name]=callback}
  invoke(event){this.listeners[event]()}
}
const ids={};
for(const match of html.matchAll(/\sid="([a-z]+)"/g)){
  assert(!ids[match[1]]);
  ids[match[1]]=new Element();
}
ids.dataset.textContent=html.split('<script type="application/json" id="dataset">')[1].split('</script>')[0];
const data=JSON.parse(ids.dataset.textContent);
assert.equal(data.length,all.length);
const byKey=new Map(all.map(m=>[key(m),m]));
for(const r of data){
  const m=byKey.get(JSON.stringify([r.project,r.file,r.line,r.col,r.name,r.result]));
  assert.equal(r.prev,old(m).Diagnostic);assert.equal(r.now,m.Diagnostic);
  assert.equal(r.detail,m.Message || '');assert.equal(r.prior,old(m).Message || '');
  assert.deepEqual(r.blockers,m.Blockers || []);
}
const options={};
for(const name of ['group','kind','project','condition']){
  const select=html.split('<select id="'+name+'">')[1].split('</select>')[0];
  options[name]=[...select.matchAll(/<option value="([^"]*)">/g)].map(m=>m[1]);
  ids[name].value=options[name][0];
}
vm.runInNewContext(html.split('<script>')[1].split('</script>')[0],{
  document:{getElementById:id=>ids[id], createElement:()=>new Element()}
},{timeout:3000});
function set(name,value){
  if(name!=='search')assert(options[name].includes(value),name+' '+value);
  ids[name].value=value;
  ids[name].invoke(name==='search'?'input':'change');
}
function check(result,start=0){
  const n=result.length,end=Math.min(n,start+40);
  assert.equal(ids.count.textContent,n?n.toLocaleString('ja-JP')+' 件中 '+(start+1)+' ～ '+end+' 件':'該当なし');
  assert.equal(ids.rows.children.length,end-start);
  assert.equal(ids.back.disabled,start===0);assert.equal(ids.next.disabled,end===n);
  const names=new Set(result.map(m=>m.Method));
  for(const row of ids.rows.children)assert(names.has(row.children[0].children[0].textContent));
}
const changed=all.filter(m=>old(m).Diagnostic!==m.Diagnostic);
const ok=m=>['clean','PURE002'].includes(m.Diagnostic);
const unknown=all.filter(m=>m.Diagnostic==='PURE003');
check(changed);
ids.improved.invoke('click');check(all.filter(m=>!ok(old(m))&&ok(m)));
ids.generics.invoke('click');check(unknown.filter(m=>m.Features.includes('generic-method')));
ids.reset.invoke('click');check(all);
for(const kind of ['clean','PURE001','PURE002','PURE003']){
  set('kind',kind);check(all.filter(m=>m.Diagnostic===kind));
}
set('kind','gained');check(all.filter(m=>!ok(old(m))&&ok(m)));
set('kind','lost');check(all.filter(m=>ok(old(m))&&!ok(m)));
set('kind','reasons');check(unknown.filter(m=>old(m).Diagnostic==='PURE003'&&(m.Reason!==old(m).Reason||m.SignatureDetail!==old(m).SignatureDetail)));
set('kind','multiple');check(unknown.filter(m=>(m.Blockers||[]).length>1));
ids.reset.invoke('click');check(all);
ids.next.invoke('click');check(all,40);
ids.back.invoke('click');check(all);
for(const name of ['generic-method','instance','generic-owner']){
  set('group',name);check(all.filter(m=>m.Features.includes(name)));
}
const trio=all.filter(m=>[...new Set((old(m).Blockers||[]).map(v=>v.split(':')[0]))].sort().join(',')==='parameter,receiver,result');
if(trio.length){
  set('group','trio');check(trio);
  ids.triple.invoke('click');check(trio.filter(m=>m.Diagnostic==='PURE003'));
}
ids.reset.invoke('click');
for(const cond of new Set(unknown.flatMap(m=>(m.Blockers||[]).map(v=>v.split(':')[0])))){
  set('condition',cond);check(unknown.filter(m=>(m.Blockers||[]).some(v=>v.split(':')[0]===cond)));
}
ids.reset.invoke('click');
const project=all[0].Project;
set('project',project);check(all.filter(m=>m.Project===project));
set('search','NO:SUCH:METHOD');check([]);
ids.reset.invoke('click');
set('search','qUaLiFy');
check(all.filter(m=>[m.Method,m.Result,m.File,m.Message||'',old(m).Message||''].some(s=>s.toLowerCase().includes('qualify'))));
console.log('PASS offline report, 3 builds, search, rows, paging and diagnostic filters. Selected '+quality.field.total+', census '+all.length+', changed '+changed.length+', unknown '+unknown.length+', generic-method '+all.filter(m=>m.Features.includes('generic-method')).length+', prior triple '+(trio.length || 'unavailable'));
