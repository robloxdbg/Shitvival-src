'use strict';
const fs=require('fs'),path=require('path'),{PNG}=require('pngjs');
const {score}=require('./native-shot');
const base=process.env.RENDER_COMPARE_URL||'http://127.0.0.1:5098';
const refs=path.resolve(__dirname,'../refs'),out=process.env.RENDER_COMPARE_OUTPUT||path.resolve(__dirname,'../../test-results/render-parity');fs.mkdirSync(out,{recursive:true});
(async()=>{const rows=[];for(const id of (process.env.RENDER_COMPARE_IDS||'156,23,261').split(','))for(const type of ['AvatarHeadshot','Avatar']){
 const description=JSON.parse(fs.readFileSync(path.join(refs,'u'+id+'.json')));
 const ref=PNG.sync.read(fs.readFileSync(path.join(refs,(type==='Avatar'?'u':'h')+id+'.png')));
 const response=await fetch(base+'/v1/avatar-2d',{method:'POST',headers:{'content-type':'application/json'},body:JSON.stringify({description,type,size:ref.width})});
 const body=await response.json();if(!response.ok){
  const row={id,type,rig:description.playerAvatarType,error:body.code||body.error||response.status,assets:body.assets||[]};
  rows.push(row);console.error(JSON.stringify(row));
  fs.writeFileSync(path.join(out,'scores.json'),JSON.stringify({endpoint:base,rows},null,2));
  process.exitCode=1;continue;
 }
 const image=await fetch(base+'/files/'+body.hash);if(!image.ok)throw Error('Image unavailable');const png=Buffer.from(await image.arrayBuffer());fs.writeFileSync(path.join(out,type+'_'+id+'.png'),png);
 const metrics=score(PNG.sync.read(png),ref);const row={id,type,rig:description.playerAvatarType,...metrics};rows.push(row);console.log(JSON.stringify(row));fs.writeFileSync(path.join(out,'scores.json'),JSON.stringify({endpoint:base,rows},null,2));
}})().catch(e=>{console.error(e.message);process.exitCode=1});
