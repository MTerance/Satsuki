import {position,local,inside,snapPoint,mapPixel,worldXZ} from './akiba-board-layout-math.js';
const root=document.getElementById('board-layout');
if(root) start(root);
function start(root) {
    const $=id=>root.querySelector('#bl-'+id);
    const canvas=$('canvas'),ctx=canvas.getContext('2d'),image=new Image();
    const editable=root.dataset.canEdit==='true';
    // Visual preference only: never part of a board draft or sent to its API.
    const markerSizes=[11,16,22,30],markerStorageKey='akiba.board.markerRadius.v1';
    let markerRadius=16;
    try {
        const saved=Number(localStorage.getItem(markerStorageKey));
        if(markerSizes.includes(saved))markerRadius=saved;
    } catch {}
    $('marker-size').value=String(markerRadius);
    let manifest,map,board,surfaces=new Map(),cells=[],grids=new Map();
    let active=null,selected=null,tool='select',copy=null,dirty=false,saving=false,ready=false;
    let scale=1,fitScale=1,offsetX=0,offsetY=0,w=1,h=1,dpr=1,drag=null,ghost=null;
    const status=(s,error=false)=>{$('status').textContent=s;$('status').classList.toggle('bl-error',error);};
    const current=()=>cells.find(c=>c.cellId===selected);
    const grid=()=>grids.get(active)||{surfaceId:active,snap:true,step:2};
    const role=s=>s.placementAllowed?(s.traversalAllowed?'Jeu + déplacement':'Cases uniquement'):(s.traversalAllowed?'Transit':'Non jouable');
    const color=s=>s.placementAllowed?(s.traversalAllowed?'#37d4b8':'#e9b64e'):(s.traversalAllowed?'#6ba9ff':'#a0a9ba');
    const fmt=n=>Number(n).toFixed(3);
    const xyz=p=>`X ${fmt(p.x)} · Y ${fmt(p.y)} · Z ${fmt(p.z)}`;
    const id=s=>s.toLowerCase();
    const vis=s=>s&&($('level').value==='*'||s.level===$('level').value)&&($('transit').checked||s.placementAllowed||!s.traversalAllowed);
    function option(select,value,text) { const o=document.createElement('option');o.value=value;o.textContent=text;select.append(o); }
    function screen(p) {const a=mapPixel(map,p);return {x:offsetX+a.x*scale,y:offsetY+a.y*scale};}
    function pointer(e) {const r=canvas.getBoundingClientRect();return {x:e.clientX-r.left,y:e.clientY-r.top};}
    function xz(p) {return worldXZ(map,{x:(p.x-offsetX)/scale,y:(p.y-offsetY)/scale});}
    function at(p,s) {const a=xz(p);return local(s,a.x,a.z);}
    function drawLine(a,b,stroke,width=1,dash=[]) {
        ctx.beginPath();ctx.setLineDash(dash);ctx.strokeStyle=stroke;ctx.lineWidth=width;
        ctx.moveTo(a.x,a.y);ctx.lineTo(b.x,b.y);ctx.stroke();ctx.setLineDash([]);
    }
    function text(p,t,fill='#fff',size=12) {
        ctx.font=`600 ${size}px system-ui`;ctx.textAlign='center';ctx.textBaseline='middle';
        const tw=ctx.measureText(t).width+10;
        ctx.fillStyle='#101a27dd';ctx.fillRect(p.x-tw/2,p.y-9,tw,18);
        ctx.fillStyle=fill;ctx.fillText(t,p.x,p.y);
    }
    function polygon(s) {
        ctx.beginPath();
        s.vertices.forEach((v,i)=>{const p=screen(v);if(i===0)ctx.moveTo(p.x,p.y);else ctx.lineTo(p.x,p.y);});
        ctx.closePath();
    }
    function drawGrid(s) {
        const g=grid();
        if(!g.snap||!Number.isFinite(g.step))return;
        const nu=Math.floor(s.width/(2*g.step)),nv=Math.floor(s.depth/(2*g.step));
        if(nu+nv>180)return; // avoid unreadable dense rendering; snapping remains exact.
        for(let i=-nu;i<=nu;i++){const u=.5+i*g.step/s.width;drawLine(screen(position(s,u,0)),screen(position(s,u,1)),'#d7f9ee66');}
        for(let i=-nv;i<=nv;i++){const v=.5+i*g.step/s.depth;drawLine(screen(position(s,0,v)),screen(position(s,1,v)),'#d7f9ee66');}
    }
    function marker(c,preview=false) {
        const s=surfaces.get(id(c.surfaceId));if(!vis(s))return;
        const p=screen(position(s,c.u,c.v)),highlight=c.cellId===selected;
        ctx.save();ctx.translate(p.x,p.y);
        ctx.beginPath();
        for(let i=0;i<6;i++){const a=i*Math.PI/3-Math.PI/6;const x=markerRadius*Math.cos(a),y=markerRadius*Math.sin(a);if(i===0)ctx.moveTo(x,y);else ctx.lineTo(x,y);}
        ctx.closePath();ctx.fillStyle=preview?'#f7d96c88':highlight?'#f7d96c':'#f3f5ff';ctx.fill();
        ctx.strokeStyle=highlight?'#fff':'#20304a';ctx.lineWidth=highlight?3:2;ctx.stroke();
        const angle=c.rotationDegrees*Math.PI/180;
        // The local U direction rotated toward V, projected through the actual frame.
        const center=position(s,c.u,c.v),ahead={x:center.x+Math.cos(angle)*s.axisU.x+Math.sin(angle)*s.axisV.x,
          z:center.z+Math.cos(angle)*s.axisU.z+Math.sin(angle)*s.axisV.z};
        const q=screen(ahead),len=Math.hypot(q.x-p.x,q.y-p.y)||1;
        drawLine({x:0,y:0},{x:markerRadius*.73*(q.x-p.x)/len,y:markerRadius*.73*(q.y-p.y)/len},'#1d3655',2);
        ctx.restore();
        if(!preview)text({x:p.x,y:p.y+markerRadius+10},c.label||c.cellId.slice(0,6),highlight?'#f7d96c':'#fff',11);
    }
    function render() {
        if(!ready)return;
        ctx.setTransform(dpr,0,0,dpr,0,0);ctx.clearRect(0,0,w,h);
        ctx.fillStyle='#101827';ctx.fillRect(0,0,w,h);
        if(image.complete&&image.naturalWidth) {
            ctx.globalAlpha=.67;ctx.drawImage(image,offsetX,offsetY,map.widthPx*scale,map.heightPx*scale);ctx.globalAlpha=1;
        }
        const visible=[...surfaces.values()].filter(vis).sort((a,b)=>(id(a.id)===active?1:0)-(id(b.id)===active?1:0));
        for(const s of visible) {
            polygon(s);ctx.fillStyle=color(s)+(id(s.id)===active?'50':'25');ctx.fill();
            ctx.strokeStyle=color(s);ctx.lineWidth=id(s.id)===active?3:1.5;ctx.stroke();
        }
        const a=surfaces.get(active);if(a&&vis(a)&&a.placementAllowed)drawGrid(a);
        if($('links').checked)for(const link of manifest.connections) {
            const from=surfaces.get(id(link.from.surfaceId)),to=surfaces.get(id(link.to.surfaceId));
            if(!vis(from)&&!vis(to))continue;
            const p=screen(link.from.position),q=screen(link.to.position);
            const both=vis(from)&&vis(to);
            drawLine(p,q,both?'#ffc078cc':'#ffc07888',both?2:1.5,[6,4]);
            for(const a of [p,q]){ctx.beginPath();ctx.arc(a.x,a.y,3,0,Math.PI*2);ctx.fillStyle='#ffc078';ctx.fill();}
            if(!link.bidirectional){const t=Math.atan2(q.y-p.y,q.x-p.x);drawLine(q,{x:q.x-9*Math.cos(t-.5),y:q.y-9*Math.sin(t-.5)},'#ffc078',2);drawLine(q,{x:q.x-9*Math.cos(t+.5),y:q.y-9*Math.sin(t+.5)},'#ffc078',2);}
            if(!both)text(vis(from)?q:p,(link.bidirectional?'↔ ':vis(from)?'→ ':'← ')+(vis(from)?to.level:from.level),'#ffc078',10);
        }
        for(const s of visible)text(screen(s.center),s.name+' · '+s.level,color(s),11);
        for(const c of cells)if(c.cellId!==selected)marker(c);
        if(current())marker(current());
        if(ghost)marker(ghost,true);
        $('zoom').textContent=Math.round(scale/fitScale*100)+' %';
    }
    function size(reset=false) {
        const r=canvas.getBoundingClientRect(),oldW=w,oldH=h;
        w=Math.max(1,r.width);h=Math.max(1,r.height);dpr=Math.min(window.devicePixelRatio||1,2);
        canvas.width=Math.round(w*dpr);canvas.height=Math.round(h*dpr);
        if(!map)return;
        fitScale=Math.max(.000001,Math.min(w/map.widthPx,h/map.heightPx)*.96);
        if(reset){scale=fitScale;offsetX=(w-map.widthPx*scale)/2;offsetY=(h-map.heightPx*scale)/2;}
        else{offsetX+=(w-oldW)/2;offsetY+=(h-oldH)/2;}
        render();
    }
    function zoom(f,p={x:w/2,y:h/2}) {
        const next=Math.max(fitScale*.5,Math.min(fitScale*50,scale*f)),ratio=next/scale;
        offsetX=p.x-(p.x-offsetX)*ratio;offsetY=p.y-(p.y-offsetY)*ratio;scale=next;render();
    }
    function refreshSurfaces() {
        const list=$('surface'),visible=[...surfaces.values()].filter(vis);
        list.replaceChildren();option(list,'','Choisir une surface');
        for(const s of visible)option(list,id(s.id),s.name+' — '+role(s));
        if(!visible.some(s=>id(s.id)===active))active=null;
        if(!active)active=id(visible.find(s=>s.placementAllowed)?.id||visible[0]?.id||'')||null;
        list.value=active||'';
        syncSurface();
    }
    function syncSurface() {
        const s=surfaces.get(active),g=grid();
        $('surface-info').textContent=s?`${role(s)} · ${s.level}\nY : ${fmt(Math.min(...s.vertices.map(v=>v.y)))} → ${fmt(Math.max(...s.vertices.map(v=>v.y)))}\n${fmt(s.width)} × ${fmt(s.depth)} u.`:'Aucune surface visible.';
        $('snap').checked=g.snap;$('step').value=g.step;
        $('snap').disabled=$('step').disabled=!editable||saving||!s?.placementAllowed;
        $('add').disabled=$('move').disabled=!editable||saving||!s?.placementAllowed;
        $('focus').disabled=!s;
    }
    function setTool(t) {
        if(!editable&&t!=='select'&&t!=='pan')return;
        tool=t;ghost=null;if(t!=='add')copy=null;
        for(const name of ['select','add','move','pan'])$(name).setAttribute('aria-pressed',String(t===name));
        $('help').textContent={select:'Cliquez une case ou une surface visible.',add:'Cliquez dans la surface active pour poser une case.',move:'Cliquez dans la surface active pour repositionner la case sélectionnée.',pan:'Glissez le plan. Molette : zoom.'}[t];
        canvas.style.cursor=t==='pan'?'grab':t==='select'?'default':'crosshair';render();
    }
    function refreshCells() {
        const list=$('cell-list');list.replaceChildren();
        for(const c of cells) {
            const s=surfaces.get(id(c.surfaceId));
            option(list,c.cellId,(c.label||c.cellId.slice(0,6))+' — '+s.name+' / '+s.level);
        }
        list.value=selected||'';$('count').textContent=cells.length;
        const c=current();$('cell-fields').disabled=!c||!editable||saving;
        for(const key of ['label','u','v'])$(key).value=c?.[key]??'';
        $('rotation').value=c?.rotationDegrees??'';
        $('position').textContent=c?xyz(position(surfaces.get(id(c.surfaceId)),c.u,c.v)):'X — · Y — · Z —';
        render();
    }
    function choose(c,changeSurface=true) {
        selected=c?.cellId||null;
        if(c&&changeSurface){const s=surfaces.get(id(c.surfaceId));$('level').value=s.level;active=id(s.id);refreshSurfaces();}
        refreshCells();
    }
    function markDirty() {
        if(!ready||!editable||saving)return;
        dirty=true;$('save').disabled=!editable||saving;status('Modifications non enregistrées.');
    }
    function applyGrid() {
        const s=surfaces.get(active),step=Number($('step').value);
        if(!editable||saving||!s?.placementAllowed)return;
        if(!Number.isFinite(step)||step<.05||step>1000){status('Pas de grille : 0,05 à 1000 unités.',true);syncSurface();return;}
        grids.set(active,{surfaceId:active,snap:$('snap').checked,step});markDirty();ghost=null;render();
    }
    function hitCell(p) {
        const candidates=cells.filter(c=>vis(surfaces.get(id(c.surfaceId)))).map(c=>{
            const q=screen(position(surfaces.get(id(c.surfaceId)),c.u,c.v));return {c,d:Math.hypot(p.x-q.x,p.y-q.y)};
        }).filter(x=>x.d<=markerRadius+3).sort((a,b)=>a.d-b.d);
        // Prefer the active surface if markers overlap.
        return candidates.find(x=>id(x.c.surfaceId)===active)?.c||candidates[0]?.c;
    }
    function place(p) {
        if(saving||!ready)return;
        if(tool==='select') {
            const c=hitCell(p);if(c){choose(c);return;}
            const matches=[...surfaces.values()].filter(s=>vis(s)&&inside(at(p,s)));
            if(matches.length===1){active=id(matches[0].id);refreshSurfaces();choose(null,false);}
            else if(matches.length>1)status('Surfaces superposées : choisissez explicitement la surface dans la liste.',true);
            else choose(null,false);
            return;
        }
        if(!editable||tool==='pan')return;
        const s=surfaces.get(active);
        if(!s?.placementAllowed||!vis(s)){status('Sélectionnez une surface autorisant le placement.',true);return;}
        const q=snapPoint(s,at(p,s),grid());
        if(!q){status('Le point est hors de la surface active.',true);return;}
        if(tool==='move') {
            const c=current();if(!c){status('Sélectionnez une case avant de la déplacer.',true);return;}
            Object.assign(c,q,{surfaceId:active});markDirty();choose(c,false);setTool('select');
        } else {
            if(cells.length>=2000){status('Maximum de 2000 cases.',true);return;}
            let n=cells.length+1;
            const labels=new Set(cells.map(c=>c.label));
            while(labels.has('Case '+n))n++;
            const c={cellId:crypto.randomUUID(),surfaceId:active,...q,rotationDegrees:copy?.rotationDegrees??0,label:'Case '+n};
            cells.push(c);copy=null;markDirty();choose(c,false);
            if(tool==='add')render();
        }
    }
    function updateFields() {
        const c=current();if(!c||!editable||saving)return;
        const u=$('u').valueAsNumber,v=$('v').valueAsNumber,rotation=$('rotation').valueAsNumber;
        if(!Number.isFinite(u)||!Number.isFinite(v)||u<0||u>1||v<0||v>1||!Number.isFinite(rotation)||rotation<0||rotation>=360){
            status('U/V doivent appartenir à [0,1] et la rotation à [0,360[.',true);refreshCells();return;
        }
        Object.assign(c,{label:$('label').value,u,v,rotationDegrees:rotation});markDirty();refreshCells();
    }
    function load(data) {
        board=data.draft.board;manifest=data.geometry.manifest;map=data.capture.manifest.map;
        surfaces=new Map(manifest.surfaces.map(s=>[id(s.id),s]));
        cells=data.draft.cells.map(c=>({...c.placement}));grids=new Map(data.draft.grids.map(g=>[id(g.surfaceId),g]));
        $('name').value=board.name;$('revision').textContent=board.revision;
        const level=$('level'),prior=level.value,levels=[...new Set(manifest.surfaces.map(s=>s.level))];
        level.replaceChildren();option(level,'*','Tous les niveaux');levels.forEach(l=>option(level,l,l));
        level.value=levels.includes(prior)||prior==='*'?prior:(manifest.surfaces.find(s=>s.placementAllowed)?.level||levels[0]||'*');
        ready=true;dirty=false;ghost=null;refreshSurfaces();refreshCells();$('save').disabled=true;
        $('surface-fields').disabled=false;$('tools').disabled=false;$('name').disabled=!editable;
        syncSurface();$('duplicate').disabled=!editable;status(editable?'Brouillon chargé.':'Lecture seule.');
    }
    async function save() {
        if(!ready||!dirty||saving||!editable)return;
        if(!$('name').value.trim()){status('Le nom du plateau est obligatoire.',true);return;}
        saving=true;root.classList.add('bl-saving');$('save').disabled=true;
        $('surface-fields').disabled=$('cell-fields').disabled=$('tools').disabled=$('name').disabled=true;
        status('Enregistrement…');
        const fd=new FormData($('token'));
        fd.set('payload',JSON.stringify({expectedRevision:board.revision,name:$('name').value,cells,grids:[...grids.values()]}));
        try {
            const response=await fetch(root.dataset.saveUrl,{method:'POST',body:fd,credentials:'same-origin',redirect:'error'});
            if(!response.ok){
                let message='HTTP '+response.status;
                try{message=(await response.json()).error||message;}catch{}
                if(response.status===409)message+=' Vos modifications restent dans cet onglet.';
                throw new Error(message);
            }
            const data=await response.json();
            saving=false;load(data);status('Révision '+board.revision+' enregistrée.');
        } catch(e){status('Enregistrement non confirmé : '+e.message,true);}
        finally{
            saving=false;root.classList.remove('bl-saving');$('name').disabled=!editable;
            $('surface-fields').disabled=false;$('tools').disabled=false;syncSurface();refreshCells();$('save').disabled=!dirty||!editable;
        }
    }
    $('marker-size').addEventListener('change',()=>{
        const value=Number($('marker-size').value);
        if(!markerSizes.includes(value))return;
        markerRadius=value;
        try { localStorage.setItem(markerStorageKey,String(markerRadius)); } catch {}
        render();
    });
    $('level').addEventListener('change',()=>{ghost=null;refreshSurfaces();render();});
    $('surface').addEventListener('change',()=>{active=$('surface').value||null;ghost=null;syncSurface();render();});
    for(const n of ['transit','links'])$(n).addEventListener('change',()=>{refreshSurfaces();render();});
    for(const n of ['snap','step'])$(n).addEventListener('change',applyGrid);
    for(const n of ['select','add','move','pan'])$(n).addEventListener('click',()=>setTool(n));
    $('cell-list').addEventListener('change',()=>choose(cells.find(c=>c.cellId===$('cell-list').value)));
    for(const n of ['label','u','v','rotation'])$(n).addEventListener('change',updateFields);
    $('name').addEventListener('input',markDirty);
    $('duplicate').addEventListener('click',()=>{if(current()&&editable&&!saving){setTool('add');copy={...current()};status('Cliquez la destination de la copie.');}});
    $('delete').addEventListener('click',()=>{if(current()&&editable&&!saving){cells=cells.filter(c=>c.cellId!==selected);selected=null;markDirty();refreshCells();}});
    $('save').addEventListener('click',save);
    $('focus').addEventListener('click',()=>{
        const s=surfaces.get(active);if(!s)return;
        const pts=s.vertices.map(v=>mapPixel(map,v));
        const minX=Math.min(...pts.map(p=>p.x)),maxX=Math.max(...pts.map(p=>p.x));
        const minY=Math.min(...pts.map(p=>p.y)),maxY=Math.max(...pts.map(p=>p.y));
        scale=Math.min(fitScale*50,w*.7/Math.max(1,maxX-minX),h*.7/Math.max(1,maxY-minY));
        offsetX=w/2-(minX+maxX)/2*scale;offsetY=h/2-(minY+maxY)/2*scale;render();
    });
    $('fit').addEventListener('click',()=>size(true));$('plus').addEventListener('click',()=>zoom(1.3));$('minus').addEventListener('click',()=>zoom(1/1.3));
    canvas.addEventListener('wheel',e=>{if(ready){e.preventDefault();zoom(e.deltaY<0?1.12:1/1.12,pointer(e));}},{passive:false});
    canvas.addEventListener('pointerdown',e=>{
        if(!ready)return;
        if(e.button===1||tool==='pan'){e.preventDefault();drag=pointer(e);canvas.setPointerCapture(e.pointerId);canvas.style.cursor='grabbing';}
        else if(e.button===0)place(pointer(e));
    });
    canvas.addEventListener('pointermove',e=>{
        if(!ready)return;const p=pointer(e);
        if(drag){offsetX+=p.x-drag.x;offsetY+=p.y-drag.y;drag=p;render();return;}
        const s=surfaces.get(active),a=s?at(p,s):null;
        $('pointer').textContent=inside(a)?xyz(position(s,a.u,a.v)):'X — · Y — · Z —';
        const q=s?.placementAllowed&&editable&&!saving&&(tool==='add'||tool==='move')?snapPoint(s,a,grid()):null;
        ghost=q?{cellId:'preview',surfaceId:active,...q,rotationDegrees:(tool==='move'?current():copy)?.rotationDegrees??0}:null;render();
    });
    for(const event of ['pointerup','pointercancel','lostpointercapture'])canvas.addEventListener(event,()=>{drag=null;canvas.style.cursor=tool==='pan'?'grab':tool==='select'?'default':'crosshair';});
    canvas.addEventListener('pointerleave',()=>{ghost=null;render();});
    window.addEventListener('beforeunload',e=>{if(dirty){e.preventDefault();e.returnValue='';}});
    new ResizeObserver(()=>size()).observe(canvas);
    async function init() {
        try {
            const r=await fetch(root.dataset.dataUrl,{credentials:'same-origin',redirect:'error'});
            if(!r.ok)throw new Error('HTTP '+r.status);
            load(await r.json());size(true);
            image.onload=render;image.onerror=()=>status('Image de référence indisponible ; vérifiez la capture.',true);
            image.src=root.dataset.mapUrl;
        }catch(e){status('Chargement impossible : '+e.message,true);}
    }
    init();
}
