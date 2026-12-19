// SPDX-License-Identifier: Apache-2.0
import { prepareKernel } from './vertex-kernel';
import { sampleArtMeshBlendShapeWeight } from '@core/artMeshBlendShape';
import type { ParameterValues, RigArtMesh } from '@core/types';

type Point = { x: number; y: number };

// Memory layout in doubles: XY per affected vertex, then for each shape its
// weight and end index followed by (XY slot, delta X, delta Y) triples.
function accumulate(data: Float64Array, start: number) {
 for (let i = start; i < data.length;) {
  const weight = data[i++], end = data[i++];
  for (; i < end; i += 3) {
   const slot = data[i];
   data[slot] += data[i + 1] * weight;
   data[slot + 1] += data[i + 2] * weight;
  }
 }
}

export function prepareBlends(mesh: RigArtMesh) {
 const shapes = mesh.blendShapes;
 if (!shapes?.length || shapes.length > 65536) return;
 const ids = new Map<string,number>();
 let records = 0;
 for (const s of shapes) {
  // Unusual inputs, replacement shapes and repeated IDs use the core sampler.
  if (s.additive === false || !Number.isFinite(s.neutralInput) ||
      !Number.isFinite(s.targetInput) || s.neutralInput === s.targetInput || !Array.isArray(s.offsets)) return;
  records += s.offsets.length;
  if (records > 500_000) return;
  const seen = new Set<string>();
  for (const p of s.offsets) {
   if (typeof p?.vertexId !== 'string' || seen.has(p.vertexId) ||
       !Number.isFinite(p.x) || !Number.isFinite(p.y)) return;
   seen.add(p.vertexId);
   if (!ids.has(p.vertexId)) ids.set(p.vertexId, 2 * ids.size);
  }
 }
 const names = [...ids.keys()];
 const start = 2 * names.length;
 const length = start + 2 * shapes.length + 3 * records;
 const { data, run } = prepareKernel('accumulate', length, start, accumulate);
 const weights: number[] = [];
 let cursor = start;
 for (const shape of shapes) {
  weights.push(cursor);
  data[cursor + 1] = cursor + 2 + 3 * shape.offsets.length;
  cursor += 2;
  for (const delta of shape.offsets) {
   data[cursor++] = ids.get(delta.vertexId)!;
   data[cursor++] = delta.x;
   data[cursor++] = delta.y;
  }
 }
 return (offsets: Map<string,Point>, values: ParameterValues) => {
  // Seed with the actual 1D/grid result before each accumulation. Keep each
  // multiply/add in authored order, including negative and zero weights.
  for (let i = 0; i < names.length; i++) {
   const p = offsets.get(names[i]);
   data[2*i] = p?.x ?? 0;
   data[2*i+1] = p?.y ?? 0;
  }
  for (let i = 0; i < shapes.length; i++) {
   const shape = shapes[i], input = values[shape.parameter] ?? shape.neutralInput;
   if (!Number.isFinite(input)) return false;
   data[weights[i]] = sampleArtMeshBlendShapeWeight(shape, input);
  }
  run();
  for (let i = 0; i < names.length; i++) offsets.set(names[i], {x:data[2*i], y:data[2*i+1]});
  return true;
 };
}
