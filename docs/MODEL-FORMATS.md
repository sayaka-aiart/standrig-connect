# Model format compatibility

Connect reads legacy RigDocument JSON, `standrig-bundle` v1 and v2, and `standrig-packed` v1. Either bundle can contain a packed rig. StandRig 0.3.2 uses bundle v2 for active local or shared blend constraints and per-pair Glue influence or pins. Older readers reject these files before playback. Other models retain the v1 envelope.

The evaluator follows the local and linked shape parameters and every rule's control parameter. It applies each stitch's multiplier after evaluating animated Glue strength. A pin holds the chosen endpoint in place.

Packed offsets stay compact through
managed metadata and slot storage. At the embedded V8 evaluation boundary an
adapter validates topology, ordered vertex IDs, indices, lengths, finite values
and an eight-million packed-offset budget, then restores the evaluator's
ordinary offset representation. Lossless Float64, Float32 and 1/32px Int16
encodings are supported; Connect does not quantize or thin authored data.

External PNG references resolve beneath the selected model's directory. Local
`/assets/...` references also resolve there. Traversal, remote URLs, UNC paths
and links below that directory are rejected. PNG signatures, dimensions and
optional SHA-256 are checked. Each PNG is limited to 96MiB; the model including
imported PNGs is limited to 384MiB (UTF-8 bytes). Rendered images use the GPU's
Direct3D texture dimension limit, a 64MiB limit per decoded BGRA texture, and a
separate total GPU texture budget. Image effects retain their 4096px per-side limit. Unsupported
blend modes on visible parts are rejected; statically hidden PSD layers do not
prevent loading. This is not a claim of pixel-identical rendering with StandRig.

Slots embed imported images and keep their model payload separate from settings,
with SHA-256 integrity. The source model is never rewritten. Legacy slots remain
readable. Older Connect binaries cannot read the new packed format.

Motion loading uses a separate 16MiB UTF-8 byte limit in both the native UI and
evaluator. Existing key-count, interpolation and range validation still applies.
Connect evaluates its own model and motion: service HTTP compression, ETags and
SSE delta frames do not require a network protocol change here.

Rig features of the pinned StandRig core play as in StandRig: keyed draw order
and draw order groups, multiply/screen colors (applied by the native shader;
masks draw with neutral colors), inverted clips, and pendulum physics. Where a
rig's pendulum overwrites a standard parameter that Connect's tracking, idle
sway, demo pose, motions or parameter API write, or names the mouth
`ParamMouthOpenY` only, the evaluator adds the change to the parameter the rig
listens to, as StandRig's default tracking does; a tracking setup saved in the
rig decides where the head and body angles go. Multiply and screen blending run
in the GPU output merger rather than copying the frame per triangle; compared
with older builds, images can differ by up to 2/255 on a small share of pixels.

## Spatial playback

StandRigで機能を設定して画像込みの `.srig` を書き出し、Connectで読み込み直してください。首の陰影とパーツごとのワープはモデルのパラメーターに追従します。XPBD物理は物理演算が有効なときに、髪や服の曲げ・奥行き・ねじれを再生します。UV局所照明は、姿勢に合わせて影やハイライトを変化させます。Connectでの再設定は不要です。

- Neck shading uses the model's pitch convention and follows the top of the neck under the chin. The image-effect limits above apply.
- Enabled XPBD chains evaluate contacts and intermediate bend, depth and twist outputs alongside the primary physics channel. Resetting playback physics clears strand state.
- A part's own warp, including keyed pins, combines with the inherited warp before projection and vertex stitching.
- Direct3D samples a 32×32 UV light map interpolated from the current pose. Highlights and shadows preserve alpha. The map uses a shared GPU texture and does not require a full-size copy of the colored asset.

## Evaluator and verification

The core evaluator remains pinned by `scripts/evaluation/source.json`; the wire
adapter is maintained separately and hashed in evaluator provenance. Regenerate
the embedded evaluator with `npm run build:evaluator`.

Validation: `npm run test:packed` checks fixtures produced by the actual StandRig
codec, including Unicode vertex IDs, sparse/reordered offsets, malformed data
and host-API-free V8 evaluation. `dotnet run --project
native/Connect.Evaluation.Tests -c Release -- --model-documents` checks native
numeric rendering parity, external-file confinement/integrity, independent slot
restoration, and a motion containing 48,000 original keys above the former 4MiB
limit. These checks do not establish real-camera performance, OBS capture or
60fps for a particular production character.
