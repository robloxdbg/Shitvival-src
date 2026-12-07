process.env.PLAYWRIGHT_BROWSERS_PATH='C:\\ms-playwright';
const fs=require('fs'),path=require('path'),{chromium}=require('playwright'),{PNG}=require('pngjs'),{score}=require('./native-shot');
const avatar=require('../src/avatar'),camera=require('../src/thumbnailCamera'),export3d=require('../src/export3d'),grid=require('../src/lightGrid'),lighting=require('./native-lighting-reference');
const root=path.resolve(__dirname,'../..'),refs=path.join(root,'render/refs'),out=path.join(root,'test-results/render-parity/grid-experiment'),base='http://127.0.0.1:5111';fs.mkdirSync(out,{recursive:true});
(async()=>{const browser=await chromium.launch({args:['--use-angle=swiftshader','--enable-unsafe-swiftshader']});try{const page=await browser.newPage();await page.goto(base+'/native');await page.waitForFunction('window.__ready',null,{timeout:30000});const rows=[];
for(const id of (process.env.RENDER_COMPARE_IDS||'156,23,261,1,2,48').split(',')){
 let description=JSON.parse(fs.readFileSync(path.join(refs,'u'+id+'.json')));description={...description,assets:description.assets.filter(a=>![19,51].includes(a.assetType.id))};
 const response=await fetch(base+'/v1/avatar-3d',{method:'POST',body:JSON.stringify({description})});const result=await response.json();if(!response.ok)throw Error(JSON.stringify(result));
 const built=await avatar.buildAvatar(description),w=export3d.write(built,path.join(out,'files')),cam=camera.siteHeadshot(w.headExtents,w.headBox.slice(0,3));
 const rootPosition=built.rig?.world.HumanoidRootPart?.p||built.parts.find(p=>p.part==='Torso'||p.part==='UpperTorso').cframe.p;
 const point=grid.build([{position:rootPosition.map((v,k)=>v+[-5,7,-5][k]),color:[1,1,1],range:10,brightness:3}],{center:rootPosition});
 const sourceColors=Object.entries(lighting.colors()).map(([k,v])=>k+'='+v.join(',')).join('&');
 const variants={current:{extra:''},fittedPlusGrid:{extra:'',point:true},nativeColorsPlusGrid:{extra:sourceColors,point:true},nativeScenePlusGrid:{extra:sourceColors+'&sundir=.44614,-.83867,-.31239&rough=16',point:true}};
 const ref=PNG.sync.read(fs.readFileSync(path.join(refs,'h'+id+'.png')));
 for(const [name,v] of Object.entries(variants)){
 const scene=v.point?{lightGrid:{...point,data:Array.from(point.data)}}:{};
 const query=`m=${result.hash}&type=AvatarHeadshot&s=${ref.width}&camera=${camera.serialize(cam)}&${v.extra}`;
 const data=await page.evaluate(([q,scene])=>window.renderNative(q,scene),[query,scene]);const bytes=Buffer.from(data.split(',')[1],'base64');fs.writeFileSync(path.join(out,`${name}-${id}.png`),bytes);
 const row={id,name,...score(PNG.sync.read(bytes),ref)};rows.push(row);console.log(JSON.stringify(row));
 }
}fs.writeFileSync(path.join(out,'scores.json'),JSON.stringify(rows,null,2));}finally{await browser.close();}})().catch(e=>{console.error(e);process.exitCode=1});
