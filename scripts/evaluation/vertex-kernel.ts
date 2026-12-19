// SPDX-License-Identifier: Apache-2.0
// Only benchmark builds include WebAssembly. The regular bundle has no Rust
// toolchain dependency and uses exactly the same packed inputs.
declare const __VERTEX_WASM__: number[] | null;
const wasm = __VERTEX_WASM__ ? new WebAssembly.Module(new Uint8Array(__VERTEX_WASM__)) : null;

export function prepareKernel(name: 'accumulate' | 'interpolate', length: number, start: number,
                              execute: (data: Float64Array, start: number) => void) {
 if (__VERTEX_WASM__ && wasm) {
  // Each plan owns one memory. Grow once before creating its view, so the
  // per-frame loop needs neither copies across the boundary nor new views.
  const exports = new WebAssembly.Instance(wasm).exports;
  const memory = exports.memory as WebAssembly.Memory;
  const base = (exports.__heap_base as WebAssembly.Global).value as number;
  const pages = Math.ceil((base + length * 8 - memory.buffer.byteLength) / 65536);
  if (pages > 0) memory.grow(pages);
  const apply = exports[name] as CallableFunction;
  return { data: new Float64Array(memory.buffer, base, length), run: () => apply(base, length, start) };
 }
 const data = new Float64Array(length);
 return { data, run: () => execute(data, start) };
}
