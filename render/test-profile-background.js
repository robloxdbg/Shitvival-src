'use strict';
const assert=require('node:assert/strict'),zlib=require('zlib');
const {originalImage,imageId}=require('./src/profileBackground');
const {PNG}=require('pngjs');
const u32=n=>{const b=Buffer.alloc(4);b.writeUInt32LE(n);return b;};
const str=s=>Buffer.concat([u32(Buffer.byteLength(s)),Buffer.from(s)]);
function chunk(name,raw,compressed){
 let data=raw;
 if(compressed){const len=raw.length;const sizes=[];if(len>=15){let n=len-15;while(n>=255){sizes.push(255);n-=255}sizes.push(n)}data=Buffer.concat([Buffer.from([Math.min(len,15)<<4,...sizes]),raw]);}
 return Buffer.concat([Buffer.from(name,'latin1'),u32(compressed?data.length:0),u32(raw.length),u32(0),data]);
}
function binary(id,compressed){const header=Buffer.alloc(32);Buffer.from('<roblox!\x89\xff\r\n\x1a\n','latin1').copy(header);header.writeUInt32LE(1,16);header.writeUInt32LE(1,20);const value=Buffer.alloc(8);value.writeBigUInt64BE(BigInt(id)*2n);return Buffer.concat([header,
 chunk('INST',Buffer.concat([u32(0),str('IntValue'),Buffer.from([0]),u32(1),u32(0)]),compressed),
 chunk('PROP',Buffer.concat([u32(0),str('Name'),Buffer.from([1]),str('ImageId')]),compressed),
 chunk('PROP',Buffer.concat([u32(0),str('Value'),Buffer.from([27]),value]),compressed),chunk('END\0',Buffer.from('</roblox>'),false)]);}
const id=8000000000000132;
const xml=Buffer.from(`<roblox version="4"><Item class="IntValue"><Properties><int64 name="Value">${id}</int64><string name="Name">ImageId</string></Properties></Item></roblox>`);
const png=new PNG({width:2560,height:1440});png.data.fill(180);const wide=PNG.sync.write(png);
(async()=>{for(const model of [xml,binary(id,false),binary(id,true)]){assert.equal(imageId(model),id);const calls=[];const out=await originalImage(132,async n=>{calls.push(n);return n==='132'?model:wide});assert.deepEqual(calls,['132',String(id)]);assert.deepEqual(out.bytes,wide);assert.equal(out.contentType,'image/png');const decoded=PNG.sync.read(out.bytes);assert.equal(decoded.width,2560);assert.equal(decoded.height,1440);}
assert.throws(()=>imageId(Buffer.from('<roblox version="4"></roblox>')),/ImageId/);
await assert.rejects(()=>originalImage(-1,async()=>wide),/Invalid/);
await assert.rejects(()=>originalImage(132,async n=>n==='132'?xml:Buffer.from('not an image')),/invalid/);
await assert.rejects(()=>originalImage(132,async()=>{throw new Error('asset unavailable')}),/unavailable/);
console.log('PASS original full-resolution background preserved for XML, binary and LZ4 RBXM; 64-bit ImageId; missing/invalid assets fail without thumbnail substitution');
})().catch(e=>{console.error(e);process.exitCode=1});
