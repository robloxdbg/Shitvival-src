process.env.PLAYWRIGHT_BROWSERS_PATH='C:\\ms-playwright';
const fs=require('fs'),assert=require('node:assert/strict'),{chromium}=require('../../render/node_modules/playwright');
process.env.PLAYWRIGHT_BROWSERS_PATH='C:\\ms-playwright';
(async()=>{const browser=await chromium.launch();try{const page=await browser.newPage();let logins=0,sends=0,verifies=0,continues=0;const errors=[];page.on('pageerror',e=>errors.push(e.message));
await page.route('**/*',async route=>{const r=route.request(),u=new URL(r.url());
if(u.pathname==='/'){return route.fulfill({contentType:'text/html',body:fs.readFileSync(require('path').resolve(__dirname,'../../reference/captures/2026-live/login/page.html'),'utf8')});}
if(u.pathname==='/v2/login'){logins++;const p=r.postDataJSON();assert.equal(p.password,'test-password');if(logins===1)return route.fulfill({status:403,headers:{'rblx-challenge-id':'test-challenge','rblx-challenge-type':'twostepverification','rblx-challenge-metadata':Buffer.from(JSON.stringify({userId:'123',challengeId:'test-challenge'})).toString('base64')},json:{errors:[{message:'Challenge is required to authorize the request'}]}});
assert.equal(r.headers()['rblx-challenge-id'],'test-challenge');assert.equal(JSON.parse(Buffer.from(r.headers()['rblx-challenge-metadata'],'base64')).verificationToken,'verified-token');return route.fulfill({json:{user:{id:123}}});}
if(u.pathname.endsWith('/email/send-code')){sends++;return route.fulfill({json:{}});}
if(u.pathname.endsWith('/email/verify')){verifies++;assert.equal(r.postDataJSON().code,verifies===1?'000000':'123456');return verifies===1?route.fulfill({status:400,json:{errors:[{message:'Incorrect code'}]}}):route.fulfill({json:{verificationToken:'verified-token'}});}
if(u.pathname.endsWith('/challenge/v1/continue')){continues++;return route.fulfill({json:{}});}
if(u.pathname==='/home')return route.fulfill({contentType:'text/html',body:'Signed in'});
return route.fulfill({status:200,body:''});});
await page.goto('http://login.test/');await page.locator('#username').fill('test-user');await page.locator('#password').fill('test-password');await page.locator('#form').evaluate(f=>{const i=document.createElement('input');i.name='cf-turnstile-response';i.value='single-use-test-token';f.append(i)});await page.locator('#submit').click();await page.locator('#verification-code').waitFor({state:'visible'});assert.equal(sends,1);assert.equal(logins,1);
await page.locator('#verification-code').fill('000000');await page.locator('#submit').click();await page.waitForFunction(()=>document.getElementById('err').textContent==='Incorrect code');assert.equal(logins,1);
await page.locator('#verification-code').fill('123456');await page.locator('#submit').click();await page.waitForURL('**/home');assert.equal(logins,2);assert.equal(sends,1);assert.equal(continues,1);assert.deepEqual(errors,[]);console.log('PASS login: challenge -> code delivery -> wrong code retry -> verify -> continue -> authenticated retry; no real messages sent');
}finally{await browser.close()}})().catch(e=>{console.error(e);process.exitCode=1});

