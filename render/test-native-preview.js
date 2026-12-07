process.env.PLAYWRIGHT_BROWSERS_PATH='C:\\ms-playwright';
const assert=require('node:assert/strict'),{chromium}=require('playwright'),{PNG}=require('pngjs'),camera=require('./src/thumbnailCamera');
const base=process.env.RYZON_RENDER_TEST_URL||'http://127.0.0.1:5108';
async function post(route,b){const r=await fetch(base+route,{method:'POST',body:JSON.stringify(b)}),d=await r.json();assert.equal(r.status,200,JSON.stringify(d));return d;}
function bounds(p){let minX=p.width,minY=p.height,maxX=-1,maxY=-1;for(let y=0;y<p.height;y++)for(let x=0;x<p.width;x++)if(p.data[(y*p.width+x)*4+3]>32){minX=Math.min(minX,x);maxX=Math.max(maxX,x);minY=Math.min(minY,y);maxY=Math.max(maxY,y);}return {minX,minY,maxX,maxY};}
(async()=>{const browser=await chromium.launch({args:['--use-angle=swiftshader','--enable-unsafe-swiftshader']});try{const page=await browser.newPage();await page.goto(base+'/native');await page.waitForFunction('window.__ready||window.__error');assert.equal(await page.evaluate('window.__error'),undefined);
 const description={playerAvatarType:'R15',assets:[{id:1272714,assetType:{id:8},meta:{position:{X:.15,Y:.1,Z:0},scale:{X:1.1,Y:1.1,Z:1.1}}}]};
 for(const emote of [null,10921259953]){
  const studio=await post('/v1/avatar-studio',{description,emote,preview:true});
  for(const [kind,type] of [['headshot','AvatarHeadshot'],['fullbody','Avatar']]){
   const settings={distanceScale:1,yRotDeg:25,fieldOfViewDeg:30},item=studio.previews[kind],view=camera.customize(item.camera,settings);
   const q=new URLSearchParams({m:item.hash,s:'420',type,camera:camera.serialize(view)}).toString();
   const preview=PNG.sync.read(Buffer.from((await page.evaluate(q=>window.renderNative(q),q)).split(',')[1],'base64'));
   const saved=await post('/v1/avatar-2d',{description,type,size:420,customization:{camera:settings,emoteSourceAssetId:emote}}),actual=PNG.sync.read(Buffer.from(await fetch(base+'/files/'+saved.hash).then(r=>r.arrayBuffer())));
   let error=0;for(let i=0;i<actual.data.length;i++)error+=Math.abs(actual.data[i]-preview.data[i]);const mean=error/actual.data.length;
   assert.ok(mean<.1,'Native preview/save mismatch '+kind+' '+mean);
   const b=bounds(actual);assert.ok(b.maxX>b.minX&&b.maxY>b.minY);if(kind==='fullbody'){assert.ok(b.minY>0&&b.maxY<419,'Full body must fit vertically at default zoom');assert.ok(Math.abs((b.minX+b.maxX)/2-209.5)<30,'Full body must be centered');}
   console.log('PASS native preview/save pixels',kind,'emote',emote||'none','mean error',mean.toFixed(5),'bounds',JSON.stringify(b));
  }
 }
 const baseCamera={position:[0,3,-10],target:[0,3,0],fov:60},narrow=camera.customize(baseCamera,{fieldOfViewDeg:30});assert.ok(Math.abs(10*Math.tan(Math.PI/6)-Math.abs(narrow.position[2])*Math.tan(Math.PI/12))<1e-9);console.log('PASS FOV change preserves projected full-body size');
}finally{await browser.close()}})().catch(e=>{console.error(e);process.exitCode=1});
