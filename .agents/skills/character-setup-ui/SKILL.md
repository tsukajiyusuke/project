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

## Workflow D: Playable 4-Tab Settings UI & OpenXR/PC Controls *(Mode 1: Step-by-Step)*
- **Production Architecture Already Wired (Do NOT Rebuild from Scratch or Re-scan All `.cs` Files)**:
  - **Scene & UI Prefab**: `Assets/Scenes/MilltinaPlayableScene.unity` + `Assets/UI/Prefabs/SettingsMenuUI.prefab` (built/wired via 8 partials `Assets/Editor/PipelineTools/SettingsUiSetupTool*.cs`; see `references/cli_tools.md` §0 & §6 for `Lxxx` offsets).
  - **4 Tabs & Runtime Controllers**:
    - Tab 0 `SettingsMenuController` (`0..140 BPM` -> `MotionSpeed`, 5 scenes × 21 states, blackout scene fader `SceneTransitionFader`, intra-scene 0.45s S-curve `MotionTransitionPoseBlender`)
    - Tab 1 `AutoTransitionController` (20-slot playlist, loop/shuffle, 3 dual-range sliders, 5 speed curves)
    - Tab 2 `CharacterAppearanceController` (14 costume/body chips, 4 hairstyles incl. Kiriha 3 presets, 3 body variants `Cow100`/`Cow0`/`PlusXL`, non-destructive `HideFlags.DontSave` hair/eye HSV)
    - Tab 3 `AdvancedSettingsController` (5-slot JSON save, camera eye gaze, 4-tier lighting & `lilSSRT` MPB shader quality, Main/Voice/SE volumes linked to `PaizuriMotionAudioController` & `PlayableVoiceAndCountdownController` + `ClimaxCountdownHud`)
    - VR/PC Rig: `SettingsMenuInputAndPlacement`, `SettingsMenuGripHandle`, `VrLocomotionRigController` (official XRI 3.5.1 `GrabMoveProvider`, right-stick Yaw/Pitch, Quest Home recenter, topmost opaque pointer/controllers), `VrControllerGuideUi`, `DesktopOrbitCameraRig` (`stereoTargetEye = Both` always preserved), `PartnerEyeViewpointController`, and 6 partner controllers (`KneelUpright`, `Kneel02`, `SeizaSupine`, `ForearmLegGrab`, `AllFoursUpperBodyPosture`, `SupineStraddle`).
  - **Fixed 5-Scene Partition (`SettingsUiSceneCatalog.asset`)**:
    1. `Scene_Kneel`（膝立ち）: `PostureMode=0`, `MotionIndex=0..5`, `ExpressionSceneMode.Normal`
    2. `Scene_Kneel_NSeries`（膝立ち B）: `PostureMode=0`, `MotionIndex=6..7`, `ExpressionSceneMode.NSeries`
    3. `Scene_Lap`（膝上 ※内部クリップ名 `PZ1_Seiza_001..008`）: `PostureMode=1`, `MotionIndex=0..7`, `ExpressionSceneMode.Normal`
    4. `Scene_AllFours`（四つん這い）: `PostureMode=2`, `MotionIndex=0..1`, `ExpressionSceneMode.Normal`
    5. `Scene_Supine`（仰向け）: `PostureMode=3`, `MotionIndex=0..2`, `ExpressionSceneMode.Normal`
  - **VR Monotonic RenderQueue / sortingOrder & Non-Destructive `.mat` Invariants**:
    - Keep strict back-to-front order: 3D World (`2000..3000/so=0`) -> `SettingsMenuUI` (`4000/so=5000`, `bgA=0.995`, text/CanvasGroup `alpha=1.0`) -> Laser (`4005/so=5500`, `Blend Off`) -> Reticle (`4006/so=5600`) -> 3D Controllers (`4010/so=5800`, `Blend Off` + `UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX`) -> Guide Cards (`4012/so=6000`) -> Blackout Curtain (`4500/so=32000`).
    - Never assign `.renderQueue` directly on serialized shared `.mat` assets at runtime; clone with `HideFlags.DontSave` only when `mat.renderQueue != targetQueue` and destroy in `OnDestroy`.
- **Verification**:
  - If editing `SettingsMenuUI.prefab` layout/assets, run `SettingsUiSetupTool.BuildSettingsUiAssetsAndPrefabBatch` first.
  - For C#/shader-only verification, pass `-MethodArgs "-diagnoseOnly","true"` to `SettingsUiSetupTool.WirePlayableSceneAndVerifyBatch` (omit `-diagnoseOnly` ONLY when intentionally re-wiring/saving `MilltinaPlayableScene.unity` or `Milltina_Base.prefab`), clean Unity noise, notify mobile, and STOP.
