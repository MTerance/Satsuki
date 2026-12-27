import {position} from './akiba-board-layout-math.js';
const key=v=>v.toLowerCase();
export function footprint(s,c,diameter) {
    return Array.from({length:6},(_,i)=>{
        const angle=(c.rotationDegrees+i*60)*Math.PI/180,r=(c.diameter??diameter)/2;
        return position(s,c.u+r*Math.cos(angle)/s.width,c.v+r*Math.sin(angle)/s.depth);
    });
}
export function graph(manifest,bidirectional) {
    const bySurface=new Map(manifest.surfaces.filter(s=>s.traversalAllowed).map(s=>[key(s.id),[]]));
    for(const c of manifest.connections) {
        const a=key(c.from.surfaceId),b=key(c.to.surfaceId);
        if(!bySurface.has(a)||!bySurface.has(b)||bidirectional&&!c.bidirectional)continue;
        bySurface.get(a).push({connectionId:key(c.id),reverse:false,target:b});
        if(c.bidirectional)bySurface.get(b).push({connectionId:key(c.id),reverse:true,target:a});
    }
    return bySurface;
}
// Fewest authored transitions, NOT a geometric pathfinder. Manual steps can choose another route.
export function suggest(manifest,from,to,bidirectional) {
    const g=graph(manifest,bidirectional);from=key(from);to=key(to);
    if(!g.has(from)||!g.has(to))return null;
    const visited=new Set([from]),queue=[{surface:from,steps:[]}];
    for(let i=0;i<queue.length;i++){
        const {surface,steps}=queue[i];
        if(surface===to)return steps;
        if(steps.length>=64)continue;
        for(const e of g.get(surface)||[])if(!visited.has(e.target)){
            visited.add(e.target);
            queue.push({surface:e.target,steps:[...steps,{connectionId:e.connectionId,reverse:e.reverse}]});
        }
    }
    return null;
}
export function walk(manifest,from,steps,bidirectional) {
    const g=graph(manifest,bidirectional);
    let at=key(from);
    if(!g.has(at)||steps.length>64)return null;
    const visited=new Set([at]);
    for(const step of steps){
        const e=g.get(at)?.find(e=>e.connectionId===step.connectionId&&e.reverse===step.reverse);
        if(!e||visited.has(e.target))return null;
        at=e.target;visited.add(at);
    }
    return {at,visited,next:steps.length>=64?[]:(g.get(at)||[]).filter(e=>!visited.has(e.target))};
}
export function path(manifest,surfaces,a,b,steps,bidirectional) {
    if(!a||!b)return null;
    const w=walk(manifest,a.surfaceId,steps,bidirectional);
    if(!w||w.at!==key(b.surfaceId)||(a.surfaceId===b.surfaceId)!==(steps.length===0))return null;
    const connections=new Map(manifest.connections.map(c=>[key(c.id),c]));
    const points=[position(surfaces.get(key(a.surfaceId)),a.u,a.v)];
    for(const step of steps){
        const c=connections.get(step.connectionId);
        points.push((step.reverse?c.to:c.from).position,(step.reverse?c.from:c.to).position);
    }
    points.push(position(surfaces.get(key(b.surfaceId)),b.u,b.v));
    return points;
}
