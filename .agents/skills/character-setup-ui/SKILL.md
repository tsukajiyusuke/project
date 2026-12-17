---
name: character-setup-ui
description: >-
  Workflow E character/model setup and Unity preview (Mode 2 spec-first continuous execution,
  shared VRMSpringBoneColliderGroup anti-clipping, UniVRM 0.x VRMSpringBone, vrc_ref_project
  PhysBone benchmarking), Workflow B Japanese uLipSync, and Workflow D runtime MotionSpeed
  and derived-motion transition World Space UI controls. Use when setting up a character prefab,
  configuring lipsync, or wiring runtime VR UI controls.
---

# Character Setup (Workflow E), Lipsync (Workflow B) & Runtime UI (Workflow D)

## Secondary Motion & Anti-Clipping Standards (All Character Setups)
- Always configure shared body/limb colliders (`VRMSpringBoneColliderGroup`) and reusable UniVRM 0.x `VRMSpringBone` setups so hair, skirts, clothing, and soft-body parts do NOT clip into the body, arms, legs, or each other during animations or VR hand interaction.
- Keep character `.mat` assets external under `Materials/` for easy shader swaps (e.g., `lilToon` URP / `GPZ/lilToon`).
- **VRChat Reference Sandbox (`D:\vr-workspace\vrc_ref_project`)**:
  - Permanently preserved, OS-clean, Git-excluded Unity `2022.3.22f1` project (`D:\vr-workspace\u\2022.3.22f1`) with `com.vrchat.base`, `com.vrchat.avatars`, `jp.lilxyzw.liltoon`, `nadena.dev.ndmf`, `nadena.dev.modular-avatar` under `Packages\`.
  - Use ONLY `D:\vr-workspace\vrc_ref_project` when inspecting/benchmarking original VRChat `.unitypackage` assets, `VRCPhysBone`, `VRCConstraint`, or VRC animations/shaders. **NEVER install VRC SDK into `unity_project/`.**

## Workflow E: Character / Model Setup & Unity Preview *(Mode 2: Spec-First Continuous)*
- **Phase 1 (Upfront Spec Alignment & Asset Check — MANDATORY)**:
  - Non-destructively inspect raw character FBX/packages (never load raw `.unity`/`.prefab` YAML).
  - Verify all textures/masks/normal maps, external `.mat` materials, compatible shaders (`lilToon` URP), BlendShapes, and physics/animation references resolve cleanly; **STOP and resolve missing assets before executing**.
  - Lock down rig/BlendShape variants, shared colliders, secondary motion (`VRMSpringBone` + extensions), VR hand interaction rules, whether `vrc_ref_project` PhysBone benchmarking is needed, Git LFS policy, and any paid-asset needs upfront.
- **Phase 2 (Continuous Execution & Reusable Tooling)**:
  - Once instructed, run continuously without per-step stops (**STOP ONLY** if a paid Asset Store purchase needs approval).
  - **Cross-Thread Isolation**: Do NOT invoke Workflow A/B/C AI models/tools (local NVIDIA Kimodo, etc.) during Workflow E.
  - Build/reuse parameterized Editor tools under `unity_project/Assets/Editor/PipelineTools/` for Humanoid import, external `Materials/`, shared `VRMSpringBoneColliderGroup`s, soft-body/physics-hand components (calibrated quantitatively against `vrc_ref_project` when porting VRC PhysBones), base Prefab + variants, and monitor-playable test scene (`XR Device Simulator` Editor-only). Verify 0 compile errors and pass the Pre-Delivery Diagnostic Gate (`unity-preview-batch` skill).
- **Phase 3 (Preview MP4 & Delivery)**:
  - Record `< 8 MB` H.264 preview MP4 via `scripts/record_unity_preview.ps1`, verify and deliver via `scripts/deliver_preview.ps1`, and output the Mandatory Review Summary.

## Workflow B: Japanese Lipsync *(Mode 1: Step-by-Step)*
- Use **uLipSync** (C# OSS) with Japanese vowels (`あ, い, う, え, お`).
- **Step 1 (Prepare & Bake)**: Verify face mesh has Japanese vowel BlendShapes (`あ, い, う, え, お`). Generate/bake uLipSync profile or AnimationClip from `assets_raw/audio_jp/` into `assets_ready/lipsync/`, notify, and STOP.
- **Step 2 (Integrate into Unity)**: Configure `AudioSource` and uLipSync components/baked clips on character prefab in `unity_project/` via reusable Editor tools or concise Inspector steps, sync with body motion, notify, and STOP.

## Workflow D: Runtime Speed & Derived Transition UI Control *(Mode 1: Step-by-Step)*
- **Pre-Built Runtime Controllers & 5-Scene Spec (Do NOT Re-scan `.cs` Files to Rediscover)**:
  - `CharacterMotionController.controller` already defines `MotionSpeed` (`float`, default `1.0`, bound to all 21 states' Speed Multiplier), `PostureMode` (`int` `0..3`), and `MotionIndex` (`int` `0..7`), wired on `Milltina_Base.prefab` alongside:
    - `SeizaSupinePartnerController` (`PostureMode=1` 膝上カテゴリ `Scene_Lap`, `MotionIndex=0..6` W-sit + unified stationary supine partner & `-ShiftZ` root offset)
    - `AllFoursUpperBodyPostureController` (`PostureMode=2, MotionIndex=0..1` supine grind & cleavage-follow plug)
    - `CharacterFaceExpressionController` (`[DefaultExecutionOrder(12700)]`, `SetSceneMode(Normal|NSeries, resetExcitedFlag)`, `SetExcitedFlag`, `PlayCategoryRandom(VoiceCategory)` across 35 uLipSync clips; see `references/cli_tools.md` §6 for exact line numbers).
  - **Fixed 5-Scene Partition** (use one data-driven World Space UI prefab filtered by per-scene config):
    1. `Scene_Kneel`（膝立ち・通常）: `PostureMode=0`, `MotionIndex=0..5`, `ExpressionSceneMode.Normal`
    2. `Scene_Kneel_NSeries`（膝立ち・外部掴み/n_系）: `PostureMode=0`, `MotionIndex=6..7`, `ExpressionSceneMode.NSeries`
    3. `Scene_Lap`（膝上 ※旧正座 `03` 系、内部クリップ名 `PZ1_Seiza_001..008` は維持）: `PostureMode=1`, `MotionIndex=0..7`, `ExpressionSceneMode.Normal`
    4. `Scene_AllFours`（四つん這い）: `PostureMode=2`, `MotionIndex=0..1`, `ExpressionSceneMode.Normal`
    5. `Scene_Supine`（仰向け）: `PostureMode=3`, `MotionIndex=0..2`, `ExpressionSceneMode.Normal`
- **Step 1 (UI Asset Selection & Scene Config Design)**: Reuse official OpenXR / `XR Interaction Toolkit` World Space UI sample assets already under `Assets/Samples/XR Interaction Toolkit/` (or propose commercial-safe paid Asset Store option if needed). Build/verify parameterized scene & UI setup tool under `Assets/Editor/PipelineTools/`, notify mobile, and STOP.
- **Step 2 (Wire Controls & Verify)**: Wire World Space UI controls (`MotionSpeed` slider, allowed `MotionIndex` buttons/selector, body-variant / voice-expression triggers if configured) via `PipelineTools`, verify in batchmode (`RESULT_JSON:` + `clean_unity_noise.ps1`), notify mobile, and STOP.
