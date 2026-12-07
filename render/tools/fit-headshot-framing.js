process.env.PLAYWRIGHT_BROWSERS_PATH='C:\\ms-playwright';
const fs=require('fs'),path=require('path'),{chromium}=require('playwright'),{PNG}=require('pngjs'),{score}=require('./native-shot');
const avatar=require('../src/avatar'),camera=require('../src/thumbnailCamera'),export3d=require('../src/export3d');
const root=path.resolve(__dirname,'../..'),refs=path.join(root,'render/refs'),out=path.join(root,'test-results/render-parity/framing-fit'),base='http://127.0.0.1:5111';fs.mkdirSync(out,{recursive:true});
(async()=>{const browser=await chromium.launch({args:['--use-angle=swiftshader','--enable-unsafe-swiftshader']});try{const page=await browser.newPage();await page.goto(base+'/native');await page.waitForFunction('window.__ready',null,{timeout:30000});const rows=[];
for(const id of (process.env.RENDER_COMPARE_IDS||'156,23,261').split(',')){
 let description=JSON.parse(fs.readFileSync(path.join(refs,'u'+id+'.json')));description={...description,assets:description.assets.filter(a=>![19,51].includes(a.assetType.id))};
 const response=await fetch(base+'/v1/avatar-3d',{method:'POST',body:JSON.stringify({description})});const result=await response.json();if(!response.ok)throw Error(JSON.stringify(result));
 const built=await avatar.buildAvatar(description),w=export3d.write(built,path.join(out,'files')),current=camera.siteHeadshot(w.headExtents,w.headBox.slice(0,3));
 const ref=PNG.sync.read(fs.readFileSync(path.join(refs,'h'+id+'.png')));let best=null,bestBytes=null;
 for(let zoom=-6;zoom<=6;zoom++)for(let dy=-3;dy<=3;dy++){
  const scale=1+zoom*.015,offset=dy*.02,target=current.target.map((v,k)=>v+(k===1?offset:0));
  const cam={target,position:current.position.map((v,k)=>target[k]+(v-current.target[k])*scale),fov:current.fov};
  const query=`m=${result.hash}&type=AvatarHeadshot&s=${ref.width}&camera=${camera.serialize(cam)}`;
  const data=await page.evaluate(q=>window.renderNative(q),query),bytes=Buffer.from(data.split(',')[1],'base64'),metrics=score(PNG.sync.read(bytes),ref);
  const row={id,scale,offset,camera:cam,...metrics};rows.push(row);
  // Fit silhouette only: fitting colors would confuse camera and lighting error.
  if(!best||row.iou>best.iou){best=row;bestBytes=bytes;}
 }
 fs.writeFileSync(path.join(out,`best-${id}.png`),bestBytes);console.log(JSON.stringify({best}));
 fs.writeFileSync(path.join(out,'samples.json'),JSON.stringify(rows,null,2));
} }finally{await browser.close();}})().catch(e=>{console.error(e);process.exitCode=1});
