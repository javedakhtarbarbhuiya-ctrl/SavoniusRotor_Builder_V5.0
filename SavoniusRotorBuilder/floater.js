// Floater tab: size, floating level, stability, rope loads and pump flow of the floating unit. Uses the rotor (M) and helpers of Dashboard.html.
// One rigid frame (base ring, rotor, top ring, rods, housing with gears and generators). The floater slides on the rods and is clamped.
// Heights are in metres from the underside of the base ring; +X is the flow, +Y is up.
const FP=[
 ['Floater',[["D","Diameter (mm)",0],["H","Height (mm)",0],["r","Edge radius (mm)",20],["tube","Centre tube, outside (mm), 0 = automatic",0],["wall","Wall thickness (mm)",3],["rf","Material density (kg/m³)",1240]]],
 ['Cage and rotor',[["n","Number of rods",4],["dr","Rod diameter (mm), 0 = automatic",0],["rr","Rod and shaft density (kg/m³)",7900],["sa","Allowed rod stress (MPa)",70],["E","Rod stiffness E (GPa)",193],["clr","Gap between plates and rods (mm), 0 = automatic",0],["tr","Ring thickness (mm), 0 = automatic",0],["gap","Gap between rotor and rings (mm), 0 = automatic",0],["rc","Ring density (kg/m³)",1240],["rt","Rotor density (kg/m³)",1240],["range","Height adjustment range (mm)",100]]],
 ['Weights and pump',[["top","Gears, generators and housing (kg)",1],["hh","Housing height (mm)",60],["pump","Pump, at the base (kg)",0.3],["bal","Ballast on the base ring (kg)",0],["gen","Number of generators",3],["ratio","Gear ratio",5],["eg","Gear and generator efficiency",0.5],["ep","Pump efficiency",0.3],["head","Lift height above the water (m)",1]]],
 ['Water and ropes',[["h","Normal water depth (m)",1],["rise","Highest rise of the water (m)",0.3],["fall","Largest fall of the water (m)",0.1],["nr","Number of ropes",4],["la","Anchor distance from the unit (m)",2],["eye","Rope eye above the floater's underside (mm), when tied there",20],["cd","Rotor drag coefficient",1.2],["ct","Peak torque coefficient",1]]]];
const FALL=FP.flatMap(g=>g[1]),GR=9.81,LIM={fill:.65,lean:5,yaw:30,bed:.05};
S.fl=S.fl||{};
// Places to tie the ropes: name, then height and radius of the eye.
const TIES={float:['Floater edge',(g,o)=>[g.yF+o.eye/1000,g.f.R]],top:['Cage top ring',g=>[(g.c0+g.c1)/2,g.ro]],mid:['Rods at rotor mid-height',g=>[(g.y0+g.y1)/2,g.Rc+g.dr/2]],base:['Cage base ring',g=>[g.tr/2,g.ro]]};

// Floater radius at height s above its underside (rounded top and bottom edges).
const floatR=(s,f)=>{const c=Math.min(s,f.H-s),k=f.r-c;return k>0?f.R-f.r+Math.sqrt(Math.max(0,f.r*f.r-k*k)):f.R};

function floaterLayout(o){
 const mm=v=>v/1000,R=mm(o.D)/2,f={R,H:mm(o.H),r:mm(o.r),rt:mm(o.tube)/2},dr=mm(o.dr),tr=mm(o.tr),gap=mm(o.gap),m=M;
 const Rc=m.Do/2+mm(o.clr)+dr/2,ro=Rc+1.25*dr,ri=Rc-1.25*dr,hub=m.bore/2+1.5*dr,wS=1.5*dr,A=(a,b)=>Math.PI*(a*a-(b||0)**2);
 const rb=tr+gap,y0=rb+m.bt,y1=y0+m.H,rtop=y1+m.tt,c0=rtop+gap,c1=c0+tr,yF=c1+mm(o.set),hb=c1+mm(o.range)+f.H+.02,ht=hb+mm(o.hh),rh=dr/2+.001;
 const ring=tr*(A(ro,ri)+A(hub,m.bore/2)+o.n*Math.max(0,ri-hub)*wS);
 // bucket walls inside the hub are part of the hub
 let free=0;for(let i=0;i<400;i++){const a=Math.PI*(i+.5)/400,c=(m.d-m.t)/2;free+=Math.hypot((m.d-m.e)/2+c*Math.cos(a),c*Math.sin(a))>m.hd/2}
 const buckets=m.p.N*Math.PI/2*((m.d/2)**2-(m.d/2-m.t)**2)*m.H*free/400;
 const shell=2*A(f.R-f.r,f.rt)+2*Math.PI*f.R*(f.H-2*f.r)+4*Math.PI*((f.R-f.r)*Math.PI*f.r/2+f.r*f.r)+2*Math.PI*f.rt*f.H+o.n*2*Math.PI*rh*f.H;
 const rod=o.n*A(dr/2)*ht,shaft=A(m.bore/2)*(ht+.025);
 // name, mass, bottom, top, volume that can displace water
 const parts=[['Floater shell',shell*mm(o.wall)*o.rf,yF,yF+f.H,0],
  ['Rotor',0,rb,rtop,A(m.bd/2,m.bb/2)*m.bt+A(m.td/2,m.tb/2)*m.tt+A(m.hd/2,m.bore/2)*m.H+buckets],
  ['Base and top rings',2*ring*o.rc,0,c1,2*ring],['Rods',rod*o.rr,0,ht,rod],['Shaft',shaft*o.rr,0,ht+.025,shaft],
  ['Gears, generators, housing',o.top,hb,ht,0],['Pump',o.pump,0,.05,o.pump/2500],['Ballast',o.bal,0,tr,o.bal/7850]];
 parts[1][1]=parts[1][4]*o.rt;
 return{f,dr,tr,Rc,ro,ri,hub,wS,rb,y0,y1,rtop,c0,c1,yF,hb,ht,rh,parts,rp:ro+.03,mass:parts.reduce((s,p)=>s+p[1],0)}}

// Displaced volume and its moment for a waterline at height y.
function displaced(g,n,y){
 let V=0,Vy=0;const N=60,s1=Math.max(0,Math.min(g.f.H,y-g.yF)),holes=Math.PI*(g.f.rt**2+n*g.rh**2);
 for(let i=0;i<N;i++){const s=(i+.5)*s1/N,v=(Math.PI*floatR(s,g.f)**2-holes)*s1/N;V+=v;Vy+=v*(g.yF+s)}
 const fl=V;for(const[,,a,b,v]of g.parts){const k=Math.max(0,Math.min(1,(y-a)/(b-a)));V+=v*k;Vy+=v*k*(a+k*(b-a)/2)}
 return{V,Vy,fl}}

// Floating level, drag, rope load and lean at one water depth and speed.
function floaterState(o,g,depth,speed){
 const f=g.f,n=o.n,top=displaced(g,n,g.yF+f.H).V,[eye,ra]=TIES[o.tie][1](g,o),q=.5*rho*speed*speed,hmax=o.h+o.rise;
 const level=load=>{let a=0,b=g.yF+f.H;for(let i=0;i<34;i++){const c=(a+b)/2;displaced(g,n,c).V*rho<load?a=c:b=c}return(a+b)/2};
 if(top*rho<=g.mass)return{sinks:true,spare:top*rho-g.mass};
 const L=Math.hypot(o.la,hmax-(level(g.mass)-eye));     // long enough for the highest level, floating freely
 let Fv=0,y,d,F,ya,sn,drag;
 for(let i=0;i<30;i++){
  if(g.mass+Fv/GR>=top*rho)return{sinks:true,pulled:true,L,drag:F};
  y=level(g.mass+Fv/GR);const wet=(a,b)=>Math.max(0,Math.min(y,b)-a),m=M;
  // drag: force and height of each part
  drag=[[o.cd*(m.p.D*wet(g.y0,g.y1)+m.Do*(m.bt+m.tt)),(g.rb+g.rtop)/2],[2*f.R*wet(g.yF,g.yF+f.H),(g.yF+y)/2],[1.2*n*g.dr*y,y/2],[1.2*4*g.ro*g.tr,g.c1/2],[.004*(o.pump>0),.025]].map(([a,h])=>[a*q,h]);
  F=drag.reduce((s,x)=>s+x[0],0);ya=depth-(y-eye);sn=Math.min(.999,Math.max(0,ya/L));
  Fv=.5*Fv+.5*F*sn/Math.sqrt(1-sn*sn)}
 d=displaced(g,n,y);
 const load=g.mass+Fv/GR,kg=(g.parts.reduce((s,p)=>s+p[1]*(p[2]+p[3])/2,0)+Fv/GR*eye)/load,r=floatR(Math.max(0,y-g.yF),f);
 const I=y>g.yF?Math.PI/4*(r**4-f.rt**4)-n*Math.PI*g.rh**2*g.Rc**2/2:0,gm=d.Vy/d.V+I/d.V-kg,stiff=load*GR*gm;
 // The current pushes the rotor downstream and the upstream rope holds the floater, so the upstream edge dips (positive lean) when the ropes are tied above the push of the water. The pump sits downstream.
 const pumpM=(o.pump-rho*o.pump/2500)*GR*g.rp,cur=drag.reduce((s,x)=>s+x[0]*(eye-x[1]),0)+ra*Fv,deg=x=>gm>0?Math.asin(Math.max(-1,Math.min(1,x/stiff)))*180/Math.PI:NaN;
 const Q=o.ct*.25*rho*M.p.D**2*M.H*speed*speed,flat=Math.sqrt(Math.max(0,L*L-ya*ya)),hold=F*ra*(1+ra/Math.max(flat,.01));
 return{y,draft:y-g.yF,fill:(y-g.yF)/f.H,spare:top*rho-load,load,gm,kg,kb:d.Vy/d.V,F,Fv,T:Math.hypot(F,Fv),L,flat,drift:flat-o.la,Q,hold,yaw:Q<hold?Math.asin(Q/hold)*180/Math.PI:NaN,lean:deg(cur-pumpM),still:deg(-pumpM),angle:Math.asin(sn)*180/Math.PI,eye,ra}}

function floaterOK(o,g){return[o.h,o.h+o.rise].every(h=>{const s=floaterState(o,g,h,M.p.V);return!s.sinks&&s.fill<=LIM.fill&&s.gm>0&&Math.abs(s.lean)<=LIM.lean&&Math.abs(s.still)<=LIM.lean})}
const minD=o=>2*(M.Do+2*(o.clr+o.dr)/1000)/2*1000+2.5*o.dr;
// Rods. Scaling them with the rotor keeps their stress the same at the same water speed; the load then decides if they must be thicker still.
// Cautious: ropes on the rods load one rod, held only at the rings; ropes elsewhere make all rods together carry the cage from the floater.
const STOCK=[4,5,6,8,10,12,14,16,18,20,22,25,28,30,32,36,40,45,50,55,60,65,70,75,80,90,100,110,120,140,160,180,200],stockUp=d=>STOCK.find(x=>x>=d-1e-9)||Math.ceil(d/20)*20;
function rodLoad(o,g){
 const st=[o.h,o.h+o.rise].map(h=>floaterState(o,g,h,M.p.V)).filter(s=>!s.sinks);if(!st.length)return null;
 const mid=o.tie=='mid',F=Math.max(...st.map(s=>mid?s.T:s.F/o.n)),L=mid?g.c0-g.tr:g.yF,d=g.dr;
 return{F,L,stress:(mid?F*L/4:F*L)*32/(Math.PI*d**3)/1e6,bend:F*L**3/((mid?48:3)*o.E*1e9*Math.PI*d**4/64),lim:L/300}}
function sizeRods(o,autoD){
 const D=M.p.D*1000,autoR=o.dr===0;['clr','tr','gap'].forEach(k=>{if(o[k]===0)o[k]=Math.max(k=='tr'?5:8,Math.round(D/13))});if(autoR)o.dr=stockUp(Math.max(6,D/16.25));
 for(let i=0;i<12;i++){
  if(autoD){const s=suggest(o);if(!s)return false;o.D=s.D;o.H=s.H}
  if(!autoR||o.D<minD(o)||2*o.r>o.H)return true;
  const q=rodLoad(o,floaterLayout(o));if(!q||(q.stress<=o.sa&&q.bend<=q.lim))return true;
  o.dr=stockUp(o.dr+.5)}
 return true}
// Smallest floater that meets the depth and lean limits (twist and bed clearance need other ropes or deeper water, not a larger floater); height is 0.55 of the diameter.
function suggest(o){
 const step=Math.max(5,Math.round(M.Do*1000/40));
 for(let D=Math.ceil(minD(o)/step)*step;D<minD(o)*5;D+=step){const t={...o,D,H:Math.max(Math.round(D*.55/5)*5,2*o.r+5)};if(floaterOK(t,floaterLayout(t)))return t}
 return null}

$('finputs').innerHTML=FP.map(([t,l])=>`<h3>${t}</h3><div class="inputs">${l.map(([k,n,d])=>`<div><label class="f" for="f-${k}">${n}</label><input type="number" step="any" id="f-${k}" value="${S.fl[k]??d}"></div>`).join('')}</div>`).join('');
$('f-set').value=S.fl.set??20;$('f-tie').innerHTML=Object.entries(TIES).map(([k,v])=>`<option value="${k}">${v[0]}</option>`).join('');$('f-tie').value=TIES[S.fl.tie]?S.fl.tie:'mid';
let F3=null,FV={yaw:.6,pit:.2,zoom:1,all:false,rad:1,ctr:[0,0,0]};
try{const c=$('fgl'),renderer=new THREE.WebGLRenderer({canvas:c,antialias:true}),scene=new THREE.Scene(),camera=new THREE.PerspectiveCamera(32,1,.01,200),key=new THREE.DirectionalLight(0xffffff,.6),model=new THREE.Group();
 scene.background=new THREE.Color('#0a1014');key.position.set(-.5,.8,1);camera.add(key);scene.add(camera,new THREE.HemisphereLight(0xdfefff,0x35434c,.6),model);F3={c,renderer,scene,camera,model}}catch(e){$('fgl').hidden=true}

let FO=null,FG=null;
function floaterUpdate(){
 const o={};FALL.forEach(([k])=>o[k]=parseFloat($('f-'+k).value));const bad=t=>{$('ferr').textContent=t;if(t){['t-fcheck','t-fstate','t-fsize','t-fmass','t-ftie','c4','tip4'].forEach(i=>$(i).innerHTML='');FG=null;if(F3){F3.model.clear();F3.renderer.render(F3.scene,F3.camera)}$('fglmsg').textContent='Nothing to show until the inputs work.'}};
 o.tie=$('f-tie').value;if(o.tube===0)o.tube=Math.ceil(M.bore*1000+2*o.wall+4);
 const auto=S.fl.auto!==false;$('fauto').checked=auto;$('f-D').disabled=$('f-H').disabled=auto;if(auto)o.D=o.H=100;
 const pos=['D','H','r','tube','wall','rf','rr','sa','E','rc','rt','hh','ratio','eg','ep','head','h','la','cd','ct'];
 if(pos.some(k=>!(o[k]>0))||['dr','clr','tr','gap','range','top','pump','bal','rise','fall','eye'].some(k=>!(o[k]>=0))||![3,4,5,6].includes(o.n)||![3,4,5,6].includes(o.nr)||!(o.gen>=1)||o.eg>1||o.ep>1||o.fall>=o.h||o.tube<M.bore*1000+2*o.wall)
  return bad(`Check the inputs: sizes above zero, 3 to 6 rods and ropes, efficiencies up to 1, and a centre tube of at least ${(M.bore*1000+2*o.wall).toFixed(0)} mm so the shaft fits.`);
 $('f-set').max=o.range;o.set=Math.min(+$('f-set').value,o.range);$('fsetv').textContent=o.set+' mm';
 const lv=$('f-level');lv.min=-o.fall;lv.max=o.rise;const dl=levelText();
 {if(!sizeRods(o,auto))return bad('No floater size meets the limits with these weights. Reduce the weight on top, add ballast, or tie the ropes somewhere else.');if(auto){$('f-D').value=o.D;$('f-H').value=o.H}}
 if(o.D<minD(o)-1e-6||2*o.r>o.H||o.eye>o.H)return bad(`The floater must be at least ${Math.ceil(minD(o))} mm across for the rods to pass through it, at least twice as high as the edge radius, and the rope eye must be on it.`);
 bad('');const g=floaterLayout(o),V=M.p.V,a=floaterState(o,g,o.h,V),b=floaterState(o,g,o.h+o.rise,V),mm=v=>(v*1000).toFixed(0)+' mm';FO=o;FG=g;const rod=rodLoad(o,g);
 const row=(id,head,r)=>$(id).innerHTML=(head?'<tr>'+head.map(x=>`<th>${x}</th>`).join('')+'</tr>':'')+r.map(x=>'<tr>'+x.map(y=>`<td>${y}</td>`).join('')+'</tr>').join('');
 const two=f=>[a,b].map(s=>s.sinks?'–':f(s)),worst=f=>Math.max(...[a,b].map(s=>s.sinks?Infinity:Math.abs(f(s)))),low=a.sinks?NaN:o.h-o.fall-a.y;
 const chk=(n,ok,t)=>[`<span class="${ok?'good':'bad'}">${ok?'✓':'✗'} ${n}</span>`,t],sinks=a.sinks||b.sinks,nn=(v,k,u)=>Number.isFinite(v)?v.toFixed(k)+u:'–';
 row('t-fcheck',null,[
  chk('Floats',!sinks,sinks?(a.pulled||b.pulled?'The ropes pull it under':`${(-a.spare).toFixed(2)} kg too heavy`):`${Math.min(a.spare,b.spare).toFixed(2)} kg of lift to spare`),
  chk('Floater not too deep',worst(s=>s.fill)<=LIM.fill,sinks?'–':`${(worst(s=>s.fill)*100).toFixed(0)} % of its height is under water (limit ${LIM.fill*100} %)`),
  chk('Stays upright',!sinks&&a.gm>0&&b.gm>0,sinks?'–':`GM ${(Math.min(a.gm,b.gm)*1000).toFixed(0)} mm (must be above 0)`),
  chk('Lean in the current',worst(s=>s.lean)<=LIM.lean,nn(worst(s=>s.lean),1,`° (limit ${LIM.lean}°)`)),
  chk('Lean in still water',worst(s=>s.still)<=LIM.lean,nn(worst(s=>s.still),1,`° from the pump on one side (limit ${LIM.lean}°)`)),
  chk('Ropes stop it turning',worst(s=>s.yaw)<=LIM.yaw,Number.isFinite(worst(s=>s.yaw))?`It twists ${worst(s=>s.yaw).toFixed(0)}° before the ropes hold it (limit ${LIM.yaw}°)`+(worst(s=>s.yaw)>LIM.yaw?'. Tie the ropes further out':''):'The ropes cannot hold the peak torque'),
  chk('Rods strong and stiff enough',!!rod&&rod.stress<=o.sa&&rod.bend<=rod.lim,rod?`${o.dr} mm: ${rod.stress.toFixed(0)} MPa (limit ${o.sa}), bends ${(rod.bend*1000).toFixed(2)} mm (limit ${(rod.lim*1000).toFixed(1)})`:'–'),
  chk('Clear of the bed at lowest water',low>=LIM.bed,nn(low*1000,0,` mm (limit ${LIM.bed*1000} mm)`))]);
 row('t-fstate',['','Normal level',`Highest level (+${o.rise} m)`],[
  ['Floater under water',...two(s=>mm(s.draft))],['Water surface to rotor top plate',...two(s=>mm(s.y-g.rtop))],['GM (stability)',...two(s=>mm(s.gm))],['Lean in the current (+ upstream edge dips)',...two(s=>nn(s.lean,1,'°'))],['Total drag',...two(s=>s.F.toFixed(1)+' N')],
  ['Rope load, all on one rope',...two(s=>s.T.toFixed(1)+' N')],['Rope angle above the bed',...two(s=>s.angle.toFixed(0)+'°')],['Downward pull of the rope',...two(s=>s.Fv.toFixed(1)+' N')],['Peak rotor torque',...two(s=>s.Q.toFixed(2)+' N·m')],['Most torque the ropes can hold',...two(s=>s.hold.toFixed(2)+' N·m')],['Drift downstream',...two(s=>(s.drift*1000).toFixed(0)+' mm')]]);
 const P=M.P,elec=P*o.eg,flow=elec*o.ep/(rho*GR*o.head);
 row('t-fsize',null,[['Floater diameter × height',`${o.D} × ${o.H} mm`],['Total mass',g.mass.toFixed(2)+' kg'],['Full height, base to housing top',mm(g.ht)],['Rods',`${o.n} × ${o.dr} mm diameter, ${(g.ht*1000).toFixed(0)} mm long`],['Ring thickness',o.tr+' mm'],['Rod circle diameter',mm(2*g.Rc)],['Ring outside / inside diameter',`${(g.ro*2000).toFixed(0)} / ${(g.ri*2000).toFixed(0)} mm`],['Rope length, eye to anchor',a.L?a.L.toFixed(2)+' m each':'–'],
  ['Rotor power at the expected Cp',P.toFixed(2)+' W'],['Generator speed',(M.rpm*o.ratio).toFixed(0)+' rpm'],['Electric power',`${elec.toFixed(2)} W, ${(elec/o.gen).toFixed(2)} W per generator`],['Pump flow at '+o.head+' m lift',(flow*60000).toFixed(1)+' L/min']]);
 row('t-fmass',['Part','Mass (kg)'],[...g.parts.filter(p=>p[1]>0).map(p=>[p[0],p[1].toFixed(3)]),['<b>Total</b>','<b>'+g.mass.toFixed(3)+'</b>']]);
 row('t-ftie',['Ropes tied to','Smallest floater that floats upright'],Object.entries(TIES).map(([k,v])=>{const t=suggest({...o,tie:k,D:100,H:100});return[k==o.tie?`<b>${v[0]}</b>`:v[0],t?`${t.D} × ${t.H} mm`:'none found']}));
 const pts=[];for(let i=1;i<=8;i++){const v=V*i/4,s=floaterState(o,g,o.h,v);if(s.sinks||!Number.isFinite(s.lean))break;pts.push([v,s.lean])}
 chart('c4','tip4',pts,'Water speed (m/s)','Lean (°)','No lean curve: the unit sinks or tips over.');
 floater3d(dl)}

function floater3d(dl){
 if(!F3||!FG)return;const g=F3.model,o=FO,G=FG,m=M,f=G.f,depth=o.h+dl,s=floaterState(o,G,depth,m.p.V),on=i=>$(i).checked;
 g.traverse(x=>{if(x.geometry)x.geometry.dispose();if(x.material)x.material.dispose()});g.clear();
 const y=s.sinks?G.yF+f.H:s.y,bed=y-depth,mesh=(geo,mat,x=0,h=0,z=0)=>{const q=new THREE.Mesh(geo,mat);q.position.set(x,h,z);g.add(q);return q};
 const steel=()=>solid('#b6c2ca',{metalness:.5,roughness:.35}),cyl=(r,h,k=28)=>new THREE.CylinderGeometry(r,r,h,k);
 // rotor
 const rot=new THREE.Group();['#3f8fe0','#e8923a','#2fae8a','#9a74d8'].slice(0,m.p.N).forEach((c,j)=>rot.add(bucket3(j,c,false)));
 rot.add(ring3(m.hd/2,m.bore/2,-m.H/2,m.H/2,'#d65a5a'),ring3(m.bd/2,m.bb/2,-m.H/2-m.bt,-m.H/2,'#8fa3b0'),ring3(m.td/2,m.tb/2,m.H/2,m.H/2+m.tt,'#8fa3b0'));rot.position.y=(G.y0+G.y1)/2;g.add(rot);
 // cage, rods, shaft
 [[0,G.tr],[G.c0,G.c1]].forEach(([a,b])=>{g.add(ring3(G.ro,G.ri,a,b,'#6f8391'),ring3(G.hub,m.bore/2,a,b,'#6f8391'));
  for(let i=0;i<o.n;i++){const q=new THREE.Mesh(new THREE.BoxGeometry(G.ri-G.hub,G.tr,G.wS),solid('#6f8391')),h=new THREE.Group();q.position.x=(G.ri+G.hub)/2;h.add(q);h.position.y=(a+b)/2;h.rotation.y=(i+.5)*2*Math.PI/o.n;g.add(h)}});
 for(let i=0;i<o.n;i++){const t=(i+.5)*2*Math.PI/o.n;mesh(cyl(G.dr/2,G.ht),steel(),G.Rc*Math.cos(t),G.ht/2,-G.Rc*Math.sin(t))}
 mesh(cyl(m.bore/2,G.ht+.025),steel(),0,(G.ht+.025)/2);
 // floater
 const pr=[];for(let i=0;i<=40;i++){const k=f.H*(1-Math.cos(Math.PI*i/40))/2;pr.push(new THREE.Vector2(floatR(k,f),G.yF+k))}
 const see=on('fsee'),fm=solid('#f2b632',see?{transparent:true,opacity:.35,depthWrite:false}:{});
 mesh(new THREE.LatheGeometry([new THREE.Vector2(f.rt,G.yF),...pr,new THREE.Vector2(f.rt,G.yF+f.H),new THREE.Vector2(f.rt,G.yF)],96),fm);
 // housing, gear, generators
 const hh=G.ht-G.hb,R=G.Rc,rp=R*.82/(1+1/o.ratio),pin=rp/o.ratio;
 g.add(ring3(R+G.dr,R*.35,G.hb,G.ht,'#51626e'));mesh(cyl(rp,.008,72),solid('#c9d3da',{metalness:.4}),0,G.ht+.012);
 for(let i=0;i<o.gen;i++){const t=2*Math.PI*i/o.gen+.4,x=(rp+pin)*Math.cos(t),z=(rp+pin)*Math.sin(t);mesh(cyl(pin,.012),solid('#e0e7ec'),x,G.ht+.012,z);mesh(cyl(R*.16,hh*.5),solid('#2b3840'),x,G.hb-hh*.1,z)}
 // pump and hose on the downstream side
 if(o.pump>0){const p=mesh(cyl(.018,.06),solid('#3aa0b0'),G.rp,.02,0);p.rotation.x=Math.PI/2;const e=Math.max(f.R,G.ro)+.015,c=new THREE.CatmullRomCurve3([[G.rp,.03,0],[G.rp,.07,0],[G.rp,Math.max(.08,G.yF-.04),0],[e+.01,G.yF+.01,0],[e+.01,G.ht,0],[e+.05,G.ht+.04,0]].map(q=>new THREE.Vector3(...q)),false,'catmullrom',.1);mesh(new THREE.TubeGeometry(c,80,.006,10),solid('#3aa0b0'))}
 // water, bed, ropes
 const L=s.L||Math.hypot(o.la,depth),[eye,ra]=TIES[o.tie][1](G,o),ya=eye-bed,flat=Math.sqrt(Math.max(0,L*L-ya*ya)),drift=flat-o.la,W=FV.all?o.la+f.R+Math.abs(drift)+.2:2.2*f.R;
 if(on('fwater')){const w=mesh(new THREE.PlaneGeometry(2*W,2*W),glass('#3d9be0',.28),-(FV.all?drift:0),y);w.rotation.x=-Math.PI/2}
 if(FV.all){const b=mesh(new THREE.PlaneGeometry(2*W,2*W),solid('#5a4a36'),-drift,bed);b.rotation.x=-Math.PI/2}
 for(let i=0;i<o.nr;i++){const t=Math.PI+2*Math.PI*i/o.nr,A=[ra*Math.cos(t),eye,ra*Math.sin(t)],B=[(ra+o.la)*Math.cos(t)-drift,bed,(ra+o.la)*Math.sin(t)],c=Math.hypot(A[0]-B[0],A[1]-B[1],A[2]-B[2]),sag=Math.sqrt(Math.max(0,.375*c*(L-c))),P=[];
  for(let k=0;k<=30;k++){const u=k/30,q=A.map((v,j)=>v+(B[j]-v)*u);q[1]=Math.max(bed+.004,q[1]-4*sag*u*(1-u));P.push(new THREE.Vector3(...q))}
  mesh(new THREE.TubeGeometry(new THREE.CatmullRomCurve3(P),60,FV.all?.006:.002,6),solid(i?'#9c8b6a':'#ffd27a'));if(FV.all)mesh(new THREE.BoxGeometry(.1,.06,.1),solid('#8c8c8c'),B[0],bed+.03,B[2])}
 const ya3=y+.02,ax=-W;g.add(new THREE.ArrowHelper(new THREE.Vector3(1,0,0),new THREE.Vector3(ax-(FV.all?drift:0),ya3,0),W*.45,0x5cc3cf,W*.08,W*.04));
 FV.ctr=FV.all?[-drift/2,(bed+G.ht)/2,0]:[0,G.ht/2,0];FV.rad=FV.all?W*.62:Math.hypot(G.ht/2,f.R)*1.08;
 $('fglmsg').textContent=(s.sinks?'This unit does not float; it is drawn with the floater just under water. ':'')+'Yellow: floater. Blue sheet: water surface. The light rope is the upstream one, which carries the current; the others hang loose until the water rises. The unit is drawn upright, without its lean.';
 frender()}
function frender(){
 if(!F3||!FG||!F3.c.clientWidth)return;const{c,renderer,scene,camera}=F3,W=c.clientWidth,H=c.clientHeight,r=Math.min(2,devicePixelRatio||1);
 renderer.setPixelRatio(r);renderer.setSize(W,H,false);camera.aspect=W/H;const h=camera.fov*Math.PI/360,D=FV.rad/Math.sin(Math.min(h,Math.atan(Math.tan(h)*camera.aspect)))/FV.zoom,t=new THREE.Vector3(...FV.ctr),k=Math.cos(FV.pit);
 camera.position.set(Math.sin(FV.yaw)*k,Math.sin(FV.pit),Math.cos(FV.yaw)*k).multiplyScalar(D).add(t);camera.lookAt(t);camera.near=D*.01;camera.far=D+FV.rad*6;camera.updateProjectionMatrix();renderer.render(scene,camera)}
if(F3){const c=F3.c;let d;c.onpointerdown=e=>{d=[e.clientX,e.clientY];c.setPointerCapture(e.pointerId)};c.onpointerup=c.onpointercancel=()=>d=null;
 const turnF=(x,y)=>{FV.yaw-=x;FV.pit=Math.max(-1.5,Math.min(1.5,FV.pit+y));frender()};
 c.onpointermove=e=>{if(d){turnF((e.clientX-d[0])*.01,(e.clientY-d[1])*.01);d=[e.clientX,e.clientY]}};
 c.onkeydown=e=>{const q={ArrowLeft:[-.15,0],ArrowRight:[.15,0],ArrowUp:[0,.15],ArrowDown:[0,-.15]}[e.key];if(q){e.preventDefault();turnF(...q)}};
 new ResizeObserver(frender).observe(c)}
const fz=k=>{FV.zoom=Math.max(.4,Math.min(20,FV.zoom*k));frender()};$('fzin').onclick=()=>fz(1.2);$('fzout').onclick=()=>fz(1/1.2);
$('fside').onclick=()=>{FV.yaw=FV.pit=0;frender()};$('fiso').onclick=()=>{FV.yaw=.6;FV.pit=.2;FV.zoom=1;frender()};
const fview=all=>{FV.all=all;FV.zoom=1;$('funit').setAttribute('aria-pressed',!all);$('fall').setAttribute('aria-pressed',all);floater3d(+$('f-level').value)};$('funit').onclick=()=>fview(false);$('fall').onclick=()=>fview(true);
['fsee','fwater'].forEach(i=>$(i).onchange=()=>floater3d(+$('f-level').value));
$('fauto').onchange=e=>{S.fl.auto=e.target.checked;if(!S.fl.auto){S.fl.D=$('f-D').value;S.fl.H=$('f-H').value}store.set(S);floaterUpdate()};
$('freset').onclick=()=>{if(!confirm('Put all floater inputs back to their default values?'))return;S.fl={};FALL.forEach(([k,,d])=>$('f-'+k).value=d);$('f-set').value=20;$('f-tie').value='mid';$('f-level').value=0;store.set(S);floaterUpdate()};
const levelText=()=>{const v=+$('f-level').value;$('flevelv').textContent=(v>0?'+':'')+v.toFixed(2)+' m';return v};
let fwait;
function floaterSoon(){clearTimeout(fwait);fwait=setTimeout(floaterUpdate,150)} // after the last of several quick changes
document.addEventListener('input',e=>{const id=e.target.id;if(!id.startsWith('f-'))return;if(id=='f-level'){floater3d(levelText());return}
 S.fl[id.slice(2)]=e.target.value;store.set(S);if(id=='f-set')$('fsetv').textContent=e.target.value+' mm';floaterSoon()});
// Sizes for FloaterBuilder.cs, in mm. The water level is the normal one, with the pull of the ropes.
function floaterParams(){
 const g=FG,o=FO,s=floaterState(o,g,o.h,M.p.V),k={R:g.f.R,H:g.f.H,r:g.f.r,rt:g.f.rt,yF:g.yF,dr:g.dr,Rc:g.Rc,rh:g.rh,hb:g.hb,ht:g.ht,ro:g.ro,ri:g.ri,hub:g.hub,wS:g.wS,tr:g.tr,c0:g.c0,rb:g.rb,rtop:g.rtop,plate:M.Do/2,shaft:M.bore,water:s.y,depth:o.h,rp:g.rp,D:M.p.D};
 Object.keys(k).forEach(i=>k[i]=+(k[i]*1000).toFixed(6));Object.assign(k,{wall:o.wall,gap:o.gap,clr:o.clr,ratio:o.ratio,n:o.n,gen:o.gen,pump:o.pump});
 return Object.entries(k).map(([a,b])=>'f.'+a+'='+encodeURIComponent(b)).join('&')}
$('fbuild').onclick=()=>{const t=m=>$('fbuildmsg').textContent=m;
 if(!local)return t('Open this dashboard from the builder app to connect to SolidWorks.');if($('err').textContent||!FG)return t('Fix the inputs first.');
 if(floaterState(FO,FG,FO.h,M.p.V).sinks)return t('This unit does not float.');
 t('Progress is shown in the Commands panel at the top.');$('buildlog').textContent='';say('Sending build request to the desktop app...');
 chrome.webview.postMessage('floater\n'+params()+'&reuse='+($('reuse').checked?1:0)+'&'+floaterParams())};
fview(false);floaterUpdate();
