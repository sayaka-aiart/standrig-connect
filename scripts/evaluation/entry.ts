import { checkRules, validateLinks } from '@core/blendRules';
import { migrateRigDocument } from '@core/migration';
import { independentSamples, validStrandChain } from '@core/strandPhysics';
import { blendColorIssues } from '@core/blendColors';
import { sampleTone, SIDE } from '@core/toneMap';
import type { RigPartBlendColors } from '@core/types';
import { unpackModel } from './packed-rig';
import { prepareRigBindingOrder } from '@core/bindingPreparation';
import { resolveRigFrame } from '@core/evaluator';
import { EvaluationCache, withEvaluationCache } from '@core/evaluationCache';
import { parameterDefinitionsForRig, defaultParameterValues, usesCubismParameters } from '@core/parameters';
// Added by the pinned-source build adapter; valid only for this immutable session.
import { prepareNativeArtMeshResolver } from '@core/artMesh';
import { applySkinningToVertices } from '@core/skinning';
import { hasDrawOrderGroups, sortPartsByDrawOrder, sortPartsForPaint } from '@core/drawOrder';
import { trackingRedirects, applyTrackingRedirects, type TrackingRedirect } from './tracking-redirects';
import { finalGeometry } from './final-geometry';
import { renderSelection } from './render-selection';
import { validateFinitePacket } from './finite-packet';
import { initializeTracking } from './tracking-session';
import { setEffectParameterConvention } from './image-effects';
export {loadTrackingProfile,mapTracking,resetTracking,calibrateTracking,exportTrackingProfile} from './tracking-session';
export {convertFace} from './face-input';
import { parseMotion,validateMotionParameters,sampleMotion } from '@core/motion';
import { FacialController } from '@facial-runtime';
import { prepareLivePhysicsStep } from '@physics-stepping';
let facial:FacialController|undefined;
export function facialCatalog(){if(!facial)throw Error('no model');return JSON.stringify(facial.playbackCatalog());}
export function facialCommand(json:string,seconds:number){if(!facial)throw Error('no model');facialTime(seconds);return JSON.stringify(facial.command(JSON.parse(json),seconds*1000));}
export function facialState(seconds:number){if(!facial)throw Error('no model');facialTime(seconds);return JSON.stringify(facial.snapshot(seconds*1000));}
function facialTime(seconds:number){if(!Number.isFinite(seconds)||seconds<0||seconds>1e9)throw Error('invalid facial time');}
let motion:any;
export function loadMotion(json:string){
 if(!rig)throw Error('load a model first');
 const next=parseMotion(JSON.parse(json));validateMotionParameters(next,[...definitions.values()]);
 motion=next;return JSON.stringify({name:next.name,duration:next.duration,parameterIds:next.tracks.map(t=>t.parameter)});
}
export function motionValues(time:number){
 if(!motion)throw Error('no motion');
 if(!Number.isFinite(time)||time<0||time>motion.duration)throw Error('motion time outside clip');
 return JSON.stringify(sampleMotion(motion,time));
}
export { effectBuffer,registerEffect,renderEffect,clearEffects } from './image-effects';
let rig:any, definitions:Map<string,any>, physics=new Map(), lastTime:number|undefined,lastPacket:any,lastInputValues:any;
let samples=0,coreMs=0,geometryMs=0,samplingMs=0,projectionMs=0,validationMs=0;
// The evaluator owns a parsed snapshot. Its indexes must never cross a model load.
let evaluationCache = new EvaluationCache();
let meshCache=new Map<string,any>();
let lighting=new Map<string,RigPartBlendColors>();
// Interleaved attenuation and premultiplied white, as sampled by the native RG8 texture.
// This scratch buffer is copied synchronously by the caller before the next draw.
const toneBytes=new Uint8Array(SIDE*SIDE*2);
const clampedTone=new Uint8ClampedArray(toneBytes.buffer);
export function renderToneMap(partId:string){
 if(!lastPacket)throw Error('no evaluated frame');
 const field=sampleTone(lighting.get(partId),lastPacket.values);
 if(!field)return null;
 for(let i=0;i<field.length;i++){
  clampedTone[2*i]=Math.abs(field[i]);
  clampedTone[2*i+1]=Math.max(0,field[i]);
 }
 return toneBytes;
}
let redirects:TrackingRedirect[]=[];
// Per-model constants the render loop would otherwise rebuild every frame.
let defaultValues:Record<string,number>={},assetsById=new Map<string,any>();
export function profile(){return JSON.stringify({samples,coreMs:coreMs/Math.max(1,samples-10),geometryMs:geometryMs/Math.max(1,samples-10),samplingMs:samplingMs/Math.max(1,samples-10),projectionMs:projectionMs/Math.max(1,samples-10),validationMs:validationMs/Math.max(1,samples-10),clock:'Date.now milliseconds; approximate'});}
export function load(json:string){
 const next=prepareRigBindingOrder(migrateRigDocument(unpackModel(JSON.parse(json))));
 const defs=parameterDefinitionsForRig(next);
 const parameterIds=new Set<string>();for(const d of defs){if(parameterIds.has(d.id)||![d.min,d.max,d.default].every(Number.isFinite)||d.min>d.max||d.default<d.min||d.default>d.max)throw Error('invalid parameter definition');parameterIds.add(d.id);}
 if(!Number.isFinite(next.stage.width)||!Number.isFinite(next.stage.height)||next.stage.width<=0||next.stage.height<=0)throw Error('invalid stage');
 const ids=new Set(),nextLighting=new Map<string,RigPartBlendColors>();
 for(const part of next.parts){
  if(ids.has(part.id))throw Error('duplicate part');
  ids.add(part.id);
  if(part.artMesh?.constraints?.length)checkRules(part.artMesh,parameterIds);
  const colors=part.blendColors;
  if(colors?.keyforms?.some(k=>k?.toneMap!==undefined)){
   const errors=blendColorIssues(colors,parameterIds);
   if(errors.length)throw Error('invalid UV lighting on '+part.id+': '+errors.join(', '));
   nextLighting.set(part.id,colors);
  }
 }
 for(const chain of next.physics?.chains??[]){
  if(chain.enabled && chain.xpbd!==undefined && (!validStrandChain(chain,parameterIds)||!independentSamples(next,chain)))
   throw Error('invalid XPBD settings on '+chain.id);
 }
 validateLinks(next.parts,parameterIds);
 const nextFacial=new FacialController(next);
 const nextRedirects=trackingRedirects(next);
 // Complete parse/validation before replacing the current evaluation session.
 const nextDefaults=defaultParameterValues(next),nextAssets=new Map<string,any>(next.assets.map((a:any)=>[a.id,a]));
 evaluationCache = new EvaluationCache();
 lighting=nextLighting;
 rig=next;facial=nextFacial;redirects=nextRedirects;defaultValues=nextDefaults;assetsById=nextAssets;motion=undefined;definitions=new Map(defs.map(d=>[d.id,d]));physics=new Map();lastTime=undefined;lastPacket=undefined;meshCache.clear();samples=coreMs=geometryMs=samplingMs=projectionMs=validationMs=0;
 initializeTracking(defs);
 const cubism=usesCubismParameters(next);
 setEffectParameterConvention(cubism);
 return JSON.stringify({contract:1,name:rig.name,parts:rig.parts.length,parameters:defs,parameterConvention:cubism?'cubism':'standrig-legacy',stage:rig.stage,rendererReady:false,trackingRedirects:redirects.map(r=>({from:r.from,to:r.to,factor:r.factor,viaPendulum:r.viaPendulum}))});
}
export function reset(){physics.clear();lastTime=undefined;lastPacket=undefined;facial?.reset();}
export function evaluate(json:string){return advance(json,true);}
export function tick(json:string){return advance(json,false);}
export function snapshot(){if(!lastPacket)throw Error("no evaluated frame");return JSON.stringify(lastPacket);}
let vertexBuffer=new Float32Array(0),indexBuffer=new Uint32Array(0);
export function renderVertices(){return vertexBuffer;}
export function renderIndices(){return indexBuffer;}
export function renderPacket(json:string){
 advance(json,false,true);
 const geometry=lastPacket.geometry;
 const vertexCount=geometry.meshes.reduce((n:number,m:any)=>n+m.vertices.length,0),indexCount=geometry.meshes.reduce((n:number,m:any)=>n+m.triangles.length,0);
 if(vertexCount>1000000||indexCount>3000000)throw Error('render packet budget exceeded');
 if(vertexBuffer.length!==vertexCount*4)vertexBuffer=new Float32Array(vertexCount*4);
 if(indexBuffer.length!==indexCount)indexBuffer=new Uint32Array(indexCount);
 let vertexOffset=0,indexOffset=0;
 const meshes=geometry.meshes.map((m:any)=>{
  const {vertices,triangles,...metadata}=m;
  const record={...metadata,...(lighting.has(m.partId)?{hasToneMap:true}:{}),vertexOffset,vertexCount:vertices.length,indexOffset,indexCount:triangles.length};
  for(const v of vertices){vertexBuffer[vertexOffset++]=v.x;vertexBuffer[vertexOffset++]=v.y;vertexBuffer[vertexOffset++]=v.u;vertexBuffer[vertexOffset++]=v.v;}
  indexBuffer.set(triangles,indexOffset);indexOffset+=triangles.length;return record;
 });
 return JSON.stringify({contract:1,values:lastPacket.values,inputValues:lastInputValues,geometry:{...geometry,meshes}});
}
function advance(json:string,details:boolean,renderMode=false){
 return withEvaluationCache(evaluationCache,()=>evaluateFrame(json,details,renderMode));
}
function evaluateFrame(json:string,details:boolean,renderMode:boolean){
 if(!rig)throw Error('no model');
 const input=JSON.parse(json);if(!input||Array.isArray(input)||typeof input!=='object'||Object.keys(input).some(k=>!['time','values','overrides','matrix','physics'].includes(k)))throw Error('invalid request');
 if(input.physics!==undefined&&typeof input.physics!=='boolean')throw Error('invalid physics flag');
 if(input.values!==undefined&&(!input.values||Array.isArray(input.values)||typeof input.values!=='object'))throw Error('invalid values');
 const time=input.time;
 if(!Number.isFinite(time)||time<0||time>1e9)throw Error('invalid time');
 if(lastTime!==undefined&&time<lastTime)throw Error('time must be monotonic; reset before seeking');
 const values={...defaultValues};
 for(const [id,value] of Object.entries(input.values??{})){const d=definitions.get(id);if(!d||typeof value!=='number'||!Number.isFinite(value)||value<d.min||value>d.max)throw Error('invalid parameter '+id);values[id]=value;}
 if(input.overrides!==undefined&&(!input.overrides||Array.isArray(input.overrides)||typeof input.overrides!=='object'))throw Error('invalid overrides');
 for(const [id,value] of Object.entries(input.overrides??{})){const d=definitions.get(id);if(!d||typeof value!=='number'||!Number.isFinite(value)||value<d.min||value>d.max)throw Error('invalid override '+id);}
 const matrix=input.matrix??{a:1,b:0,c:0,d:1,e:0,f:0};
 for(const k of ['a','b','c','d','e','f'])if(!Number.isFinite(matrix[k]))throw Error('invalid matrix');
 // XPBD mutates particle and twist arrays in place. A rejected frame must not advance them.
 const nextPhysics=new Map([...physics].map(([key,value])=>{
  const s=value.strand;
  return [key,s?{...value,strand:{...s,particles:s.particles.map((p:object)=>({...p})),
   spin:s.spin?.slice(),spinRate:s.spinRate?.slice()}}:{...value}];
 }));
 const t0=Date.now();
 const composed={...facial!.evaluate(values,time*1000),...input.overrides};
 // Standard parameters a rig does not read directly reach the parameters it listens to.
 applyTrackingRedirects(composed,redirects,input.physics!==false);
 const step=input.physics===false?{dt:1/60,time}:prepareLivePhysicsStep(rig,composed,lastInputValues,nextPhysics,lastTime===undefined?1/60:time-lastTime,time);
 const frame=resolveRigFrame(rig,composed,matrix,{physics:input.physics!==false,physicsState:nextPhysics,physicsTime:step.time,physicsDt:step.dt});
 const t1=Date.now();
 const assets=assetsById;
 const required=renderMode?renderSelection(rig,frame.parts):undefined;
 const selected=rig.parts.filter((part:any)=>!required||required.has(part.id));
 // Keyed draw orders and draw order groups; plain rigs keep the stable drawOrder sort.
 const ordered=hasDrawOrderGroups(rig.parts)?[...sortPartsForPaint(rig.parts,selected.filter((part:any)=>part.kind==='image'),frame.values),...selected.filter((part:any)=>part.kind!=='image')]:sortPartsByDrawOrder(selected,frame.values);
 const parts=ordered.map((part:any)=>{
   const state=frame.parts.get(part.id);const asset:any=assets.get(part.assetId);
   const mesh=asset?.width>0&&asset?.height>0?cachedMesh(part,asset,frame.values):undefined;
   const localMesh=mesh&&part.artMesh?.skinning?{...mesh,vertices:applySkinningToVertices(mesh.vertices,part.artMesh.skinning,frame.skinningTransforms)}:mesh;
   return {id:part.id,drawOrder:part.drawOrder,state,localMesh};
 });
 // localMesh remains available for diagnostics; geometry contains projected post-Glue ArtMesh vertices.
 const projectedAt=Date.now();
 const geometry=finalGeometry(rig,frame,matrix,parts);
 const packet={contract:1,meshStage:'local-skinned-pre-warp-and-glue',geometry,time,values:frame.values,parts,skinningTransforms:[...frame.skinningTransforms],physics:{partOffsets:[...frame.physics.partOffsets],deformerOffsets:[...frame.physics.deformerOffsets],parameterOffsets:frame.physics.parameterOffsets}};
 const t2=Date.now();
 if(renderMode){
  // The native boundary submits projected vertices, not diagnostic local meshes
  // and shared Warp grids. Check every submitted float and metadata value once.
  for(const state of frame.parts.values())validateFinitePacket({pose:state.pose,matrix:state.matrix,opacity:state.opacity});
  validateFinitePacket({values:frame.values,inputValues:composed,physics:packet.physics,geometry:{...geometry,meshes:geometry.meshes.map(({vertices,triangles,...metadata}:any)=>metadata)}});
  let vertices=0,indices=0;for(const mesh of geometry.meshes){vertices+=mesh.vertices.length;indices+=mesh.triangles.length;for(const v of mesh.vertices)if(![v.x,v.y,v.u,v.v].every(n=>Number.isFinite(Math.fround(n))))throw Error('render float overflow');}if(vertices>1000000||indices>3000000)throw Error('render packet budget exceeded');
 }else validateFinitePacket(packet);
 const result=JSON.stringify(details?packet:{contract:1,time,parts:parts.length,rendererReady:false});
 if(++samples>10){coreMs+=t1-t0;geometryMs+=t2-t1;samplingMs+=projectedAt-t1;projectionMs+=t2-projectedAt;validationMs+=Date.now()-t2;}
 physics=nextPhysics;lastTime=time;lastPacket=packet;lastInputValues=composed;return result;
}
function cachedMesh(part:any,asset:any,values:any){
 let entry=meshCache.get(part.id);
 if(!entry){
  const mesh=part.artMesh,list=(v:any)=>Array.isArray(v)?v:[];
  // A cap or a shared total can move this mesh even while its own keys stay still.
  const link=mesh?.linkedBlend;
  const parameters=[...new Set([
   ...list(mesh?.bindings).map(b=>b?.parameter),...list(mesh?.multiBindings).flatMap(b=>list(b?.parameters)),
   ...list(mesh?.blendShapes).map(b=>b?.parameter),...list(link?.shapes).map(b=>b?.parameter),
   ...[...list(mesh?.constraints),...list(link?.localRules),...list(link?.rules)].map(r=>r?.parameter)
  ].filter(id=>typeof id==='string'))];
  entry={parameters,previous:null,mesh:undefined,resolve:prepareNativeArtMeshResolver(part,asset.width,asset.height)};meshCache.set(part.id,entry);
 }
 const current=entry.parameters.map((id:string)=>values[id]);
 if(!entry.previous||current.some((v:any,i:number)=>!Object.is(v,entry.previous[i]))){entry.mesh=entry.resolve(values);entry.previous=current;}
 return entry.mesh;
}
