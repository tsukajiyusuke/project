---
name: blender-motion-pipeline
description: >-
  Workflow A new 3D motion creation and ingestion (local NVIDIA Kimodo text-to-3D,
  LosslessCut trimmed MP4 + QuickMagic video-to-3D) and Blender headless Python (bpy)
  motion editing, character retargeting, grounding, Workbench preview MP4 rendering,
  and Unity FBX export. Use when creating motions from text/video or running Blender bpy scripts.
---

# Blender Motion & Retargeting Pipeline (Workflow A)

Follow **Mode 1 (Step-by-Step Human-in-the-Loop Gate)**: execute ONLY ONE step per turn, run `python scripts/notify_mobile.py "<summary>"` (append `--mp4 <path>` ONLY when a preview MP4 was generated), and STOP.

## Workflow A Steps
- **Step 1 (Create / Ingest)**:
  - *Text-to-3D*: Convert intent into English prompt / kinematic constraints, run local NVIDIA Kimodo (`TEXT_ENCODER_DEVICE=cpu`) into `assets_raw/motions_kimodo/`, notify, and STOP.
  - *Video-to-3D* (human-trimmed MP4 in `assets_raw/videos_trimmed/`): Inspect duration/FPS via `ffprobe` (never load video frames into context), guide/verify QuickMagic conversion into `assets_raw/motions_quickmagic/<name>.fbx`, report bone/frame metadata, notify, and STOP.
- **Step 2 (Modify, Retarget & Preview in Blender)**:
  - Write a deterministic script in `work_blender/scripts/`, apply edits and retarget to character rig in `assets_raw/characters/`, export FBX to `assets_ready/motions/` (with `_v01`/`_v02` version suffix), render Workbench preview MP4 to `work_blender/previews/<name>_preview.mp4`, output `RESULT_JSON:`, notify with `--mp4`, and STOP.
- **Step 3 (Integrate into Unity Base / Stage)**:
  - Reuse existing OpenXR base scene/stage in `unity_project/` (or propose commercial-safe paid stage asset if none exists), place approved FBX in `unity_project/Assets/GameCharacters/`, apply Humanoid preset and add Animator state via reusable tools in `unity_project/Assets/Editor/PipelineTools/`, notify, and STOP.

## Blender Headless (`bpy`) Standards
- **Windows PowerShell Invocation**:
  ```powershell
  blender --background --python <script.py> *> work_blender/last_run.log; Select-String -Path work_blender/last_run.log -Pattern "^(RESULT_JSON:|Error|Traceback)"
  ```
- **Units & Grounding**: Z-up meters in Blender. Align lowest foot/contact geometry to `Z = 0.0` (`min_foot_z`) when grounding is requested.
- **Fast Workbench Preview MP4**: If no camera exists, auto-place a camera framing full-body front-3/4 view and render compact preview (`512x512`, `BLENDER_WORKBENCH`, `FFMPEG` / `MPEG4` / `H264`) to `work_blender/previews/<name>_preview.mp4`.
- **Unity FBX Export Flags**:
  `use_selection=True`, `object_types={'ARMATURE', 'MESH'}`, `bake_anim=True`, `bake_anim_use_all_bones=True`, `add_leaf_bones=False`, `apply_unit_scale=True`.
- **Mandatory JSON Line**: Print single-line `RESULT_JSON:` with output/preview paths and key metrics (`fps`, `frame_start`, `frame_end`, `duration_sec`, `min_foot_z`, `file_size_bytes`).
