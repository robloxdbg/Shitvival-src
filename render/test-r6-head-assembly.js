'use strict';
const assert=require('node:assert/strict'),avatar=require('./src/avatar'),assets=require('./src/assets'),CF=require('./src/cframe');
(async()=>{const description={playerAvatarType:'R6',assets:[]};const before=await avatar.buildR6(description);const original=assets.get;const id=899999999999999;
assets.get=async value=>String(value)===String(id+1)?Buffer.from(`<roblox version="4"><Item class="SpecialMesh"><Properties><token name="MeshType">0</token><Vector3 name="Scale"><X>1.25</X><Y>1.25</Y><Z>1.25</Z></Vector3></Properties></Item></roblox>`):String(value)===String(id)?Buffer.from(`<roblox version="4"><Item class="SpecialMesh"><Properties><string name="Name">Mesh</string><token name="MeshType">0</token><Vector3 name="Scale"><X>.8</X><Y>1.3</Y><Z>1.1</Z></Vector3><Vector3 name="Offset"><X>.1</X><Y>.25</Y><Z>-.15</Z></Vector3><Vector3 name="VertexColor"><X>.5</X><Y>1</Y><Z>.75</Z></Vector3></Properties></Item></roblox>`):original(value);
try{const after=await avatar.buildR6({...description,assets:[{id,assetType:{id:17}}]});
const head=x=>x.groups.find(g=>g.part==='Head'),a=head(before),b=head(after),frame=before.parts.find(p=>p.isHeadPart).cframe,inv=CF.inv(frame);
const defaultAsset=await avatar.buildR6({...description,assets:[{id:id+1,assetType:{id:17}}]});
assert.deepEqual(head(defaultAsset).geometry.positions,a.geometry.positions,'explicit shipped default head must equal the default avatar head');
assert.equal(a.geometry.positions.length,b.geometry.positions.length);
for(let i=0;i<a.geometry.positions.length;i+=3){const local=CF.point(inv,Array.from(a.geometry.positions.slice(i,i+3)));const world=CF.point(frame,local.map((v,k)=>v*(1.1*.8)+(k===1?(v>0?1:-1)*.625*(1.3*.8-1.1*.8):0)+[.1,.25,-.15][k]));for(let k=0;k<3;k++)assert.ok(Math.abs(world[k]-b.geometry.positions[i+k])<2e-5,'authored head transform ignored');}
assert.deepEqual(Array.from(b.geometry.colors.slice(0,4)),[128,255,191,255]);
assert.deepEqual(b.geometry.normals,a.geometry.normals,'native Head stretch must preserve cap normals');
for(const group of before.groups.filter(g=>g.part!=='Head')){const match=after.groups.find(g=>g.name===group.name);assert.deepEqual(match.geometry.positions,group.geometry.positions,'body geometry changed');}
console.log('PASS native-normalized assembled R6 head uses built-in mesh with authored scale/offset/tint; other body geometry unchanged');
}finally{assets.get=original;}})().catch(e=>{console.error(e);process.exitCode=1});
