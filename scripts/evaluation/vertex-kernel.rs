// SPDX-License-Identifier: Apache-2.0
#![no_std]
use core::slice;

#[panic_handler]
fn panic(_: &core::panic::PanicInfo) -> ! {
    core::arch::wasm32::unreachable()
}

/// Apply additive ArtMesh blend shapes to a packed XY buffer in authored order.
/// The adapter writes pairs followed by (weight, end, (slot, dx, dy)*) records.
///
/// # Safety
/// The caller owns a single, aligned region in the module's private linear
/// memory at ptr, containing len initialized doubles, exclusively for this call.
#[no_mangle]
pub unsafe extern "C" fn accumulate(ptr: *mut f64, len: usize, start: usize) {
    let data = unsafe { slice::from_raw_parts_mut(ptr, len) };
    let (xy, shapes) = data.split_at_mut(start);
    let mut i = 0;
    while i < shapes.len() {
        let weight = shapes[i];
        let end = shapes[i + 1] as usize - start;
        i += 2;
        for triple in shapes[i..end].chunks_exact(3) {
            let slot = triple[0] as usize;
            xy[slot] += triple[1] * weight;
            xy[slot + 1] += triple[2] * weight;
        }
        i = end;
    }
}

/// The first channels doubles hold XY slots and per-axis interpolation spans.
/// The adapter supplies (destination, span, count, value...) records after them.
///
/// # Safety
/// Same allocation and exclusive access contract as accumulate.
#[no_mangle]
pub unsafe extern "C" fn interpolate(ptr: *mut f64, len: usize, channels: usize) {
    let data = unsafe { slice::from_raw_parts_mut(ptr, len) };
    let (outputs, keys) = data.split_at_mut(channels);
    let mut i = 0;
    while i < keys.len() {
        let dest = keys[i] as usize;
        let axis = keys[i + 1] as usize;
        let count = keys[i + 2] as usize;
        i += 3;
        let lo = outputs[axis] as usize;
        let hi = outputs[axis + 1] as usize;
        let a = keys[i + lo];
        outputs[dest] += if lo == hi {
            a
        } else {
            a + (keys[i + hi] - a) * outputs[axis + 2]
        };
        i += count;
    }
}
