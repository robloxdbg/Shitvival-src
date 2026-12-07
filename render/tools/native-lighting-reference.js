"use strict";
// Reference-only CPU calculation verified against 0.735 Mac Studio symbols.
// Does not establish which Lighting settings the website's thumbnail job uses.
const f=Math.fround,add=(a,b)=>f(f(a)+f(b)),sub=(a,b)=>f(f(a)-f(b)),mul=(a,b)=>f(f(a)*f(b));
const length=v=>f(Math.sqrt(add(add(mul(v[0],v[0]),mul(v[1],v[1])),mul(v[2],v[2]))));
const linear=rgb=>rgb.map(v=>mul(f(v/255),f(v/255)));
function applyColorShift(source,iblSource,shift,environmentDiffuseScale=0){
 // Graphics::applyColorShift, 0x1051e811f..0x1051e81fe.
 const mean=mul(add(add(shift[0],shift[1]),shift[2]),f(.3333)),delta=shift.map(v=>sub(v,mean));
 const magnitude=length(source),saturation=length(delta);
 return source.map((v,k)=>{
  const direct=add(v,mul(magnitude,delta[k]));
  const ibl=add(iblSource[k],mul(saturation,sub(mul(magnitude,shift[k]),iblSource[k])));
  return add(direct,mul(environmentDiffuseScale,sub(ibl,direct)));
 });
}
const SUN_TIMES=[0,18000,21600,22050,23400,63000,63900,64800,66600,86400];
// Static initializer combines constant vectors with two [0.75,0.75,0.75]
// runtime values, derived from Color3::white()*0.75.
const SUN_COLORS=[[.2,.2,.2],[.1,.1,.1],[0,0,0],[.6,.6,0],[.75,.75,.75],[.75,.75,.75],[.1,.1,.075],[.1,.05,.05],[.1,.1,.1],[.2,.2,.2]];
function sunColor(clockTime){
 const seconds=((clockTime*3600)%86400+86400)%86400;
 let i=0;while(i<SUN_TIMES.length-2&&seconds>SUN_TIMES[i+1])i++;
 const t=f((seconds-SUN_TIMES[i])/(SUN_TIMES[i+1]-SUN_TIMES[i]));
 return SUN_COLORS[i].map((v,k)=>add(v,mul(t,sub(SUN_COLORS[i+1][k],v))));
}
function colors({sun=[.75,.75,.75],ambient=[124,124,124],outdoorAmbient=[0,0,0],top=[94,100,172],bottom=[108,94,66],brightness=1,environmentDiffuseScale=0}={}){
 const source=sun.map(v=>mul(v,v)),zero=[0,0,0],a=linear(ambient),out=linear(outdoorAmbient);
 return {ambient:a,skyambient:out.map((v,k)=>Math.max(0,sub(v,a[k]))),
 lamp0:applyColorShift(source,source,linear(top),environmentDiffuseScale).map(v=>mul(v,mul(.9,Math.max(0,brightness)))),
 lamp1:applyColorShift(source,zero,linear(bottom),environmentDiffuseScale).map(v=>mul(v,mul(.36,Math.max(0,brightness))))};
}
module.exports={applyColorShift,sunColor,colors};
if(require.main===module)console.log(JSON.stringify({clockTime:9.5,sunColor:sunColor(9.5),inputs:colors({sun:sunColor(9.5)})},null,2));
