---
name: unity-preview-batch
description: >-
  Unity batchmode execution, automated H.264 preview MP4 recording, RTX 50-series GPU TDR
  and frozen-skinning guards, 4-bone skinning requirement, PlayMode recording in vrc_ref_project,
  MP4 verification gate (ffprobe/signalstats), Unity noise cleanup, and mobile delivery.
  Use whenever running Unity batchmode jobs or recording/verifying/delivering Unity previews.
---

# Unity Batchmode Execution & Automated Preview MP4 Pipeline

Use the 1-line CLI wrappers documented in [references/cli_tools.md](../../../references/cli_tools.md) instead of writing ad-hoc PowerShell commands or reading `UnityPreviewRecorderTool.cs` (`6,200+` lines).

## Shell & Concurrency Rules (Read First)
- **Cross-Shell Invocation (`PowerShell` / `cmd` / bash / MSYS — Antigravity & OpenCode)**: From non-PowerShell shells, always invoke `.ps1` scripts via `powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "& ./scripts/<script>.ps1 ..."`. Both `unity_batch.ps1 -Pattern` and `record_unity_preview.ps1 -VariantIndices` accept either PowerShell arrays (`A,B` / `0,1,2`) or a single comma-separated string (`"A,B"` / `"0,1,2"`), so `"PREFIX1,PREFIX2"` and `"0,1,2"` bind safely across all shells.
- **Single Unity Instance Lock & `-Graphics` Timeout Budget**: NEVER run two `unity_batch.ps1` or `record_unity_preview.ps1` commands in parallel against `unity_project/` (Unity will fail on the project lockfile). Set shell timeout to `>= 600s` for `-Graphics` multi-panel MP4 captures — switching from `-nographics` diagnostics to `-Graphics` triggers cold URP/lilToon shader variant compilation plus `480+` `cam.Render()` passes (`~200–260s`), exceeding a `180s` default timeout; if a command ever times out, confirm `Unity.exe` has exited before re-running. From PowerShell, chain sequentially with `;`; from `cmd`/bash/MSYS, chain separate `powershell.exe` invocations with `&&` instead of `if ($LASTEXITCODE -eq 0)` inside double-quoted `-Command "..."`.

## Standard Commands
- **Non-rendering Unity batchmode** (`scripts/unity_batch.ps1` defaults to `-nographics`; add `-Graphics` whenever the batch method calls `cam.Render()` / `ReadPixels()`, such as GPU orthographic squish checks or diagnostic PNG captures):
  ```powershell
  .\scripts\unity_batch.ps1 -Method <ToolClass.MethodBatch> -Pattern "PREFIX1,PREFIX2"
  ```
  Delete any temporary verification `.png` immediately after confirming `RESULT_JSON:` without loading it into LLM context.
- **Automated GPU Preview MP4 (`< 8 MB`, H.264, `RESULT_JSON:`)**:
  ```powershell
  .\scripts\record_unity_preview.ps1 -Mode <Mode> -Scene <scene_path> -Output work_unity/previews/<name>_preview.mp4 -Fps 30 -Duration 4.0
  ```
  Modes: `Single`, `NineGrid`, `BodyVariants`, `RealVsUnity6`, `SelfArmCompare`, `MotionClips`, `MotionCompare`, `ThreeVariantsMotion`, `FourMotionsSocketGrid`, `CustomClipsSocket` (supports `-VariantIndices 0,1,2` to emit `*_cow100` / `*_cow0` / `*_plusxl` MP4s plus `-ContactMode`, `-LiftFollowGain`, `-UnderLiftMeters`, `-SqueezeStrength`), `ThreeVariantsSocket` (`-MotionIndex`, `-CameraFraming closeup|fullbody`).
  Use official Unity **XR Device Simulator** (Editor-only) for headset-free monitor VR testing.
- **Verify + Clean Unity Noise + Mobile Deliver (1 command)**:
  ```powershell
  .\scripts\deliver_preview.ps1 -Mp4 work_unity/previews/<name>.mp4 -Message "<Workflow/Step summary>" -Grid <CxR> -TopPad 40 -Segments <N>
  ```
- **Revert Unity batchmode auto-modified noise files before Git commit**:
  ```powershell
  .\scripts\clean_unity_noise.ps1
  ```
  Also check `git status --short` / `git diff --numstat`: revert unintended batchmode touches on `Assets/UI/Fonts/NotoSansJP-*.asset`, `Assets/MeltzzZ/lilSSRT/Tex/*.renderTexture`, or `0 0` LF/CRLF-only `.mat`/`.unity`/`.prefab`/`.controller` files via `git checkout -- <files>` (tip: always pass `-MethodArgs "-diagnoseOnly","true"` to `SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch` when only C#/shaders changed so prefabs/scenes are not re-saved). **NEVER stage, modify, or revert the 2 protected user-local files**: `unity_project/Assets/XRI/Settings/Resources/XRDeviceSimulatorSettings.asset` and `unity_project/ProjectSettings/Packages/com.unity.learn.iet-framework/Settings.json`.

## Critical Batchmode Physics & GPU Reliability Rules
1. **Force Skinning Recalculation**: Any batchmode loop calling `cam.Render()` repeatedly inside one PlayerLoop tick MUST set `SkinnedMeshRenderer.forceMatrixRecalculationPerRender = true` and `updateWhenOffscreen = true` (restoring originals in `finally`); otherwise Unity caches Frame-0 skinning matrices (`PixelDiff = 0`).
2. **4-Bone Skinning (`FourBones` / `SkinQuality.Bone4`)**: Always keep `skinWeights = 4` across active `ProjectSettings/QualitySettings.asset` tiers AND `SkinnedMeshRenderer.quality = SkinQuality.Bone4` on character prefabs (Unity's `TwoBones` default tears 3-bone transitions like `Chest + Breast + Breast.001`).
3. **Progressive GPU Warm-up & RTX 50-series Transparent Guard**:
   - Warm-render `SkinnedMeshRenderer`s incrementally (`cam.Render()` + `ReadPixels` + `GL.Flush()`) before capture.
   - In Unity 6 URP batchmode capture loops, temporarily swap `Hidden/lilToonTransparent*` to `Hidden/lilToonCutout*` in memory (restoring in `finally`, never modifying `.mat` assets) to prevent `nvlddmkm` Event 153 / `DXGI_ERROR_DEVICE_HUNG` TDR on RTX 50-series GPUs.
   - **Never pass `-nographics`** when rendering preview videos.
4. **Batchmode PlayMode Recording (e.g., `D:\vr-workspace\vrc_ref_project`)**: Use `Time.captureFramerate = 30` and `yield return null` (NEVER `WaitForEndOfFrame`, which hangs without a GameView in `-batchmode`).
5. **Mandatory JSON Line (`RESULT_JSON:`)**: Tools must print a single-line `RESULT_JSON:` containing output/preview paths and verification metrics (`fps`, `frames`, `duration_sec`, `file_size_bytes`, etc.). In C#, NEVER place a format specifier immediately before an escaped closing JSON brace in `string.Format` (e.g., `"{4:F1}}}"` parses `}}` inside the format string and emits literal `F1` instead of a number); pre-format floats with `.ToString("F1", CultureInfo.InvariantCulture)` or build JSON without `string.Format` brace escaping.

## Mandatory Pre-Recording & Pre-Delivery Diagnostic Gate (All Workflows)
0. **Verify-Before-Recording Rule**: Complete all numeric/diagnostic verification (`-diagnoseOnly true`, material/bone/collider/strain/contact checks) BEFORE launching `record_unity_preview.ps1`. Never record intermediate tuning MP4s, and never load or retain videos/images in LLM context.
1. **Materials & Textures**: Confirm `MatsWithTex == MatsTotal` and `ErrShaders == 0` (keep `.mat` assets external under `Materials/`).
2. **Mesh Deformation, Per-Phase Strain & Physics**: Verify `BakeMesh` vertex displacement, per-phase breast/skin edge strain (`PHASE_STRAIN`, never rest pose alone), rest-pose collider clearance (`OVERLAP = False`, drift `~0 deg`), smooth monotonic weight transitions, and shared `VRMSpringBoneColliderGroup` wiring. When porting VRC PhysBones, quantitatively benchmark waveforms against `D:\vr-workspace\vrc_ref_project`.
3. **Framing & Non-Black Video**: Confirm `outOfFrameFrames == 0` across all postures, and pass `scripts/verify_mp4.py` (`ffprobe` `< 8 MB`, H.264, resolution/FPS/frames + `ffmpeg signalstats` non-black + per-tile motion diff) without loading video/images into LLM context.
