process.env.PLAYWRIGHT_BROWSERS_PATH='C:\\ms-playwright';
const fs=require('fs'),path=require('path'),assert=require('node:assert/strict'),{chromium}=require('../../render/node_modules/playwright');
const dir=path.resolve(__dirname,'../../server/src/Rbx.Api/Site/avatar-studio'),base=process.env.RYZON_RENDER_TEST_URL||'http://127.0.0.1:5108';
const output=process.env.RYZON_TEST_OUTPUT||path.resolve(__dirname,'../../test-results');fs.mkdirSync(output,{recursive:true});
(async()=>{const r=await fetch(base+'/v1/avatar-studio',{method:'POST',body:JSON.stringify({preview:true,description:{playerAvatarType:'R15',assets:[{id:63690008,assetType:{id:41}}]}})}),data=await r.json();assert.equal(r.status,200);
const bound=n=>({position:{xPosition:n,yPosition:n,zPosition:n},rotation:{xRotation:n,yRotation:n,zRotation:n},scale:{xScale:n,yScale:n,zScale:n}});
const state={userId:1,avatarType:'R15',manifest:'/thumbs/3d/'+data.hash,cameras:data.cameras,previews:data.previews,accessories:data.accessories.map(a=>({...a,id:a.assetId,name:'Pal Hair',typeName:'HairAccessory',meta:null,lower:bound(-1),upper:bound(2)})),worn:[{id:63690008,meta:null}],emotes:[{id:99001,name:"Test animation"}],thumbnailCustomizations:[]};
const browser=await chromium.launch({args:['--use-angle=swiftshader','--enable-unsafe-swiftshader']});try{for(const theme of ['dark'])for(const mode of ['profile-picture']){
const page=await browser.newPage({viewport:{width:1200,height:850}}),errors=[];page.on('pageerror',e=>errors.push(e.message));await page.addInitScript(t=>sessionStorage.setItem('ryzon-avatar-theme',t),theme);
await page.route('**/*',async route=>{const u=new URL(route.request().url());if(u.pathname.startsWith('/my/avatar/')){let html=fs.readFileSync(path.join(dir,'studio.html'),'utf8').replaceAll('[[MODE]]',mode).replaceAll('[[THEME]]','light').replaceAll('[[SCENE]]','default').replaceAll('[[CSRF]]','');return route.fulfill({contentType:'text/html',body:html})}
if(u.pathname==='/avatar-studio/api/state'){
 const desc={playerAvatarType:'R15',assets:[{id:63690008,assetType:{id:41}}]};
 const response=await fetch(base+'/v1/avatar-studio',{method:'POST',body:JSON.stringify({description:desc,preview:true,emote:u.searchParams.has('emote')?10921259953:null})}),x=await response.json();
 return route.fulfill({json:{...state,manifest:'/thumbs/3d/'+x.hash,cameras:x.cameras,previews:x.previews}});
}
if(u.pathname==='/_h/avatar/v1/avatar/thumbnail-customization'&&route.request().method()==='POST'){state.thumbnailCustomizations=[route.request().postDataJSON()];return route.fulfill({json:{}});}
if(u.pathname==='/_h/avatar/v1/avatar/redraw-thumbnail')return route.fulfill({json:{}});
if(u.pathname.startsWith('/_h/thumbnails/'))return route.fulfill({json:{data:[]}});
if(u.pathname.startsWith('/thumbs/3d/')){const response=await fetch(base+'/files/'+path.basename(u.pathname));return route.fulfill({contentType:response.headers.get('content-type'),body:Buffer.from(await response.arrayBuffer())})}
if(u.pathname==='/avatar-studio/native'||u.pathname.startsWith('/avatar-studio/native/')){const response=await fetch(base+u.pathname.replace('/avatar-studio/native','/native')+u.search);let body=Buffer.from(await response.arrayBuffer());if(u.pathname==='/avatar-studio/native')body=Buffer.from(body.toString().replaceAll('/native/','/avatar-studio/native/').replaceAll('/files/','/thumbs/3d/'));return route.fulfill({status:response.status,contentType:response.headers.get('content-type'),body})}
if(u.pathname.startsWith('/avatar-studio/')){const f=path.join(dir,path.basename(u.pathname));const ext=path.extname(f),types={'.js':'text/javascript','.css':'text/css','.json':'application/json','.png':'image/png','.woff2':'font/woff2'};if(fs.existsSync(f))return route.fulfill({contentType:types[ext]||'application/octet-stream',body:fs.readFileSync(f)})}return route.fulfill({status:404,body:''})});
await page.goto(base+'/my/avatar/'+mode);await page.waitForFunction('window.__ready',null,{timeout:45000});assert.deepEqual(errors,[]);assert.equal(await page.locator('html').getAttribute('data-theme'),theme);assert.equal(await page.locator('#loading').isVisible(),false);assert.equal(await page.locator('#toast').isVisible(),false);
assert.equal(await page.locator('.native-avatar-preview').count(),0);
assert.equal(await page.locator('iframe').count(),0,'live editing must not depend on thumbnail iframe');
const before=await page.locator('#stage').screenshot();
const box=await page.locator('#stage').boundingBox();
await page.mouse.move(box.x+box.width/2,box.y+box.height/2);await page.mouse.down();await page.mouse.move(box.x+box.width/2+90,box.y+box.height/2);await page.mouse.up();
await page.waitForTimeout(150);
assert.notDeepEqual(await page.locator('#stage').screenshot(),before,'drag must change the visible avatar');
await page.locator('.emote-tile .thumb').click();await page.waitForFunction(()=>document.querySelector('.emote-tile').classList.contains('selected'));
await page.locator('#ppe-right').click();
const unrotated=await page.locator('#stage').screenshot();
await page.locator('#cam-rotate').evaluate(e=>{e.value='25';e.dispatchEvent(new Event('input',{bubbles:true}))});
await page.waitForTimeout(100);
assert.notDeepEqual(await page.locator('#stage').screenshot(),unrotated,'camera control must change the live 3D view');
await page.locator('#ppe-right').click();await page.waitForFunction(()=>document.querySelector('.final-frame.fullbody').style.backgroundImage.includes('data:image/png'));
await page.locator('.final-choice[data-type="1"]').click();await page.locator('#ppe-right').click();
assert.equal(state.thumbnailCustomizations[0].emoteAssetId,99001);assert.equal(state.thumbnailCustomizations[0].camera.yRotDeg,25);assert.equal(state.thumbnailCustomizations[0].thumbnailType,1);
assert.deepEqual(errors,[]);console.log('PASS emote -> live 3D preview -> camera rotation -> square final previews -> save correct local emote/camera/type');
await page.screenshot({path:path.resolve(output,'studio-workflow.png')});console.log('PASS',mode,theme,'avatar loaded, no errors, theme consistent');await page.close();}}finally{await browser.close()}})().catch(e=>{console.error(e);process.exitCode=1});
