// Synthetic rigs run through the same bundled V8 entry points as the desktop renderer.
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {createContext,runInContext} from 'node:vm';

const context=createContext({});
runInContext(readFileSync('native/Connect.Evaluation/Resources/evaluator.js','utf8'),context);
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
