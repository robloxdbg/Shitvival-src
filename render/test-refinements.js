const assert=require('node:assert/strict'),CF=require('./src/cframe');
const base='http://127.0.0.1:5108';
async function post(route,body){const r=await fetch(base+route,{method:'POST',body:JSON.stringify(body)}),d=await r.json();assert.equal(r.status,200,JSON.stringify(d));return d;}
async function obj(hash){const m=await fetch(base+'/files/'+hash).then(r=>r.json()),text=await fetch(base+'/files/'+m.obj).then(r=>r.text());let name='',groups={};for(const l of text.split('\n')){if(l.startsWith('g ')){name=l.slice(2);groups[name]=[];}if(l.startsWith('v '))groups[name].push(l.slice(2).trim().split(/\s+/).map(Number));}return groups;}
(async()=>{for(const type of ['R6','R15']){
 const desc={playerAvatarType:type,assets:[{id:63690008,assetType:{id:41}}]},studio=await post('/v1/avatar-studio',{description:desc}),a=studio.accessories[0];
 const normal=await post('/v1/avatar-3d',{description:desc}),before=await obj(normal.hash);
 const meta={position:{X:.3,Y:.2,Z:-.1},rotation:{X:0,Y:25,Z:0},scale:{X:1.2,Y:1.1,Z:.9}};
 const changed=await post('/v1/avatar-3d',{description:{...desc,assets:[{...desc.assets[0],meta}]}}),after=await obj(changed.hash);
 assert.notEqual(normal.hash,changed.hash);const s=[1.2,1.1,.9],adjust=CF.mul(CF.at(.3,.2,-.1),CF.angles(0,25*Math.PI/180,0)),target=CF.mul(CF.mul(a.attachWorld,adjust),CF.inv({p:a.attach.p.map((v,i)=>v*s[i]),r:a.attach.r}));
 before[a.group].forEach((v,i)=>{const local=CF.point(CF.inv(a.base),v).map((x,k)=>x*s[k]),expected=CF.point(target,local);expected.forEach((x,k)=>assert.ok(Math.abs(x-after[a.group][i][k])<.002,type+' transform mismatch'));});
 for(const name of Object.keys(before))if(name!==a.group)assert.deepEqual(before[name],after[name]);
 const neutralStudio=await post('/v1/avatar-studio',{description:{...desc,assets:[{...desc.assets[0],meta}]}});assert.equal(studio.hash,neutralStudio.hash);
 console.log('PASS',type,'saved adjustment changes accessory geometry only; preview transform agrees');
}
const description={playerAvatarType:'R15',assets:[]};
const normal=await post('/v1/avatar-2d',{description,type:'AvatarHeadshot',size:150});
const custom=await post('/v1/avatar-2d',{description,type:'AvatarHeadshot',size:150,customization:{camera:{distanceScale:.8,yRotDeg:20,fieldOfViewDeg:30}}});
assert.notEqual(normal.hash,custom.hash);console.log('PASS saved camera changes thumbnail');
})().catch(e=>{console.error(e);process.exitCode=1});
