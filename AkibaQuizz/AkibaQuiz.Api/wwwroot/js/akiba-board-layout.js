import {position,local,inside,snapPoint,mapPixel,worldXZ} from './akiba-board-layout-math.js';
import {footprint,suggest,walk,path} from './akiba-board-network.js';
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
    let network={defaultDiameter:2,minimumSpacing:0,links:[]},routeSteps=null,selectedLink=null,connectSource=null;
    let active=null,selected=null,tool='select',copy=null,dirty=false,saving=false,ready=false;
    let scale=1,fitScale=1,offsetX=0,offsetY=0,w=1,h=1,dpr=1,drag=null,ghost=null;
    const status=(s,error=false)=>{$('status').textContent=s;$('status').classList.toggle('bl-error',error);};
    const current=()=>cells.find(c=>c.cellId===selected);
    const toolNames=['select','add','move','connect','pan','settings'];
    const cursor=()=>tool==='pan'?'grab':['add','move','connect'].includes(tool)&&editable?'crosshair':'default';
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
    function cellName(c) {return c?.label||c?.cellId.slice(0,6)||'Case absente';}
    function findCell(cid) {return cells.find(c=>c.cellId===cid);}
    function connectionName(step) {
        const c=manifest.connections.find(c=>id(c.id)===step.connectionId);
        if(!c)return 'Transition absente';
        const a=surfaces.get(id((step.reverse?c.to:c.from).surfaceId)),b=surfaces.get(id((step.reverse?c.from:c.to).surfaceId));
        return c.name+' — '+a.name+' → '+b.name+' ('+c.kind+')';
    }
    function endpoints(){return [findCell($('from').value),findCell($('to').value)];}
    function routePoints(l) {
        return path(manifest,surfaces,findCell(l.fromCellId),findCell(l.toCellId),l.steps,l.bidirectional);
    }
    function drawFootprint(c,preview=false) {
        const s=surfaces.get(id(c.surfaceId));if(!vis(s))return;
        const vertices=footprint(s,c,network.defaultDiameter).map(screen);
        ctx.beginPath();vertices.forEach((v,i)=>{if(i===0)ctx.moveTo(v.x,v.y);else ctx.lineTo(v.x,v.y);});ctx.closePath();
        ctx.fillStyle=preview?'#f7d96c44':c.cellId===selected?'#f7d96c66':'#50e5df35';ctx.fill();
        ctx.strokeStyle=preview||c.cellId===selected?'#f7d96c':'#50e5df';ctx.lineWidth=2;ctx.stroke();
    }
    function drawRoute(l,preview=false) {
        const a=findCell(l.fromCellId),b=findCell(l.toCellId);
        if(!a||!b||(!vis(surfaces.get(id(a.surfaceId)))&&!vis(surfaces.get(id(b.surfaceId)))))return;
        const points=routePoints(l);if(!points)return;
        const highlight=l.linkId===selectedLink||preview,stroke=highlight?'#f7d96c':'#40dcff';
        const p=points.map(screen),dash=preview?[6,4]:[];
        for(let i=1;i<p.length;i++){
            const a=p[i-1],b=p[i];drawLine(a,b,'#081827bb',highlight?6:5,dash);drawLine(a,b,stroke,highlight?3.5:2.5,dash);
            if(Math.hypot(b.x-a.x,b.y-a.y)<12)continue;
            const arrow=(start,end)=>{
                const q={x:start.x+(end.x-start.x)*.58,y:start.y+(end.y-start.y)*.58},t=Math.atan2(end.y-start.y,end.x-start.x);
                drawLine(q,{x:q.x-8*Math.cos(t-.5),y:q.y-8*Math.sin(t-.5)},stroke,2);
                drawLine(q,{x:q.x-8*Math.cos(t+.5),y:q.y-8*Math.sin(t+.5)},stroke,2);
            };
            arrow(a,b);if(l.bidirectional)arrow(b,a);
        }
    }
    function refreshNetwork() {
        const from=$('from').value,to=$('to').value;
        for(const [name,value] of [['from',from],['to',to]]){
            const sel=$(name);sel.replaceChildren();option(sel,'','Choisir une case');
            for(const c of cells){const s=surfaces.get(id(c.surfaceId));option(sel,c.cellId,cellName(c)+' · '+s.name+' / '+s.level);}
            sel.value=findCell(value)?value:'';
        }
        const list=$('link-list');list.replaceChildren();
        for(const l of network.links)option(list,l.linkId,cellName(findCell(l.fromCellId))+(l.bidirectional?' ↔ ':' → ')+cellName(findCell(l.toCellId)));
        list.value=selectedLink||'';$('link-count').textContent=network.links.length;
        const link=network.links.find(l=>l.linkId===selectedLink);
        $('link-info').textContent=link?(link.steps.length?link.steps.map(connectionName).join('\n'):'Liaison locale directe.'):'Choisissez une liaison pour afficher son trajet.';
        $('delete-link').disabled=!link||!editable||saving;
        $('network-fields').disabled=!editable||saving;
        $('size-fields').disabled=!editable||saving;
        refreshRoute();
        syncInspector();
    }
    function refreshRoute() {
        const [a,b]=endpoints(),two=$('two-way').checked;
        const sel=$('next-step');sel.replaceChildren();option(sel,'','Choisir une transition');
        let info='Choisissez les deux cases.';
        let valid=false;
        if(a&&b&&a!==b){
            if(routeSteps===null)info='Aucun trajet proposé dans ce sens. Essayez le trajet manuel ou vérifiez les liaisons SSS.';
            else {
                const state=walk(manifest,a.surfaceId,routeSteps,two);
                if(state){
                    const dest=id(b.surfaceId);
                    valid=state.at===dest&&(id(a.surfaceId)===dest)===(routeSteps.length===0);
                    info=routeSteps.length?routeSteps.map(connectionName).join('\n'):'Trajet local / début du trajet.';
                    info+='\n'+(valid?'Destination atteinte.':'Position actuelle : '+surfaces.get(state.at).name);
                    if(!valid)for(const e of state.next)option(sel,e.connectionId+':'+Number(e.reverse),connectionName(e));
                }else info='Trajet invalide. Recommencez ou modifiez le sens.';
            }
            if(network.links.some(l=>(l.fromCellId===a.cellId&&l.toCellId===b.cellId)||(l.fromCellId===b.cellId&&l.toCellId===a.cellId))){
                info+='\nCes cases sont déjà reliées.';valid=false;
            }
        }
        $('route-info').textContent=info;
        $('add-link').disabled=!valid||!editable||saving||network.links.length>=4000||network.links.reduce((sum,l)=>sum+l.steps.length,0)+(routeSteps?.length??0)>16000;
        $('append-step').disabled=sel.options.length<=1||!editable||saving;
        render();
    }
    function propose() {
        const [a,b]=endpoints();
        routeSteps=a&&b&&a!==b?suggest(manifest,a.surfaceId,b.surfaceId,$('two-way').checked):null;
        refreshRoute();
    }
    function markValidation(report) {
        $('validation-state').textContent='Contrôle de la révision '+board.revision+' (les brouillons incomplets restent enregistrables).';
        for(const key of ['geometry','rush','quest']){
            const list=$('issues-'+key);list.replaceChildren();
            const all=report[key]||[];
            if(!all.length){const li=document.createElement('li');li.textContent='Aucune anomalie détectée.';list.append(li);}
            for(const issue of all){
                const li=document.createElement('li');
                li.textContent=issue.message+' ';
                for(const cid of [issue.cellId,issue.otherCellId]){
                    const c=findCell(cid);if(!c)continue;
                    const button=document.createElement('button');button.type='button';button.textContent=cellName(c);
                    button.addEventListener('click',()=>{
                        choose(c);
                        if(!['select','add','move'].includes(tool))status('Case localisée. Outil Sélectionner pour afficher ses propriétés.');
                    });li.append(button);
                }
                list.append(li);
            }
        }
    }
    function marker(c,preview=false) {
        const s=surfaces.get(id(c.surfaceId));if(!vis(s))return;
        const p=screen(position(s,c.u,c.v)),highlight=c.cellId===selected;
        if(!$('markers').checked){
            ctx.beginPath();ctx.arc(p.x,p.y,3,0,Math.PI*2);ctx.fillStyle=highlight?'#f7d96c':'#fff';ctx.fill();
            if(highlight&&!preview)text({x:p.x,y:p.y+12},cellName(c),'#f7d96c',11);
            return;
        }
        ctx.save();ctx.translate(p.x,p.y);
        ctx.beginPath();
        for(let i=0;i<6;i++){const a=i*Math.PI/3-Math.PI/6;const x=markerRadius*Math.cos(a),y=markerRadius*Math.sin(a);if(i===0)ctx.moveTo(x,y);else ctx.lineTo(x,y);}
        ctx.closePath();ctx.fillStyle=preview?'#f7d96c88':highlight?'#f7d96c':c.role==='Start'?'#86efac':c.role==='Finish'?'#f9a8d4':'#f3f5ff';ctx.fill();
        ctx.strokeStyle=highlight?'#fff':'#20304a';ctx.lineWidth=highlight?3:2;ctx.stroke();
        const angle=c.rotationDegrees*Math.PI/180;
        // The local U direction rotated toward V, projected through the actual frame.
        const center=position(s,c.u,c.v),ahead={x:center.x+Math.cos(angle)*s.axisU.x+Math.sin(angle)*s.axisV.x,
          z:center.z+Math.cos(angle)*s.axisU.z+Math.sin(angle)*s.axisV.z};
        const q=screen(ahead),len=Math.hypot(q.x-p.x,q.y-p.y)||1;
        drawLine({x:0,y:0},{x:markerRadius*.73*(q.x-p.x)/len,y:markerRadius*.73*(q.y-p.y)/len},'#1d3655',2);
        ctx.restore();
        if(!preview)text({x:p.x,y:p.y+markerRadius+10},cellName(c)+(c.role==='Start'?' · D':c.role==='Finish'?' · A':''),highlight?'#f7d96c':'#fff',11);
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
        const a=surfaces.get(active);if(a&&vis(a)&&a.placementAllowed&&['add','move'].includes(tool))drawGrid(a);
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
        if($('network-visible').checked)for(const l of network.links)drawRoute(l);
        const [from,to]=endpoints();
        if(tool==='connect'&&routeSteps&&from&&to&&$('network-visible').checked)drawRoute({fromCellId:from.cellId,toCellId:to.cellId,steps:routeSteps,bidirectional:$('two-way').checked},true);
        if($('footprints').checked){
            for(const c of cells)drawFootprint(c);
            if(ghost)drawFootprint(ghost,true);
        }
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
        $('focus').disabled=!s;
        syncInspector();
    }
    function syncInspector() {
        // Keep all controls mounted. Switching tools changes visibility only;
        // it must not clear a draft, selection, zoom, grid, or route.
        const hasCell=!!current();
        const show=(name,on)=>{$(name).hidden=!on;};
        show('surface-fields',['select','add','move','pan'].includes(tool));
        show('grid-controls',['add','move'].includes(tool));
        show('size-fields',tool==='settings');
        show('cell-list-fields',['select','add','move'].includes(tool));
        show('cell-list-help',tool==='add');
        show('cell-fields',['select','add','move'].includes(tool)&&hasCell);
        show('cell-name-fields',['select','add','move'].includes(tool)&&hasCell);
        show('duplicate',tool==='add'&&editable);
        show('delete',tool!=='move'&&editable);
        show('case-actions',editable&&tool!=='move');
        show('network-fields',tool==='connect'&&editable);
        show('link-list-fields',tool==='connect');
        $('tools').disabled=!ready||saving;
        $('select').disabled=$('pan').disabled=$('settings').disabled=$('connect').disabled=!ready||saving;
        $('add').disabled=$('move').disabled=!ready||!editable||saving;
        $('network-fields').disabled=!ready||!editable||saving||cells.length<2;
        $('size-fields').disabled=!ready||!editable||saving;
        $('cell-name-fields').disabled=$('cell-fields').disabled=!ready||!editable||saving||!hasCell;
        $('surface-fields').disabled=!ready||saving;
        $('level').disabled=!ready;
        $('duplicate').disabled=!editable||saving||!hasCell;
        for(const name of toolNames)$(name).setAttribute('aria-pressed',String(tool===name));
        $('inspector-title').textContent={
            select:'Sélection',add:'Ajouter une case',move:'Déplacer une case',connect:'Liaisons',
            pan:'Navigation',settings:'Réglages du plateau'
        }[tool];
        const help=!ready?'Chargement du plateau…':{
            select:'Cliquez une case ou une surface, ou choisissez une case dans la liste.',
            add:'Choisissez une surface et cliquez sur le plan. Renommez la dernière case dans les propriétés.',
            move:hasCell?'Cliquez la nouvelle position. Choisissez une autre case dans la liste pour la déplacer à son tour.':'Choisissez une case à déplacer dans la liste ou sur le plan.',
            pan:'Glissez le plan pour déplacer la vue. Molette : zoom. Vous pouvez centrer la surface active.',
            connect:editable?(cells.length<2?'Créez au moins deux cases avant de les relier.':'Cliquez la source puis la destination, ou utilisez les listes. Vous pouvez enchaîner les liaisons.'):'Choisissez une liaison pour consulter son trajet.',
            settings:'Ajustez le diamètre standard et l’espacement minimal. La taille des repères reste un réglage d’affichage.'
        }[tool];
        if($('help').textContent!==help)$('help').textContent=help;
    }
    function setTool(t) {
        if(!ready||saving||!toolNames.includes(t)||(!editable&&['add','move'].includes(t)))return;
        if(t!==tool){
            tool=t;ghost=null;if(t!=='add')copy=null;if(t!=='connect')connectSource=null;
            $('inspector').scrollTop=0;
        }
        syncInspector();canvas.style.cursor=cursor();render();
    }
    function refreshCaseList() {
        const list=$('cell-list');list.replaceChildren();
        for(const c of cells) {
            const s=surfaces.get(id(c.surfaceId));
            option(list,c.cellId,(c.label||c.cellId.slice(0,6))+' — '+s.name+' / '+s.level);
        }
        list.value=selected||'';$('count').textContent=cells.length;
    }
    function refreshCells() {
        refreshCaseList();
        const c=current();
        for(const key of ['label','u','v'])$(key).value=c?.[key]??'';
        $('rotation').value=c?.rotationDegrees??'';
        $('diameter').value=c?.diameter??'';$('role').value=c?.role??'Normal';
        $('position').textContent=c?xyz(position(surfaces.get(id(c.surfaceId)),c.u,c.v)):'X — · Y — · Z —';
        refreshNetwork();syncInspector();render();
    }
    function choose(c,changeSurface=true) {
        selected=c?.cellId||null;
        if(c&&changeSurface){const s=surfaces.get(id(c.surfaceId));$('level').value=s.level;active=id(s.id);refreshSurfaces();}
        refreshCells();
        if(c&&changeSurface&&['select','add'].includes(tool))$('inspector').scrollTop=0;
    }
    function markDirty() {
        if(!ready||!editable||saving)return;
        dirty=true;$('validation-state').textContent='Modifications locales : enregistrez pour actualiser les contrôles.';$('save').disabled=!editable||saving;status('Modifications non enregistrées.');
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
        }).filter(x=>{
            if(x.d<=($('markers').checked?markerRadius+3:7))return true;
            if(!$('footprints').checked)return false;
            const s=surfaces.get(id(x.c.surfaceId)),poly=footprint(s,x.c,network.defaultDiameter).map(screen);
            let sign=0;
            for(let i=0;i<poly.length;i++){
                const a=poly[i],b=poly[(i+1)%poly.length],cross=(b.x-a.x)*(p.y-a.y)-(b.y-a.y)*(p.x-a.x);
                if(Math.abs(cross)<1e-8)continue;
                if(sign&&Math.sign(cross)!==sign)return false;
                sign=Math.sign(cross);
            }
            return true;
        }).sort((a,b)=>a.d-b.d);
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
        if(!editable||tool==='pan'||tool==='settings')return;
        if(tool==='connect'){
            const c=hitCell(p);if(!c){status('Cliquez un repère de case.',true);return;}
            if(!connectSource){connectSource=c.cellId;$('from').value=c.cellId;$('to').value='';routeSteps=null;choose(c);status('Cliquez maintenant la destination.');}
            else if(c.cellId!==connectSource){$('from').value=connectSource;$('to').value=c.cellId;connectSource=null;propose();status('Vérifiez le trajet puis confirmez la liaison.');}
            return;
        }
        if(tool!=='add'&&tool!=='move')return;
        if(tool==='move'&&!current()){
            const c=hitCell(p);
            if(c)choose(c);else status('Sélectionnez une case avant de la déplacer.',true);
            return;
        }
        const s=surfaces.get(active);
        if(!s?.placementAllowed||!vis(s)){status('Sélectionnez une surface autorisant le placement.',true);return;}
        const q=snapPoint(s,at(p,s),grid());
        if(!q){status('Le point est hors de la surface active.',true);return;}
        if(tool==='move') {
            const c=current();if(!c){status('Sélectionnez une case avant de la déplacer.',true);return;}
            if(id(c.surfaceId)!==active&&network.links.some(l=>l.fromCellId===c.cellId||l.toCellId===c.cellId)){
                status('Supprimez les liaisons de cette case avant de changer sa surface.',true);return;
            }
            Object.assign(c,q,{surfaceId:active});markDirty();choose(c,false);
        } else {
            if(cells.length>=2000){status('Maximum de 2000 cases.',true);return;}
            let n=cells.length+1;
            const labels=new Set(cells.map(c=>c.label));
            while(labels.has('Case '+n))n++;
            const c={cellId:crypto.randomUUID(),surfaceId:active,...q,rotationDegrees:copy?.rotationDegrees??0,label:'Case '+n,diameter:copy?.diameter??null,role:'Normal'};
            cells.push(c);copy=null;markDirty();choose(c,false);$('inspector').scrollTop=0;
            if(tool==='add')render();
        }
    }
    function renameCell() {
        const c=current();if(!c||!editable||saving||!ready||!['select','add','move'].includes(tool))return;
        const label=$('label').value;
        if(label.length>80||label===(c.label??''))return;
        // Update the model while typing, not through the UV/rotation validator.
        // Do not rebuild the text input: preserve its focus and caret.
        c.label=label;markDirty();refreshCaseList();refreshNetwork();render();
    }
    function updateFields() {
        const c=current();if(!c||!editable||saving)return;
        const u=$('u').valueAsNumber,v=$('v').valueAsNumber,rotation=$('rotation').valueAsNumber;
        if(!Number.isFinite(u)||!Number.isFinite(v)||u<0||u>1||v<0||v>1||!Number.isFinite(rotation)||rotation<0||rotation>=360){
            status('U/V doivent appartenir à [0,1] et la rotation à [0,360[.',true);refreshCells();return;
        }
        const diameter=$('diameter').value===''?null:$('diameter').valueAsNumber;
        if(diameter!==null&&(!Number.isFinite(diameter)||diameter<.05||diameter>1000)){status('Diamètre : 0,05 à 1000 unités.',true);refreshCells();return;}
        Object.assign(c,{u,v,rotationDegrees:rotation,diameter,role:$('role').value});markDirty();refreshCells();
    }
    function load(data) {
        board=data.draft.board;manifest=data.geometry.manifest;map=data.capture.manifest.map;
        surfaces=new Map(manifest.surfaces.map(s=>[id(s.id),s]));
        cells=data.draft.cells.map(c=>({...c.placement}));grids=new Map(data.draft.grids.map(g=>[id(g.surfaceId),g]));
        network=data.draft.network;
        routeSteps=null;connectSource=null;
        if(!network.links.some(l=>l.linkId===selectedLink))selectedLink=null;
        if(!current())selected=null;
        $('diameter-default').value=network.defaultDiameter;$('spacing').value=network.minimumSpacing;
        $('name').value=board.name;$('revision').textContent=board.revision;
        const level=$('level'),prior=level.value,levels=[...new Set(manifest.surfaces.map(s=>s.level))];
        level.replaceChildren();option(level,'*','Tous les niveaux');levels.forEach(l=>option(level,l,l));
        level.value=levels.includes(prior)||prior==='*'?prior:(manifest.surfaces.find(s=>s.placementAllowed)?.level||levels[0]||'*');
        ready=true;dirty=false;ghost=null;refreshSurfaces();refreshCells();$('save').disabled=true;
        $('surface-fields').disabled=false;$('tools').disabled=false;$('name').disabled=!editable;
        syncSurface();syncInspector();canvas.style.cursor=cursor();markValidation(data.draft.validation);status(editable?'Brouillon chargé.':'Lecture seule.');
    }
    async function save() {
        if(!ready||!dirty||saving||!editable)return;
        if(!$('name').value.trim()){status('Le nom du plateau est obligatoire.',true);return;}
        saving=true;$('network-fields').disabled=$('size-fields').disabled=$('delete-link').disabled=true;root.classList.add('bl-saving');$('save').disabled=true;
        $('surface-fields').disabled=$('cell-fields').disabled=$('cell-name-fields').disabled=$('tools').disabled=$('name').disabled=true;
        status('Enregistrement…');
        const fd=new FormData($('token'));
        fd.set('payload',JSON.stringify({expectedRevision:board.revision,name:$('name').value,cells,grids:[...grids.values()],network}));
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
    $('level').addEventListener('change',()=>{if(!ready)return;ghost=null;refreshSurfaces();render();});
    $('surface').addEventListener('change',()=>{if(!ready)return;active=$('surface').value||null;ghost=null;syncSurface();render();});
    for(const n of ['transit','links','network-visible','footprints','markers'])$(n).addEventListener('change',()=>{if(!ready)return;refreshSurfaces();render();});
    for(const n of ['snap','step'])$(n).addEventListener('change',applyGrid);
    for(const n of toolNames)$(n).addEventListener('click',()=>setTool(n));
    $('cell-list').addEventListener('change',()=>choose(cells.find(c=>c.cellId===$('cell-list').value)));
    $('label').addEventListener('input',renameCell);
    $('label').addEventListener('change',renameCell);
    for(const n of ['u','v','rotation','diameter','role'])$(n).addEventListener('change',updateFields);
    $('name').addEventListener('input',markDirty);
    $('duplicate').addEventListener('click',()=>{if(tool==='add'&&current()&&editable&&!saving){copy={...current()};status('Cliquez la destination de la copie.');}});
    $('delete').addEventListener('click',()=>{if(current()&&editable&&!saving){const linked=network.links.filter(l=>l.fromCellId===selected||l.toCellId===selected);
        if(linked.length&&!window.confirm('Supprimer également les '+linked.length+' liaisons de cette case ?'))return;
        network.links=network.links.filter(l=>l.fromCellId!==selected&&l.toCellId!==selected);routeSteps=null;
        cells=cells.filter(c=>c.cellId!==selected);selected=null;markDirty();refreshCells();}});
    $('save').addEventListener('click',save);
    for(const n of ['diameter-default','spacing'])$(n).addEventListener('change',()=>{
        if(!editable||saving)return;
        const d=$('diameter-default').valueAsNumber,gap=$('spacing').valueAsNumber;
        if(!Number.isFinite(d)||d<.05||d>1000||!Number.isFinite(gap)||gap<0||gap>1000){
            status('Dimensions invalides.',true);$('diameter-default').value=network.defaultDiameter;$('spacing').value=network.minimumSpacing;return;
        }
        network.defaultDiameter=d;network.minimumSpacing=gap;markDirty();render();
    });
    for(const n of ['from','to','two-way'])$(n).addEventListener('change',propose);
    $('suggest').addEventListener('click',propose);
    $('reset-route').addEventListener('click',()=>{routeSteps=[];refreshRoute();});
    $('append-step').addEventListener('click',()=>{
        const value=$('next-step').value;if(!value||routeSteps===null)return;
        const [connectionId,reverse]=value.split(':');routeSteps.push({connectionId,reverse:reverse==='1'});refreshRoute();
    });
    $('add-link').addEventListener('click',()=>{
        if(saving||!editable||tool!=='connect'||$('add-link').disabled)return;
        const [a,b]=endpoints();
        const link={linkId:crypto.randomUUID(),fromCellId:a.cellId,toCellId:b.cellId,bidirectional:$('two-way').checked,steps:routeSteps.map(s=>({...s}))};
        network.links.push(link);selectedLink=link.linkId;routeSteps=null;connectSource=null;
        $('from').value='';$('to').value='';markDirty();refreshNetwork();
        status('Liaison ajoutée. Cliquez une autre source pour continuer.');
    });
    $('link-list').addEventListener('change',()=>{
        selectedLink=$('link-list').value||null;
        const link=network.links.find(l=>l.linkId===selectedLink);
        if(link){$('level').value='*';refreshSurfaces();}refreshNetwork();
    });
    $('delete-link').addEventListener('click',()=>{
        if(!editable||saving||!selectedLink)return;
        network.links=network.links.filter(l=>l.linkId!==selectedLink);selectedLink=null;markDirty();refreshNetwork();
    });
    $('focus').addEventListener('click',()=>{
        const s=surfaces.get(active);if(!s)return;
        const pts=s.vertices.map(v=>mapPixel(map,v));
        const minX=Math.min(...pts.map(p=>p.x)),maxX=Math.max(...pts.map(p=>p.x));
        const minY=Math.min(...pts.map(p=>p.y)),maxY=Math.max(...pts.map(p=>p.y));
        scale=Math.min(fitScale*50,w*.7/Math.max(1,maxX-minX),h*.7/Math.max(1,maxY-minY));
        offsetX=w/2-(minX+maxX)/2*scale;offsetY=h/2-(minY+maxY)/2*scale;render();
    });
    $('fit').addEventListener('click',()=>{if(ready)size(true);});$('plus').addEventListener('click',()=>{if(ready)zoom(1.3);});$('minus').addEventListener('click',()=>{if(ready)zoom(1/1.3);});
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
        ghost=q?{cellId:'preview',surfaceId:active,...q,rotationDegrees:(tool==='move'?current():copy)?.rotationDegrees??0,diameter:(tool==='move'?current():copy)?.diameter??null}:null;render();
    });
    for(const event of ['pointerup','pointercancel','lostpointercapture'])canvas.addEventListener(event,()=>{drag=null;canvas.style.cursor=cursor();});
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
    syncInspector();
    init();
}
