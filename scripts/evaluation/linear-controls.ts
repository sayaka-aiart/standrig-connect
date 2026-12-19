// SPDX-License-Identifier: Apache-2.0
import type { ParameterValues, RigSharedWarpField } from '@core/types';
import { prepareKernel } from './vertex-kernel';
import { evaluationCache } from '@core/evaluationCache';

type Point = RigSharedWarpField['controlPoints'][number];
type Axis = { parameter: string; inputs: number[]; index: number };

// Reuse one key search per input axis and retain the exact authored add order.
// Curves, duplicate keys and replacement channels stay on the core path.
function compile(field: RigSharedWarpField) {
 if (field.controlPoints.length > 4096) return;
 const axes = new Map<string, Axis>();
 const records: number[] = [];
 const start = 2 * field.controlPoints.length;
 for (const [point, control] of field.controlPoints.entries()) {
  if (!Number.isFinite(control.offsetX) || !Number.isFinite(control.offsetY)) return;
  for (const b of (control.bindings ?? []).slice(0, 16)) {
   if (records.length + 3 + b.keys.length > 1_000_000) return;
   if (b.additive === false || (b.interpolation && b.interpolation !== 'linear') || b.curve ||
       (b.property !== 'offsetX' && b.property !== 'offsetY') || !b.keys.length ||
       b.keys.some((key, i) => !Number.isFinite(key.input) || !Number.isFinite(key.value) ||
         (i > 0 && key.input <= b.keys[i - 1].input))) return;
   const inputs = b.keys.map(key => key.input);
   const id = JSON.stringify([b.parameter, inputs]);
   let axis = axes.get(id);
   if (!axis) {
    axis = { parameter: b.parameter, inputs, index: start + 3 * axes.size };
    axes.set(id, axis);
   }
   records.push(2 * point + (b.property === 'offsetY' ? 1 : 0), axis.index, b.keys.length);
   for (const key of b.keys) records.push(key.value);
  }
 }
 if (!axes.size) return;
 const channels = start + 3 * axes.size;
 const {data, run} = prepareKernel('interpolate', channels + records.length, channels, interpolate);
 data.set(records, channels);
 return { axes: [...axes.values()], data, run };
}

// Layout in doubles: current XY pairs, (lo, hi, fraction) per axis,
// then (destination, axis index, key count, key values...) per channel.
function interpolate(data: Float64Array, channels: number) {
 for (let i = channels; i < data.length;) {
  const dest = data[i++], axis = data[i++], count = data[i++];
  const lo = data[axis], hi = data[axis + 1], a = data[i + lo];
  data[dest] += lo === hi ? a : a + (data[i + hi] - a) * data[axis + 2];
  i += count;
 }
}

export function applyLinearControls(field: RigSharedWarpField, points: Point[], values: ParameterValues): boolean {
 const plan = evaluationCache()?.get('connect-linear-controls', field, () => compile(field));
 if (!plan) return false;
 const { axes, data } = plan;
 for (const {parameter, inputs: keys, index} of axes) {
  const x = values[parameter] ?? 0, last = keys.length - 1;
  if (!Number.isFinite(x)) return false;
  if (x <= keys[0] || x >= keys[last]) {
   data[index] = data[index + 1] = x <= keys[0] ? 0 : last;
  } else {
   let i = 1;
   while (keys[i] < x) i++;
   data[index] = i - 1;
   data[index + 1] = i;
   data[index + 2] = (x - keys[i - 1]) / (keys[i] - keys[i - 1]);
  }
 }
 for (let i = 0; i < points.length; i++) {
  data[2*i] = points[i].offsetX;
  data[2*i+1] = points[i].offsetY;
 }
 plan.run();
 for (let i = 0; i < points.length; i++) {
  points[i].offsetX = data[2*i];
  points[i].offsetY = data[2*i+1];
 }
 return true;
}
