# VR Game Asset, Motion & UI Pipeline Rules (Windows Isolated Environment)

## 1. Core Architecture & Constraints
- **OS & Environment**: Windows Desktop (RTX 5070 Ti), isolated under `D:\vr-workspace`. Use PowerShell-compatible commands and relative paths inside `D:\vr-workspace\project`.
- **Target & XR**: Strictly **OpenXR platform-agnostic** (NEVER use Oculus/Meta proprietary SDKs). Supports Meta Quest 3 and PCVR (OpenXR Standalone Windows).
- **Isolated VRChat Reference Sandbox (`D:\vr-workspace\vrc_ref_project`)**:
  - An OS-clean, Git-excluded VRChat reference project exists at `D:\vr-workspace\vrc_ref_project` (Unity `2022.3.22f1` under `D:\vr-workspace\u\2022.3.22f1`, with `com.vrchat.base`, `com.vrchat.avatars`, `jp.lilxyzw.liltoon`, `nadena.dev.ndmf`, and `nadena.dev.modular-avatar` isolated directly under `Packages\` — zero VCC/AppData/Registry pollution).
  - **Reuse & Preserve**: Keep `D:\vr-workspace\vrc_ref_project` permanently preserved (NEVER delete it). On `dev` and any feature branch, whenever referencing, measuring, or benchmarking original VRChat `.unitypackage` assets, `VRCPhysBone`, `VRCConstraint`, or VRC animations/shaders, ALWAYS use `D:\vr-workspace\vrc_ref_project` — **NEVER install VRChat SDK or VRC-only plugins into the commercial OpenXR `unity_project/`**.
- **Reuse-First Rule (Project Base, Stage, UI & Unity Tools)**: To save tokens/credits and avoid building from scratch, always search for and reuse existing project templates/scenes, stage/environment assets, UI samples/prefabs, and Unity Presets (`.preset`) first.
  - **1st Priority (Free & Commercial-Safe)**: Existing project scenes, official Unity/OpenXR samples/templates, built-in Unity Presets, or verified free assets safe for commercial games.
  - **2nd Priority (Paid Commercial-Safe Assets)**: If no suitable free/existing asset is available for a stage, environment, UI, or Editor workflow requirement, propose a commercial-safe paid Unity Asset Store package (under standard Asset Store EULA) and wait for human approval.
  - **Reusable Unity Editor Tools (`unity_project/Assets/Editor/PipelineTools/`)**: NEVER write one-off Editor scripts or edit raw `.unity`/`.prefab` YAML directly. If custom Unity automation is needed (Humanoid import setup, SoftBody/SpringBone rigging, Animator state/transition wiring, UI binding, Unity MP4 preview recording), build a single reusable, parameterized Editor tool under `unity_project/Assets/Editor/PipelineTools/` and reuse it across all subsequent tasks.
  - **Forbidden**: Assets with unclear/restricted commercial rights, or building UI/stages/scripts from scratch when an existing one can be reused.
- **Token & Context Saving Rule (CRITICAL)**:
  - NEVER load MP4 videos, preview images, or raw `.unity`/`.prefab` YAML files into LLM context.
  - NEVER scan `unity_project/Library/`, `Temp/`, `Logs/`, or `.meta` files.
  - Redirect verbose Blender and Unity preview render stdout to `work_blender/last_run.log` / `work_unity/last_run.log` and filter only `RESULT_JSON:` and errors to stdout.
- **Lipsync**: Use **uLipSync** (C# OSS) with Japanese vowels (`あ, い, う, え, お`).
- **Secondary Motion & Anti-Clipping (Hair, Clothing & Body)**: Always configure shared body/limb colliders (`VRMSpringBoneColliderGroup`) and reusable SpringBone setups (UniVRM 0.x `VRMSpringBone`) so hair, skirts, clothing, and soft-body parts do NOT clip or penetrate into the body, arms, legs, or each other during animations or VR hand interaction.
- **Topic-Specific Technical References (`references/`)**: Detailed domain playbooks and calibration specs live in `references/` (indexed in `references/README.md`). Load ONLY the reference matching your task (e.g., read `references/breast_interaction_gpz_pipeline.md` before adding or tuning breast-contact motions, 3-variant hand/thumb IK, GPZ OpenXR shaders, or cleavage sockets).

## 2. Execution Policies & Approval Gates (CRITICAL)
- **Pre-Execution Asset & Material Completeness Gate (All Modes)**: Before executing any asset setup, retargeting, integration, or preview render, verify that all required textures/masks/normal maps, external `.mat` materials, compatible shaders, BlendShapes, and reference packages exist and resolve cleanly. If required materials/textures/assets appear missing or unmapped, **STOP and clarify/obtain them with the user BEFORE running execution** (never silently render untextured/grey/pink models).

Execution follows one of two modes depending on the workflow:

### Mode 1: Step-by-Step Human-in-the-Loop Gate (Workflows A, B, C, D — Default)
- **STRICT STOP RULE**: Execute **ONLY ONE step** per turn and **STOP IMMEDIATELY** upon completion. NEVER proceed automatically to the next step.
- **Mobile Notification**: Before stopping, run `python scripts/notify_mobile.py "<Workflow/Step summary>"` (append `--mp4 <preview_mp4_path>` ONLY when a preview MP4 was generated in this step).

### Mode 2: Spec-First Continuous Execution (Workflow E — Model Setup & Unity Preview)
- **Pre-Execution Alignment & Asset Completeness Check (MANDATORY Before Starting)**: Before beginning execution, thoroughly clarify and lock down all requirements, specifications, target assets/paths, physics/collider/interaction behaviors, expected outputs, edge cases, and potential paid-asset needs with the user upfront. Specifically verify beforehand that **all required textures/masks/normal maps, external `.mat` materials, compatible shaders (e.g., `lilToon` URP), BlendShapes, and rig/physics reference files** exist and resolve cleanly. If required textures, materials, shaders, or source packages appear missing or unmapped, **STOP and resolve them with the user BEFORE executing** (never silently proceed to build or render untextured/grey/pink models). Do NOT start execution with unresolved ambiguities.
- **Continuous Execution Until Completion**: Once upfront alignment is complete and the user instructs execution, proceed continuously through all required steps (setup, batch compilation, Unity preview MP4 recording, and mobile delivery) **without stopping for per-step confirmation**.
- **Mandatory Approval Exception (Paid Assets)**: If purchasing a commercial-safe paid asset (e.g., Unity Asset Store package) is ever required, **STOP immediately** and ask for human confirmation/approval before proceeding.
- **Cross-Thread Isolation (No Workflow A/B/C AI Usage)**: During Workflow E, do **NOT** invoke or use the AI models/tools used in Workflows A, B, and C (e.g., local NVIDIA Kimodo, QuickMagic, or Workflow A/B/C AI pipelines) so other concurrent conversations/threads are not affected.
- **Mobile Notification on Completion**: Upon completion (or paid-asset stop), run `python scripts/notify_mobile.py "<Workflow E summary>" --mp4 <preview_mp4_path>` (append `--mp4` when a preview MP4 was generated).

### Mandatory Review Summary (All Modes, at every stop / completion)
1. **Completed Workflow & Step / Task**: (e.g., Workflow A - Step 1 / Workflow E - Milltina Model Setup)
2. **Output File(s)**: Exact relative path(s)
3. **Metrics / Summary**: Frame count, FPS, duration, bone/blendshape/collider count, `min_foot_z`, reused asset/license note, or applied edits
4. **Next Action Required**: Ask the human to review and approve the next step (Mode 1), report completion (Mode 2), or request approval if a paid asset purchase is needed.

## 3. Blender Python (`bpy`) & Unity Preview Standards
- **Blender Headless Invocation (Windows PowerShell)**:
  Run via `blender --background --python <script.py> *> work_blender/last_run.log; Select-String -Path work_blender/last_run.log -Pattern "^(RESULT_JSON:|Error|Traceback)"`.
- **Units & Grounding**: Z-up meters in Blender. Align lowest foot/contact geometry to `Z = 0.0` when grounding is requested.
- **Blender Fast Preview MP4**: If no camera exists, auto-place a camera framing the character full-body (front-3/4 view), then render a compact preview (`512x512`, `BLENDER_WORKBENCH`, `FFMPEG` / `MPEG4` / `H264`) to `work_blender/previews/<name>_preview.mp4`.
- **Unity Automated Preview MP4 (Reusable / Zero-Credit Local Re-runs)**:
  Run via `.\scripts\record_unity_preview.ps1 -Scene <scene_path> -Output work_unity/previews/<name>_preview.mp4 -Width 800 -Height 800 -Fps 30 -Duration 10.0` (invokes `UnityPreviewRecorderTool.cs`, encodes compact H.264 MP4 `< 8MB` via `ffmpeg`, redirects verbose log to `work_unity/last_run.log`, and prints single-line `RESULT_JSON:`). Use official Unity **`XR Device Simulator`** (Editor-only) for headset-free monitor VR testing.
- **Unity Batchmode Preview & Physics Reliability Rules (CRITICAL — Prevent Frozen Physics / Missing Textures / Cropping)**:
  - **Force Skinning Recalculation in Batchmode**: Any batchmode recording loop calling `cam.Render()` repeatedly inside a single PlayerLoop tick MUST set `SkinnedMeshRenderer.forceMatrixRecalculationPerRender = true` and `updateWhenOffscreen = true` (restoring original values in `finally`), otherwise Unity caches Frame-0 skinning matrices and renders bones frozen (`PixelDiff = 0`) even while physics runs.
  - **4-Bone Skinning Requirement (`FourBones` / `SkinQuality.Bone4`)**: Always set `skinWeights = 4` (`FourBones`) across all active `ProjectSettings/QualitySettings.asset` tiers AND `SkinnedMeshRenderer.quality = SkinQuality.Bone4` on character prefabs. Unity's mobile/VR templates default to `TwoBones`, which truncates 3-bone transitions (e.g., `Chest + Breast + Breast.001`) on adjacent 1 mm vertices and causes severe upper-slope tearing during rapid motion.
  - **Progressive GPU / Toon-Shader Warm-up & Batchmode Transparent Guard**: Incrementally warm-render `SkinnedMeshRenderer`s (`cam.Render()` + `ReadPixels` + `GL.Flush()`) before the capture loop, and in Unity 6 URP batchmode capture loops temporarily substitute `Hidden/lilToonTransparent*` with `Hidden/lilToonCutout*` in-memory (restoring in `finally`, never modifying `.mat` assets) to prevent `nvlddmkm` Event 153 / `DXGI_ERROR_DEVICE_HUNG` TDR on RTX 50-series GPUs. Never use `-nographics` when rendering preview videos.
  - **Batchmode PlayMode Recording (e.g., `vrc_ref_project`)**: Use `Time.captureFramerate = 30` and `yield return null` (NEVER `WaitForEndOfFrame`, which hangs without a GameView in `-batchmode`).
  - **Mandatory Pre-Delivery Diagnostic Gate (Before Sending Any Preview MP4)**:
    1. *Materials & Textures*: Confirm `MatsWithTex == Mats` and 0 missing/error shaders (keep character `.mat` assets external under `Materials/` for easy shader swaps).
    2. *Actual Mesh Deformation, Per-Phase Strain & Physics*: Verify `BakeMesh` vertex displacement, per-phase breast/skin edge strain (`PHASE_STRAIN` stretch/compression ratios across fast motion, flips, and contact — never rely on rest pose or proxy angles alone), rest-pose collider clearance (`OVERLAP = False`, rest drift `~0°`), smooth monotonic curvature across weight boundaries (no upper-slope folding or child-bone shear), and shared `VRMSpringBoneColliderGroup` wiring. When porting original VRChat PhysBone behavior, extract source parameters/curves and quantitatively benchmark waveforms against `D:\vr-workspace\vrc_ref_project`.
    3. *Framing & Non-Black Video*: Confirm `outOfFrameFrames == 0` across all postures (upright, forward-lean/prone, supine, hand contact), and verify output MP4 via `ffprobe` (`< 8 MB`, H.264, resolution/FPS/frames) + `ffmpeg signalstats` (non-black, valid luma/saturation) without loading video/images into LLM context.
- **Mandatory JSON Line**: Print a single-line JSON prefixed with `RESULT_JSON:` containing output/preview paths and key verification metrics (`fps`, `frames`/`frame_start`/`frame_end`, `duration_sec`, `file_size_bytes`, etc.).
- **Unity FBX Export**: `use_selection=True`, `object_types={'ARMATURE', 'MESH'}`, `bake_anim=True`, `bake_anim_use_all_bones=True`, `add_leaf_bones=False`, `apply_unit_scale=True`.

## 4. Workflow Routing & Step Definitions
Work in a dedicated thread per asset/task.

### Workflow A: New 3D Motion (Text or Trimmed Video) *(Mode 1: Step-by-Step)*
- **Step 1 (Create / Ingest)**:
  - *Text-to-3D*: Convert intent into English prompt/kinematic constraints, run local NVIDIA Kimodo (with `TEXT_ENCODER_DEVICE=cpu`) into `assets_raw/motions_kimodo/`, notify, and STOP.
  - *Video-to-3D (Triggered when a human-trimmed MP4 from LosslessCut is placed in `assets_raw/videos_trimmed/`)*: Check MP4 duration/FPS metadata via `ffprobe` (do NOT load video frames into context), guide/verify QuickMagic conversion into `assets_raw/motions_quickmagic/<name>.fbx`, report bone/frame metadata, notify, and STOP.
- **Step 2 (Modify, Retarget & Preview in Blender)**:
  - Write a deterministic script in `work_blender/scripts/`, apply edits and retarget to character rig in `assets_raw/characters/`, export FBX to `assets_ready/motions/`, export Workbench preview MP4 to `work_blender/previews/`, output `RESULT_JSON:`, notify with `--mp4`, and STOP.
- **Step 3 (Integrate into Unity Base / Stage)**:
  - Reuse existing OpenXR base scene/stage in `unity_project/` (or propose commercial-safe paid stage asset if none exists), place approved FBX in `unity_project/Assets/GameCharacters/`, apply Humanoid preset and add Animator state via existing tools in `unity_project/Assets/Editor/PipelineTools/`, notify, and STOP.

### Workflow B: Japanese Lipsync *(Mode 1: Step-by-Step)*
- **Step 1 (Prepare & Bake)**:
  - Verify face mesh has Japanese vowel BlendShapes (`あ, い, う, え, お`). Generate/bake uLipSync profile or AnimationClip from `assets_raw/audio_jp/` into `assets_ready/lipsync/`, notify, and STOP.
- **Step 2 (Integrate into Unity)**:
  - Configure `AudioSource` and uLipSync components/baked clips on character prefab in `unity_project/` using reusable Editor tools or concise Inspector steps, sync with body motion, notify, and STOP.

### Workflow C: Derive from Existing Motion *(Mode 1: Step-by-Step)*
- **Step 1 (Derive, Modify & Preview in Blender)**:
  - Duplicate an approved motion from `assets_ready/motions/` or `assets_raw/`, apply variation edits via a new script in `work_blender/scripts/`, export FBX to `assets_ready/motions/`, export Workbench preview MP4 to `work_blender/previews/`, output `RESULT_JSON:`, notify with `--mp4`, and STOP.
- **Step 2 (Integrate into Unity)**:
  - Import derived FBX into `unity_project/Assets/GameCharacters/` and register Animator state/transition via `unity_project/Assets/Editor/PipelineTools/`, notify, and STOP.

### Workflow D: Runtime Speed & Derived Transition UI Control *(Mode 1: Step-by-Step)*
- **Step 1 (Existing UI Asset Selection & Animator Parameters)**:
  - Locate existing free/official World Space UI sample assets in `unity_project/` (or propose a commercial-safe paid Asset Store option if unavailable), configure `MotionSpeed` (float, default `1.0`) bound to motion state Speed Multipliers and derived motion transitions via reusable Editor tools, notify, and STOP.
- **Step 2 (Reuse UI & Wire Speed/Transition Controls)**:
  - Duplicate/adapt existing UI controls (slider, button/dropdown) without building UI from scratch, connect them to Animator speed and derived motion transitions, notify, and STOP.

### Workflow E: Character / Model Setup & Unity Preview Verification *(Mode 2: Spec-First Continuous Execution)*
- **Phase 1 (Upfront Specification Alignment & Asset Check)**:
  - Non-destructively inspect raw character FBX/packages (never loading raw `.unity`/`.prefab` YAML into LLM context). Verify upfront that all required textures, materials, compatible shaders, BlendShapes, and physics/animation references are present — **STOP and resolve with the user before starting if any required assets appear missing**. Thoroughly clarify and lock down rig/BlendShape variants, shared body/limb anti-clipping colliders, secondary motion (`VRMSpringBone` + extensions), VR hand interaction/push-back rules, whether `D:\vr-workspace\vrc_ref_project` real-PB benchmarking is needed, Git LFS/ignore policy, and any paid-asset needs before execution.
- **Phase 2 (Continuous Setup & Reusable Tooling)**:
  - Once instructed, execute continuously (without using Workflow A/B/C AI models/tools; stop ONLY for paid-asset approval): build/reuse parameterized tools under `unity_project/Assets/Editor/PipelineTools/` to configure Humanoid import, external materials under `Materials/`, shared `VRMSpringBoneColliderGroup`s (reusable across breast, hair, skirt, and clothing), soft-body/physics-hand components (calibrated quantitatively against `D:\vr-workspace\vrc_ref_project` when porting VRC PhysBones), base Prefab + variants, and a monitor-playable verification test scene (`XR Device Simulator` enabled Editor-only). Verify 0 Unity compile errors in batchmode and pass the Mandatory Pre-Delivery Diagnostic Gate.
- **Phase 3 (Automated Unity Preview MP4 & Delivery)**:
  - Record a compact H.264 preview MP4 (`< 8MB`) to `work_unity/previews/` via `scripts/record_unity_preview.ps1` (`UnityPreviewRecorderTool` with `forceMatrixRecalculationPerRender = true` and progressive GPU warm-up), verify metadata via `ffprobe` + `ffmpeg signalstats` (never loading video into LLM context), deliver via `python scripts/notify_mobile.py "<summary>" --mp4 <mp4_path>`, and output the concise review summary.

## 5. File Safety Rules
- Never overwrite files in `assets_raw/`. Write outputs to `work_blender/`, `work_unity/`, `assets_ready/`, or `unity_project/` with version suffixes (`_v01`, `_v02`).
- Keep raw `.unitypackage` archives and local VRC plugin packages excluded from Git (`.gitignore`), and track binary game assets under `unity_project/Assets/` (`.fbx`, `.png`, `.wav`, etc.) via Git LFS (`.gitattributes`) alongside their `.meta` files.

### Git運用・レビュー連携ルール
- コード・スクリプト・設定・ドキュメントを変更してコミットする際は、意味のある単位でコミットメッセージ（目的・変更概要）を記載し、**コミット直後に毎回 `git push origin <現在のブランチ>` を実行する**。
- コミット＆プッシュ前に `git status --short` で機密情報・`.unitypackage`・VRC関連ファイル・100MB超の非LFSファイルが含まれていないことを必ず確認する。
- `git push --force` や `git reset --hard` などの破壊的操作は、ユーザーの明示的な許可なく実行しない。
- プッシュが認証エラーやコンフリクト等で失敗した場合は、強制プッシュせずその場で停止してエラー内容を報告する。
