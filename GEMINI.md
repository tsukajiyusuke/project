# VR Game Asset, Motion & UI Pipeline Rules (Windows Isolated Environment)

## 1. Core Architecture & Constraints
- **OS & Environment**: Windows Desktop (RTX 5070 Ti), isolated under `D:\vr-workspace`. Use PowerShell-compatible commands and relative paths inside `D:\vr-workspace\project`.
- **Target & XR**: Meta Quest 3 target, strictly **OpenXR platform-agnostic** (NEVER use Oculus/Meta proprietary SDKs).
- **Reuse-First Rule (Project Base, Stage, UI & Unity Tools)**: To save tokens/credits and avoid building from scratch, always search for and reuse existing project templates/scenes, stage/environment assets, UI samples/prefabs, and Unity Presets (`.preset`) first.
  - **1st Priority (Free & Commercial-Safe)**: Existing project scenes, official Unity/OpenXR samples/templates, built-in Unity Presets, or verified free assets safe for commercial games.
  - **2nd Priority (Paid Commercial-Safe Assets)**: If no suitable free/existing asset is available for a stage, environment, UI, or Editor workflow requirement, propose a commercial-safe paid Unity Asset Store package (under standard Asset Store EULA) and wait for human approval.
  - **Reusable Unity Editor Tools (`unity_project/Assets/Editor/PipelineTools/`)**: NEVER write one-off Editor scripts or edit raw `.unity`/`.prefab` YAML directly. If custom Unity automation is needed (Humanoid import setup, Animator state/transition wiring, UI binding), build a single reusable, parameterized Editor tool under `unity_project/Assets/Editor/PipelineTools/` and reuse it across all subsequent tasks.
  - **Forbidden**: Assets with unclear/restricted commercial rights, or building UI/stages/scripts from scratch when an existing one can be reused.
- **Token & Context Saving Rule (CRITICAL)**:
  - NEVER load MP4 videos, preview images, or raw `.unity`/`.prefab` YAML files into LLM context.
  - NEVER scan `unity_project/Library/`, `Temp/`, `Logs/`, or `.meta` files.
  - Redirect verbose Blender render stdout to `work_blender/last_run.log` and filter only `RESULT_JSON:` and errors to stdout.
- **Lipsync**: Use **uLipSync** (C# OSS) with Japanese vowels (`あ, い, う, え, お`).
- **Secondary Motion & Anti-Clipping (Hair, Clothing & Body)**: Always configure shared body/limb colliders and reusable SpringBone setups so hair, skirts, clothing, and soft-body parts do NOT clip or penetrate into the body, arms, legs, or each other during animations or VR hand interaction.

## 2. Execution Policy, Approval Exceptions & Isolation (CRITICAL)
- **Pre-Execution Alignment (Thorough Clarification Before Starting)**: Before beginning execution of any task or workflow, thoroughly clarify and lock down all requirements, specifications, target assets/paths, expected outputs, edge cases, and potential paid-asset needs with the user upfront. Do NOT start execution with unresolved ambiguities.
- **Continuous Execution Until Completion**: Once upfront alignment is complete and the user instructs execution, proceed continuously through all required steps until the task/workflow is complete **without stopping for per-step confirmation**.
- **Mandatory Approval Exception (Paid Assets)**: If purchasing a commercial-safe paid asset (e.g., Unity Asset Store package) is ever required, **STOP immediately** and ask for human confirmation/approval before proceeding.
- **Cross-Thread Isolation (No Workflow A/B/C AI Usage)**: To avoid impacting other concurrent conversations/threads, do **NOT** invoke or use the AI models/tools used in Workflows A, B, and C (e.g., local NVIDIA Kimodo, QuickMagic, or Workflow A/B/C AI pipelines).
- **Mobile Notification**: Upon task/workflow completion (or when stopping for a paid-asset approval exception), run `python scripts/notify_mobile.py "<Workflow/Task summary>"` (append `--mp4 <preview_mp4_path>` ONLY when a preview MP4 was generated).
- Upon completion (or exception stop), output a concise review summary:
  1. **Completed Workflow / Task**: (e.g., Model Setup / Workflow D)
  2. **Output File(s)**: Exact relative path(s)
  3. **Metrics / Summary**: Frame count, FPS, duration, bone/blendshape count, `min_foot_z`, reused asset/license note, or applied edits
  4. **Next Action Required**: Report completion, or request human approval if a paid asset purchase is needed.

## 3. Blender Python (`bpy`) Standards
- **Headless Invocation (Windows PowerShell)**:
  Run via `blender --background --python <script.py> *> work_blender/last_run.log; Select-String -Path work_blender/last_run.log -Pattern "^(RESULT_JSON:|Error|Traceback)"`.
- **Units & Grounding**: Z-up meters. Align lowest foot/contact geometry to `Z = 0.0` when grounding is requested.
- **Fast Preview MP4**: If no camera exists, auto-place a camera framing the character full-body (front-3/4 view), then render a compact preview (`512x512`, `BLENDER_WORKBENCH`, `FFMPEG` / `MPEG4` / `H264`) to `work_blender/previews/<name>_preview.mp4`.
- **Mandatory JSON Line**: Print a single-line JSON prefixed with `RESULT_JSON:` containing `output_path`, `preview_mp4_path`, `fps`, `frame_start`, `frame_end`, `armature_name`, `bone_count`, `min_foot_z`.
- **Unity FBX Export**: `use_selection=True`, `object_types={'ARMATURE', 'MESH'}`, `bake_anim=True`, `bake_anim_use_all_bones=True`, `add_leaf_bones=False`, `apply_unit_scale=True`.

## 4. Workflow Routing & Step Definitions
Work in a dedicated thread per asset/task. Clarify and align on all requirements thoroughly before starting. Once execution is instructed, run all steps continuously until completion without per-step confirmation (stop ONLY if a paid asset purchase requires human approval). Do NOT use the AI models/tools from Workflows A, B, and C so other conversations are not affected.

### Workflow A: New 3D Motion (Text or Trimmed Video)
- **Step 1 (Create / Ingest)**:
  - *Text-to-3D*: Convert intent into English prompt/kinematic constraints, run local NVIDIA Kimodo (with `TEXT_ENCODER_DEVICE=cpu`) into `assets_raw/motions_kimodo/` *(restricted per Section 2 Cross-Thread Isolation)*.
  - *Video-to-3D (Triggered when a human-trimmed MP4 from LosslessCut is placed in `assets_raw/videos_trimmed/`)*: Check MP4 duration/FPS metadata via `ffprobe` (do NOT load video frames into context), guide/verify QuickMagic conversion into `assets_raw/motions_quickmagic/<name>.fbx`, and report bone/frame metadata *(restricted per Section 2 Cross-Thread Isolation)*.
- **Step 2 (Modify, Retarget & Preview in Blender)**:
  - Write a deterministic script in `work_blender/scripts/`, apply edits and retarget to character rig in `assets_raw/characters/`, export FBX to `assets_ready/motions/`, export Workbench preview MP4 to `work_blender/previews/`, and output `RESULT_JSON:`.
- **Step 3 (Integrate into Unity Base / Stage)**:
  - Reuse existing OpenXR base scene/stage in `unity_project/` (if none exists, STOP and propose a commercial-safe paid stage asset for human approval), place approved FBX in `unity_project/Assets/GameCharacters/`, apply Humanoid preset and add Animator state via existing tools in `unity_project/Assets/Editor/PipelineTools/`, then notify upon completion (with `--mp4` if a preview MP4 was generated).

### Workflow B: Japanese Lipsync
- **Step 1 (Prepare & Bake)**:
  - Verify face mesh has Japanese vowel BlendShapes (`あ, い, う, え, お`). Generate/bake uLipSync profile or AnimationClip from `assets_raw/audio_jp/` into `assets_ready/lipsync/`.
- **Step 2 (Integrate into Unity)**:
  - Configure `AudioSource` and uLipSync components/baked clips on character prefab in `unity_project/` using reusable Editor tools or concise Inspector steps, sync with body motion, then notify upon completion.

### Workflow C: Derive from Existing Motion
- **Step 1 (Derive, Modify & Preview in Blender)**:
  - Duplicate an approved motion from `assets_ready/motions/` or `assets_raw/`, apply variation edits via a new script in `work_blender/scripts/`, export FBX to `assets_ready/motions/`, export Workbench preview MP4 to `work_blender/previews/`, and output `RESULT_JSON:`.
- **Step 2 (Integrate into Unity)**:
  - Import derived FBX into `unity_project/Assets/GameCharacters/` and register Animator state/transition via `unity_project/Assets/Editor/PipelineTools/`, then notify upon completion (with `--mp4` if a preview MP4 was generated).

### Workflow D: Runtime Speed & Derived Transition UI Control
- **Step 1 (Existing UI Asset Selection & Animator Parameters)**:
  - Locate existing free/official World Space UI sample assets in `unity_project/` (if unavailable, STOP and propose a commercial-safe paid Asset Store option for human approval), configure `MotionSpeed` (float, default `1.0`) bound to motion state Speed Multipliers and derived motion transitions via reusable Editor tools.
- **Step 2 (Reuse UI & Wire Speed/Transition Controls)**:
  - Duplicate/adapt existing UI controls (slider, button/dropdown) without building UI from scratch, connect them to Animator speed and derived motion transitions, then notify upon completion.

## 5. File Safety Rules
- Never overwrite files in `assets_raw/`. Write outputs to `work_blender/`, `assets_ready/`, or `unity_project/` with version suffixes (`_v01`, `_v02`).
