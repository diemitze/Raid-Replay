// Read Unity 6000.5.7f1 scene metadata only. Never load a scene or change game data.
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const root = path.join(process.argv[2], 'EscapeFromTarkov_Data');
const read = f => fs.readFileSync(path.join(root,f));
const project = f => path.join(__dirname,'..','src',f);
const gg = read('globalgamemanagers');
let pos = gg.indexOf('Assets/Scenes/MainScene.unity') - 8;
const n = gg.readUInt32LE(pos);
assert.equal(n,773);
pos += 4;
const scenes = [];
for(let i=0;i<n;i++) {
    const length=gg.readUInt32LE(pos);
    pos+=4;
    scenes.push(gg.toString('utf8',pos,pos+length));
    pos=(pos+length+3)&~3;
}
function metadata(file,full=false) {
    let b;
    if(full) b=read(file);
    else {
        const fd=fs.openSync(path.join(root,file),'r');
        try {
            const h=Buffer.alloc(48);
            fs.readSync(fd,h);
            const size=h.readUInt32BE(36);
            assert(size>48 && size<128*1024*1024);
            b=Buffer.alloc(size);
            assert.equal(fs.readSync(fd,b,0,size,0),size);
        } finally { fs.closeSync(fd); }
    }
    assert.equal(b.readUInt32BE(8),23);
    let p=b.indexOf(0,48)+6;
    assert.equal(b[p-1],0);
    const rd=()=>b.readInt32LE((p+=4)-4), types=[], count=rd();
    assert(count>=0 && count<100000);
    for(let i=0;i<count;i++){
        const t=rd();
        types.push(t);
        p+=19+(t===114?16:0);
    }
    const objects=rd();
    p=(p+3)&~3;
    const start=p;
    p+=objects*24;
    const scripts=rd();
    assert(scripts>=0 && scripts<10000);
    const refs=p;
    p+=scripts*12;
    const files=rd(), externals=[''];
    for(let j=0;j<files;j++){
        p=b.indexOf(0,p)+21;
        const end=b.indexOf(0,p);
        externals.push(b.toString('utf8',p,end));
        p=end+1;
    }
    return {b,start,types,objects,scripts,refs,externals};
}
const a=metadata('globalgamemanagers.assets',true), scripts=new Map();
let hasDepthFog=false;
for(let index=0;index<a.objects;index++){
    let p=a.start+24*index;
    if(a.types[a.b.readInt32LE(p+20)]===48) {
        const offset=a.b.readUInt32BE(36)+Number(a.b.readBigInt64LE(p+8));
        const shader=a.b.subarray(offset,offset+a.b.readUInt32LE(p+16));
        if(shader.includes('Hidden/GlobalFog') && ['_CameraDepthTexture','_DistanceParams','_SceneFogMode','_SceneFogParams','unity_FogColor'].every(k=>shader.includes(k)))
            hasDepthFog=true;
    }
    if(a.types[a.b.readInt32LE(p+20)]!==115) continue;
    const id=a.b.readBigInt64LE(p);
    p=a.b.readUInt32BE(36)+Number(a.b.readBigInt64LE(p+8));
    function str(){
        const length=a.b.readUInt32LE(p);
        p+=4;
        const s=a.b.toString('utf8',p,p+length);
        p=(p+length+3)&~3;
        return s;
    }
    str(); p+=20;
    const type=str(), ns=str(), assembly=str().replace(/\.dll$/i,'');
    assert(type.length>0 && assembly.length>0 && assembly.length<200);
    scripts.set(id,[ns?ns+'.'+type:type,assembly]);
}
assert(hasDepthFog,'EFT depth fog shader unavailable');
const data=fs.readFileSync(project('ReplayMap.cs'),'utf8');
const excludes=new Set([...data.split('HashSet<string> Exclude=')[1].split('};')[0].matchAll(/"(\w+)"/g)].map(m=>m[1]));
assert(excludes.has('loot'));
const cylinders=new Set([...data.split('bool CylindersOnly(string path) =>')[1].split(';')[0].matchAll(/"([^"]+\.unity)"/g)].map(m=>m[1]));
assert.deepEqual([...cylinders].map(p=>scenes.indexOf(p)),[115,758]);
const used=new Set();
const graphics=new Set();
for(const [,bundle,name] of data.matchAll(/return Key\("([^"]+)","([^"]+)"\)/g)){
    const bytes=read('StreamingAssets/Windows/maps/'+bundle+'.bundle').toString('latin1');
    assert(bytes.toLowerCase().includes(name.toLowerCase()+'.scenespreset'),bundle+' / '+name);
    const paths=new Set(bytes.match(/Assets\/Content\/Locations\/[^\x00-\x1f]{1,250}?\.unity/g));
    assert(paths.size>0,bundle);
    let count=0;
    for(const file of paths){
        if (/_scripts\.unity$/i.test(file)) {
            const id=scenes.indexOf(file);
            assert(id>=0,file);
            const meta=metadata('level'+id);
            for(let j=0;j<meta.scripts;j++)
                if(scripts.get(meta.b.readBigInt64LE(meta.refs+j*12+4))?.[0]==='RenderStackController')
                    graphics.add(id);
        }
        if(!cylinders.has(file) && path.basename(file,'.unity').toLowerCase().split('_').some(v=>excludes.has(v)))continue;
        const index=scenes.indexOf(file);
        assert(index>=0,file);
        used.add(index);
        count++;
    }
    console.log(bundle,count);
}
const components=new Map(),unresolved=new Set(),perScene=new Map();
if(process.argv.includes('--cells')) require('./HitCells.cjs')(root, metadata, used);
assert(graphics.has(525) && graphics.has(540));
// An ordinary replay and a film both need a real EFT profile. Follow the
// serialized reference in every supported environment. Read only the
// referenced object from potentially large shared asset files.
const verified = new Map();
for (const index of graphics) {
    const meta=metadata('level'+index,true);
    let found=false;
    for(let i=0;i<meta.objects;i++){
        const p=meta.start+24*i;
        if(meta.types[meta.b.readInt32LE(p+20)]!==114)continue;
        const offset=meta.b.readUInt32BE(36)+Number(meta.b.readBigInt64LE(p+8));
        if(scripts.get(meta.b.readBigInt64LE(offset+20))?.[0]!=='RenderStackController')continue;
        const file=meta.externals[meta.b.readInt32LE(offset+32)];
        assert(file && path.basename(file)===file,'Invalid profile file for '+index);
        if(index===525 || index===540)assert.equal(file,'sharedassets525.assets');
        const asset=metadata(file);
        const id=meta.b.readBigInt64LE(offset+36);
        for(let j=0;j<asset.objects;j++){
            const q=asset.start+j*24;
            if(asset.b.readBigInt64LE(q)!==id)continue;
            const loc=asset.b.readUInt32BE(36)+Number(asset.b.readBigInt64LE(q+8));
            const data=Buffer.alloc(Math.min(asset.b.readUInt32LE(q+16),512));
            const fd=fs.openSync(path.join(root,file),'r');
            try {assert.equal(fs.readSync(fd,data,0,data.length,loc),data.length);}
            finally {fs.closeSync(fd);}
            assert.equal(scripts.get(data.readBigInt64LE(20))[0],'RenderStackStructure.Data.Profile');
            const size=data.readUInt32LE(28);
            assert(size>0 && size<=data.length-32);
            const profile=data.toString('utf8',32,32+size);
            if(index===525 || index===540)assert.equal(profile,'FactoryStaticSky');
            verified.set(index,profile);
            found=true;
        }
    }
    assert(found,'Missing EFT render profile '+index);
}
console.log('PASS • FactoryStaticSky, day and night, '+verified.size+' environment scenes with EFT profiles');
if(process.argv.includes('--profiles'))console.log([...verified]);
for(const id of graphics) used.add(id);
for(const index of used){
    const l=metadata('level'+index);
    perScene.set(index,new Set());
    for(let i=0;i<l.scripts;i++){
        const p=l.refs+12*i, file=l.externals[l.b.readInt32LE(p)], key=l.b.readBigInt64LE(p+4);
        if(!key) continue;
        if(file!=='globalgamemanagers.assets'||!scripts.has(key)) {unresolved.add(file+':'+key);continue;}
        let [type,assembly]=scripts.get(key);
        // EFT 48982 contains a stale editor script reference on Lighthouse.
        // It has no player type. Keep both light renderers under their actual
        // Il2CppInterop namespaces so their lifecycle remains isolated.
        if(index===196 && type==='EFT.SinglePlayerApplication')continue;
        if(/^Systems\.Effects\.(Area|Tube)LightRenderer$/.test(type))type='Il2Cpp'+type;
        components.set(type,assembly);
        perScene.get(index).add(type);
    }
}
console.log(used.size,'scene candidates,',components.size,'types, unresolved',unresolved.size,[...unresolved].slice(0,4));
for(const i of [115,758])assert(perScene.get(i)?.has('EFT.GameTriggers.HandlerExplosion'));
assert.equal(unresolved.size,0);
const names=[...components.keys()].sort();
assert(names.includes('LocationScene') && names.length>60 && names.length<=256);
const output=['namespace RaidReplay','{','    // Generated by tests/Scenes.cjs for EFT 48982.',
    '    internal static partial class SceneIsolation','    {',
    '        internal static bool FilmEnvironment(int index) => index is '+[...graphics].sort((a,b)=>a-b).join(' or ')+';',
    '        static readonly string[] Components =','        {',
    ...names.map(k=>'            '+JSON.stringify(k+', '+components.get(k))+','),
     '        };','        static readonly System.Collections.Generic.Dictionary<int,byte[]> SceneScripts = new()',
    '        {', ...[...perScene].sort(([a],[b])=>a-b).map(([id,types])=>
        '            ['+id+'] = new byte[] { '+[...types].sort().map(k=>names.indexOf(k)).join(',')+' },'),
    '        };','    }','}',''].join('\n');
if(process.argv.includes('--generate')) fs.writeFileSync(project('SceneTypes.cs'),output);
else assert.equal(fs.readFileSync(project('SceneTypes.cs'),'utf8').replace(/\r/g,''),output);
