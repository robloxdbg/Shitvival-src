"use strict";
const assert=require('node:assert/strict'),grid=require('./src/lightGrid');
assert.equal(grid.pointAttenuation(0,10,3),3);
assert.equal(grid.pointAttenuation(5,10,3),3);
assert.equal(grid.pointAttenuation(10,10,3),0);
assert.equal(grid.pointAttenuation(100,10,3),0);
assert.equal(grid.pointAttenuation(0,0,3),0);
assert.ok(grid.pointAttenuation(8,10,3)>grid.pointAttenuation(9,10,3));
assert.deepEqual(grid.encode([0,0,0]),[0,0,0,13]);
assert.deepEqual(grid.encode([120,120,120]),[255,255,255,255]);
for(const color of [[.1,.2,.5],[1,2,3],[120,60,0]]){const bytes=grid.encode(color),decoded=grid.decode(bytes),error=bytes[3]/255*120/255/2+1e-6;for(let k=0;k<3;k++)assert.ok(Math.abs(color[k]-decoded[k])<=error);}
const dark=grid.build([],{size:8});assert.ok(Array.from(dark.data).every((v,i)=>v===(i%4===3?13:0)));
const lit=grid.build([{position:[2,2,2],color:[1,0,0],range:10,brightness:1}],{size:8});
assert.ok(Array.from(lit.data).some((v,i)=>i%4===0&&v>0));assert.ok(Array.from(lit.data).every((v,i)=>i%4!==1&&i%4!==2||v===0));
assert.throws(()=>grid.build([],{size:100}),/size/);
console.log('PASS point-light inner plateau/range cutoff, monotonic falloff, native RGBM bounds/quantization and blurred grid channel isolation');
