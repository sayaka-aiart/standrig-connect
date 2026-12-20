# StandRig Connect 0.3.2

[**Windows downloads**](https://github.com/sayaka-aiart/standrig-connect/releases) · **A Windows tracking and streaming app** · [日本語](README.md)

Animate models made in [StandRig](https://github.com/sayaka-aiart/StandRig) with a camera and send output to OBS. Once you export a `.srig` model with embedded images, Connect can play it without running StandRig, a browser or Python. Model evaluation uses embedded V8 internally.

[Set up the Windows ZIP](#using-the-windows-zip) · [Build from source](#build-and-run)

## Features

- Receive 52 ARKit channels from iFacialMocap directly over UDP or from VBridger over VMC. [Perfect Sync setup](docs/FACIAL-API.md#perfect-sync-tracking)
- Map custom VMC output names to model parameters and edit or save mappings in the app or through its authenticated local HTTP API. [VMC mapping API](docs/FACIAL-API.md#vmc割り当てをhttp-apiで操作する)
- [External parameter API](docs/PARAMETER-API.md): discover, temporarily override and clear values over local HTTP.
- [Audio lip sync](docs/LIPSYNC.md#english): calibrate five vowels from your voice, adjust volume/gate and additional mouth delay.
- [Expressions, visemes and their external API](docs/FACIAL-API.md#english): select, mix and clear presets authored in StandRig.
- Embedded-image model (.srig) loading and Direct3D 11 rendering. Textures larger than 4,096 pixels on one side are supported within the GPU limits. [Model and image limits](docs/MODEL-FORMATS.md)
- Camera tracking for head orientation, eyelids, gaze and mouth; mirrored by default.
- Gain, inversion, smoothing, eye closure threshold and neutral calibration.
- Local slots containing a model copy and tracking settings; last-used slot selected on startup.
- StandRig motion loading, playback, pause, stop, seek, speed and looping.
- Play head turns created with the 3D head tool, neck shading, XPBD hair and cloth physics, per-part warps and local UV lighting. [Try them without a camera](#preview-head-turns-and-model-effects)
- Breathing, breathing with sway, and breathing with smooth random micro-movement.
- OBS Game Capture / Window Capture and optional Spout2 output.
- Processing continues with the control window minimized or in the tray.

Optional upper-body tracking estimates shoulder yaw and roll. Body pitch uses shoulders and hips; arms and full-body tracking are not supported. Built-in expression hotkeys are not implemented. Audio lip sync uses speaker-calibrated vowel matching. External scripts can use the facial API.

## External tracking app terms

Connect contains its own receiver implementations based on the published iFacialMocap UDP and VMC protocols. Obtain iFacialMocap and VBridger separately and follow the terms of the apps you use. [iFacialMocap developer specification](https://www.ifacialmocap.com/for-developer/) · [iFacialMocap terms FAQ](https://www.ifacialmocap.com/q-a/) · [VBridger EULA](https://store.steampowered.com//eula/1898830_eula_0) · [VMC Protocol](https://protocol.vmc.info/english)

## Playing models created in StandRig 0.3.2

Export the adjusted head poses to play back hair volume, tied locks and hat or accessory motion. Connect also applies per-axis blend limits, constraints shared across parts, and each Glue stitch's individual influence and pinned endpoint.

Use StandRig and Connect 0.3.2 or newer for models with these constraints or per-stitch settings. If an older export lost strength values, export again from the original workspace. Existing models remain readable. See [model formats](docs/MODEL-FORMATS.md).

## Using the Windows ZIP

Download the Windows x64 ZIP from [GitHub Releases](https://github.com/sayaka-aiart/standrig-connect/releases) and extract the entire archive into a writable folder.

1. Install Microsoft's .NET 8 Desktop Runtime and ASP.NET Core 8 Runtime, both x64.
2. Run `Setup-Runtime.cmd` for playback, or `Setup-Tracking.cmd` for camera tracking. The latter installs V8 plus face and upper-body inference.
3. Start `Connect.Desktop.exe` and open a `.srig` model with embedded images.

Initial setup needs internet access. Native V8, inference DLLs and inference models are excluded from the ZIP, downloaded from pinned official sources and verified with SHA-256. ZIP users do not need Visual Studio, an SDK or Python.

[Setup details](docs/PORTABLE.md) · [Binary third-party notices](docs/BINARY-NOTICES.md)

Before use or redistribution, read and accept the [Microsoft runtime conditions](licenses/MICROSOFT-RUNTIME-TERMS.md). They cover only Microsoft runtime portions inside the native DLLs; Connect's own code remains Apache-2.0.

## Build and run

Install Windows x64, .NET 8 SDK, an appropriately licensed Visual Studio 2022 installation (such as Community for eligible users) with C++ tools and a Windows SDK. See [details](docs/BUILD.md). Run PowerShell in the repository root:

```powershell
powershell -NoProfile -File scripts/build-native.ps1
# Optional face inference: downloads pinned third-party files.
powershell -NoProfile -File scripts/setup-native-inference.ps1
.\native\Connect.Desktop\bin\Release\net8.0-windows\Connect.Desktop.exe
```

The generated evaluator is included; ordinary builds and usage do not need Node.js. Framework-dependent execution requires the .NET 8 Windows Desktop Runtime and ASP.NET Core 8 Runtime.


Models use `.srig` (JSON content). Existing embedded-image `.json`, `standrig-packed` v1 and bundles containing packed rigs remain supported. Keep referenced external PNGs beneath the model's directory when opening it. Connect imports these images, and saved model slots retain them independently.

## Usage

1. In StandRig, prepare the model and click **「画像込みモデルを書き出す（.srig）」** to export it with images. If you already have a `.srig`, start at step 2.
2. In Connect, open the Model (`モデル`) tab, click **「モデルを開く（.srig / .json）…」** and select the `.srig`. To check movement without a camera, try the [automatic demo](#preview-head-turns-and-model-effects).
3. Enable tracking in Streaming (`配信`). Start a webcam from Streaming, or choose iFacialMocap or VBridger in Perfect Sync. Calibrate and adjust as needed.
4. Save a slot in Model. Use `スロットを使う` to restore it next time.
5. Select an idle preset or load a motion in `モーション`.
6. For a model exported with registered facial presets, select expressions/vowels in `表情・母音`. Expression strength and layer-specific clear are available.
7. For audio-driven lips, start a recording input in `リップシンク`, calibrate five vowels and enable application. The model needs A/I/U/E/O/Silence.

Slots are saved manually under `%LOCALAPPDATA%\StandRigConnect\model-slots`. They store the model copy, calibration and controls, including its facial catalog, but not camera startup, OBS output, motion playback, idle selection or current expression/viseme selections. Old payloads are retained and storage grows; cleanup/history UI is not implemented.

Evaluation order is base input → tracking → additive idle → loaded motion → expressions → visemes → numeric API overrides → physics → rendering. Later layers override only supplied parameters. Idle leaves eyes and mouth alone. When no breathing parameter is bound to the model, a small vertical stretch anchored at the stage bottom provides breathing movement.

## Preview head turns and model effects

If you used [StandRig’s 3D head tool](https://github.com/sayaka-aiart/StandRig/blob/main/docs/HEAD-XY.md), click **「.srig を書き出す」** and open the resulting model in Connect. The `.head.json` preset is for reusing head and hair settings in StandRig.

**To preview without a camera**, open Motion (`モーション`) and turn on **「自動動作デモ（顔・体・目・口）」**. Watch the model turn left and right (`ParamAngleX`) and look up and down (`ParamAngleY`). To try an effect bound to a custom parameter, play a motion that drives it or set its value through the [external parameter API](docs/PARAMETER-API.md).

For live head turns, switch off the demo and use a webcam or direct iFacialMocap input. Connect’s [VBridger VMC receiver](docs/FACIAL-API.md#perfect-sync-tracking) reads facial weights only. It does not receive head rotation.

| Model feature | What to look for in Connect |
| --- | --- |
| Neck shading | The shadow under the chin follows the top edge of the neck as the head turns or looks down. |
| XPBD hair and cloth physics | Hair and clothing bend, sway in depth, twist and respond to contact with surfaces such as shoulders according to the enabled physics settings. |
| Per-part warps | A part’s deformation and animated pins combine with the parent’s motion. For example, the tip of a lock of hair can bend as the whole head turns. |
| Local UV lighting | Shadows and highlights change across the surface of a part with each pose, preserving its opacity. |

Connect uses the settings saved in the `.srig` for all four features. No extra setup is needed in Connect. **After editing the model**, export a fresh `.srig` from StandRig and open it in Connect. Slots keep a copy of the model, so choose **「新しいスロットに保存」 (Save to a new slot)** to use the revision next time. See [playback support and rendering details](docs/MODEL-FORMATS.md#spatial-playback).

## Control parameters externally

Connect exposes its external parameter API at `http://127.0.0.1:22036`: discover parameter IDs and ranges, temporarily override values, and clear selected or all overrides. AI scripts and other tools can call it directly without running StandRig. Credentials are stored in `%LOCALAPPDATA%\StandRigConnect\api-session.json`; Connect's API tab shows the location. Never share or commit this file.

Overrides affect only supplied parameters and expire after one second by default (configurable from 100 to 10000ms), restoring ordinary input. Renew before expiry for continuous control. Retrieve a new model session ID after switching models. Stream Deck integration can use scripts or actions supporting HTTP calls; a dedicated plugin and built-in hotkey configuration are not implemented.

[Request formats and Python example](docs/PARAMETER-API.md). This API belongs to Connect and does not persistently edit model files.

## Expressions and visemes

Register expressions and A/I/U/E/O/Silence mouth poses in StandRig, export an embedded-image `.srig`, and load it in Connect. The `表情・母音` tab selects registered entries, adjusts expression strength and clears individual layers. Registration/editing and Live2D `.exp3.json` import/export belong to StandRig.

Facial layers coexist with camera tracking, idle and motion. Clear restores current live input; model switch/render stop releases selection. Processing continues while minimized/in the tray, and the composed image goes to OBS/Spout2. Use the separate `リップシンク` tab for audio-driven mouth poses.

**GET / POST `/api/v1/facial`** discovers presets/state, selects expressions, selects/mixes vowels and clears layers. It shares parameter API authentication and model sessions. POST returns 202 for queued acceptance; GET reports application on the renderer thread. Facial selection has no TTL and persists until cleared. See [formats and Python example](docs/FACIAL-API.md).

## Audio lip sync

In `リップシンク`, choose and start a Windows recording endpoint. Click each A/I/U/E/O calibration button and speak that vowel for about two seconds, then enable `音声で口を動かす`. All five model targets plus Silence must be registered in StandRig. Silence closes the mouth.

The analyzer adapts uLipSync MFCC stages to managed .NET without Unity; capture uses NAudio.Wasapi. No Unity, Python or additional pretrained model is needed. Use a microphone or DAW route that appears as a Windows recording endpoint. Audio is not recorded to a file, monitored or forwarded to OBS.

`音量・遅延を調整…` adjusts gain, silence threshold, full opening level and **additional mouth-only delay from 0 to 2000ms**. No automatic audio/video synchronization is included. Calibration/settings save locally; input/application start OFF on each launch. Manual vowel commands and model changes suspend automatic application. See [routing, delay, licenses and validation scope](docs/LIPSYNC.md#english).

## Output resolution and framing

Open Streaming (`配信`) → `解像度・構図…` to choose 640×480, 1280×720, 1920×1080, 720×1280, 1080×1920 or 1080×1080. The initial default remains 640×480.

On the preview, **mouse wheel zooms; left-drag moves the model**. Zoom ranges from 25% to 300%, anchored at the cursor. Dragging is not limited to half the canvas size: you can continue moving in any direction after zooming. If the model moves off-screen, open `解像度・構図…` and click `全体を表示` to reset zoom and position. Framing changes the output image itself, including Spout2.

The preview window fits on the screen while Spout2 sends the selected render resolution. Window Capture depends on window size; use Spout2 for transparent output at the configured resolution. Receivers may need to reacquire the texture during a resolution change.

Resolution and framing are saved automatically as local app-wide settings and restored on startup, separately from model slots. Changing resolution does not reload the model, tracking or motion.

## OBS output

| Method | OBS setup | Output window |
| --- | --- | --- |
| Game Capture | Select `Output — Model`, allow transparency | Keep visible |
| Window Capture | Windows Graphics Capture; opaque background | Keep visible |
| Spout2 | Separate receiver plugin; select `StandRig Connect`, Premultiplied Alpha | May be hidden; build with Spout and enable sending |

The control window may be minimized. × hides it to the tray; exit through the tray menu. No OBS plugin is bundled. Use one instance at a time.

## Limits and license

Output resolution is configurable, with a target loop of 60Hz. Higher resolutions increase GPU load and memory use; actual performance depends on model and PC. Rendering, camera and OBS have been exercised locally, not qualified for every GPU, camera or sleep/resume scenario.

Movement requires the corresponding parameters and rigging. See [model formats](docs/MODEL-FORMATS.md) for compatibility and validation details.

| Resource | Limit |
| --- | --- |
| Model | 384 MiB including imported images |
| Standard textures | GPU dimension limit per side and 64 MiB per decoded texture |
| Image effects such as neck shading (`contourShade`, `tint`, `alphaReveal`) | 4,096 px per side and 16,777,216 pixels across all affected parts |
| Motion | 16 MiB with all authored keys preserved |

The renderer prefers the high-performance GPU. Textures, including effect copies, can use up to half the available local GPU memory, capped at 2 GiB (256 MiB if memory information is unavailable). Large models take longer to load, require more RAM and GPU memory, and may run below 60 fps.

During playback, Connect reuses key lookups for shared warps and vertex indices for blend shapes. This reduces per-frame work while retaining all keys and vertices. [Implementation and comparison steps](docs/BUILD.md#compare-vertex-deformation-in-javascript-and-rust)

`additive` angle-image transitions finish each mesh with normal compositing, then add both premultiplied RGB and alpha once. Complementary weights retain opacity where both source images are opaque. This differs from a glow-style additive color blend. Normal, multiply and screen blending remain unchanged. Live physics advances in bounded small steps even when rendering slows down.

Large-model slots store the raw model separately from small settings JSON and verify its SHA-256. Legacy slots remain readable; new slots require this version of Connect, so retain the original model file as well.

Camera processing is local with no ordinary upload or recording. Explicit diagnostics may save screenshots/reports. Private artwork, settings and test assets are excluded from source distribution.

[Source distribution](docs/SOURCE-DISTRIBUTION.md) · [Third-party notices](THIRD_PARTY.md)

Original code is [Apache-2.0](LICENSE); third-party components and artwork retain their licenses. This is independent of Live2D/Cubism and does not directly play CMO3/MOC3 files.

See [Upper-body tracking](docs/UPPER-BODY.md#english) for optional setup and limitations.

Idle breathing and micro-motion are added to tracking values. Loaded motion and external API overrides retain priority on their channels. If the breath parameter is not referenced by parts or deformers, breathing uses up to 1.2% vertical stretch anchored at the stage bottom as a simple fallback.
