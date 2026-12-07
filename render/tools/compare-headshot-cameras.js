process.env.PLAYWRIGHT_BROWSERS_PATH='C:\\ms-playwright';
const fs=require('fs'),path=require('path'),{chromium}=require('playwright'),{PNG}=require('pngjs'),{score}=require('./native-shot');
const avatar=require('../src/avatar'),camera=require('../src/thumbnailCamera'),export3d=require('../src/export3d');
const root=path.resolve(__dirname,'../..'),refs=path.join(root,'render/refs'),out=path.join(root,'test-results/render-parity/camera-experiment'),base=process.env.RENDER_COMPARE_URL||'http://127.0.0.1:5111';
fs.mkdirSync(out,{recursive:true});
(async()=>{const browser=await chromium.launch({args:['--use-angle=swiftshader','--enable-unsafe-swiftshader']});try{const page=await browser.newPage();await page.goto(base+'/native');await page.waitForFunction('window.__ready',null,{timeout:30000});const rows=[];
for(const id of (process.env.RENDER_COMPARE_IDS||'156,23,261,1,2,48').split(',')){
 let d=JSON.parse(fs.readFileSync(path.join(refs,'u'+id+'.json')));d={...d,assets:d.assets.filter(a=>![19,51].includes(a.assetType.id))};
 const response=await fetch(base+'/v1/avatar-3d',{method:'POST',body:JSON.stringify({description:d})});const result=await response.json();if(!response.ok)throw Error(JSON.stringify(result));
 const built=await avatar.buildAvatar(d),w=export3d.write(built,path.join(out,'files')),current=camera.siteHeadshot(w.headExtents,w.headBox.slice(0,3));
 const sourceMargin={...current,position:current.position.map((v,k)=>current.target[k]+(v-current.target[k])*1.3/1.3638)};
 const min=w.headExtents.slice(0,3),max=w.headExtents.slice(3,6),target=min.map((v,k)=>(v+max[k])/2),dist=Math.hypot(...sourceMargin.position.map((v,k)=>v-sourceMargin.target[k]));
 const meshCenter={position:[target[0],target[1],target[2]-dist],target,fov:30};
 const perspectiveFit=(margin)=>{
 let distance=0; const tan=Math.tan(Math.PI/12),target=current.target;
 for(const g of built.groups.filter(g=>g.head))for(let i=0;i<g.geometry.positions.length;i+=3){const p=g.geometry.positions;
 distance=Math.max(distance,Math.max(Math.abs(p[i]-target[0]),Math.abs(p[i+1]-target[1]))*margin/tan-(p[i+2]-target[2]));}
 return {position:[target[0],target[1],target[2]-distance],target,fov:30};
 };
 const diagonal=Math.hypot(...max.map((v,k)=>v-min[k]));
 const sphereDistance=diagonal/2/Math.sin(Math.PI/12)*.8;
 const sphereFit={target:current.target,position:[current.target[0],current.target[1],current.target[2]-sphereDistance],fov:30};
 const variants={current,sphereFit,sourceMargin,perspective110:perspectiveFit(1.1),perspective120:perspectiveFit(1.2),meshCenter,nativePartBounds:w.headCamera};
 const ref=PNG.sync.read(fs.readFileSync(path.join(refs,'h'+id+'.png')));
 for(const [name,cam] of Object.entries(variants)){
 const data=await page.evaluate(q=>window.renderNative(q),`m=${result.hash}&type=AvatarHeadshot&s=${ref.width}&camera=${camera.serialize(cam)}`);
 const bytes=Buffer.from(data.split(',')[1],'base64');fs.writeFileSync(path.join(out,`${name}-${id}.png`),bytes);
 const row={id,name,camera:cam,...score(PNG.sync.read(bytes),ref)};rows.push(row);console.log(JSON.stringify(row));
 }
}fs.writeFileSync(path.join(out,'scores.json'),JSON.stringify(rows,null,2));}finally{await browser.close();}})().catch(e=>{console.error(e);process.exitCode=1});
