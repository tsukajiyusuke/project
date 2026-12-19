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

## Mandatory References (Partial Read Only — Never Load 34–40 KB Reference or Large `.cs` Files in Full)
- 1-line CLI wrappers & C# method line index (grep/read only the target `<= 120`-line section; `SupinePartnerPlacementTool` is split into 6 focused `SupinePartnerPlacementTool*.cs` partial files): [references/cli_tools.md](../../../references/cli_tools.md)
- 3-variant Hand IK, `ForearmCradleHug`, SoftBody & OpenXR GPZ socket calibration spec (grep/read only the matching posture/mode section): [references/breast_interaction_gpz_pipeline.md](../../../references/breast_interaction_gpz_pipeline.md)

## Workflow C - Step 1: Import / Derive & Fast 3-Variant Tuning
1. **Inspect raw VMD before importing**:
   - `python scripts/inspect_vmd.py assets_raw/motions_vmd/<file>.vmd` (check duration, `全ての親` stage offset, `左足ＩＫ`/`右足ＩＫ`).
2. **Import VMD or Retargeted FBX to Unity Humanoid `.anim`**:
   - For VMD: run `VmdMotionImportTool.ImportVmdFolderBatch` via `./scripts/unity_batch.ps1` (see `references/cli_tools.md`). Retargeting invariants: MMD left-handed -> Unity Y180, A-pose `38 deg` -> Milltina pure FBX bind T-pose (never `muscle=0`), subtract frame-0 `全ての親` stage offset, solve 2-bone analytical leg IK scaled to `tposeHipsY / 11.2f` when `足ＩＫ` exists.
   - For Kimodo/Blender retargeted FBX: run `HumanoidFbxMotionImportTool.ImportFbxToHumanoidAnimBatch` and refine/diagnose via `HumanoidMotionPolishTool.PolishHumanoidClipBatch` (`-diagnoseOnly true` for fast non-destructive metrics).
   - **Git tracking & 100 MB guard**: Never track intermediate iteration `.anim` folders (e.g., `Kimodo_Grind*`, `VMD_*`, or untrimmed raw imports `> 50–120 MB`) in Git — keep intermediate work local/gitignored and commit only approved loop clips promoted into `Paizuri_Vol1_Approved/` (`~2–8 MB`).
3. **Derive & Fast 3-Variant Diagnostic Loop (Max 2–3 Runs — NEVER Blindly Sweep 10+ Runs)**:
   - Derive clip once with `MotionClipDerivativeTool.DeriveVmdWorldUpperOnFixedLowerBatch` (or inspect curves via `scripts/anim_curve_stats.py`).
   - **Fast C# tuning path (~15–25s)**: When adjusting SoftBody / HandIK / GPZ C# parameters on an existing derived `.anim`, ALWAYS pass `"-diagnoseOnly","true"` (for `CaptureSeizaPartnerInitialPreviewsBatch`, keep `"-diagVideoFrames","24"` — NEVER pass `120` in `-diagnoseOnly`, which runs 120 full-mesh `BakeMesh` O(N×M) clearance scans and takes `~245s` vs `~20s` for `24` frames!). Note that `SEIZA_PARTNER_INIT_DIAG` prints pre-pole `t=0` `ArmClear`, whereas `SEIZA_VIDEO_DIAG` prints the authoritative post-pole full-cycle `ArmMin(MaxPen)`.
   - **Milltina 3-Variant Fixed Breakpoints** (do NOT guess radii):
     - `Big100_Cow0`: `collisionRadius = 0.060m`, `breastsCowWeight = 0` (`cowT = 0, xlT = 0`)
     - `Big100_Cow100`: `collisionRadius = 0.068m`, `breastsCowWeight = 100` (`cowT = 1, xlT = 0`)
     - `Cow100_PlusXL`: `collisionRadius = 0.082m`, `breastsCowWeight = 100`, bone scale `(1.4, 1.2, 1.4)` (`xlT = Clamp01((r - 0.072f) / 0.008f) = 1`; NEVER use `0.085f` threshold or `xlT` stays `0`!)
   - **Symptom → Orthogonal Knob Decision Table** (gate all new-mode overrides so existing `MotionIndex=0..4` states remain bit-identical):
     - *Front cleavage V-gap open (`CLEAV_2D_DIAG MidZAvg > 5–8mm`)*: Do **NOT** rely on global `CleavSkinGap` (sternum vertices sit near `x = 0` and hide front V-gaps). Close front domes via **inward yaw (`16°..20°`) + Chest-Right lateral flattening (`lateralSqueeze = 0.05..0.14`, no axial stretch) + lowered `minSepScale` (`0.87..0.95`, pure `±X` push + cone clamp `>= 40°`)**. NEVER push root `+X` (`inwardGatherMeters > +5mm`), which causes deep sternum overlap and `Strain > 1.35x`.
     - *Upper/deep cleavage overlap (`CrossVerts > 0` or `GpuUpperMin < -2mm`)*: Set `inwardGatherMeters` slightly **negative (`-4.5..-7.0mm` outward root relief)** while keeping inward yaw (`16°..20°`); roots separate cleanly while front domes stay kissing (`0..3mm`, `CrossVerts = 0`, `GpuFrontOverlapBins = 0`, `Strain <= 1.35x`).
     - *Front seam pried open ONLY by GPU shader (`GpuMidMin` wider than CPU)*: Default `normalDentRadiusMeters = 0.042m` is wider than the `0.017m` plug; in `ForearmCradleHug`, use `armNormalDentRadiusMeters = 0.028m` / `armNormalDentDepthMeters = 0.016m` so `GPZ_Dent` hugs the plug without pushing front cleavage walls apart.
     - *Breast tip crater / dimple artifact in `ForearmCradleHug`*: Keep `enableArmHugTouchDimples = false` (`Touch = 0`) and `EffectiveArmSquishMaxMeters >= 0.032m` so `GPZ_Squish` underside crease never hits the shader crater-cutoff step.
     - *Forearm-to-breast air gap or missing squish in `ForearmCradleHug` / `LateralArmSqueeze` + supine partner*: Do **NOT** pass `overrideHandSquish = true` to `SetExternalUndersideSquishPlane` during `ForearmCradleHug` (or `LateralArmSqueeze` when `breastMinY >= supportPlaneY`) — `externalUndersideOverrideHands` replaces both `SqC`/`SqH` forearm squish rays with a flat horizontal partner plane. In `ForearmCradleHug` + supine partner (`_forearmCradleSupinePartnerMode && _forearmCradlePressInM > 0`), all 3 variants (`Cow100`, `Cow0`, `PlusXL`) press the lower-front breasts while lifting (retracting/protracting `clavFwdDeg` in closed loop up to `34°` on `PlusXL`, locking `SqC`/`SqH` to live inner forearm skin, and on `PlusXL` widening elbows to `0.132m` + shifting both hands `26%` wrist-ward along opposite forearms so lowered `PlusXL` breasts fit cleanly with `Crater = 0` and `Pen = 0`). In `LateralArmSqueeze`, tune lateral press/relief via `SetLateralArmSqueezePress` (`-forearmBreastPressMm`, negative values soften squish to match `Cow100`).
     - *Vertical stroke lost in floor-locked seated poses (W-sit / Seiza) or crossed-arm clips*:
       1. Detect alternating L/R clips via sign reversal of `(LeftHand.y - RightHand.y)` (`min < -0.012m && max > +0.012m`), NEVER `abs(LeftHand.y - RightHand.y)` — crossed-arm `ForearmCradleHug` stacks one forearm permanently above the other (`|dy| ~ 3cm`) in-phase, so `abs(dy)` misclassifies it as alternating and zeroes synchronous vertical pump waves.
       2. When scrubbing a `PlayableGraph` via `SetTime(t); Evaluate(0f)` with a floor-locked pelvis, read rhythmic pump phase from Chest-local elbow/shoulder muscle elevation (`0.5 * (elL_Chest.y + elR_Chest.y)`) rather than world `Chest.y` — `Evaluate(0f)` does not integrate `RootT.y` deltas and opposing `Spine`/`Chest` Front-Back curves can cancel in world `Y`. When `t = 0` must be the periodic lowest point, anchor `PreseedSelfGrabPalmAnchors` at `t = 0` (`u(0) = 0`), warm up one full periodic cycle before frame 0, and drive vertical stroke primarily via seated hip/torso lift (`wsitVerticalLift`) so forearms, hands, and breasts translate upward together without distorting intra-arm IK angles.
     - *PlusXL plug tip buried (`TipVsTopY` deep negative) / tight arm cradle in `ForearmCradleHug`*: Do **NOT** try to match `TipVsTopY` by lowering `PlusXL` breast bones alone — `CalibrateCleavageSockets` anchors Normal `PlugBaseY` at rest `botCleavY` (`~4cm` lower on `PlusXL`'s `19.8cm` breasts than `Cow100`/`Cow0`) while `Chest`-weighted upper-cleavage skin stays high, and over-dropping breasts past elbow reach (`rMinReachY > ~0.85 * len1`) collapses elbow Z so crossed wrists fail to cross midline and causes `belowRF` clipping. Gate all three orthogonal fixes strictly on `ForearmCradleHug && xlT`: (1) widen elbows (`±14.4..15.0cm`) and slide the opposite-arm palm target from elbow (`oppGripT = 0`) to distal forearm/wrist (`oppGripT ≈ 0.63`) while keeping elbow forward Z reach; (2) lower `PlusXL` `xlCradleLift`/`xlCradlePitch` inside the widened cradle (supporting negative clamp in `SetExtraUnderSupportCradle`) and add outward root relief (`armInwardGather ≈ -11mm`, slightly lower yaw) to keep `CrossVerts = 0` when pitch drops; (3) offset `GPZOpenXRContactBridge.GetLiveCleavageSocketWorld` Normal socket Y upward (`+0.042m * xlT`) so `PlugBaseY` matches `Cow100`/`Cow0` (`~0.34m`) at uniform `13.5cm` plug length.
4. **Preview & Deliver**:
   - Record 3-variant preview MP4s in 1 command via `./scripts/record_unity_preview.ps1 -Mode CustomClipsSocket -VariantIndices 0,1,2 ...` and verify/clean/deliver via `./scripts/deliver_preview.ps1`, then STOP with the Mandatory Review Summary.

## Workflow C - Step 2: Promote & Integrate into Unity
1. **Protect existing states & respect crossfade / ExecutionOrder invariants**:
   - Keep `Paizuri_Vol1_Approved` existing states and `SoftBodyBreastController` behavior for non-targeted modes bit-identical.
   - **Animator crossfade ownership**: During Mecanim transitions between two states sharing a mode (e.g., `AllFours` -> `AllFours`), incoming `OnStateEnter` fires *before* outgoing `OnStateExit` and both `OnStateUpdate` callbacks overlap. Skip outgoing `OnStateUpdate` when `animator.IsInTransition(layerIndex) && GetNextAnimatorStateInfo(layerIndex).fullPathHash != stateInfo.fullPathHash`, track active state owners so the newest entered state wins, and clear external posture/plug/squish overrides in `OnStateExit` ONLY when the last active owner exits.
   - **Post-SoftBody ExecutionOrder**: Any runtime solver reading live deformed breast positions (closed-loop hand IK, root-fixed cleavage-tracking plug) MUST run *after* `SoftBodyBreastController.StepSoftBody` (`DefaultExecutionOrder 12000`) and *before* `GPZOpenXRContactBridge` (`12600`), never inside a pre-SoftBody posture script (`11400`).
2. **Promote & Rebuild Controller**:
   - Configure state parameters (`liftFollowGain`, `underLiftHeightMeters`, `squeezeStrength`, `palmAdhesionStrength`, `cleavageSocketMode`, plus `overrideContactMode` / `stateContactMode = HandContactMode.ForearmCradleHug` for crossed-arm cradle clips) in `unity_project/Assets/Editor/PipelineTools/MotionAnimatorIntegrationTool.cs`.
   - Run promotion, `CharacterMotionController.controller` rebuild, Prefab/Scene wiring, and 3-variant diagnostics (`Big100_Cow0`, `Big100_Cow100`, `PlusXL`):
     ```powershell
     .\scripts\unity_batch.ps1 -Method MotionAnimatorIntegrationTool.WireSelfHandAndRebuildControllerBatch -MethodArgs "-promotePairs","<srcAssetPath>=<dstClipName>" -Pattern PROMOTE_CLIP_OK,INTEGRATION_STATE_CHECK,FIT_3D_DIAG,SOCKET_DEPTH_DIAG
     ```
3. **Verify Gates**:
   - Confirm `EXIT=0`, `states_passed == state_count`, `verified_variants == 3`, `mats_with_tex == mats_total`, `err_shaders == 0`, `Dent = 120/120`, and review `FIT_3D_DIAG` / `SOCKET_DEPTH_DIAG` against [breast_interaction_gpz_pipeline.md](../../../references/breast_interaction_gpz_pipeline.md).
4. **3-Variant Preview (when requested)**:
   - Use `-Mode ThreeVariantsSocket -MotionIndex <idx>` (`-CameraFraming closeup` at `Az=0, El=12` and/or `-CameraFraming fullbody` at `Az=55, El=10`; automatically renders only postures that define `<idx>`), verify & deliver via `scripts/deliver_preview.ps1` (`-Grid 3x1 -TopPad 40`), then STOP for human approval before committing/merging.
