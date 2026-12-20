# Build and development / ビルド・開発

## Windows x64 prerequisites

- .NET 8 SDK. Running a framework-dependent build requires both the .NET 8 Windows Desktop Runtime and ASP.NET Core 8 Runtime (for the local Kestrel API). The SDK development environment supplies these runtimes.
- Visual Studio 2022 Community (subject to its individual/open-source eligibility), or another appropriately licensed Visual Studio installation: Desktop development with C++, MSVC x64 tools and Windows SDK.
- Microsoft Visual C++ x64 runtime when running on a machine without the build tools.
- Git for optional Spout SDK setup and evaluator regeneration.
- Node.js 24+ and npm only for evaluator regeneration and TypeScript checks.

## Native app

```powershell
powershell -NoProfile -File scripts/build-native.ps1
powershell -NoProfile -File scripts/setup-native-inference.ps1
.\native\Connect.Desktop\bin\Release\net8.0-windows\Connect.Desktop.exe
```

Run from the repository root. The inference setup is optional for playback, required for camera face inference. It downloads a pinned MediaPipe wheel and Face Landmarker model and verifies SHA-256; Python is not needed. Setup does not open the camera. Enable camera access in Windows privacy settings if necessary.

通常のビルドは同梱の評価コードを使用します。カメラ推論のセットアップにはネット接続が必要です。アプリ更新時はトレイから終了してからビルドしてください。DLLを含む出力フォルダ全体が必要で、EXEだけのコピーでは動作しません。

## Optional Spout2

```powershell
powershell -NoProfile -File scripts/setup-spout.ps1
powershell -NoProfile -File scripts/build-native.ps1 -WithSpout
```

Setup checks out the pinned SDK in ignored workspace/vendor. OBS needs a separately installed Spout2 receiver. The default build does not include Spout support. Building without -WithSpout again replaces the Spout-enabled graphics DLL.

## Regenerate the embedded evaluator

The original source commit and generated hash are recorded in scripts/evaluation/source.json and native/Connect.Evaluation/Resources/provenance.json. The committed evaluator allows standalone native builds. To regenerate it:

```powershell
npm ci
# Use a separate checkout. Do not reuse a working model project.
git clone https://github.com/sayaka-aiart/StandRig.git workspace/standrig-source
git -C workspace/standrig-source checkout --detach 44af799c5c5e533b2ce895eed1d1c0be6333311b
node scripts/build-evaluator.mjs workspace/standrig-source
```

The script archives the fixed commit, not the checkout's current working files. Node modules are build dependencies, not a browser runtime for the native app. Preserve the generated license files and source provenance when updating.

When updating the pin, the prepared mesh adapter must also match the pinned
resolver's closure. New cores move its body into `resolveArtMeshInternal` with
an optional `onStage` diagnostic callback. The generated native callback binds
`const onStage=undefined;` so copied references stay valid without enabling
diagnostic snapshots during playback. Evaluator builds execute a synthetic
authored mesh through both diagnostic evaluation and the native render packet
before writing provenance; compilation alone does not catch missing bindings.

## Compare vertex deformation in JavaScript and Rust

Connect caches grid indexes per model and shares key searches across control points within each frame.
The standard evaluator uses JavaScript with 64-bit floating-point arrays for
linear shared warp channels and additive ArtMesh blend shapes. Channels with
custom curves, replacement shapes and duplicate vertex offsets retain the
original sampler where needed. Loading another model discards the cached data.

For an optional comparison, first regenerate the standard evaluator above.
Install the Rust WebAssembly target with rustup, then run these commands from
the repository root with a local model that uses the relevant deformations.

```powershell
rustup toolchain install 1.93.1 --profile minimal --target wasm32-unknown-unknown
$env:RUSTUP_TOOLCHAIN = '1.93.1'
node scripts/build-evaluator.mjs workspace/standrig-source --rust-vertices
node scripts/evaluation/test-spatial-playback.mjs --rust-vertices
dotnet run --project native/Connect.Evaluation.Tests -c Release -- --vertex-benchmark path/to/model.srig
```

The experimental build embeds two Rust functions in an evaluator under
`reports/vertex-rust/`. The desktop bundle stays unchanged. Both builds run
in embedded V8 with the same inputs and physics. The benchmark drives available
head, body and mouth parameters or the synthetic X and Y axes. It alternates
the execution order, compares metadata, XYUV bytes and index buffers for all
301 frames, and excludes the first 30 from timings. Times cover frame evaluation
and buffer readback. Use the desktop render benchmark to measure drawing speed.

通常の再生やビルドにはRustは不要です。上記の比較では、選択したモデルの共有ワープと
表情による頂点変形を同じ入力で計算します。Rust版は比較用のフォルダーにだけ出力されます。
実際の描画速度はデスクトップ版で別途確認してください。

## Tests

```powershell
dotnet run --project native/Connect.Tests -c Release
dotnet run --project native/Connect.Evaluation.Tests -c Release -- --facial
# Core checks include synthetic MFCC/calibration/delay tests; no microphone is opened.
node --experimental-strip-types scripts/evaluation/test-finite-packet.mjs
node scripts/evaluation/test-spatial-playback.mjs
# Requires evaluator regeneration/vendor source above:
node scripts/evaluation/test-final-geometry.mjs
node scripts/evaluation/test-render-selection.mjs
node scripts/evaluation/test-live-physics.mjs
# Draw order, blend colors, pendulum redirects and inverted clips through the generated evaluator:
node scripts/evaluation/test-rig-features.mjs
dotnet run --project native/Connect.Evaluation.Tests -c Release -- --model-documents
# Use the public StandRig sample, or explicitly supply your own exported model:
node scripts/evaluation/make-render-fixture.mjs workspace/standrig-source/examples/sample.standrig.json
node scripts/evaluation/make-fixture.mjs reports/native-render-sample.json
dotnet run --project native/Connect.Evaluation.Tests -c Release -- reports/evaluation
dotnet run --project native/Connect.Evaluation.Tests -c Release -- --model-slots
dotnet native/Connect.Desktop/bin/Release/net8.0-windows/Connect.Desktop.dll --composite-render-test reports/composite.json
# Optional: your own model, motion (at most 60 seconds), and a NEW output folder.
dotnet native/Connect.Desktop/bin/Release/net8.0-windows/Connect.Desktop.dll --model-motion-render-test path/to/model.srig path/to/motion.json reports/model-motion [1080x1080 or 1080x1080@2]
dotnet run --project native/Connect.Evaluation.Tests -c Release -- --model-document-file path/to/model.srig reports/large-model-slot
```

Some additional evaluation modes require local fixture files (for example reports/native-production-source.json for eye checks). These files are deliberately not distributed. Do not interpret an unavailable private-fixture check as a passed check. Tests using a public synthetic sample are distinct from real-character visual review.

Core checks cover lifecycle and idle bounds/continuity. Numeric tests do not prove camera direction, visual quality or OBS reception. Review those with your own model and devices. Test output belongs under ignored reports/.

If Git reports a local certificate-store error on Windows, retry with `git -c http.sslBackend=schannel clone ...`; do not disable certificate verification.

## Building the Windows ZIP

Run `powershell -NoProfile -File scripts/package-native.ps1 -Destination reports/connect-candidate -WithSpout` after Spout setup. Use a new destination. Packaging defaults to `Microsoft.VisualStudio.Product.Community`; `-VisualStudioProduct` can select another licensed edition. This records toolchain metadata and uses the release static CRT (`/MT`). It does not grant or verify license rights.

The ZIP excludes native V8 and inference files; see [PORTABLE.md](PORTABLE.md) for first-run setup and [BINARY-NOTICES.md](BINARY-NOTICES.md) for notices. Local packages default to `releaseApproved=false`. For an approved publication, run the same command with `-ApprovedRelease` in a clean checkout of the selected commit. The flag records the publisher’s decision in `BUILD-INFO.json`. Third-party terms still apply.
