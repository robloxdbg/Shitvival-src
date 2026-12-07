process.env.PLAYWRIGHT_BROWSERS_PATH='C:\\ms-playwright';
const fs=require('fs'),path=require('path'),assert=require('node:assert/strict'),{chromium}=require('playwright'),{PNG}=require('pngjs');
const {build}=require('../src/lightGrid'),camera=require('../src/thumbnailCamera'),out=path.resolve(__dirname,'../../test-results/render-parity/light-grid');fs.mkdirSync(out,{recursive:true});
(async()=>{const browser=await chromium.launch({args:['--use-angle=swiftshader','--enable-unsafe-swiftshader']});try{
 const page=await browser.newPage();
 await page.addInitScript(()=>{
  window.gpuResources={buffers:0,textures:0};
  for(const [create,remove,key] of [['createBuffer','deleteBuffer','buffers'],['createTexture','deleteTexture','textures']]){
   const a=WebGL2RenderingContext.prototype[create],b=WebGL2RenderingContext.prototype[remove];
   WebGL2RenderingContext.prototype[create]=function(...args){const result=a.apply(this,args);if(result)window.gpuResources[key]++;return result;};
   WebGL2RenderingContext.prototype[remove]=function(value){if(value)window.gpuResources[key]--;return b.call(this,value);};
  }
 });
 await page.goto('http://127.0.0.1:5111/native');await page.waitForFunction('window.__ready',null,{timeout:30000});
 const description=JSON.parse(fs.readFileSync(path.resolve(__dirname,'../refs/u156.json')));
 const response=await fetch('http://127.0.0.1:5111/v1/avatar-3d',{method:'POST',body:JSON.stringify({description})});const {hash}=await response.json();assert.ok(hash);
 const a=await require('../src/avatar').buildR6(description),w=require('../src/export3d').write(a,path.join(out,'files')),cam=camera.siteHeadshot(w.headExtents,w.headBox.slice(0,3));
 const query=`m=${hash}&type=AvatarHeadshot&s=150&camera=${camera.serialize(cam)}`;
 const root=a.parts.find(p=>p.part==='Torso').cframe.p;
 const resourceBaseline=await page.evaluate(()=>({...window.gpuResources}));
 const scenes={baseline:null,dark:build([],{center:root}),point:build([{position:root.map((v,k)=>v+[-5,7,-5][k]),color:[1,1,1],range:10,brightness:3}],{center:root}),baselineAfter:null};
 const results={};for(const [name,grid] of Object.entries(scenes)){
 const scene=grid?{lightGrid:{...grid,data:Array.from(grid.data)}}:{};
 const url=await page.evaluate(([query,scene])=>window.renderNative(query,scene),[query,scene]);const bytes=Buffer.from(url.split(',')[1],'base64');fs.writeFileSync(path.join(out,name+'.png'),bytes);results[name]=PNG.sync.read(bytes);
 }
 const baselineFile=process.env.NATIVE_GRID_BASELINE||path.resolve(__dirname,'../../test-results/render-parity/v46/AvatarHeadshot_156.png');
 const baselineArtifactCompared=fs.existsSync(baselineFile);
 if(baselineArtifactCompared)assert.deepEqual(results.baseline.data,PNG.sync.read(fs.readFileSync(baselineFile)).data,'GPU cleanup changed previously saved baseline pixels');
 assert.deepEqual(results.dark.data,results.baseline.data,'empty grid must preserve the default render');
 assert.deepEqual(results.baselineAfter.data,results.baseline.data,'grid state leaked into subsequent renders');
 let brighter=0,opaque=0;for(let i=0;i<results.point.data.length;i+=4){assert.equal(results.point.data[i+3],results.baseline.data[i+3],'lighting changed silhouette');if(results.point.data[i+3]>128){opaque++;if(results.point.data[i]+results.point.data[i+1]+results.point.data[i+2]>results.baseline.data[i]+results.baseline.data[i+1]+results.baseline.data[i+2])brighter++;}}
 assert.ok(brighter>0);const resourceAfter=await page.evaluate(()=>({...window.gpuResources}));assert.deepEqual(resourceAfter,resourceBaseline,'transient GPU resources leaked');console.log(JSON.stringify({pass:true,brighterPixels:brighter,opaquePixels:opaque,emptyGridIdentical:true,stateRestored:true,gpuResourcesStable:true,baselineArtifactCompared}));
}finally{await browser.close();}})().catch(e=>{console.error(e);process.exitCode=1});
