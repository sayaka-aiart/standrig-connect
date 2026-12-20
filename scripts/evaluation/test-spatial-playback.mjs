// Synthetic rigs run through the same bundled V8 entry points as the desktop renderer.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {createContext,runInContext} from 'node:vm';

const context=createContext({});
const bundle=process.argv.includes('--rust-vertices')?'reports/vertex-rust':'native/Connect.Evaluation/Resources';
runInContext(readFileSync(bundle+'/evaluator.js','utf8'),context);
const api=context.StandRigEvaluation;
const parameter=(id,min=-1,max=1)=>({id,label:id,min,max,default:0});
const image={id:'img',width:32,height:32,name:'img',type:'image',src:'data:,'};
const part={id:'p',name:'patch',kind:'image',parentId:null,assetId:'img',visible:true,drawOrder:0,
 transform:{x:0,y:0,rotation:0,scaleX:1,scaleY:1,pivotX:0,pivotY:0,opacity:1}};
const model={schemaVersion:'0.1.0',name:'spatial',stage:{width:64,height:64},assets:[image],parts:[part],
 parameters:['X','Y','Main','Bend','Depth','Twist'].map(id=>parameter(id)),physics:{enabled:false,chains:[]}};
const load=rig=>api.load(JSON.stringify(rig));
const render=(time,values,extra={})=>JSON.parse(api.renderPacket(JSON.stringify({time,values,...extra})));

// A part can have a Warp even when it has no mesh or parent deformer.
const warped=structuredClone(model);
warped.parts[0].warp={enabled:true,bendX:0,bendY:0,taperX:0,taperY:0,grid:{columns:4,rows:4},
 pins:[{id:'center',name:'center',enabled:true,u:.5,v:.5,offsetX:0,offsetY:0,radius:.4,strength:1,
  bindings:[{parameter:'X',property:'offsetY',additive:true,keys:[{input:0,value:0},{input:1,value:5}]}]}]};
load(warped);
assert.equal(render(0,{X:0}).geometry.meshes[0].vertexCount,25);
const centerY=()=>api.renderVertices()[12*4+1];
assert.equal(centerY(),16);
render(0,{X:1});assert.equal(centerY(),21);
render(0,{X:0});assert.equal(centerY(),16);

// Several channels share a key search, but each has its own output values.
// The first vertex is exactly at the top left warp control.
const shared=structuredClone(model);
const point={id:'corner',column:0,row:0,enabled:true,offsetX:1,offsetY:-1,bindings:[]};
shared.deformers=[{id:'d',name:'warp',kind:'warp',parentId:null,visible:true,targetPartIds:['p'],
 origin:{x:0,y:0},transform:{...part.transform},sharedWarp:{version:1,enabled:true,
 grid:{columns:1,rows:1},bounds:{left:0,top:0,width:32,height:32},controlPoints:[point]}}];
const channel=(parameter,property,values)=>({parameter,property,additive:true,interpolation:'linear',
 keys:values.map((value,i)=>({input:(i-1)*.5,value}))});
const xy=(X,Y=0)=>{
 render(0,{X,Y},{physics:false});
 return Array.from(api.renderVertices().slice(0,2));
};
point.bindings=[channel('X','offsetX',[-4,0,6]),channel('X','offsetY',[4,0,-6]),
 channel('Y','offsetX',[2,0,4]),channel('Y','offsetY',[3])];
load(shared);
assert.deepEqual(xy(-1,1),[1,6]);
assert.deepEqual(xy(0),[1,2]);
assert.deepEqual(xy(.25,-.25),[5,-1]);
assert.deepEqual(xy(1),[7,-4]);
api.reset();
assert.deepEqual(xy(-.5,.5),[1,6]);
point.bindings=Array.from({length:17},()=>channel('X','offsetX',[1]));
load(shared);
assert.deepEqual(xy(1),[17,-1],'only the first 16 channels apply');
point.bindings=[{...channel('X','offsetY',[0,2,10]),interpolation:'smoothstep',additive:false}];
load(shared);
assert.deepEqual(xy(.125),[1,3.25],'replacement and eased channels retain core semantics');
point.bindings=[channel('X','offsetX',[0,2,10])];
point.bindings[0].keys.reverse();
load(shared);
assert.deepEqual(xy(.125),[5,-1],'unsorted keys retain core semantics');

// Combine signed sparse shapes with a pre-existing 2D grid on the same vertex.
const fixture=JSON.parse(readFileSync('scripts/evaluation/packed-fixtures.json','utf8')).cases[0].expected;
fixture.parts[0].transform.pivotX=fixture.parts[0].transform.pivotY=0;
const mesh=fixture.parts[0].artMesh;
const vertexId=mesh.vertices[0].id;
const vertex=values=>JSON.parse(api.evaluate(JSON.stringify({time:0,values,physics:false}))).parts[0].localMesh.vertices[0];
const poses=[{X:1,Y:-1},{X:.5,Y:-.25},{X:-1,Y:1},{X:0,Y:0},{X:1,Y:-1}];
load(fixture);
const grid=poses.map(vertex);
mesh.blendShapes=[
 {id:'positive',parameter:'X',neutralInput:0,targetInput:1,additive:true,offsets:[{vertexId,x:6,y:-1}]},
 {id:'negative',parameter:'Y',neutralInput:0,targetInput:-1,additive:true,offsets:[{vertexId,x:-2,y:4}]}];
load(fixture);
for(const [i,values] of poses.entries()){
 const a=Math.max(0,values.X),b=Math.max(0,-values.Y);
 const actual=vertex(values);
 assert.equal(actual.x,grid[i].x+6*a-2*b);
 assert.equal(actual.y,grid[i].y-a+4*b);
 render(0,values,{physics:false});
 assert.deepEqual(Array.from(api.renderVertices().slice(0,2)),[Math.fround(actual.x),Math.fround(actual.y)]);
}
mesh.blendShapes[1].offsets.unshift({vertexId,x:100,y:100});
load(fixture);
assert.equal(vertex(poses[0]).x,grid[0].x+6-2,'the last duplicate wins');
mesh.blendShapes[1].offsets.shift();
mesh.blendShapes[1].additive=false;
load(fixture);
assert.equal(vertex(poses[0]).x,-2,'a replacement shape overwrites the grid and prior shapes');
mesh.blendShapes[1].additive=true;
mesh.blendShapes[0].offsets[0].x=12;
load(fixture);
assert.equal(vertex(poses[0]).x,grid[0].x+12-2,'same IDs on another model must not reuse deltas');
assert.throws(()=>api.load('{'));
assert.equal(vertex(poses[1]).x,grid[1].x+6-.5,'a rejected load preserves the current model');
console.log('PASS shared warp channels, sparse blend shapes, fallback interpolation and model changes');

// Downward chin shadow keeps alpha and dissolves at rest. Mask requests ignore shading.
load(model);
const shade={profile:'neck',color:'#985b72',strength:.38,axisStrength:.9,width:.14,
 yawParameter:'X',pitchParameter:'Y',maxYaw:1,maxPitch:1};
const rgba=api.effectBuffer(32*32*4);rgba.fill(200);
api.registerEffect('p',32,32,rgba,JSON.stringify({contourShade:shade}));
const effect=(Y,mask=false)=>api.renderEffect('p',JSON.stringify({Y}),mask);
const rest=effect(0),shadow=effect(1),top=16*4;
assert.ok(shadow[top]<rest[top]);
assert.equal(shadow[top+3],rest[top+3]);
assert.deepEqual(effect(1,true),rest);
assert.deepEqual(effect(0),rest);

// Adjacent negative/positive samples must stay separate during bilinear filtering.
const lit=structuredClone(model);
const keys=[0,1].flatMap(X=>[0,1].map(Y=>({inputs:{X,Y},toneMap:X&&Y?'40a0'.repeat(512):'80'.repeat(1024)})));
lit.parts[0].blendColors={parameters:['X','Y'],keyforms:keys};
lit.parts.push({...part,id:'plain',drawOrder:1});
load(lit);
const draw=render(0,{X:1,Y:1});
assert.equal(draw.geometry.meshes[0].hasToneMap,true);
assert.equal(draw.geometry.meshes[1].hasToneMap,undefined);
assert.equal(api.renderToneMap('plain'),null);
const samples=()=>Array.from(api.renderToneMap('p').slice(0,4));
assert.deepEqual(samples(),[64,0,32,32]);
render(.1,{X:.5,Y:.5});assert.deepEqual(samples(),[16,0,8,8]);
render(.2,{X:0,Y:1});assert.equal(api.renderToneMap('p'),null);
keys[0].toneMap='ff';
assert.throws(()=>load(lit),/invalid UV lighting/);

// An XPBD driver writes the main channel plus independent intermediate samples.
const rig=structuredClone(model);
const chain={id:'strand',enabled:true,targetPartIds:[],sourceParameters:[{parameter:'X',scale:.6}],
 stiffness:40,damping:8,mass:1,gravity:0,wind:0,output:{property:'rotation',scale:1},
 parameterOutput:{parameter:'Main',scale:1,min:-1,max:1},
 xpbd:{segments:6,travel:.4,compliance:.000001,shapeCompliance:.018,tipMass:1.65,radius:.03,
  spatial:{depthTravel:.21,viewYaw:20,bend:.48,twist:.65,inertia:.4,selfCollision:true,
   outputs:[{parameter:'Bend',component:'bend',at:.52},{parameter:'Depth',component:'depth',at:.64},
    {parameter:'Twist',component:'twist',at:.83}]}}};
rig.physics={enabled:true,chains:[chain]};
load(rig);
function trace(fail=false){
 api.reset();
 const frames=[];
 for(let i=0;i<90;i++){
  const t=i/60;
  if(fail&&i===15)assert.throws(()=>render(t,{X:-1},{matrix:{a:1,b:0,c:0,d:1,e:1e100,f:0}}),/render float overflow/);
  frames.push(render(t,{X:i<45?1:-1}).values);
 }
 return frames;
}
const frames=trace();
for(const id of ['Main','Bend','Depth','Twist']){
 assert.ok(frames.every(f=>Number.isFinite(f[id]))&&frames.some(f=>Math.abs(f[id])>.01),id);
}
assert.deepEqual(trace(true),frames,'a rejected frame must leave all strand state unchanged');
assert.equal(api.renderToneMap('p'),null,'lighting must not leak across loads');
api.reset();
assert.equal(render(0,{X:1},{physics:false}).values.Bend,0);
chain.xpbd.spatial.outputs[1].parameter='Main';
assert.throws(()=>load(rig),/invalid XPBD/);
console.log('PASS part Warp, neck shadow, UV lighting, XPBD outputs, reset and rejected frames');

// A rule's driver or peer can change while the local shape parameter is stationary.
const testRig=structuredClone(fixture);
const owner=testRig.parts[0],local=owner.artMesh;
local.bindings=[];local.multiBindings=[];
local.blendShapes=[{id:'blink',parameter:'X',neutralInput:0,targetInput:1,additive:true,offsets:[{vertexId,x:8,y:4}]}];
local.constraints=[{id:'lid',enabled:true,channel:'x',shapeIds:['blink'],parameter:'Y',curve:[{input:0,limit:.25},{input:1,limit:1}]}];
const loadExtended=rig=>load({format:'standrig-bundle',version:2,rig});
loadExtended(testRig);
for(const [Y,x] of [[0,2],[1,8],[.5,5],[0,2]]){
 assert.deepEqual([vertex({X:1,Y}).x,vertex({X:1,Y}).y],[x,4]);
 render(0,{X:1,Y},{physics:false});
 assert.deepEqual(Array.from(api.renderVertices().slice(0,2)),[x,4]);
}
assert.throws(()=>load({format:'standrig-bundle',version:3,rig:testRig}));
assert.equal(vertex({X:1,Y:1}).x,8);
delete local.constraints;
owner.id='a';
const peer=structuredClone(owner);peer.id='b';peer.drawOrder=owner.drawOrder+1;
peer.artMesh.blendShapes[0].id='other';peer.artMesh.blendShapes[0].parameter='Y';
testRig.parts=[owner,peer];
const link={owners:['a','b'],shapes:testRig.parts.map(p=>({...p.artMesh.blendShapes[0],offsets:[]})),localRules:[],
 rules:[{id:'shared',enabled:true,group:'total',total:1,shapeIds:['blink','other']}]};
for(const p of testRig.parts)p.artMesh.linkedBlend=link;
loadExtended(testRig);
for(const [Y,x] of [[0,8],[1,4],[0,8]])assert.equal(vertex({X:1,Y}).x,x);
const stale=structuredClone(testRig);
stale.parts[1].artMesh.blendShapes[0].targetInput=.5;
assert.throws(()=>loadExtended(stale),/stale blend inputs/);
assert.equal(vertex({X:1,Y:1}).x,4,'a failed load must preserve the previous model');
for(const p of testRig.parts){delete p.artMesh.linkedBlend;p.artMesh.blendShapes=[];}
peer.transform.x=owner.transform.x+8;
const pair=(index,influence,pin)=>({a:local.vertices[index].id,b:local.vertices[index].id,influence,pin});
testRig.glue=[{id:'join',name:'join',status:'active',enabled:true,mode:'stitch',partAId:'a',partBId:'b',
 strength:1,weightA:1,weightB:1,priority:0,vertexPairs:[pair(0,.5,'a'),pair(1,0,'a'),pair(2,1,'b')],
 blendShapes:[{id:'fade',kind:'glue',glueId:'join',parameter:'Y',neutralInput:0,targetInput:1,strength:-.5}]}];
loadExtended(testRig);
for(const Y of [0,.5,1,0]){
 const packet=render(0,{X:0,Y},{physics:false});
 const frame=api.renderVertices(),position=(id,index)=>frame[packet.geometry.meshes.find(m=>m.partId===id).vertexOffset+4*index];
 const scale=1-.5*Y;
 for(const [i,weight] of [[0,.5],[1,0],[2,1]]){
  const a=position('a',i),b=position('b',i);
  assert.ok(Math.abs((b-a)-8*(1-scale*weight))<1e-4,'stitch '+i+' Y='+Y);
  const fixed=i===2?b:a;
  assert.ok(Math.abs(fixed-local.vertices[i].x-(i===2?peer:owner).transform.x)<1e-4);
 }
}
console.log('PASS v2 local/linked blend constraints, cache updates, animated stitches, pins and mixed influence');
