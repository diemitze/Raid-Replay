// node tests/Scenes.cjs <game> --cells. Only 8 m occupancy runs go into the DLL.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');

module.exports = function buildCells(root, metadata, scenes) {
    const assets = new Map();
    const cell = 8;
    function objects(file, visit) {
        const { b, types, start, objects } = file;
        for (let i=0; i<objects; i++) {
            const p=start+24*i;
            visit(types[b.readInt32LE(p+20)], b.readUInt32LE(p),
                b.readUInt32BE(36)+Number(b.readBigInt64LE(p+8)), b.readUInt32LE(p+16));
        }
    }

    // Unity 6000.5.7f1. Each submesh has a local bounding box in its header.
    function boxes(name,id) {
        if (!name || !/^(sharedassets\d+|resources)\.assets$|^level\d+$/.test(name)) return null;
        if (!assets.has(name)) {
            const meshes = new Map();
            objects(metadata(name), (type,key,offset,size) => {
                if (type===43) meshes.set(key,{offset,size});
            });
            assets.set(name,{meshes,fd:fs.openSync(path.join(root,name),'r')});
        }
        const {meshes,fd}=assets.get(name);
        const mesh=meshes.get(id);
        if (!mesh) return null;
        if (mesh.boxes) return mesh.boxes;
        const data=Buffer.alloc(Math.min(mesh.size,4096));
        fs.readSync(fd,data,0,data.length,mesh.offset);
        const p=(data.readUInt32LE(0)+7)&~3;
        if (p+4>data.length) return null;
        const count=data.readUInt32LE(p);
        if (!count || p+4+48*count>data.length) return null;
        const result=[];
        for (let k=0;k<count;k++) {
            const box=Array.from({length:6},(_,j)=>data.readFloatLE(p+28+48*k+j*4));
            if (!box.every(v=>Math.abs(v)<10000) || box.slice(3).some(v=>v<0)) return null;
            result.push(box);
        }
        return mesh.boxes=result;
    }

    function transform(b,p) {
        const [x,y,z,w,a,c,d,s,t,u]=Array.from({length:10},(_,i)=>b.readFloatLE(p+12+4*i));
        return [(1-2*(y*y+z*z))*s,2*(x*y-z*w)*t,2*(x*z+y*w)*u,a,
            2*(x*y+z*w)*s,(1-2*(x*x+z*z))*t,2*(y*z-x*w)*u,c,
            2*(x*z-y*w)*s,2*(y*z+x*w)*t,(1-2*(x*x+y*y))*u,d];
    }
    function multiply(a,b) {
        return b.map((v,i)=>{
            const r=i&~3, c=i&3;
            return a[r]*b[c]+a[r+1]*b[c+4]+a[r+2]*b[c+8]+(c===3?a[r+3]:0);
        });
    }

    function indexScene(index) {
        const name='level'+index, file=metadata(name,true), {b,externals}=file;
        const byId=new Map(), byObject=new Map(), rows=new Map(), filters=new Map(), visible=[];
        let whole=false;
        objects(file,(type,id,p,size)=>{
            if (type===218) whole=true; // terrain tiles
            if (type===4) {
                const node={local:transform(b,p),parent:b.readUInt32LE(p+size-8)};
                byId.set(id,node);
                byObject.set(b.readUInt32LE(p+4),node);
            }
            if (type===33) filters.set(b.readUInt32LE(p+4),p);
            if ([23,108,137,199,212].includes(type)) visible.push([type,b.readUInt32LE(p+4),p]);
        });
        function world(node) {
            if (!node.world) node.world=node.parent ? multiply(world(byId.get(node.parent)),node.local) : node.local;
            return node.world;
        }
        function add(m,[x,y,z,a,c,d],range=0) {
            function span(i) {
                const center=m[i]*x+m[i+1]*y+m[i+2]*z+m[i+3];
                const extent=Math.abs(m[i])*a+Math.abs(m[i+1])*c+Math.abs(m[i+2])*d+range;
                return [Math.floor((center-extent)/cell),Math.floor((center+extent)/cell)];
            }
            const [x0,x1]=span(0),[z0,z1]=span(8);
            if (!(Math.max(Math.abs(x0),Math.abs(z0),Math.abs(x1),Math.abs(z1))<32000) ||
                (x1-x0+1)*(z1-z0+1)>40000) { whole=true; return; }
            for(let row=z0;row<=z1;row++) {
                if(!rows.has(row)) rows.set(row,new Set());
                const set=rows.get(row);
                for(let col=x0;col<=x1;col++)set.add(col);
            }
        }
        for(const [type,go,p] of visible) {
            if(whole || !byObject.has(go)) return null;
            const m=world(byObject.get(go));
            if(type===108) {
                if(b.readInt32LE(p+16)===1) return null;
                add(m,[0,0,0,0,0,0],b.readFloatLE(p+40));
                continue;
            }
            const q=filters.get(go);
            if(!q) { add(m,[0,0,0,4,4,4]); continue; }
            const ref=b.readInt32LE(q+12), id=b.readUInt32LE(q+16);
            const mesh=boxes(ref ? externals[ref] : name,id);
            if (!mesh && id && ref && !externals[ref]?.includes('unity default resources')) return null;
            for(const box of mesh || [[0,0,0,1,1,1]]) add(m,box);
        }
        if(whole || !rows.size) return null;
        const runs=[];
        for(const [z,columns] of rows) {
            let last;
            for(const x of [...columns].sort((a,b)=>a-b)) {
                if(last && last[2]+1===x) last[2]=x;
                else { last=[z,x,x]; runs.push(last); }
            }
        }
        return runs;
    }
    const records=[];
    try {
        for(const id of scenes) {
            const runs=indexScene(id);
            if(!runs) continue;
            const record=Buffer.alloc(6+runs.length*6);
            record.writeUInt16LE(id);
            record.writeUInt32LE(runs.length,2);
            runs.flat().forEach((value,i)=>record.writeInt16LE(value,6+2*i));
            records.push(record);
        }
    } finally { for(const {fd} of assets.values())fs.closeSync(fd); }
    console.log('Spatial index:',records.length,'of',scenes.size);
    assert(records.length>250);
    fs.writeFileSync(path.join(__dirname,'../assets/HitCells.bin'),Buffer.concat(records));
};
