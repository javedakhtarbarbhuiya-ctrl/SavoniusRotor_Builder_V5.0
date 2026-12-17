// Batch tab: a list of designs that the desktop app builds, meshes and analyses one after another (BatchRunner.cs).
const BV=[['tw','Twist (°)'],['N','Buckets'],['ov','Overlap e/d'],['AR','Aspect ratio H/D'],['t','Bucket thickness (mm)']];
S.bt=S.bt||{};S.bt.list=S.bt.list||[];
let batchBusy=false,batchState={};
$('binputs').innerHTML=[...BV,['tsr','Tip speed ratios']].map(([k,n])=>`<div><label class="f" for="b-${k}">${n}</label><input type="text" id="b-${k}" style="width:100%;font:14px var(--mono);background:var(--bg);color:var(--fg);border:1px solid var(--line);border-radius:5px;padding:6px 8px"></div>`).join('');
[...BV,['tsr']].forEach(([k])=>$('b-'+k).value=S.bt[k]??(k=='tw'?'0, 45, 90':$('i-'+k).value));
$('b-q').value=S.bt.q||'medium';$('b-it').value=S.bt.it||'300';
const batchSay=(t,c)=>{$('batchmsg').textContent=t;$('batchmsg').className=c||''};
const batchNumbers=id=>{const v=$(id).value.split(/[,;\s]+/).filter(Boolean).map(Number);if(!v.length||v.some(x=>!Number.isFinite(x)))throw Error('Check the values: '+$(id).previousElementSibling.textContent+'.');return[...new Set(v)]};
// Everything the app needs for one design: the tab 1 inputs with some of them replaced.
function batchDesign(over,tsr){
 const old={};Object.keys(over).forEach(k=>{old[k]=$('i-'+k).value;$('i-'+k).value=over[k]});
 try{
  if(!calc())throw Error('This combination is not a valid design: '+Object.entries(over).map(([k,v])=>k+' '+v).join(', ')+'. Check it in tab 1.');
  if(M.vof)throw Error('The batch supports single-phase water only. Change the model configuration in tab 1.');
  const enc=o=>Object.entries(o).map(([k,v])=>k+'='+encodeURIComponent(v)).join('&');
  return{name:BV.map(([k])=>k+over[k]).join('_'),tsr:tsr.join(', '),
   build:params().replace(/scope=[^&]*/,'scope=FULL_CFD_DOMAIN')+'&reuse=1',mesh:enc({quality:$('b-q').value,t:M.p.t}),
   solve:enc({V:M.p.V,D:M.p.D,H:M.H,plate:M.Do,total:M.H+M.bt+M.tt,iterations:$('b-it').value,tsr:tsr.join(','),...Object.fromEntries(Object.entries(M.p).map(([k,v])=>['p.'+k,v]))})}
 }finally{Object.keys(old).forEach(k=>$('i-'+k).value=old[k]);calc()}}
function batchDraw(){
 const l=S.bt.list,e=s=>String(s).replace(/[&<>"]/g,c=>'&#'+c.charCodeAt(0)+';');
 $('t-batch').innerHTML=l.length?'<tr><th>Design</th><th>TSR</th><th>Status</th><th></th></tr>'+l.map((d,i)=>{const s=batchState[d.name]||{status:'Waiting'};
  return`<tr><td>${i+1}. ${e(d.name)}</td><td>${e(d.tsr)}</td><td class="${{good:'good',bad:'bad',warn:'warn'}[s.kind]||''}" style="white-space:normal">${e(s.status)}</td><td><button data-b="up" data-n="${i}" aria-label="Move up">↑</button> <button data-b="down" data-n="${i}" aria-label="Move down">↓</button> <button data-b="del" data-n="${i}" aria-label="Remove">✕</button></td></tr>`}).join(''):'<tr><td>No designs yet. Set the values above and press Add to queue.</td></tr>';
 document.querySelectorAll('[data-b]').forEach(b=>{b.disabled=batchBusy;b.onclick=()=>{const i=+b.dataset.n,j=b.dataset.b=='up'?i-1:i+1;if(b.dataset.b=='del')l.splice(i,1);else if(j>=0&&j<l.length)[l[i],l[j]]=[l[j],l[i]];store.set(S);batchDraw()}});
 // About 15 minutes to build and mesh, and 6.5 s per iteration, measured on this PC with 640,000 cells.
 const runs=l.map(d=>d.tsr.split(',').length*+new URLSearchParams(d.solve).get('iterations')),n=l.reduce((a,d)=>a+d.tsr.split(',').length,0),h=(l.length*15+runs.reduce((a,b)=>a+b,0)*6.5/60)/60;
 $('batchtime').textContent=l.length?`${l.length} design(s), ${n} analysis run(s). Rough time: ${h<1?'under 1 hour':'up to '+Math.ceil(h)+' hours'}.`:'';
 ['badd','bclear','bstart'].forEach(i=>$(i).disabled=batchBusy);$('bstop').hidden=!batchBusy}
$('badd').onclick=()=>{try{
 const v=BV.map(([k])=>batchNumbers('b-'+k)),tsr=batchNumbers('b-tsr');if(tsr.some(t=>!(t>0)))throw Error('Tip speed ratios must be above zero.');
 let all=[{}];BV.forEach(([k],i)=>all=all.flatMap(o=>v[i].map(x=>({...o,[k]:x}))));
 if(all.length>50)throw Error('That makes '+all.length+' designs. Add at most 50 at a time.');
 const made=all.map(o=>batchDesign(o,tsr));let added=0;
 made.forEach(d=>{delete batchState[d.name];const i=S.bt.list.findIndex(x=>x.name==d.name);if(i>=0)S.bt.list[i]=d;else{S.bt.list.push(d);added++}});
 store.set(S);batchDraw();batchSay(`${added} added${made.length>added?`, ${made.length-added} already in the queue and updated`:''}.`)}catch(e){batchSay(e.message,'bad')}};
$('bclear').onclick=()=>{S.bt.list=[];batchState={};store.set(S);batchDraw();batchSay('')};
$('bstart').onclick=()=>{if(!S.bt.list.length)return batchSay('Add at least one design first.','bad');if(!local)return batchSay('Open this dashboard in the Savonius Rotor Builder app to run a batch.','bad');
 $('batchlog').textContent='';batchState={};batchSay('Starting...');chrome.webview.postMessage('batch\n'+S.bt.list.map(d=>[encodeURIComponent(d.name),d.build,d.mesh,d.solve].join('|')).join('\n'))};
$('bstop').onclick=()=>{batchSay('Stopping...');chrome.webview.postMessage('batchstop')};
$('bmail').onclick=()=>{if(local)chrome.webview.postMessage('batchmail')};$('bopen').onclick=()=>{if(local)chrome.webview.postMessage('batchopen')};
[...BV,['tsr'],['q'],['it']].forEach(([k])=>$('b-'+k).addEventListener('input',e=>{S.bt[k]=e.target.value;store.set(S)}));
window.savoniusBatch=json=>{const s=JSON.parse(json);batchBusy=s.busy;s.items.forEach(i=>batchState[i.name]=i);batchDraw();batchSay(s.busy?'The batch is running.':s.note,s.busy?'':/ 0 failed/.test(s.note)?'good':'warn')};
window.savoniusBatchLog=line=>{const l=$('batchlog');l.textContent+=(l.textContent?'\n':'')+line;l.scrollTop=l.scrollHeight};
window.savoniusBatchError=t=>batchSay(t,'bad');
window.savoniusMail=t=>$('mailmsg').textContent=t;
batchDraw();if(local)chrome.webview.postMessage('batchget');
