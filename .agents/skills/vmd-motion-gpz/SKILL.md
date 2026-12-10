---
name: vmd-motion-gpz
description: >-
  Workflow C motion derivation, VMD retargeting (MMD to Unity Humanoid, 2-bone leg IK),
  Animator controller integration, and 3-body-variant breast-contact / hand IK / OpenXR GPZ
  cleavage socket setup. Use when importing or deriving VMD/Paizuri motions, updating
  CharacterMotionController, or tuning SoftBody/HandIK/GPZ parameters.
---

# VMD / Motion Derivation & GPZ Breast Interaction (Workflow C)

Follow **Mode 1 (Step-by-Step Human-in-the-Loop Gate)**: execute ONLY ONE step per turn, deliver mobile notification, and STOP for human approval.

## Mandatory References (Load on Demand)
- CLI 1-line commands (do not read `scripts/*.ps1`/`*.py` source): [references/cli_tools.md](../../../references/cli_tools.md)
- Detailed 3-variant Hand IK, SoftBody, and OpenXR GPZ socket calibration spec: [references/breast_interaction_gpz_pipeline.md](../../../references/breast_interaction_gpz_pipeline.md)

## Workflow C - Step 1: Import / Derive & Preview
1. **Inspect raw VMD before importing**:
   - Run `D:\vr-workspace\project\.venv\Scripts\python.exe scripts/inspect_vmd.py assets_raw/motions_vmd/<file>.vmd` to check duration, bone keys, stage offsets (`全ての親`), and leg IK (`左足ＩＫ`/`右足ＩＫ`).
2. **Import VMD to Unity Humanoid `.anim`**:
   - Use reusable tool `unity_project/Assets/Editor/PipelineTools/VmdMotionImportTool.cs` via `scripts/unity_batch.ps1`:
     ```powershell
     .\scripts\unity_batch.ps1 -Method VmdMotionImportTool.ImportVmdFolderBatch -MethodArgs "-vmdFolder","assets_raw/motions_vmd","-vmdFilter","<file>.vmd","-outputFolder","Assets/GameCharacters/Common/Motions/<OutDir>","-clipPrefix","<Prefix>_" -Pattern VMD_
     ```
   - Retargeting invariants: MMD left-handed -> Unity Y180, A-pose `38 deg` -> Milltina pure FBX bind T-pose (never `muscle=0`), subtract frame-0 `全ての親` stage offset, solve 2-bone analytical leg IK scaled to `tposeHipsY / 11.2f` when `足ＩＫ` exists.
   - **Git 100 MB safety guard**: Long untrimmed raw `.anim` imports (e.g., > 60s YAML) can exceed 100 MB; keep raw full-length intermediate clips untracked locally and commit only trimmed loop-derived clips (`~2-8 MB`).
3. **Derive / Edit**:
   - Reuse parameterized methods in `unity_project/Assets/Editor/PipelineTools/MotionClipDerivativeTool.cs` (or Blender script in `work_blender/scripts/` for FBX derivations).
   - Inspect `.anim` curves without loading YAML via `scripts/anim_curve_stats.py`.
4. **Preview & Deliver**:
   - Record preview MP4 via `scripts/record_unity_preview.ps1` (see `unity-preview-batch` skill) and deliver via `scripts/deliver_preview.ps1`, then STOP and output the Mandatory Review Summary.

## Workflow C - Step 2: Promote & Integrate into Unity
1. **Protect existing states**: Keep `Paizuri_Vol1_Approved` existing states (`MotionIndex=0..3`) and `SoftBodyBreastController` behavior for `liftFollowGain <= 1.60` bit-identical.
2. **Promote & Rebuild Controller**:
   - Configure state parameters (`liftFollowGain`, `underLiftHeightMeters`, `squeezeStrength`, `palmAdhesionStrength`, `cleavageSocketMode`) in `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`.
   - Run promotion, `CharacterMotionController.controller` rebuild, Prefab/Scene wiring, and 3-variant diagnostics (`Big100_Cow0`, `Big100_Cow100`, `PlusXL`):
     ```powershell
     .\scripts\unity_batch.ps1 -Method MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch -MethodArgs "-promotePairs","<srcAssetPath>=<dstClipName>" -Pattern PROMOTE_CLIP_OK,INTEGRATION_STATE_CHECK,FIT_3D_DIAG,SOCKET_DEPTH_DIAG
     ```
3. **Verify Gates**:
   - Confirm `EXIT=0`, `states_passed == state_count`, `verified_variants == 3`, `mats_with_tex == mats_total`, `err_shaders == 0`, `Dent = 120/120`, and review `FIT_3D_DIAG` / `SOCKET_DEPTH_DIAG` against [breast_interaction_gpz_pipeline.md](../../../references/breast_interaction_gpz_pipeline.md).
4. **3-Variant Preview (when requested)**:
   - Use `-Mode ThreeVariantsSocket -MotionIndex <idx>` (`-CameraFraming closeup` at `Az=0, El=12` and/or `-CameraFraming fullbody` at `Az=55, El=10`), verify & deliver via `scripts/deliver_preview.ps1`, then STOP for human approval before committing/merging.
