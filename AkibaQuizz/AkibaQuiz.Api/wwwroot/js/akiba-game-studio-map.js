import {mapPixel} from './akiba-board-layout-math.js';

// Read-only F5 geometry. Functional edits never alter the layout or the XYZ positions.
const colors={Neutral:'#64748b',Challenge:'#3478d5',Bonus:'#e7b749',Malus:'#db6274',Event:'#a16fde',Start:'#36b58c',Finish:'#eb8d49'};
const roles={Neutral:'Neutre',Challenge:'Épreuve',Bonus:'Bonus',Malus:'Malus',Event:'Événement',Start:'Départ',Finish:'Arrivée'};
const symbols={Neutral:'·',Challenge:'?',Bonus:'+',Malus:'−',Event:'!',Start:'D',Finish:'A'};
const validPosition=p=>p&&[p.x,p.y,p.z].every(Number.isFinite);
export function validateStudioPlan(data,editor){
 const d=data?.draft,m=data?.capture?.manifest?.map;
 if(!d||!m||!editor?.board||d.board.id!==editor.board.id||d.board.revision!==editor.board.revision)
  throw Error('Le plateau a changé. Rechargez le jeu avant toute affectation visuelle.');
 if(!Number.isSafeInteger(d.board.idCapture)||d.board.idCapture!==data.capture.capture?.id)
  throw Error('Capture de référence incohérente.');
 const b=m.bounds;
 if(m.projection!=="orthographic"||m.imageXAxis!=="+X"||m.imageYAxis!=="+Z"||!Number.isInteger(m.widthPx)||!Number.isInteger(m.heightPx)||m.widthPx<=0||m.heightPx<=0||
  !b||![b.minX,b.maxX,b.minZ,b.maxZ].every(Number.isFinite)||b.maxX<=b.minX||b.maxZ<=b.minZ)
  throw Error('Projection du plan invalide.');
 const expected=new Map(editor.cells.map(x=>[x.cellId,x]));
 const surfaces=new Map((data.geometry?.manifest?.surfaces??[]).map(s=>[s.id.toLowerCase(),s]));
 if(!Array.isArray(d.cells)||d.cells.length!==expected.size)throw Error('Liste des cases incompatible avec la révision du jeu.');
 const seen=new Set(),cells=[];
 for(const raw of d.cells){
  const c=raw.placement,p=raw.position,match=expected.get(c?.cellId),surface=surfaces.get(c?.surfaceId?.toLowerCase());
  if(!match||seen.has(c.cellId)||!surface||!validPosition(p)||match.surfaceId.toLowerCase()!==c.surfaceId.toLowerCase()||match.role!==c.role)
   throw Error('Géométrie des cases incohérente. Rechargez le plateau.');
  seen.add(c.cellId);const point=mapPixel(m,p);
  if(!Number.isFinite(point.x)||!Number.isFinite(point.y))throw Error('Position de case invalide.');
  cells.push({...match,level:surface.level??'Sans niveau',surfaceName:surface.name,position:p,px:point.x,py:point.y});
 }
 const links=new Map((d.network?.links??[]).map(l=>[l.linkId,l]));
 const paths=(d.paths??[]).flatMap(p=>{
  const l=links.get(p.linkId);
  return l&&seen.has(l.fromCellId)&&seen.has(l.toCellId)&&Array.isArray(p.points)&&p.points.length>=2&&p.points.every(validPosition)?
   [{...l,points:p.points.map(q=>mapPixel(m,q))}]:[];
 });
 return {board:d.board,map:m,cells,paths,levels:[...new Set(cells.map(c=>c.level))].sort((a,b)=>a.localeCompare(b,'fr',{numeric:true}))};
}
export function displayedKind(cell,mode,config){
 return cell.role==='Start'?'Start':cell.role==='Finish'&&mode==='AKIBA_QUEST'?'Finish':config?.kind??'Neutral';
}
export function studioHit(points,x,y,radius){
 let best=null,dist=Infinity;
 for(let i=points.length-1;i>=0;i--){
  const p=points[i],d=Math.hypot(p.x-x,p.y-y);
  if(d<=radius&&d<dist){best=p.cell;dist=d;}
 }
 return best;
}
export class StudioMap {
 constructor(host,callbacks){
  this.host=host;this.cb=callbacks;this.canvas=host.querySelector('#bg-plan');this.ctx=this.canvas.getContext('2d');
  this.plan=null;this.image=null;this.version=0;this.scale=1;this.fitScale=1;this.ox=0;this.oy=0;
  this.width=1;this.height=1;this.dpr=1;this.level='*';this.kind='*';this.labels=true;this.links=true;
  this.tool='select';this.radius=16;this.visual={mode:'',config:new Map(),selected:null,multi:new Set(),preview:new Set(),warning:new Set()};
  this.points=[];this.drag=null;
  this.canvas.addEventListener('pointerdown',e=>this.down(e));
  this.canvas.addEventListener('pointermove',e=>this.move(e));
  this.canvas.addEventListener('pointerup',e=>this.up(e));
  this.canvas.addEventListener('pointercancel',()=>{this.drag=null;});
  this.canvas.addEventListener('lostpointercapture',()=>{this.drag=null;});
  this.canvas.addEventListener('wheel',e=>{if(!this.plan)return;e.preventDefault();const p=this.pointer(e);this.zoom(Math.exp(-e.deltaY*.0015),p.x,p.y);},{passive:false});
  this.canvas.addEventListener('dragover',e=>{if(this.plan&&e.dataTransfer.types.includes('application/x-akiba-challenge')){e.preventDefault();e.dataTransfer.dropEffect='copy';}});
  this.canvas.addEventListener('drop',e=>{
   if(!this.plan)return;const value=e.dataTransfer.getData('application/x-akiba-challenge');if(!value)return;e.preventDefault();
   const p=this.pointer(e),c=studioHit(this.points,p.x,p.y,this.radius+7);if(c)this.cb.drop(c,Number(value));else this.cb.message('Déposez l’épreuve sur une case visible.',true);
  });
  this.canvas.addEventListener('keydown',e=>{
   if(!this.plan)return;
   if(e.key==='+'||e.key==='='){e.preventDefault();this.zoom(1.25);}
   if(e.key==='-'){e.preventDefault();this.zoom(.8);}
   if(e.key==='0'){e.preventDefault();this.fit();}
   if(['ArrowLeft','ArrowRight','ArrowUp','ArrowDown'].includes(e.key)){e.preventDefault();this.ox+=e.key==='ArrowLeft'?55:e.key==='ArrowRight'?-55:0;this.oy+=e.key==='ArrowUp'?55:e.key==='ArrowDown'?-55:0;this.draw();}
  });
  this.observer=new ResizeObserver(()=>this.resize());this.observer.observe(this.canvas);
 }
 clear(){this.version++;this.plan=null;this.image=null;this.points=[];this.drag=null;this.draw();}
 load(plan,url){
  const v=++this.version;this.plan=plan;this.image=null;this.level='*';this.kind='*';this.resize(true);this.fit();
  const img=new Image();
  img.onload=()=>{
   if(v!==this.version)return;
   if(img.naturalWidth!==plan.map.widthPx||img.naturalHeight!==plan.map.heightPx){this.cb.imageState('Le PNG ne correspond pas à la capture. Coordonnées seules.');return;}
   this.image=img;this.cb.imageState('');this.draw();
  };
  img.onerror=()=>{if(v===this.version)this.cb.imageState('PNG indisponible : les coordonnées du plateau restent affichées.');};
  img.src=url;
 }
 setVisual(v){this.visual=v;this.draw();}
 setOptions(opts){Object.assign(this,opts);this.canvas.style.cursor=this.tool==='pan'?'grab':'crosshair';this.draw();}
 pointer(e){const r=this.canvas.getBoundingClientRect();return {x:e.clientX-r.left,y:e.clientY-r.top};}
 resize(force=false){
  const r=this.canvas.getBoundingClientRect();if(r.width<2||r.height<2)return;
  const w=r.width,h=r.height,old=this.fitScale,dpr=Math.min(window.devicePixelRatio||1,2);
  if(!force&&w===this.width&&h===this.height&&dpr===this.dpr)return;
  const centerX=(this.width/2-this.ox)/this.scale,centerY=(this.height/2-this.oy)/this.scale;
  this.width=w;this.height=h;this.dpr=dpr;this.canvas.width=Math.round(w*dpr);this.canvas.height=Math.round(h*dpr);
  if(this.plan){
   this.fitScale=Math.max(.0001,Math.min(w/this.plan.map.widthPx,h/this.plan.map.heightPx)*.9);
   if(force||!old)this.fit();else{this.scale=this.fitScale*Math.min(20,Math.max(.5,this.scale/old));this.ox=w/2-centerX*this.scale;this.oy=h/2-centerY*this.scale;}
  }this.draw();
 }
 fit(){if(!this.plan)return;const m=this.plan.map;this.fitScale=Math.max(.0001,Math.min(this.width/m.widthPx,this.height/m.heightPx)*.9);this.scale=this.fitScale;
  this.ox=(this.width-m.widthPx*this.scale)/2;this.oy=(this.height-m.heightPx*this.scale)/2;this.draw();}
 zoom(f,x=this.width/2,y=this.height/2){if(!this.plan)return;const s=Math.min(this.fitScale*20,Math.max(this.fitScale*.5,this.scale*f));const z=s/this.scale;this.ox=x-(x-this.ox)*z;this.oy=y-(y-this.oy)*z;this.scale=s;this.draw();}
 focus(id){const c=this.plan?.cells.find(x=>x.cellId===id);if(!c)return;
  this.scale=Math.max(this.scale,this.fitScale*2);this.ox=this.width/2-c.px*this.scale;this.oy=this.height/2-c.py*this.scale;this.draw();}
 down(e){
  if(!this.plan||![0,1].includes(e.button))return;
  const p=this.pointer(e);this.drag={...p,ox:this.ox,oy:this.oy,pan:this.tool==='pan'||e.button===1,moved:false,pointer:e.pointerId};
  this.canvas.setPointerCapture(e.pointerId);
 }
 move(e){
  if(!this.plan)return;const p=this.pointer(e),d=this.drag;
  if(d&&d.pointer===e.pointerId){
   const dx=p.x-d.x,dy=p.y-d.y;if(Math.hypot(dx,dy)>4)d.moved=true;
   if(d.pan){this.ox=d.ox+dx;this.oy=d.oy+dy;this.canvas.style.cursor='grabbing';this.draw();}
  } else {
   const c=studioHit(this.points,p.x,p.y,this.radius+6);this.canvas.title=c?(c.label||'Case')+' · '+roles[displayedKind(c,this.visual.mode,this.visual.config.get(c.cellId))]+' · '+c.level:'Plan du plateau';
  }
 }
 up(e){
  const d=this.drag;if(!d||d.pointer!==e.pointerId)return;this.drag=null;
  this.canvas.style.cursor=this.tool==='pan'?'grab':'crosshair';
  if(d.pan||d.moved)return;
  const p=this.pointer(e),c=studioHit(this.points,p.x,p.y,this.radius+6);if(c)this.cb.select(c,this.tool==='multi'||e.ctrlKey||e.metaKey||e.shiftKey);
 }
 draw(){
  const c=this.ctx;if(!c)return;c.setTransform(this.dpr,0,0,this.dpr,0,0);c.clearRect(0,0,this.width,this.height);c.fillStyle='#101925';c.fillRect(0,0,this.width,this.height);
  this.points=[];if(!this.plan)return;
  const m=this.plan.map,point=p=>({x:this.ox+p.x*this.scale,y:this.oy+p.y*this.scale});
  c.fillStyle='#243749';c.fillRect(this.ox,this.oy,m.widthPx*this.scale,m.heightPx*this.scale);
  if(this.image){c.globalAlpha=.78;c.drawImage(this.image,this.ox,this.oy,m.widthPx*this.scale,m.heightPx*this.scale);c.globalAlpha=1;}
  const v=this.visual,all=this.plan.cells.filter(p=>(this.level==='*'||p.level===this.level));
  const visible=all.filter(p=>this.kind==='*'||(this.kind==='Incomplete'?v.warning.has(p.cellId):displayedKind(p,v.mode,v.config.get(p.cellId))===this.kind));
  const ids=new Set(visible.map(p=>p.cellId));
  if(this.links)for(const l of this.plan.paths){
   if(!ids.has(l.fromCellId)||!ids.has(l.toCellId))continue;
   c.beginPath();l.points.forEach((p,i)=>{const a=point(p);i?c.lineTo(a.x,a.y):c.moveTo(a.x,a.y);});c.strokeStyle='#132230';c.lineWidth=5;c.stroke();c.strokeStyle='#91d5ee';c.lineWidth=2;c.stroke();
   if(!l.bidirectional){const a=point(l.points.at(-2)),b=point(l.points.at(-1)),t=Math.atan2(b.y-a.y,b.x-a.x);if(Math.hypot(b.x-a.x,b.y-a.y)>12){const x=(a.x+b.x)/2,y=(a.y+b.y)/2;c.beginPath();c.moveTo(x,y);c.lineTo(x-9*Math.cos(t-.5),y-9*Math.sin(t-.5));c.moveTo(x,y);c.lineTo(x-9*Math.cos(t+.5),y-9*Math.sin(t+.5));c.stroke();}}
  }
  visible.sort((a,b)=>Number(a.cellId===v.selected)-Number(b.cellId===v.selected));
  for(const p of visible){
   const xy=point({x:p.px,y:p.py});if(xy.x<-80||xy.x>this.width+80||xy.y<-80||xy.y>this.height+80)continue;
   this.points.push({...xy,cell:p});
   const cfg=v.config.get(p.cellId),k=displayedKind(p,v.mode,cfg),r=this.radius,chosen=v.selected===p.cellId||v.multi.has(p.cellId),preview=v.preview.has(p.cellId);
   c.beginPath();for(let i=0;i<6;i++){const a=i*Math.PI/3,x=xy.x+r*Math.cos(a),y=xy.y+r*Math.sin(a);i?c.lineTo(x,y):c.moveTo(x,y);}c.closePath();
   c.fillStyle=preview?colors.Challenge:colors[k]??colors.Neutral;c.fill();
   c.strokeStyle=chosen?'#fff':preview?'#9df4ff':'#132230';c.lineWidth=chosen?3:2;c.setLineDash(preview?[4,3]:[]);c.stroke();c.setLineDash([]);
   c.font='700 11px system-ui';c.textAlign='center';c.textBaseline='middle';c.fillStyle=k==='Bonus'?'#17222f':'#fff';c.fillText(symbols[k]??'?',xy.x,xy.y);
   if(k==='Challenge'&&!preview){c.beginPath();c.arc(xy.x+r*.78,xy.y-r*.72,9,0,Math.PI*2);c.fillStyle='#e7f2ff';c.fill();c.fillStyle='#17222f';c.font='700 10px system-ui';c.fillText(String(cfg?.challengeIds?.length??0),xy.x+r*.78,xy.y-r*.72);}
   if(v.warning.has(p.cellId)){c.fillStyle='#ffd06a';c.beginPath();c.arc(xy.x-r*.75,xy.y-r*.7,6,0,Math.PI*2);c.fill();c.fillStyle='#17222f';c.font='700 9px system-ui';c.fillText('!',xy.x-r*.75,xy.y-r*.7);}
   if(this.labels||chosen){const t=String(p.label||p.cellId.slice(0,6)).slice(0,26);c.font='600 11px system-ui';const w=c.measureText(t).width+8;
    c.fillStyle='#101925e8';c.fillRect(xy.x-w/2,xy.y+r+3,w,16);c.fillStyle='#fff';c.fillText(t,xy.x,xy.y+r+11);}
  }
  this.cb.zoomLabel(Math.round(this.scale/this.fitScale*100)+' %');
  this.cb.visibleCount(visible.length);
 }
}
