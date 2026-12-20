// Orthographic PNG maps X to right and Z to down; Y comes only from the selected 3D plane.
export function position(s,u,v) {
    const a=(u-.5)*s.width,b=(v-.5)*s.depth;
    return Object.fromEntries(['x','y','z'].map(k=>[k,s.center[k]+s.axisU[k]*a+s.axisV[k]*b]));
}
export function local(s,x,z) {
    const dx=x-s.center.x,dz=z-s.center.z;
    const det=s.axisU.x*s.axisV.z-s.axisU.z*s.axisV.x;
    if(Math.abs(det)<1e-8)return null;
    return {u:.5+(dx*s.axisV.z-dz*s.axisV.x)/det/s.width,
            v:.5+(s.axisU.x*dz-s.axisU.z*dx)/det/s.depth};
}
export function inside(p) {
    return p && p.u>=-1e-9&&p.u<=1+1e-9&&p.v>=-1e-9&&p.v<=1+1e-9;
}
export function snapPoint(s,p,grid) {
    if(!inside(p))return null;
    const clamp=n=>Math.max(0,Math.min(1,n));
    if(!grid.snap)return {u:clamp(p.u),v:clamp(p.v)};
    if(!Number.isFinite(grid.step)||grid.step<.05||grid.step>1000)return null;
    // Center-anchored lattice; choose the nearest grid point that remains on the plane.
    const axis=(v,w)=>{
        const limit=Math.floor(w/(2*grid.step)+1e-10);
        const n=Math.max(-limit,Math.min(limit,Math.round((v-.5)*w/grid.step)));
        return clamp(.5+n*grid.step/w);
    };
    return {u:axis(p.u,s.width),v:axis(p.v,s.depth)};
}
export function mapPixel(map,p) {
    const b=map.bounds;
    return {x:(p.x-b.minX)/(b.maxX-b.minX)*map.widthPx,
            y:(p.z-b.minZ)/(b.maxZ-b.minZ)*map.heightPx};
}
export function worldXZ(map,p) {
    const b=map.bounds;
    return {x:b.minX+p.x/map.widthPx*(b.maxX-b.minX),
            z:b.minZ+p.y/map.heightPx*(b.maxZ-b.minZ)};
}
