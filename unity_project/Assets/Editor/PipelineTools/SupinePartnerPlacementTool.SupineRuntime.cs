using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using VRM;
using VRGame.SoftBody;
using Debug = UnityEngine.Debug;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SupinePartnerPlacementTool
    {
        private static readonly string[] ApprovedSupineClipPaths = new[]
        {
            "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_001_Alt01.anim",
            "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_002_Motion03.anim",
            "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_003_PartnerGrabThrust.anim"
        };

        /// <summary>
        /// Calibrates and wires production runtime SupineStraddlePartnerController for all 9 pairs
        /// (3 body variants x 3 Supine motions: PostureMode=3, MotionIndex=0..2):
        ///   - mIdx=0 (PZ1_Supine_001_Alt01) &amp; mIdx=1 (PZ1_Supine_002_Motion03):
        ///       Unified floor-grounded kneeling straddle partner + horizontal plug (BackShiftZ=-0.008m, PlusXL extra -0.006m)
        ///   - mIdx=2 (PZ1_Supine_003_PartnerGrabThrust):
        ///       25-keyframe C0 periodic kneeling hip-thrust (0.0mm knee/toe slide) + breast-locked partner hands &amp; 30 fingers
        ///       + pelvis-riding horizontal plug + variant-calibrated cleavage gather
        /// Saves calibrations to Milltina_Base.prefab and wires CharacterMotionController.controller.
        /// </summary>
        public static void CalibrateAndWireSupineRuntimeBatch()
        {
            int exitCode = 1;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string basePrefabPath = GetArg(args, "-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                float plugBackShiftZ = float.Parse(GetArg(args, "-supinePlugBackShiftZ", "-0.008"), CultureInfo.InvariantCulture);
                float plusXlExtraShiftZ = float.Parse(GetArg(args, "-supinePlusXlExtraShiftZ", "-0.006"), CultureInfo.InvariantCulture);
                string m2BackClearArg = GetArg(args, "-supineM2BackClearZ", "");
                float gazeForwardFromFloorDeg = float.Parse(GetArg(args, "-gazeForwardFromFloorDeg", "30.0"), CultureInfo.InvariantCulture);

                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null)
                    throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

                var clips = new AnimationClip[ApprovedSupineClipPaths.Length];
                for (int i = 0; i < clips.Length; i++)
                {
                    clips[i] = AssetDatabase.LoadAssetAtPath<AnimationClip>(ApprovedSupineClipPaths[i]);
                    if (clips[i] == null)
                        throw new FileNotFoundException($"Missing Supine clip: {ApprovedSupineClipPaths[i]}");
                }

                const int keyframeCount = 25; // 24 periodic intervals + closing frame [24] == [0]
                const float breastRideM = 0.0030f;

                var allCalibrations = new List<SupineStraddleMotionCalibration>(9);
                int passCount = 0;

                for (int vIdx = 0; vIdx < 3; vIdx++)
                {
                    string vTag = vIdx == 0 ? "cow100" : (vIdx == 1 ? "cow0" : "plusxl");
                    bool isCow0 = vIdx == 1;
                    bool isPlusXL = vIdx == 2;

                    Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                    if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                    var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                    if (harness == null || harness.variantInstances == null || vIdx >= harness.variantInstances.Length)
                        throw new InvalidOperationException($"SoftBodyTestHarness or variant {vIdx} missing in {scenePath}");

                    harness.PrepareDeterministicDemo();
                    harness.SelectVariant(vIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    GameObject charGo = harness.variantInstances[vIdx];
                    if (charGo == null) throw new InvalidOperationException($"Variant {vIdx} instance null.");
                    SoftBodyContactSource.ClearAllRegistered();

                    Vector3 baseOrigW = charGo.transform.position;
                    Quaternion baseRotW = charGo.transform.rotation;
                    Quaternion invBaseRotW = Quaternion.Inverse(baseRotW);

                    var anim = charGo.GetComponentInChildren<Animator>(true);
                    var sb = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var existingSupineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                    bool savedSupineEnabled = existingSupineCtrl != null && existingSupineCtrl.enabled;
                    if (existingSupineCtrl != null)
                    {
                        existingSupineCtrl.SetShowPartnerMeshInPlayMode(false);
                        existingSupineCtrl.enabled = false;
                    }
                    if (anim == null || sb == null || rig == null || gpz == null)
                        throw new InvalidOperationException($"Missing required components on variant {vIdx}.");

                    var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                    var savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        savedSbTypes[i] = springBones[i].m_updateType;
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }

                    var runtimeAc = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                    if (runtimeAc == null) throw new FileNotFoundException($"Missing AnimatorController: {controllerPath}");
                    anim.runtimeAnimatorController = runtimeAc;
                    anim.enabled = true;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);

                    var millSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                    SkinnedMeshRenderer millBodySmr = gpz.bodySkinnedMesh;
                    if (millBodySmr == null)
                    {
                        foreach (var s in millSmrs)
                            if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) { millBodySmr = s; break; }
                    }
                    if (millBodySmr != null)
                    {
                        millBodySmr.forceMatrixRecalculationPerRender = true;
                        millBodySmr.updateWhenOffscreen = true;
                        millBodySmr.quality = SkinQuality.Bone4;
                    }

                    float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
                    float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
                    Vector3 plugAxisW = Vector3.back; // (0, 0, -1) toward Milltina's head/cleavage
                    Quaternion plugRotW = Quaternion.LookRotation(plugAxisW, Vector3.up);

                    GameObject partnerGo = null;
                    KneelingStraddlePartnerSolver solver = null;
                    SupineSpringBoneFloorGuard.Handle floorGuard = default;
                    Mesh tmpBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };

                    try
                    {
                        Transform headT = anim.GetBoneTransform(HumanBodyBones.Head);
                        floorGuard = SupineSpringBoneFloorGuard.Attach(charGo, headT != null ? headT.position : charGo.transform.position, 0.024f);

                        // =========================================================================
                        // PART A: Unified static kneeling straddle for mIdx=0 (Alt01) & mIdx=1 (Motion03)
                        //         Driven via EXACT production CharacterMotionController.controller (PostureMode=3, MotionIndex=1)
                        //         so FootIK/RootT/SoftBody match PlayMode & VerifySupineRuntimeBatch bit-for-bit!
                        // =========================================================================
                        // Volume-preserving ceiling stretch & tighter inward gather for Cow0/Cow100 so breasts wrap the plug!
                        bool m0UseGather = !isPlusXL;
                        float m0GatherM = isCow0 ? 0.018f : (!isPlusXL ? 0.015f : 0f);
                        float m0YawDeg = isCow0 ? 18.0f : (!isPlusXL ? 16.0f : 0f);
                        float m0MinSep = isCow0 ? 0.46f : (!isPlusXL ? 0.47f : 1.0f);
                        float m0LatSq = isCow0 ? 0.08f : (!isPlusXL ? 0.07f : 0f);
                        bool m0UseStretch = !isPlusXL;
                        float m0Stretch = isCow0 ? 0.24f : (!isPlusXL ? 0.18f : 0f);
                        float m0SlideM = isCow0 ? 0.012f : (!isPlusXL ? 0.009f : 0f);

                        Vector3 unifiedPlugBaseW;
                        Vector3 unifiedPartnerTargetW;
                        float unifiedHipLiftY = 0f;
                        Vector3 lockedHeadPosW = Vector3.zero;
                        Quaternion lockedHeadRotW = Quaternion.identity;
                        float lockedGazeFromFloorDeg = 0f;

                        {
                            gpz.activeSocketMode = CleavageSocketMode.Normal;
                            if (m0UseGather)
                                rig.SetExternalBreastGatherOverride(true, m0GatherM, m0YawDeg, m0MinSep, m0LatSq, ignoreBodyFitWeight: true);
                            if (m0UseStretch)
                                sb.SetExternalForwardStretch(m0Stretch, m0SlideM, 0f);

                            anim.SetInteger("PostureMode", 3);
                            anim.SetInteger("MotionIndex", 1);

                            const int refWarmup = 30;
                            const int refSamples = 30;
                            float rDt = 1f / 30f;
                            for (int w = 0; w < refWarmup; w++)
                            {
                                anim.Update(rDt);
                                rig.StepHandFit(rDt);
                                foreach (var sp in springBones) sp.ManualUpdate(rDt);
                                sb.StepSoftBody(rDt);
                                gpz.ApplyGPZContactsToRenderer();
                            }

                            var sPosArr = new Vector3[refSamples];
                            Vector3 meanPos = Vector3.zero;
                            Vector3 avgDir = Vector3.zero;
                            float peakTopY = 0f;
                            for (int si = 0; si < refSamples; si++)
                            {
                                anim.Update(rDt);
                                rig.StepHandFit(rDt);
                                foreach (var sp in springBones) sp.ManualUpdate(rDt);
                                sb.StepSoftBody(rDt);
                                gpz.ApplyGPZContactsToRenderer();

                                gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 sPos, out Vector3 sDir);
                                sPosArr[si] = sPos;
                                meanPos += sPos;
                                avgDir += sDir;
                                if (millBodySmr != null)
                                {
                                    millBodySmr.BakeMesh(tmpBake, true);
                                    var bv = tmpBake.vertices;
                                    var bl2w = millBodySmr.transform.localToWorldMatrix;
                                    for (int bi = 0; bi < bv.Length; bi++)
                                    {
                                        Vector3 wp = bl2w.MultiplyPoint3x4(bv[bi]);
                                        if (Mathf.Abs(wp.x) < 0.14f && wp.z >= sPos.z - 0.14f && wp.z <= sPos.z + 0.04f)
                                            if (wp.y > peakTopY) peakTopY = wp.y;
                                    }
                                }
                            }
                            meanPos /= refSamples;
                            avgDir = avgDir.sqrMagnitude > 1e-6f ? avgDir.normalized : Vector3.back;
                            avgDir.x = 0f;
                            if (avgDir.sqrMagnitude > 1e-6f) avgDir.Normalize();
                            else avgDir = Vector3.back;
                            float minProj = float.MaxValue;
                            for (int si = 0; si < refSamples; si++)
                            {
                                float pr = Vector3.Dot(sPosArr[si] - meanPos, avgDir);
                                if (pr < minProj) minProj = pr;
                            }
                            unifiedPlugBaseW = meanPos + avgDir * (minProj + 0.008f);
                            if (peakTopY > 0.15f)
                                unifiedPlugBaseW.y = Mathf.Clamp(peakTopY - 0.068f, 0.138f, 0.152f);
                            unifiedPlugBaseW.z += plugBackShiftZ + (isPlusXL ? plusXlExtraShiftZ : 0f);

                            // Ensure m0/m1 plug never buries into Milltina's non-breast supine sternum/chest wall!
                            MeasureSupineSternumAndBreastWrap(
                                anim, millBodySmr, sb, tmpBake,
                                unifiedPlugBaseW.z - plugLen, unifiedPlugBaseW.z, unifiedPlugBaseW.y,
                                out float m0SternumTopY, out float m0BreastTopY, out float m0CleavGapMm);
                            float m0MinSafePlugY = m0SternumTopY + plugRad + 0.006f;
                            if (unifiedPlugBaseW.y < m0MinSafePlugY)
                                unifiedPlugBaseW.y = m0MinSafePlugY;

                            // Spawn partner & solve floor-grounded kneeling straddle clearing Milltina's supine torso
                            partnerGo = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                            solver = new KneelingStraddlePartnerSolver();
                            if (!solver.Initialize(partnerGo))
                                throw new InvalidOperationException($"KneelingStraddlePartnerSolver.Initialize failed on {vTag}.");

                            var staticCfg = KneelingStraddlePartnerSolver.Config.Default;
                            staticCfg.PelvisForwardPitchDeg = -4.0f;
                            staticCfg.SpineForwardLean = 0.12f;
                            staticCfg.ChestForwardLean = -0.55f;
                            var staticDiag = solver.SolveAndPlaceOverSupineBody(
                                unifiedPlugBaseW, plugAxisW, millBodySmr, staticCfg,
                                out unifiedPartnerTargetW, out Vector3 finalStaticPlugBaseW);
                            if (finalStaticPlugBaseW.y < m0MinSafePlugY)
                            {
                                float dy = m0MinSafePlugY - finalStaticPlugBaseW.y;
                                unifiedPartnerTargetW.y += dy;
                                finalStaticPlugBaseW.y += dy;
                                staticDiag = solver.SolveAndPlace(unifiedPartnerTargetW, plugAxisW, staticCfg);
                            }
                            unifiedHipLiftY = staticDiag.HipLiftY;

                            // Slouch upper back ("猫背") so gaze points gazeForwardFromFloorDeg (30 deg) forward from floor (-Y),
                            // then guarantee exact 0.0mm reachability at peak back-thrust (u=-1.0) so Head locks rigidly
                            // across m0, m1, AND all 25 frames of m2!
                            lockedGazeFromFloorDeg = solver.ApplySlouchedBackForGazeAngle(
                                gazeForwardFromFloorDeg, out lockedHeadPosW, out lockedHeadRotW, out Vector3 lockedHeadGazeW);

                            var probeThrustCfg = KneelingStraddlePartnerSolver.HipThrustConfig.Default;
                            probeThrustCfg.PelvisThrustTiltDeg = 10.0f;
                            if (isCow0) probeThrustCfg.HalfHipZMeters = 0.056f;
                            else if (!isPlusXL) probeThrustCfg.HalfHipZMeters = 0.048f;
                            solver.PlantReferenceFeetAndKneesFromCurrentPose(staticDiag, finalStaticPlugBaseW);
                            solver.SolveHipThrustStep(unifiedPartnerTargetW, plugAxisW, staticCfg, probeThrustCfg, -1.0f, out _, out _, out _);
                            Transform spProbe = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
                            float spineChainLen = solver.MeasureSpineToHeadChainLength();
                            if (spProbe != null)
                            {
                                Vector3 spToH = lockedHeadPosW - spProbe.position;
                                float maxReach = spineChainLen * 0.955f;
                                if (spToH.magnitude > maxReach)
                                    lockedHeadPosW = spProbe.position + spToH.normalized * maxReach;
                            }

                            // Re-pose m0/m1 at exact static midpoint with Head locked to lockedHeadPosW/lockedHeadRotW,
                            // then place Partner's hands gripping Partner's OWN waist ("自分の腰を掴む")!
                            staticDiag = solver.SolveAndPlace(unifiedPartnerTargetW, plugAxisW, staticCfg);
                            solver.ApplySlouchedBackForGazeAngle(gazeForwardFromFloorDeg, out _, out _, out _);
                            solver.SolveSpineLockHeadWorld(lockedHeadPosW, lockedHeadRotW, out _, out _);
                            solver.PoseArmsGrabOwnWaistWorld(out float m0WaistPalmMm, out float m0WaistFngMaxMm, out float m0ElbowDeg);
                            float m0ArmLegSkinMm = solver.MeasureArmVsOwnLegSkinClearanceMm(out float m0ArmLegCapMm, out Vector3 m0ElbW, out Vector3 m0HndW);
                            solver.GetPartnerHeadPoseWorld(out lockedHeadPosW, out lockedHeadRotW, out lockedHeadGazeW);
                            lockedGazeFromFloorDeg = Mathf.Atan2(-lockedHeadGazeW.z, -lockedHeadGazeW.y) * Mathf.Rad2Deg;
                            if (diagnoseOnly)
                            {
                                MeasureSupineWaistBreastGap(
                                    anim, millBodySmr, sb, solver.PartnerAnimator, solver.PartnerRenderers, tmpBake,
                                    finalStaticPlugBaseW.z - plugLen,
                                    out float bMinZ, out float bMaxZ, out float pWaistMinZ, out float neckZ, out float gapMm, out float tipToNeckMm, out float waistBreastPenMm);
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SUPINE_GAP_DIAG[{0} m0/1]: PlugZ={1:F3} PlugTipZ={2:F3} MillBreastZ=[{3:F3}..{4:F3}] PartnerWaistMinZ={5:F3} Gap={6:+0.0;-0.0}mm WaistPen={10:F1}mm NeckZ={7:F3} TipToNeck={8:+0.0;-0.0}mm HeadZ={9:F3}",
                                    vTag, finalStaticPlugBaseW.z, finalStaticPlugBaseW.z - plugLen,
                                    bMinZ, bMaxZ, pWaistMinZ, gapMm, neckZ, tipToNeckMm, lockedHeadPosW.z, waistBreastPenMm));
                                Transform spT = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
                                Transform chT = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Chest);
                                Transform uaT = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SUPINE_ARM_DIAG[{0} m0/1 WAIST]: Spine=({1:F3},{2:F3}) Chest=({3:F3},{4:F3}) Sh=({5:F3},{6:F3},{7:F3}) Elb=({8:F3},{9:F3},{10:F3}) Hnd=({11:F3},{12:F3},{13:F3}) WaistPalm={14:+0.0;-0.0}mm WaistFngMax={15:+0.0;-0.0}mm ElbAng={16:F1}deg LegSkin={17:F1}mm LegCap={18:F1}mm",
                                    vTag, spT.position.y, spT.position.z, chT.position.y, chT.position.z,
                                    uaT.position.x, uaT.position.y, uaT.position.z,
                                    m0ElbW.x, m0ElbW.y, m0ElbW.z,
                                    m0HndW.x, m0HndW.y, m0HndW.z,
                                    m0WaistPalmMm, m0WaistFngMaxMm, m0ElbowDeg, m0ArmLegSkinMm, m0ArmLegCapMm));
                            }

                            var pBones = CachePartnerFullBones(solver.PartnerAnimator);
                            int matsWithTex, matsTotal, errSh;
                            AuditPartnerMaterials(solver.PartnerRenderers, out matsWithTex, out matsTotal, out errSh);

                            var staticFrame = CapturePartnerFrame(
                                partnerGo, pBones, baseOrigW, invBaseRotW,
                                finalStaticPlugBaseW, plugAxisW, plugRotW);

                            float m0PlugSternumClrMm = (finalStaticPlugBaseW.y - plugRad - m0SternumTopY) * 1000f;
                            float m0WrapTopMm = (m0BreastTopY - (finalStaticPlugBaseW.y + plugRad)) * 1000f;

                            for (int mIdx = 0; mIdx <= 1; mIdx++)
                            {
                                bool ok = matsWithTex == matsTotal && matsTotal > 0 && errSh == 0
                                    && Mathf.Abs(staticDiag.KneeMinY) <= 0.008f
                                    && m0ArmLegSkinMm >= 0.0f && Mathf.Abs(m0WaistPalmMm) <= 6.0f && m0WaistFngMaxMm <= 6.0f
                                    && m0PlugSternumClrMm >= 0.0f;
                                if (ok) passCount++;

                                allCalibrations.Add(new SupineStraddleMotionCalibration
                                {
                                    variantIndex = vIdx,
                                    motionIndex = mIdx,
                                    variantName = vTag,
                                    motionName = clips[mIdx].name,
                                    partnerRootLocalScale = partnerGo.transform.localScale,
                                    isDynamicThrust = false,
                                    plugLengthMeters = plugLen,
                                    plugRadiusMeters = plugRad,
                                    useBreastGatherOverride = m0UseGather,
                                    breastInwardGatherMeters = m0GatherM,
                                    breastInwardYawDeg = m0YawDeg,
                                    breastMinSepScale = m0MinSep,
                                    breastLateralSqueeze = m0LatSq,
                                    useBreastForwardStretch = m0UseStretch,
                                    breastForwardStretch = m0Stretch,
                                    breastForwardSlideMeters = m0SlideM,
                                    frames = new[] { CloneFrame(staticFrame) }
                                });

                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SUPINE_CALIB_ENTRY[{0} m{1}]: Pass={2} Clip={3} Dynamic=False PlugBase=({4:F3},{5:F3},{6:F3}) SternumClr={20:F1}mm WrapTop={21:+0.0;-0.0}mm CleavGap={22:F1}mm HeadPos=({13:F3},{14:F3},{15:F3}) GazeFromFloor={16:F1}deg WaistPalm={17:+0.0;-0.0}mm WaistFngMax={18:+0.0;-0.0}mm ArmLegSkin={19:F1}mm KneeMinY={8:F1}mm ToeMinY={9:F1}mm Mats={10}/{11} ErrSh={12}",
                                    vTag, mIdx, ok, clips[mIdx].name,
                                    finalStaticPlugBaseW.x, finalStaticPlugBaseW.y, finalStaticPlugBaseW.z,
                                    unifiedHipLiftY * 1000f, staticDiag.KneeMinY * 1000f, staticDiag.ToeTipMinY * 1000f,
                                    matsWithTex, matsTotal, errSh,
                                    lockedHeadPosW.x, lockedHeadPosW.y, lockedHeadPosW.z, lockedGazeFromFloorDeg,
                                    m0WaistPalmMm, m0WaistFngMaxMm, m0ArmLegSkinMm,
                                    m0PlugSternumClrMm, m0WrapTopMm, m0CleavGapMm));
                            }
                        }

                        // =========================================================================
                        // PART B: Dynamic 25-keyframe C0 periodic Hip-Thrust + Breast-Locked Hands
                        //         for mIdx=2 (PZ1_Supine_003_PartnerGrabThrust), driven via EXACT production
                        //         CharacterMotionController.controller (PostureMode=3, MotionIndex=2) so
                        //         FootIK/RootT/SelfHandBreastStateBehaviour/SoftBody match runtime 0.000mm!
                        // =========================================================================
                        AnimationClip grabClip = clips[2];
                        float grabClipLen = Mathf.Max(0.1f, grabClip.length);
                        {
                            var straddleCfg = KneelingStraddlePartnerSolver.Config.Default;
                            straddleCfg.PelvisForwardPitchDeg = -4.0f;
                            straddleCfg.SpineForwardLean = 0.12f;
                            straddleCfg.ChestForwardLean = -0.55f;

                            var thrustCfg = KneelingStraddlePartnerSolver.HipThrustConfig.Default;
                            thrustCfg.PelvisThrustTiltDeg = 10.0f;
                            var grabCfg = KneelingStraddlePartnerSolver.BreastGrabConfig.Default;
                            // Outer-side breast hold ("胸の外側を持つ") across ALL 3 variants matching Variant 3 (PlusXL) outer-cupping posture & natural opposing V-thumb!
                            grabCfg.PalmDirOut = 0.84f;
                            grabCfg.PalmDirUp = 0.58f;
                            grabCfg.PalmDirBack = -0.22f;
                            grabCfg.FingerDirInwardBias = 0.50f;
                            grabCfg.FingerDirDownBias = 0.50f;
                            grabCfg.ElbowOutBias = 1.00f;
                            grabCfg.ElbowUpBias = 0.55f;
                            grabCfg.ElbowBackBias = -0.45f;
                            grabCfg.ClavicleForwardAssist = 0.00f;
                            thrustCfg.HalfHipZMeters = 0.036f;
                            if (isCow0)
                            {
                                grabCfg.PalmDirOut = 0.84f;
                                grabCfg.PalmDirUp = 0.58f;
                                grabCfg.PalmDirBack = -0.22f;
                                grabCfg.FingerDirInwardBias = 0.50f;
                                grabCfg.FingerDirDownBias = 0.50f;
                                thrustCfg.HalfHipZMeters = 0.022f;
                            }
                            else if (isPlusXL)
                            {
                                grabCfg.PalmDirOut = 0.84f;
                                grabCfg.PalmDirUp = 0.58f;
                                grabCfg.PalmDirBack = -0.18f;
                                grabCfg.FingerDirInwardBias = 0.50f;
                                grabCfg.FingerDirDownBias = 0.52f;
                                thrustCfg.HalfHipZMeters = 0.038f;
                            }

                            // Stronger inward cleavage gather + volume-preserving ceiling stretch (Chest +Z == World +Y when supine!)
                            // on Cow0 & Cow100 so breasts wrap completely around the plug!
                            float m2GatherM = isPlusXL ? (0.0135f * 0.65f) : (isCow0 ? 0.025f : 0.022f);
                            float m2YawDeg = isPlusXL ? (17.0f * 0.50f) : (isCow0 ? 25.0f : 23.0f);
                            float m2LatSq = isPlusXL ? (0.105f * 0.35f) : (isCow0 ? 0.135f : 0.125f);
                            float m2MinSepScale = isPlusXL ? 0.62f : 0.45f;
                            bool m2UseStretch = !isPlusXL;
                            float m2Stretch = isCow0 ? 0.30f : (!isPlusXL ? 0.24f : 0f);
                            float m2SlideM = isCow0 ? 0.015f : (!isPlusXL ? 0.012f : 0f);

                            float EvalThrustU(float ph)
                            {
                                float ang = ph * Mathf.PI * 2f;
                                return Mathf.Clamp((Mathf.Sin(ang) + 0.12f * Mathf.Sin(2f * ang)) / 1.045f, -1f, 1f);
                            }

                            void ApplyM2BreastOverrides()
                            {
                                rig.SetExternalBreastGatherOverride(
                                    true,
                                    m2GatherM,
                                    m2YawDeg,
                                    m2MinSepScale,
                                    m2LatSq,
                                    ignoreBodyFitWeight: true);
                                sb.SetExtraUnderSupportCradle(
                                    0f, 0f,
                                    m2GatherM,
                                    m2YawDeg,
                                    m2MinSepScale,
                                    m2LatSq);
                                if (m2UseStretch)
                                    sb.SetExternalForwardStretch(m2Stretch, m2SlideM, 0f);
                                else
                                    sb.ClearExternalForwardStretch();
                            }

                            ApplyM2BreastOverrides();
                            anim.SetInteger("PostureMode", 3);
                            anim.SetInteger("MotionIndex", 2);
                            gpz.activeSocketMode = CleavageSocketMode.Normal;

                            int nIntervals = keyframeCount - 1;
                            float stepDt = grabClipLen / nIntervals;
                            // Warm up 30 frames at 1/30s (EXACT match to SupineStraddlePartnerController.StepPreSoftBody + VerifySupineRuntimeBatch!)
                            for (int t = 0; t < 30; t++)
                            {
                                anim.Update(1f / 30f);
                                ApplyM2BreastOverrides();
                                rig.StepHandFit(1f / 30f);
                                foreach (var sp in springBones) sp.ManualUpdate(1f / 30f);
                                sb.StepSoftBody(1f / 30f);
                                gpz.ApplyGPZContactsToRenderer();
                            }
                            int grabStateHash = anim.GetCurrentAnimatorStateInfo(0).fullPathHash;
                            anim.Play(grabStateHash, 0, 0f);
                            anim.Update(0f);
                            for (int wf = 0; wf < nIntervals; wf++)
                            {
                                anim.Update(stepDt);
                                ApplyM2BreastOverrides();
                                rig.StepHandFit(stepDt);
                                foreach (var sp in springBones) sp.ManualUpdate(stepDt);
                                sb.StepSoftBody(stepDt);
                                gpz.ApplyGPZContactsToRenderer();
                            }

                            // Recompute exact midpoint reference target on LIVE runtime PZ1_Supine_003_PartnerGrabThrust (ph == 0.000)
                            var refStraddleCfg = KneelingStraddlePartnerSolver.Config.Default;
                            solver.SolveAndPlaceOverSupineBody(
                                unifiedPlugBaseW, plugAxisW, millBodySmr, refStraddleCfg,
                                out Vector3 grabPartnerTargetW, out Vector3 grabMidPlugBaseW);
                            float m2BackClearZ = !string.IsNullOrEmpty(m2BackClearArg)
                                ? float.Parse(m2BackClearArg, CultureInfo.InvariantCulture)
                                : (isPlusXL ? 0.006f : 0.010f);
                            grabPartnerTargetW.z += m2BackClearZ;
                            grabMidPlugBaseW.z += m2BackClearZ;

                            // Measure Milltina's live non-breast sternum top & ceiling-stretched breast top under the plug corridor,
                            // then lift BOTH grabPartnerTargetW.y and grabMidPlugBaseW.y so the horizontal plug sits STRICTLY ABOVE
                            // Milltina's sternum (+10..12mm clear, ZERO burial into Milltina's body!) and deeply wrapped inside the cleavage!
                            MeasureSupineSternumAndBreastWrap(
                                anim, millBodySmr, sb, tmpBake,
                                grabMidPlugBaseW.z - plugLen - 0.045f, grabMidPlugBaseW.z + 0.045f, grabMidPlugBaseW.y,
                                out float m2SternumTopY, out float m2BreastTopY, out float m2CleavGapMm);
                            float m2MinSafePlugY = m2SternumTopY + plugRad + 0.008f; // >= +8mm above sternum even at peak thrust
                            float m2TargetPlugY = Mathf.Max(m2SternumTopY + plugRad + 0.013f, grabMidPlugBaseW.y);
                            float m2MaxWrapPlugY = m2BreastTopY - plugRad - 0.014f;
                            if (m2MaxWrapPlugY > m2MinSafePlugY + 0.005f)
                                m2TargetPlugY = Mathf.Clamp(m2TargetPlugY, m2MinSafePlugY + 0.005f, m2MaxWrapPlugY);
                            float plugLiftDeltaY = Mathf.Max(0f, m2TargetPlugY - grabMidPlugBaseW.y);
                            grabPartnerTargetW.y += plugLiftDeltaY;
                            grabMidPlugBaseW.y += plugLiftDeltaY;
                            // Keep thrust pelvis tilt gentle so plug glides horizontally above sternum without dipping into chest wall!
                            thrustCfg.PelvisThrustTiltDeg = 4.5f;
                            thrustCfg.HalfHipZMeters = isCow0 ? 0.034f : (isPlusXL ? 0.038f : 0.040f);

                            // Re-measure wrap at final target plug height
                            MeasureSupineSternumAndBreastWrap(
                                anim, millBodySmr, sb, tmpBake,
                                grabMidPlugBaseW.z - plugLen, grabMidPlugBaseW.z, grabMidPlugBaseW.y,
                                out m2SternumTopY, out m2BreastTopY, out m2CleavGapMm);
                            float m2WrapTopMm = (m2BreastTopY - (grabMidPlugBaseW.y + plugRad)) * 1000f;

                            var midKDiag = solver.SolveAndPlace(grabPartnerTargetW, plugAxisW, straddleCfg);
                            solver.PlantReferenceFeetAndKneesFromCurrentPose(midKDiag, grabMidPlugBaseW);
                            solver.ApplySlouchedBackForGazeAngle(gazeForwardFromFloorDeg, out _, out _, out _);
                            solver.SolveSpineLockHeadWorld(lockedHeadPosW, lockedHeadRotW, out _, out _);
                            var midGrabDiag = solver.ApplyPartnerBreastGrabPose(charGo, sb, grabMidPlugBaseW, grabMidPlugBaseW + plugAxisW * plugLen, plugRad, grabCfg, millBodySmr);
                            if (diagnoseOnly)
                            {
                                MeasureSupineWaistBreastGap(
                                    anim, millBodySmr, sb, solver.PartnerAnimator, solver.PartnerRenderers, tmpBake,
                                    grabMidPlugBaseW.z - plugLen,
                                    out float bMinZ, out float bMaxZ, out float pWaistMinZ, out float neckZ, out float gapMm, out float tipToNeckMm, out float waistBreastPenMm);
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SUPINE_GAP_DIAG[{0} m2_mid]: PlugZ={1:F3} PlugTipZ={2:F3} MillBreastZ=[{3:F3}..{4:F3}] PartnerWaistMinZ={5:F3} Gap={6:+0.0;-0.0}mm WaistPen={9:F1}mm NeckZ={7:F3} TipToNeck={8:+0.0;-0.0}mm",
                                    vTag, grabMidPlugBaseW.z, grabMidPlugBaseW.z - plugLen,
                                    bMinZ, bMaxZ, pWaistMinZ, gapMm, neckZ, tipToNeckMm, waistBreastPenMm));
                            }
                            float m2PalmGapMaxAbsMm = Mathf.Max(Mathf.Abs(midGrabDiag.LeftPalmGapMm), Mathf.Abs(midGrabDiag.RightPalmGapMm));
                            float m2PalmMinSignedMm = Mathf.Min(midGrabDiag.LeftPalmMinSignedMm, midGrabDiag.RightPalmMinSignedMm);
                            float m2FngGapMaxMm = Mathf.Max(midGrabDiag.LeftFingerMaxGapMm, midGrabDiag.RightFingerMaxGapMm);
                            float m2FngMinSignedMm = Mathf.Min(midGrabDiag.LeftFingerMinSignedMm, midGrabDiag.RightFingerMinSignedMm);
                            float m2ThmGapMaxMm = Mathf.Max(midGrabDiag.LeftThumbGapMm, midGrabDiag.RightThumbGapMm);
                            float m2ThmMinSignedMm = Mathf.Min(midGrabDiag.LeftThumbMinSignedMm, midGrabDiag.RightThumbMinSignedMm);
                            {
                                Transform cLH = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                                Transform cIdxP = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                Transform cIdxD = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                                Transform cThmP = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                Transform cThmD = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                Vector3 cThmDir = (cThmP != null && cThmD != null && (cThmD.position - cThmP.position).sqrMagnitude > 1e-6f)
                                    ? (cThmD.position - cThmP.position).normalized : Vector3.zero;
                                var stNow = anim.GetCurrentAnimatorStateInfo(0);
                                var hL = sb.GetExternalBreastHold(true);
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SUPINE_GRAB_FLUSH[{0}]: stHash={15} ph={16:F3} holdW={19:F2} holdLift={20:F4} Chest={17} bL={18} bLLoc={21} bLRot={22} LHand=({9:F3},{10:F3},{11:F3}) IdxP={26} IdxD=({12:F3},{13:F3},{14:F3}) ThmD={27} ThmDir={28} PalmL={1:+0.0;-0.0}mm PalmR={2:+0.0;-0.0}mm PalmMinSd={24:+0.0;-0.0}mm FngMaxL={3:+0.0;-0.0}mm FngMaxR={4:+0.0;-0.0}mm FngMinSd={25:+0.0;-0.0}mm ThmL={5:+0.0;-0.0}mm ThmR={6:+0.0;-0.0}mm ThmMinSd={23:+0.0;-0.0}mm PlugClr={7:F1}mm | L: {8} | R: {29}",
                                    vTag, midGrabDiag.LeftPalmGapMm, midGrabDiag.RightPalmGapMm,
                                    midGrabDiag.LeftFingerMaxGapMm, midGrabDiag.RightFingerMaxGapMm,
                                    midGrabDiag.LeftThumbGapMm, midGrabDiag.RightThumbGapMm,
                                    midGrabDiag.MinThumbPlugClearMm, midGrabDiag.LeftFingerSummary,
                                    cLH != null ? cLH.position.x : 0f, cLH != null ? cLH.position.y : 0f, cLH != null ? cLH.position.z : 0f,
                                    cIdxD != null ? cIdxD.position.x : 0f, cIdxD != null ? cIdxD.position.y : 0f, cIdxD != null ? cIdxD.position.z : 0f,
                                    stNow.fullPathHash, stNow.normalizedTime - Mathf.Floor(stNow.normalizedTime),
                                    sb.chestBone != null ? sb.chestBone.position.ToString("F3") : "null",
                                    sb.breastLeft != null ? sb.breastLeft.position.ToString("F3") : "null",
                                    hL.weight, hL.liftMeters,
                                    sb.breastLeft != null ? sb.breastLeft.localPosition.ToString("F4") : "null",
                                    sb.breastLeft != null ? sb.breastLeft.localRotation.eulerAngles.ToString("F1") : "null",
                                    m2ThmMinSignedMm, m2PalmMinSignedMm, m2FngMinSignedMm,
                                    cIdxP != null ? cIdxP.position.ToString("F3") : "null",
                                    cThmD != null ? cThmD.position.ToString("F3") : "null",
                                    cThmDir.ToString("F3"),
                                    midGrabDiag.RightFingerSummary));
                            }
                            var handLockSnap = solver.CaptureBreastLockedHandSnapshot(sb);

                            // Stage 3: Pre-scan full 24-frame periodic thrust cycle (returns deterministically to ph == 0.000)
                            // to compute smooth per-keyframe outward lift guaranteeing >= +0.55mm skin clearance at every thrust phase.
                            var rawLiftL = new float[nIntervals];
                            var rawLiftR = new float[nIntervals];
                            var outDirL = new Vector3[nIntervals];
                            var outDirR = new Vector3[nIntervals];
                            Transform pLSh = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftShoulder);
                            Transform pRSh = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightShoulder);
                            for (int ps = 0; ps < nIntervals; ps++)
                            {
                                float psPh = anim.GetCurrentAnimatorStateInfo(0).normalizedTime;
                                psPh -= Mathf.Floor(psPh);
                                float psU = EvalThrustU(psPh);
                                solver.SolveHipThrustStep(grabPartnerTargetW, plugAxisW, straddleCfg, thrustCfg, psU, out Vector3 psPlugBase, out _, out _);
                                if (psPlugBase.y < m2MinSafePlugY) psPlugBase.y = m2MinSafePlugY;
                                solver.ApplySlouchedBackForGazeAngle(gazeForwardFromFloorDeg, out _, out _, out _);
                                solver.SolveSpineLockHeadWorld(lockedHeadPosW, lockedHeadRotW, out _, out _);
                                Quaternion savedLSh = pLSh != null ? pLSh.localRotation : Quaternion.identity;
                                Quaternion savedRSh = pRSh != null ? pRSh.localRotation : Quaternion.identity;
                                float liftLM = 0f, liftRM = 0f;
                                Vector3 dirL = Vector3.up, dirR = Vector3.up;
                                for (int it = 0; it < 3; it++)
                                {
                                    if (it > 0)
                                    {
                                        if (pLSh != null) pLSh.localRotation = savedLSh;
                                        if (pRSh != null) pRSh.localRotation = savedRSh;
                                    }
                                    solver.ApplyBreastLockedHandPose(sb, handLockSnap, psPlugBase, psPlugBase + plugAxisW * plugLen, plugRad, grabCfg, dirL * liftLM, dirR * liftRM);
                                    solver.MeasureSkinnedHandsMinSignedDist(charGo, sb, millBodySmr, handLockSnap.IsPartnerLeftOnMilltinaLeft, out float lMinSdM, out float rMinSdM, out dirL, out dirR);
                                    if (lMinSdM >= 0.00055f && rMinSdM >= 0.00055f) break;
                                    if (lMinSdM < 0.00055f) liftLM += (0.00070f - lMinSdM) * 1.15f;
                                    if (rMinSdM < 0.00055f) liftRM += (0.00070f - rMinSdM) * 1.15f;
                                }
                                rawLiftL[ps] = liftLM;
                                rawLiftR[ps] = liftRM;
                                outDirL[ps] = dirL;
                                outDirR[ps] = dirR;

                                anim.Update(stepDt);
                                ApplyM2BreastOverrides();
                                rig.StepHandFit(stepDt);
                                foreach (var sp in springBones) sp.ManualUpdate(stepDt);
                                sb.StepSoftBody(stepDt);
                                gpz.ApplyGPZContactsToRenderer();
                            }
                            // Smooth 3D outward lift vectors periodically (both direction AND magnitude) so hand/elbow
                            // trajectories stay silky C1 smooth with zero 1-frame skin-normal flips!
                            var smoothVecL = new Vector3[nIntervals];
                            var smoothVecR = new Vector3[nIntervals];
                            for (int i = 0; i < nIntervals; i++)
                            {
                                smoothVecL[i] = outDirL[i] * rawLiftL[i];
                                smoothVecR[i] = outDirR[i] * rawLiftR[i];
                            }
                            for (int spPass = 0; spPass < 3; spPass++)
                            {
                                var nxtVL = new Vector3[nIntervals];
                                var nxtVR = new Vector3[nIntervals];
                                for (int i = 0; i < nIntervals; i++)
                                {
                                    int im = (i - 1 + nIntervals) % nIntervals;
                                    int ip = (i + 1) % nIntervals;
                                    Vector3 avgL = 0.25f * smoothVecL[im] + 0.50f * smoothVecL[i] + 0.25f * smoothVecL[ip];
                                    Vector3 avgR = 0.25f * smoothVecR[im] + 0.50f * smoothVecR[i] + 0.25f * smoothVecR[ip];
                                    float reqL = Mathf.Max(rawLiftL[i], avgL.magnitude);
                                    float reqR = Mathf.Max(rawLiftR[i], avgR.magnitude);
                                    nxtVL[i] = avgL.sqrMagnitude > 1e-8f ? avgL.normalized * reqL : smoothVecL[i];
                                    nxtVR[i] = avgR.sqrMagnitude > 1e-8f ? avgR.normalized * reqR : smoothVecR[i];
                                }
                                smoothVecL = nxtVL;
                                smoothVecR = nxtVR;
                            }

                            var pBones = CachePartnerFullBones(solver.PartnerAnimator);
                            int matsWithTex, matsTotal, errSh;
                            AuditPartnerMaterials(solver.PartnerRenderers, out matsWithTex, out matsTotal, out errSh);

                            var thrustFrames = new SupineStraddleSampleFrame[keyframeCount];
                            float minCrotchZ = float.MaxValue, maxCrotchZ = float.MinValue;
                            float maxKneeSlideMm = 0f, maxToeSlideMm = 0f;
                            float minKneeY = float.MaxValue, minToeY = float.MaxValue;
                            float maxHeadPosErrMm = 0f, maxHeadRotErrDeg = 0f;
                            float minM2ArmLegSkinMm = 999f, minM2ArmLegCapMm = 999f;
                            float maxM2WristBendDeg = 0f, minM2ElbowDeg = 999f;
                            float minM2PlugSternumClrMm = 999f;
                            float minCycleHandSdMm = 999f;

                            Quaternion bakeBaseLSh = pLSh != null ? pLSh.localRotation : Quaternion.identity;
                            Quaternion bakeBaseRSh = pRSh != null ? pRSh.localRotation : Quaternion.identity;
                            for (int ki = 0; ki < nIntervals; ki++)
                            {
                                float curPh = anim.GetCurrentAnimatorStateInfo(0).normalizedTime;
                                curPh -= Mathf.Floor(curPh);
                                float u = EvalThrustU(curPh);

                                var kDiag = solver.SolveHipThrustStep(
                                    grabPartnerTargetW, plugAxisW, straddleCfg, thrustCfg, u,
                                    out Vector3 fPlugBase, out float kSlideMm, out float tSlideMm);
                                // Hard floor guard so horizontal plug NEVER dips into Milltina's sternum during thrust!
                                if (fPlugBase.y < m2MinSafePlugY) fPlugBase.y = m2MinSafePlugY;
                                float stClrMm = (fPlugBase.y - plugRad - m2SternumTopY) * 1000f;
                                if (stClrMm < minM2PlugSternumClrMm) minM2PlugSternumClrMm = stClrMm;
                                solver.ApplySlouchedBackForGazeAngle(gazeForwardFromFloorDeg, out _, out _, out _);
                                solver.SolveSpineLockHeadWorld(lockedHeadPosW, lockedHeadRotW, out float hPosErrMm, out float hRotErrDeg);
                                if (hPosErrMm > maxHeadPosErrMm) maxHeadPosErrMm = hPosErrMm;
                                if (hRotErrDeg > maxHeadRotErrDeg) maxHeadRotErrDeg = hRotErrDeg;
                                // Reset shoulder clavicle rotations before each stateless frame solve
                                if (pLSh != null) pLSh.localRotation = bakeBaseLSh;
                                if (pRSh != null) pRSh.localRotation = bakeBaseRSh;
                                var gDiag = solver.ApplyBreastLockedHandPose(
                                    sb, handLockSnap, fPlugBase, fPlugBase + plugAxisW * plugLen, plugRad, grabCfg,
                                    smoothVecL[ki], smoothVecR[ki]);
                                if (ki % 4 == 0)
                                {
                                    solver.MeasureSkinnedHandsMinSignedDist(charGo, sb, millBodySmr, handLockSnap.IsPartnerLeftOnMilltinaLeft, out float cycLSdM, out float cycRSdM, out _, out _);
                                    float cycMinMm = Mathf.Min(cycLSdM, cycRSdM) * 1000f;
                                    if (cycMinMm < minCycleHandSdMm) minCycleHandSdMm = cycMinMm;
                                }
                                float wb = Mathf.Max(gDiag.LeftWristBendDeg, gDiag.RightWristBendDeg);
                                if (wb > maxM2WristBendDeg) maxM2WristBendDeg = wb;
                                float elb = Mathf.Min(gDiag.LeftElbowDeg, gDiag.RightElbowDeg);
                                if (elb < minM2ElbowDeg) minM2ElbowDeg = elb;
                                if (ki % 3 == 0)
                                {
                                    float skMm = solver.MeasureArmVsOwnLegSkinClearanceMm(out float cpMm, out Vector3 m2ElbW, out Vector3 m2HndW);
                                    if (skMm < minM2ArmLegSkinMm) minM2ArmLegSkinMm = skMm;
                                    if (cpMm < minM2ArmLegCapMm) minM2ArmLegCapMm = cpMm;
                                    if (diagnoseOnly && (ki == 0 || ki == 6 || ki == 18))
                                    {
                                        MeasureSupineWaistBreastGap(
                                            anim, millBodySmr, sb, solver.PartnerAnimator, solver.PartnerRenderers, tmpBake,
                                            fPlugBase.z - plugLen,
                                            out float kbMinZ, out float kbMaxZ, out float kpWaistMinZ, out float kNeckZ, out float kGapMm, out float kTipNeckMm, out float kWaistPenMm);
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SUPINE_GAP_DIAG[{0} m2 ki={1:D2} u={2:+0.00;-0.00}]: PlugZ={3:F3} MillBreastZ=[{4:F3}..{5:F3}] PartnerWaistMinZ={6:F3} Gap={7:+0.0;-0.0}mm WaistPen={8:F1}mm TipToNeck={9:+0.0;-0.0}mm",
                                            vTag, ki, u, fPlugBase.z, kbMinZ, kbMaxZ, kpWaistMinZ, kGapMm, kWaistPenMm, kTipNeckMm));
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SUPINE_ARM_DIAG[{0} m2 ki={1:D2} u={2:+0.00;-0.00}]: Elb=({3:F3},{4:F3},{5:F3}) Hnd=({6:F3},{7:F3},{8:F3}) ElbAng={9:F1}deg WristBend={10:F1}deg LegSkin={11:F1}mm LegCap={12:F1}mm",
                                            vTag, ki, u, m2ElbW.x, m2ElbW.y, m2ElbW.z, m2HndW.x, m2HndW.y, m2HndW.z,
                                            elb, wb, skMm, cpMm));
                                    }
                                }

                                if (kDiag.CrotchPlus3World.z < minCrotchZ) minCrotchZ = kDiag.CrotchPlus3World.z;
                                if (kDiag.CrotchPlus3World.z > maxCrotchZ) maxCrotchZ = kDiag.CrotchPlus3World.z;
                                if (kSlideMm > maxKneeSlideMm) maxKneeSlideMm = kSlideMm;
                                if (tSlideMm > maxToeSlideMm) maxToeSlideMm = tSlideMm;
                                if (kDiag.KneeMinY < minKneeY) minKneeY = kDiag.KneeMinY;
                                if (kDiag.ToeTipMinY < minToeY) minToeY = kDiag.ToeTipMinY;

                                thrustFrames[ki] = CapturePartnerFrame(
                                    partnerGo, pBones, baseOrigW, invBaseRotW,
                                    fPlugBase, plugAxisW, plugRotW);

                                anim.Update(stepDt);
                                ApplyM2BreastOverrides();
                                rig.StepHandFit(stepDt);
                                foreach (var sp in springBones) sp.ManualUpdate(stepDt);
                                sb.StepSoftBody(stepDt);
                                gpz.ApplyGPZContactsToRenderer();
                            }
                            // Exact C0 periodic closure: frame[24] == frame[0]
                            thrustFrames[keyframeCount - 1] = CloneFrame(thrustFrames[0]);

                            float thrustSpanMm = (maxCrotchZ - minCrotchZ) * 1000f;
                            bool ok = matsWithTex == matsTotal && matsTotal > 0 && errSh == 0
                                && thrustSpanMm >= 30.0f && maxKneeSlideMm <= 1.0f && maxToeSlideMm <= 1.0f
                                && maxHeadPosErrMm <= 1.0f && maxHeadRotErrDeg <= 0.5f
                                && minM2ArmLegSkinMm >= 0.0f
                                && minM2PlugSternumClrMm >= 4.0f
                                && m2PalmGapMaxAbsMm <= 4.5f && m2FngGapMaxMm <= 4.5f && m2ThmGapMaxMm <= 4.5f
                                && m2ThmMinSignedMm >= 0.0f && m2FngMinSignedMm >= 0.0f && m2PalmMinSignedMm >= 0.0f
                                && minCycleHandSdMm >= 0.0f;
                            if (ok) passCount++;

                            allCalibrations.Add(new SupineStraddleMotionCalibration
                            {
                                variantIndex = vIdx,
                                motionIndex = 2,
                                variantName = vTag,
                                motionName = grabClip.name,
                                partnerRootLocalScale = partnerGo.transform.localScale,
                                isDynamicThrust = true,
                                plugLengthMeters = plugLen,
                                plugRadiusMeters = plugRad,
                                useBreastGatherOverride = true,
                                breastInwardGatherMeters = m2GatherM,
                                breastInwardYawDeg = m2YawDeg,
                                breastMinSepScale = m2MinSepScale,
                                breastLateralSqueeze = m2LatSq,
                                useBreastForwardStretch = m2UseStretch,
                                breastForwardStretch = m2Stretch,
                                breastForwardSlideMeters = m2SlideM,
                                frames = thrustFrames
                            });

                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "SUPINE_CALIB_ENTRY[{0} m2]: Pass={1} Clip={2} Dynamic=True Keys={3} ThrustZSpan={4:F1}mm PlugY={20:F3} SternumTop={21:F3} SternumClr={22:F1}mm BreastTop={23:F3} WrapTop={24:+0.0;-0.0}mm CleavGap={25:F1}mm HeadErr={12:F2}mm/{13:F2}deg ArmLegSkin={14:F1}mm PalmGap={17:F1}mm FngMax={18:F1}mm ThmMax={19:F1}mm ThmMinSd={26:+0.0;-0.0}mm FngMinSd={27:+0.0;-0.0}mm PalmMinSd={28:+0.0;-0.0}mm CycMinSd={29:+0.0;-0.0}mm KneeSlide={5:F2}mm ToeSlide={6:F2}mm Mats={9}/{10} ErrSh={11}",
                                vTag, ok, grabClip.name, thrustFrames.Length, thrustSpanMm,
                                maxKneeSlideMm, maxToeSlideMm, minKneeY * 1000f, minToeY * 1000f,
                                matsWithTex, matsTotal, errSh, maxHeadPosErrMm, maxHeadRotErrDeg,
                                minM2ArmLegSkinMm, minM2ArmLegCapMm, maxM2WristBendDeg,
                                m2PalmGapMaxAbsMm, m2FngGapMaxMm, m2ThmGapMaxMm,
                                grabMidPlugBaseW.y, m2SternumTopY, minM2PlugSternumClrMm, m2BreastTopY, m2WrapTopMm, m2CleavGapMm,
                                m2ThmMinSignedMm, m2FngMinSignedMm, m2PalmMinSignedMm, minCycleHandSdMm));
                        }
                    }
                    finally
                    {
                        rig.ClearExternalBreastGatherOverride();
                        sb.ClearExternalForwardStretch();
                        if (existingSupineCtrl != null) existingSupineCtrl.enabled = savedSupineEnabled;
                        SupineSpringBoneFloorGuard.Detach(floorGuard);
                        if (solver != null) solver.Dispose();
                        if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);
                        if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                        for (int i = 0; i < springBones.Length; i++)
                            springBones[i].m_updateType = savedSbTypes[i];
                    }
                }

                int wiredStates = 0;
                if (!diagnoseOnly && passCount == allCalibrations.Count)
                {
                    GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                    if (prefabRoot == null) throw new FileNotFoundException($"Missing base prefab: {basePrefabPath}");
                    try
                    {
                        var sc = prefabRoot.GetComponent<SupineStraddlePartnerController>();
                        if (sc == null) sc = prefabRoot.AddComponent<SupineStraddlePartnerController>();
                        sc.animator = prefabRoot.GetComponentInChildren<Animator>(true);
                        sc.softBody = prefabRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                        sc.handRig = prefabRoot.GetComponent<SelfHandBreastRigController>() ?? prefabRoot.GetComponentInChildren<SelfHandBreastRigController>(true);
                        sc.gpz = prefabRoot.GetComponent<GPZOpenXRContactBridge>() ?? prefabRoot.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                        sc.partnerPrefab = partnerPrefab;
                        sc.autoSpawnPartnerInPlayMode = true;
                        sc.showPartnerMeshInPlayMode = true;
                        sc.calibrations = allCalibrations.ToArray();
                        sc.isCalibrated = true;
                        EditorUtility.SetDirty(sc);
                        PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(prefabRoot);
                    }

                    var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                    if (ac != null && ac.layers != null && ac.layers.Length > 0)
                    {
                        var sm = ac.layers[0].stateMachine;
                        foreach (var cs in sm.states)
                        {
                            var st = cs.state;
                            if (st == null || st.behaviours == null) continue;
                            int mIdx = -1;
                            if (st.name.IndexOf("Supine_001", StringComparison.OrdinalIgnoreCase) >= 0) mIdx = 0;
                            else if (st.name.IndexOf("Supine_002", StringComparison.OrdinalIgnoreCase) >= 0) mIdx = 1;
                            else if (st.name.IndexOf("Supine_003", StringComparison.OrdinalIgnoreCase) >= 0) mIdx = 2;
                            if (mIdx < 0) continue;

                            foreach (var b in st.behaviours)
                            {
                                if (b is SelfHandBreastStateBehaviour sbBhv)
                                {
                                    sbBhv.enableSupineStraddlePartner = true;
                                    sbBhv.supineMotionIndex = mIdx;
                                    EditorUtility.SetDirty(sbBhv);
                                    wiredStates++;
                                }
                            }
                        }
                        EditorUtility.SetDirty(ac);
                    }
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                    Debug.Log($"SUPINE_CALIB_WIRED: Prefab={basePrefabPath} Entries={allCalibrations.Count} WiredStates={wiredStates}/3");
                }

                bool allOk = (passCount == 9) && (diagnoseOnly || wiredStates == 3);
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"" + (allOk ? "ok" : "fail") + "\""
                    + ",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                    + ",\"calibrated_pairs\":" + allCalibrations.Count
                    + ",\"passed_pairs\":" + passCount
                    + ",\"wired_states\":" + wiredStates + "}");
                exitCode = allOk ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_CALIB_ERROR: " + ex);
                exitCode = 1;
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// Verifies production runtime SupineStraddlePartnerController across all 9 pairs
        /// (3 body variants x PostureMode=3, MotionIndex=0..2), dynamic parent Transform move+rotate,
        /// showPartnerMeshInPlayMode toggle, and clean exit restoration to Kneel (PostureMode=0, MotionIndex=0).
        /// </summary>
        public static void VerifySupineRuntimeBatch()
        {
            int exitCode = 1;
            Mesh tmpBake = null;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                var ac = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                if (ac == null) throw new FileNotFoundException($"Missing controller: {controllerPath}");

                tmpBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                int totalChecked = 0, totalPass = 0, exitCleanCount = 0;

                for (int vIdx = 0; vIdx < 3; vIdx++)
                {
                    Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                    if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                    var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                    if (harness == null || harness.variantInstances == null || vIdx >= harness.variantInstances.Length)
                        throw new InvalidOperationException($"SoftBodyTestHarness or variant {vIdx} missing.");

                    harness.PrepareDeterministicDemo();
                    harness.SelectVariant(vIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    GameObject charGo = harness.variantInstances[vIdx];
                    SoftBodyContactSource.ClearAllRegistered();

                    var anim = charGo.GetComponentInChildren<Animator>(true);
                    var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                    if (supineCtrl == null || !supineCtrl.isCalibrated)
                        throw new InvalidOperationException($"SupineStraddlePartnerController missing or uncalibrated on variant {vIdx}.");

                    Transform origPlugTf = gpz.worldPlugTransform;
                    bool origSoftTilt = gpz.enableSoftPlugTilt;

                    var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }

                    anim.runtimeAnimatorController = ac;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    anim.enabled = true;
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    supineCtrl.CacheReferences();

                    float dt = 1f / 30f;
                    Vector3 refVariantHeadPos = Vector3.zero;
                    Quaternion refVariantHeadRot = Quaternion.identity;
                    bool hasRefVariantHead = false;

                    for (int mIdx = 0; mIdx < 3; mIdx++)
                    {
                        anim.SetInteger("PostureMode", 3);
                        anim.SetInteger("MotionIndex", mIdx);

                        for (int w = 0; w < 30; w++)
                        {
                            anim.Update(dt);
                            supineCtrl.StepPreSoftBody();
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();
                        }

                        GameObject pGo = supineCtrl.ActivePartnerInstance;
                        GameObject plugGo = supineCtrl.ActivePlugRoot;
                        var pSmrs = pGo != null ? pGo.GetComponentsInChildren<SkinnedMeshRenderer>(true) : Array.Empty<SkinnedMeshRenderer>();
                        AuditPartnerMaterials(pSmrs, out int pMatsWithTex, out int pMatsTotal, out int pErrShaders);
                        bool bone4Ok = pSmrs.Length > 0;
                        foreach (var smr in pSmrs)
                        {
                            if (smr != null && smr.quality != SkinQuality.Bone4) bone4Ok = false;
                        }

                        float floorMinY = MeasurePartnerMinY(pSmrs, tmpBake);
                        float minHipsZ = float.MaxValue, maxHipsZ = float.MinValue;
                        Vector3 refLKnee = supineCtrl.LastLKneeWorldPos;
                        Vector3 refRKnee = supineCtrl.LastRKneeWorldPos;
                        Vector3 refLToes = supineCtrl.LastLToesWorldPos;
                        Vector3 refRToes = supineCtrl.LastRToesWorldPos;
                        if (!hasRefVariantHead)
                        {
                            refVariantHeadPos = supineCtrl.LastHeadWorldPos;
                            refVariantHeadRot = supineCtrl.LastHeadWorldRot;
                            hasRefVariantHead = true;
                        }
                        float maxKneeSlideMm = 0f, maxToeSlideMm = 0f;
                        float maxHeadDriftMm = 0f, maxHeadRotDriftDeg = 0f;
                        float rtMaxFingerSkinMinMm = 0f, rtMaxTipSkinMinMm = 0f;
                        float rtMinThumbSignedMm = 999f, rtMinAllFingersSignedMm = 999f, rtMinPalmSignedMm = 999f;
                        int dentOk = 0;
                        bool activeOk = true;

                        for (int f = 0; f < 90; f++)
                        {
                            anim.Update(dt);
                            supineCtrl.StepPreSoftBody();
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();

                            if (mIdx == 2 && (f == 0 || f == 4 || f == 8 || f == 12 || f == 16 || f == 20) && pGo != null)
                            {
                                // Live runtime MLS surface audit of EVERY partner finger (all 3 phalanges x 10 fingers) & palm vs Milltina's continuous breast+torso skin!
                                SkinnedMeshRenderer mBodySmr = null;
                                foreach (var s in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                                    if (s != null && s.sharedMesh != null && s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 && s.name.IndexOf("Milltina", StringComparison.OrdinalIgnoreCase) >= 0) { mBodySmr = s; break; }
                                if (mBodySmr == null)
                                    foreach (var s in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                                        if (s != null && s.sharedMesh != null && s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) { mBodySmr = s; break; }
                                Animator pAnim = pGo.GetComponentInChildren<Animator>(true);
                                if (mBodySmr != null && pAnim != null && ctrl.breastLeft != null && ctrl.breastRight != null
                                    && KneelingStraddlePartnerSolver.ExtractSupineBreastAndTorsoSkinSurface(
                                        charGo, ctrl, mBodySmr,
                                        out _, out Vector3[] coreL, out Vector3[] coreR,
                                        out Vector3[] skinL, out Vector3[] nrmL,
                                        out Vector3[] skinR, out Vector3[] nrmR))
                                {
                                    var pMesh = new Mesh();
                                    try
                                    {
                                        Transform pLUA = pAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                                        Transform pRUA = pAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                                        Transform pLHand = pAnim.GetBoneTransform(HumanBodyBones.LeftHand);
                                        Transform pRHand = pAnim.GetBoneTransform(HumanBodyBones.RightHand);
                                        bool millLeftPosX = ctrl.breastLeft.position.x >= ctrl.breastRight.position.x;
                                        bool pLeftPosX = (pLUA != null && pRUA != null) ? (pLUA.position.x >= pRUA.position.x) : true;
                                        bool sameSide = (pLeftPosX == millLeftPosX);

                                        Vector3[] pLCoreV = sameSide ? coreL : coreR;
                                        Vector3[] pLSkinV = sameSide ? skinL : skinR;
                                        Vector3[] pLSkinN = sameSide ? nrmL : nrmR;
                                        Vector3[] pRSkinV = sameSide ? skinR : skinL;
                                        Vector3[] pRSkinN = sameSide ? nrmR : nrmL;

                                        Vector3 lbMin = new Vector3(99f, 99f, 99f), lbMax = new Vector3(-99f, -99f, -99f);
                                        for (int bi = 0; bi < pLCoreV.Length; bi++)
                                        {
                                            lbMin = Vector3.Min(lbMin, pLCoreV[bi]);
                                            lbMax = Vector3.Max(lbMax, pLCoreV[bi]);
                                        }

                                        var fNames = new[] { "Thm", "Idx", "Mid", "Rng", "Lit" };
                                        var fProx = new[]
                                        {
                                            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftLittleProximal,
                                            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal
                                        };
                                        var fInter = new[]
                                        {
                                            HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftLittleIntermediate,
                                            HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightLittleIntermediate
                                        };
                                        var fDist = new[]
                                        {
                                            HumanBodyBones.LeftThumbDistal, HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal, HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleDistal,
                                            HumanBodyBones.RightThumbDistal, HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal
                                        };

                                        var boneToFg = new Dictionary<Transform, int>();
                                        var distToFg = new Dictionary<Transform, int>();
                                        for (int fg = 0; fg < 10; fg++)
                                        {
                                            Transform t0 = pAnim.GetBoneTransform(fProx[fg]);
                                            Transform t1 = pAnim.GetBoneTransform(fInter[fg]);
                                            Transform t2 = pAnim.GetBoneTransform(fDist[fg]);
                                            if (t0 != null) boneToFg[t0] = fg;
                                            if (t1 != null) boneToFg[t1] = fg;
                                            if (t2 != null) { boneToFg[t2] = fg; distToFg[t2] = fg; }
                                        }
                                        var lHandTree = pLHand != null ? new HashSet<Transform>(pLHand.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                                        var rHandTree = pRHand != null ? new HashSet<Transform>(pRHand.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();

                                        var fgMinSd = new float[10];
                                        var fgMinSkin = new float[10];
                                        var fgMinTip = new float[10];
                                        for (int fg = 0; fg < 10; fg++) { fgMinSd[fg] = 999f; fgMinSkin[fg] = 999f; fgMinTip[fg] = 999f; }
                                        float palmMinSdL = 999f, palmMinSdR = 999f;
                                        var fgW = new float[10];
                                        var distW = new float[10];

                                        foreach (var pSmr in pSmrs)
                                        {
                                            if (pSmr == null || pSmr.sharedMesh == null) continue;
                                            var pb = pSmr.bones;
                                            var pbw = pSmr.sharedMesh.boneWeights;
                                            var bFg = new int[pb.Length];
                                            var bDistFg = new int[pb.Length];
                                            var bSide = new int[pb.Length]; // 1 = LeftHandTree, 2 = RightHandTree
                                            bool anyHandBone = false;
                                            for (int bi = 0; bi < pb.Length; bi++)
                                            {
                                                Transform bt = pb[bi];
                                                bFg[bi] = (bt != null && boneToFg.TryGetValue(bt, out int fg)) ? fg : -1;
                                                bDistFg[bi] = (bt != null && distToFg.TryGetValue(bt, out int dfg)) ? dfg : -1;
                                                bSide[bi] = bt == null ? 0 : (lHandTree.Contains(bt) ? 1 : (rHandTree.Contains(bt) ? 2 : 0));
                                                if (bSide[bi] != 0) anyHandBone = true;
                                            }
                                            if (!anyHandBone) continue;

                                            pSmr.BakeMesh(pMesh, true);
                                            var pv = pMesh.vertices;
                                            var pl2w = pSmr.transform.localToWorldMatrix;
                                            for (int vi = 0; vi < pv.Length && vi < pbw.Length; vi++)
                                            {
                                                var bw = pbw[vi];
                                                float wLH =
                                                    (bw.boneIndex0 >= 0 && bSide[bw.boneIndex0] == 1 ? bw.weight0 : 0f) +
                                                    (bw.boneIndex1 >= 0 && bSide[bw.boneIndex1] == 1 ? bw.weight1 : 0f) +
                                                    (bw.boneIndex2 >= 0 && bSide[bw.boneIndex2] == 1 ? bw.weight2 : 0f) +
                                                    (bw.boneIndex3 >= 0 && bSide[bw.boneIndex3] == 1 ? bw.weight3 : 0f);
                                                float wRH =
                                                    (bw.boneIndex0 >= 0 && bSide[bw.boneIndex0] == 2 ? bw.weight0 : 0f) +
                                                    (bw.boneIndex1 >= 0 && bSide[bw.boneIndex1] == 2 ? bw.weight1 : 0f) +
                                                    (bw.boneIndex2 >= 0 && bSide[bw.boneIndex2] == 2 ? bw.weight2 : 0f) +
                                                    (bw.boneIndex3 >= 0 && bSide[bw.boneIndex3] == 2 ? bw.weight3 : 0f);
                                                if (wLH < 0.30f && wRH < 0.30f) continue;

                                                Vector3 wp = pl2w.MultiplyPoint3x4(pv[vi]);
                                                float sdLMm = 999f, sdRMm = 999f;
                                                if (wLH >= 0.30f)
                                                {
                                                    sdLMm = KneelingStraddlePartnerSolver.EvalSignedDistToSkinSurface(wp, pLSkinV, pLSkinN) * 1000f;
                                                    if (wLH >= 0.35f && sdLMm < palmMinSdL) palmMinSdL = sdLMm;
                                                }
                                                if (wRH >= 0.30f)
                                                {
                                                    sdRMm = KneelingStraddlePartnerSolver.EvalSignedDistToSkinSurface(wp, pRSkinV, pRSkinN) * 1000f;
                                                    if (wRH >= 0.35f && sdRMm < palmMinSdR) palmMinSdR = sdRMm;
                                                }

                                                Array.Clear(fgW, 0, 10);
                                                Array.Clear(distW, 0, 10);
                                                void AccBone(int bIdx, float wt)
                                                {
                                                    if (bIdx < 0 || bIdx >= bFg.Length || wt <= 0f) return;
                                                    if (bFg[bIdx] >= 0) fgW[bFg[bIdx]] += wt;
                                                    if (bDistFg[bIdx] >= 0) distW[bDistFg[bIdx]] += wt;
                                                }
                                                AccBone(bw.boneIndex0, bw.weight0);
                                                AccBone(bw.boneIndex1, bw.weight1);
                                                AccBone(bw.boneIndex2, bw.weight2);
                                                AccBone(bw.boneIndex3, bw.weight3);

                                                for (int fg = 0; fg < 10; fg++)
                                                {
                                                    if (fgW[fg] < 0.30f) continue;
                                                    float sdMm = fg < 5 ? sdLMm : sdRMm;
                                                    float gapMm = Mathf.Max(0f, sdMm);
                                                    if (sdMm < fgMinSd[fg]) fgMinSd[fg] = sdMm;
                                                    if (gapMm < fgMinSkin[fg]) fgMinSkin[fg] = gapMm;
                                                    if (distW[fg] >= 0.30f && gapMm < fgMinTip[fg]) fgMinTip[fg] = gapMm;
                                                }
                                            }
                                        }

                                        var minSkinMm = new float[5];
                                        var minTipMm = new float[5];
                                        var minSignedMm = new float[5];
                                        for (int fi = 0; fi < 5; fi++)
                                        {
                                            minSignedMm[fi] = Mathf.Min(fgMinSd[fi], fgMinSd[fi + 5]);
                                            minSkinMm[fi] = Mathf.Max(fgMinSkin[fi], fgMinSkin[fi + 5]);
                                            minTipMm[fi] = Mathf.Max(fgMinTip[fi], fgMinTip[fi + 5]);
                                            if (minSignedMm[fi] < rtMinAllFingersSignedMm) rtMinAllFingersSignedMm = minSignedMm[fi];
                                            if (minSkinMm[fi] > rtMaxFingerSkinMinMm) rtMaxFingerSkinMinMm = minSkinMm[fi];
                                            if (minTipMm[fi] > rtMaxTipSkinMinMm) rtMaxTipSkinMinMm = minTipMm[fi];
                                        }
                                        if (minSignedMm[0] < rtMinThumbSignedMm) rtMinThumbSignedMm = minSignedMm[0];
                                        float framePalmMinMm = Mathf.Min(palmMinSdL, palmMinSdR);
                                        if (framePalmMinMm < rtMinPalmSignedMm) rtMinPalmSignedMm = framePalmMinMm;

                                        if (f == 0)
                                        {
                                            Transform tThmP = pAnim.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                            Transform tThmI = pAnim.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
                                            Transform tThmD = pAnim.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                            Transform tIdxP = pAnim.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                            Transform tIdxD = pAnim.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                                            Transform tLitP = pAnim.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                                            Transform tLitD = pAnim.GetBoneTransform(HumanBodyBones.LeftLittleDistal);
                                            Vector3 thmDirW = (tThmP != null && tThmD != null && (tThmD.position - tThmP.position).sqrMagnitude > 1e-6f)
                                                ? (tThmD.position - tThmP.position).normalized : Vector3.zero;
                                            var stRt = anim.GetCurrentAnimatorStateInfo(0);
                                            var hRt = ctrl.GetExternalBreastHold(true);
                                            var sbLog = new System.Text.StringBuilder();
                                            sbLog.AppendFormat(CultureInfo.InvariantCulture,
                                                "SUPINE_RT_FINGER_AUDIT[v{0} m2]: stHash={13} ph={14:F3} holdW={17:F2} holdLift={18:F4} Chest={15} bL={16} bLLoc={19} bLRot={20} LiveBBox(X=[{1:F3}..{2:F3}],Y=[{3:F3}..{4:F3}],Z=[{5:F3}..{6:F3}]) LHand=({7:F3},{8:F3},{9:F3}) IdxP={22} IdxD=({10:F3},{11:F3},{12:F3}) LitP={23} LitD={24} ThmP={25} ThmI={26} ThmD={27} ThmDir={28} PalmMinSd={21:+0.0;-0.0}mm | ",
                                                vIdx, lbMin.x, lbMax.x, lbMin.y, lbMax.y, lbMin.z, lbMax.z,
                                                pLHand != null ? pLHand.position.x : 0f, pLHand != null ? pLHand.position.y : 0f, pLHand != null ? pLHand.position.z : 0f,
                                                tIdxD != null ? tIdxD.position.x : 0f, tIdxD != null ? tIdxD.position.y : 0f, tIdxD != null ? tIdxD.position.z : 0f,
                                                stRt.fullPathHash, stRt.normalizedTime - Mathf.Floor(stRt.normalizedTime),
                                                ctrl.chestBone != null ? ctrl.chestBone.position.ToString("F3") : "null",
                                                ctrl.breastLeft != null ? ctrl.breastLeft.position.ToString("F3") : "null",
                                                hRt.weight, hRt.liftMeters,
                                                ctrl.breastLeft != null ? ctrl.breastLeft.localPosition.ToString("F4") : "null",
                                                ctrl.breastLeft != null ? ctrl.breastLeft.localRotation.eulerAngles.ToString("F1") : "null",
                                                framePalmMinMm,
                                                tIdxP != null ? tIdxP.position.ToString("F3") : "null",
                                                tLitP != null ? tLitP.position.ToString("F3") : "null",
                                                tLitD != null ? tLitD.position.ToString("F3") : "null",
                                                tThmP != null ? tThmP.position.ToString("F3") : "null",
                                                tThmI != null ? tThmI.position.ToString("F3") : "null",
                                                tThmD != null ? tThmD.position.ToString("F3") : "null",
                                                thmDirW.ToString("F3"));
                                            for (int fi = 0; fi < 5; fi++)
                                            {
                                                sbLog.AppendFormat(CultureInfo.InvariantCulture,
                                                    "{0}(Skin={1:F1}mm,Tip={2:F1}mm,MinSd={3:+0.0;-0.0}mm) ", fNames[fi], minSkinMm[fi], minTipMm[fi], minSignedMm[fi]);
                                            }
                                            Debug.Log(sbLog.ToString());
                                        }
                                    }
                                    finally
                                    {
                                        UnityEngine.Object.DestroyImmediate(pMesh);
                                    }
                                }
                            }

                            if (!supineCtrl.SupineStraddleActive || supineCtrl.ActiveMotionIndex != mIdx
                                || pGo == null || !pGo.activeSelf || plugGo == null || !plugGo.activeSelf)
                                activeOk = false;
                            if (gpz.LastDentActive) dentOk++;

                            float hz = supineCtrl.LastHipsWorldPos.z;
                            if (hz < minHipsZ) minHipsZ = hz;
                            if (hz > maxHipsZ) maxHipsZ = hz;

                            float ks = Mathf.Max(
                                Vector3.Distance(supineCtrl.LastLKneeWorldPos, refLKnee) * 1000f,
                                Vector3.Distance(supineCtrl.LastRKneeWorldPos, refRKnee) * 1000f);
                            float ts = Mathf.Max(
                                Vector3.Distance(supineCtrl.LastLToesWorldPos, refLToes) * 1000f,
                                Vector3.Distance(supineCtrl.LastRToesWorldPos, refRToes) * 1000f);
                            if (ks > maxKneeSlideMm) maxKneeSlideMm = ks;
                            if (ts > maxToeSlideMm) maxToeSlideMm = ts;

                            float hd = Vector3.Distance(supineCtrl.LastHeadWorldPos, refVariantHeadPos) * 1000f;
                            float hr = Quaternion.Angle(supineCtrl.LastHeadWorldRot, refVariantHeadRot);
                            if (hd > maxHeadDriftMm) maxHeadDriftMm = hd;
                            if (hr > maxHeadRotDriftDeg) maxHeadRotDriftDeg = hr;
                        }

                        // Dynamic parent Transform move + rotate test
                        Vector3 savedPos = charGo.transform.position;
                        Quaternion savedRot = charGo.transform.rotation;
                        Vector3 relPartnerBefore = Quaternion.Inverse(savedRot) * (supineCtrl.LastPartnerWorldPos - savedPos);
                        Vector3 relPlugBefore = Quaternion.Inverse(savedRot) * (supineCtrl.LastPlugBaseWorld - savedPos);
                        Vector3 movedPos = savedPos + new Vector3(1.20f, 0.35f, -0.80f);
                        Quaternion movedRot = Quaternion.Euler(0f, 45f, 0f) * savedRot;
                        charGo.transform.SetPositionAndRotation(movedPos, movedRot);
                        supineCtrl.StepPreSoftBody();
                        Vector3 expectedPartnerW = movedPos + movedRot * relPartnerBefore;
                        Vector3 expectedPlugW = movedPos + movedRot * relPlugBefore;
                        float parentErrMm = Mathf.Max(
                            Vector3.Distance(supineCtrl.LastPartnerWorldPos, expectedPartnerW),
                            Vector3.Distance(supineCtrl.LastPlugBaseWorld, expectedPlugW)) * 1000f;
                        charGo.transform.SetPositionAndRotation(savedPos, savedRot);
                        supineCtrl.StepPreSoftBody();

                        // Instant showPartnerMeshInPlayMode toggle (Renderer.enabled only; GameObject stays active for eye POV)
                        supineCtrl.SetShowPartnerMeshInPlayMode(false);
                        bool hiddenOk = pGo != null && pGo.activeSelf && ArePartnerRenderersInState(pGo, false) && plugGo != null && plugGo.activeSelf;
                        supineCtrl.SetShowPartnerMeshInPlayMode(true);
                        bool shownOk = pGo != null && pGo.activeSelf && ArePartnerRenderersInState(pGo, true);
                        bool toggleOk = hiddenOk && shownOk;

                        float hipsZSpanMm = (maxHipsZ - minHipsZ) * 1000f;
                        bool matOk = pMatsTotal > 0 && pMatsWithTex == pMatsTotal && pErrShaders == 0 && bone4Ok;
                        bool floorOk = floorMinY >= -0.008f && floorMinY <= 0.012f;
                        bool motionOk = (mIdx < 2)
                            ? (maxKneeSlideMm <= 0.10f && maxToeSlideMm <= 0.10f && maxHeadDriftMm <= 1.0f)
                            : (hipsZSpanMm >= 30.0f && maxKneeSlideMm <= 1.0f && maxToeSlideMm <= 1.0f
                                && maxHeadDriftMm <= 2.5f && maxHeadRotDriftDeg <= 0.5f
                                && rtMaxFingerSkinMinMm <= 4.5f
                                && rtMinThumbSignedMm >= -0.4f
                                && rtMinAllFingersSignedMm >= -0.4f
                                && rtMinPalmSignedMm >= -0.4f);
                        bool pass = activeOk && matOk && floorOk && dentOk == 90 && motionOk
                            && parentErrMm <= 0.10f && toggleOk;
                        totalChecked++;
                        if (pass) totalPass++;

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_RUNTIME_DIAG[v{0} m{1}]: Pass={2} Active={3} Mats={4}/{5} ErrSh={6} Bone4={7} FloorMinY={8:F2}mm Dent={9}/90 HipsZSpan={10:F1}mm HeadDrift={18:F2}mm/{19:F2}deg KneeSlide={11:F2}mm ToeSlide={12:F2}mm FngSkin={20:F1}mm TipSkin={21:F1}mm ThmMinSd={22:+0.0;-0.0}mm FngMinSd={23:+0.0;-0.0}mm PalmMinSd={24:+0.0;-0.0}mm ParentErr={13:F3}mm Toggle={14} PlugBase=({15:F3},{16:F3},{17:F3})",
                            vIdx, mIdx, pass, activeOk, pMatsWithTex, pMatsTotal, pErrShaders, bone4Ok,
                            floorMinY * 1000f, dentOk, hipsZSpanMm, maxKneeSlideMm, maxToeSlideMm, parentErrMm, toggleOk,
                            supineCtrl.LastPlugBaseWorld.x, supineCtrl.LastPlugBaseWorld.y, supineCtrl.LastPlugBaseWorld.z,
                            maxHeadDriftMm, maxHeadRotDriftDeg,
                            rtMaxFingerSkinMinMm, rtMaxTipSkinMinMm,
                            rtMinThumbSignedMm < 900f ? rtMinThumbSignedMm : 0f,
                            rtMinAllFingersSignedMm < 900f ? rtMinAllFingersSignedMm : 0f,
                            rtMinPalmSignedMm < 900f ? rtMinPalmSignedMm : 0f));
                    }

                    // Clean exit verification: transition to Kneel (PostureMode=0, MotionIndex=0)
                    anim.SetInteger("PostureMode", 0);
                    anim.SetInteger("MotionIndex", 0);
                    for (int w = 0; w < 20; w++)
                    {
                        anim.Update(dt);
                        supineCtrl.StepPreSoftBody();
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }

                    bool supineInactive = !supineCtrl.SupineStraddleActive && supineCtrl.ActivePartnerInstance == null && supineCtrl.ActivePlugRoot == null;
                    var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                    if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(true);
                    supineCtrl.ForceClearSupineStraddleStates(true);
                    bool gpzClean = gpz.worldPlugTransform == origPlugTf
                        && gpz.enableSoftPlugTilt == origSoftTilt;
                    bool exitClean = supineInactive && gpzClean;
                    if (exitClean) exitCleanCount++;

                    Debug.Log($"SUPINE_RUNTIME_EXIT[v{vIdx}]: Clean={exitClean} Active={supineCtrl.SupineStraddleActive} PlugRestored={gpz.worldPlugTransform == origPlugTf}");
                    if (!exitClean) throw new InvalidOperationException($"Residual SupineStraddle state after exit on variant {vIdx}.");
                }

                bool allOk = (totalPass == totalChecked) && (totalChecked == 9) && (exitCleanCount == 3);
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"" + (allOk ? "ok" : "fail") + "\""
                    + ",\"checked_pairs\":" + totalChecked
                    + ",\"passed_pairs\":" + totalPass
                    + ",\"exit_clean_variants\":" + exitCleanCount + "}");
                exitCode = allOk ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_RUNTIME_VERIFY_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// Records a 2x2 multi-view H.264 preview MP4 driven strictly by the production
        /// SupineStraddlePartnerController + CharacterMotionController (PostureMode=3, MotionIndex=0..2)
        /// for one body variant (0=Cow100, 1=Cow0, 2=PlusXL), playing all 3 Supine motions sequentially.
        /// </summary>
        public static void RecordSupineRuntimePreviewBatch()
        {
            int exitCode = 1;
            var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();
            var springBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType origType)>();
            var smrBackups = new List<(SkinnedMeshRenderer smr, SkinQuality origQual, bool origOffscreen, bool origRecalc)>();
            SupineStraddlePartnerController supineCtrlRef = null;
            GameObject camGo = null;
            GameObject visualPlugCapsule = null;
            Material plugMat = null;
            RenderTexture rt = null;
            Texture2D panelTex = null;
            Texture2D combined = null;
            string tempFramesDir = null;

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required for RecordSupineRuntimePreviewBatch. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                int vIdx = Mathf.Clamp(int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture), 0, 2);
                int framesPerMotion = Mathf.Clamp(int.Parse(GetArg(args, "-framesPerMotion", "60"), CultureInfo.InvariantCulture), 30, 120);
                int fps = Mathf.Clamp(int.Parse(GetArg(args, "-videoFps", "30"), CultureInfo.InvariantCulture), 15, 60);
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                string vTag = vIdx == 0 ? "cow100" : (vIdx == 1 ? "cow0" : "plusxl");
                string outMp4Arg = GetArg(args, "-outputMp4", $"work_unity/previews/supine_runtime_{vTag}_v01.mp4");
                string outMp4Path = Path.IsPathRooted(outMp4Arg) ? outMp4Arg : Path.GetFullPath(Path.Combine(projectRoot, outMp4Arg));
                string ffmpegExe = GetArg(args, "-ffmpegPath", @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe");
                if (!File.Exists(ffmpegExe)) throw new FileNotFoundException($"Missing ffmpeg: {ffmpegExe}");

                var ac = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                if (ac == null) throw new FileNotFoundException($"Missing controller: {controllerPath}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null || harness.variantInstances == null || vIdx >= harness.variantInstances.Length)
                    throw new InvalidOperationException($"SoftBodyTestHarness or variant {vIdx} missing.");

                harness.PrepareDeterministicDemo();
                harness.SelectVariant(vIdx);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                GameObject charGo = harness.variantInstances[vIdx];
                SoftBodyContactSource.ClearAllRegistered();

                var anim = charGo.GetComponentInChildren<Animator>(true);
                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                supineCtrlRef = supineCtrl;
                if (supineCtrl == null || !supineCtrl.isCalibrated)
                    throw new InvalidOperationException($"SupineStraddlePartnerController uncalibrated on variant {vIdx}.");

                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                for (int i = 0; i < springBones.Length; i++)
                {
                    springBackups.Add((springBones[i], springBones[i].m_updateType));
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }

                anim.runtimeAnimatorController = ac;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                anim.enabled = true;
                anim.Rebind();
                anim.SetFloat("MotionSpeed", 1.0f);
                supineCtrl.CacheReferences();

                float dt = 1f / fps;
                anim.SetInteger("PostureMode", 3);
                anim.SetInteger("MotionIndex", 0);
                for (int w = 0; w < 24; w++)
                {
                    anim.Update(dt);
                    supineCtrl.StepPreSoftBody();
                    rig.StepHandFit(dt);
                    foreach (var sp in springBones) sp.ManualUpdate(dt);
                    ctrl.StepSoftBody(dt);
                    gpz.ApplyGPZContactsToRenderer();
                }

                GameObject pGo = supineCtrl.ActivePartnerInstance;
                GameObject plugGo = supineCtrl.ActivePlugRoot;
                if (pGo == null || plugGo == null)
                    throw new InvalidOperationException("SupineStraddlePartnerController failed to spawn partner/plug.");

                // Swap transparent lilToon to Opaque for batchmode GPU stability (RTX 50-series)
                var allSmrs = new List<SkinnedMeshRenderer>();
                allSmrs.AddRange(charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                allSmrs.AddRange(pGo.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                var seenMats = new HashSet<Material>();
                Shader opaqueLil = Shader.Find("lilToon");
                foreach (var smr in allSmrs)
                {
                    if (smr == null) continue;
                    smrBackups.Add((smr, smr.quality, smr.updateWhenOffscreen, smr.forceMatrixRecalculationPerRender));
                    smr.quality = SkinQuality.Bone4;
                    smr.updateWhenOffscreen = true;
                    smr.forceMatrixRecalculationPerRender = true;
                    foreach (var mat in smr.sharedMaterials)
                    {
                        if (mat == null || !seenMats.Add(mat) || mat.shader == null) continue;
                        if (opaqueLil != null && mat.shader.name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            swappedMats.Add((mat, mat.shader, mat.renderQueue));
                            mat.shader = opaqueLil;
                            mat.renderQueue = 2000;
                        }
                    }
                }

                // Visual plug capsule parented to live runtime plugRoot
                float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
                float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
                visualPlugCapsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                visualPlugCapsule.name = "__SupineRuntimePreviewPlug";
                UnityEngine.Object.DestroyImmediate(visualPlugCapsule.GetComponent<Collider>());
                visualPlugCapsule.transform.SetParent(plugGo.transform, false);
                visualPlugCapsule.transform.localPosition = new Vector3(0f, 0f, plugLen * 0.5f);
                visualPlugCapsule.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                visualPlugCapsule.transform.localScale = new Vector3(plugRad * 2f, plugLen * 0.5f, plugRad * 2f);
                plugMat = new Material(Shader.Find("Standard")) { hideFlags = HideFlags.HideAndDontSave };
                plugMat.color = new Color(0.92f, 0.72f, 0.64f, 1.0f);
                plugMat.SetFloat("_Glossiness", 0.35f);
                visualPlugCapsule.GetComponent<Renderer>().sharedMaterial = plugMat;

                camGo = new GameObject("__SupineRuntimePreviewCam");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.13f, 0.14f, 0.17f, 1f);
                cam.fieldOfView = 34f;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 30f;

                int outW = panelW * 2;
                int outH = panelH * 2 + headerH;
                rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                rt.Create();
                cam.targetTexture = rt;
                panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                combined = new Texture2D(outW, outH, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };

                // Staggered GPU warmup (RTX 50-series TDR guard)
                foreach (var s in allSmrs) if (s != null) s.enabled = false;
                cam.transform.position = new Vector3(1.1f, 0.75f, 0.5f);
                cam.transform.LookAt(new Vector3(0f, 0.25f, 0f), Vector3.up);
                cam.Render();
                RenderTexture.active = rt;
                panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false);
                RenderTexture.active = null;
                GL.Flush();
                foreach (var s in allSmrs)
                {
                    if (s == null) continue;
                    s.enabled = true;
                    cam.Render();
                    RenderTexture.active = rt;
                    panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false);
                    RenderTexture.active = null;
                    GL.Flush();
                }

                string outDir = Path.GetDirectoryName(outMp4Path);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
                tempFramesDir = Path.Combine(Path.GetTempPath(), $"supine_rt_{vTag}_{Guid.NewGuid():N}");
                Directory.CreateDirectory(tempFramesDir);

                Vector3 rootW = charGo.transform.position;
                Vector3 tgtSide = rootW + new Vector3(0f, 0.28f, -0.02f);
                Vector3 tgtClose = rootW + new Vector3(0f, 0.24f, -0.04f);

                void RenderPanel(int px, int py, Vector3 target, float azDeg, float elDeg, float dist)
                {
                    float azR = azDeg * Mathf.Deg2Rad;
                    float elR = elDeg * Mathf.Deg2Rad;
                    Vector3 dir = new Vector3(Mathf.Sin(azR) * Mathf.Cos(elR), Mathf.Sin(elR), Mathf.Cos(azR) * Mathf.Cos(elR));
                    cam.transform.position = target + dir * dist;
                    cam.transform.LookAt(target, Vector3.up);
                    cam.Render();
                    RenderTexture.active = rt;
                    panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false);
                    panelTex.Apply(false);
                    RenderTexture.active = null;
                    GL.Flush();
                    combined.SetPixels(px, py, panelW, panelH, panelTex.GetPixels());
                }

                Color[] headerPixels = new Color[outW * headerH];
                Color barCol = new Color(0.11f, 0.12f, 0.15f, 1f);
                for (int i = 0; i < headerPixels.Length; i++) headerPixels[i] = barCol;

                string[] motionLabels = new[] { "04-0 Alt01", "04-1 Motion03", "04-2 PartnerGrabThrust" };
                int globalFrame = 0;
                int dentFrames = 0;

                for (int mIdx = 0; mIdx < 3; mIdx++)
                {
                    anim.SetInteger("PostureMode", 3);
                    anim.SetInteger("MotionIndex", mIdx);
                    for (int w = 0; w < 24; w++)
                    {
                        anim.Update(dt);
                        supineCtrl.StepPreSoftBody();
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }

                    for (int f = 0; f < framesPerMotion; f++)
                    {
                        anim.Update(dt);
                        supineCtrl.StepPreSoftBody();
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                        if (gpz.LastDentActive) dentFrames++;

                        // 2x2 tiles: Top-Left=Right Side, Top-Right=Front-3/4, Bottom-Left=Right Head-Side Close, Bottom-Right=Left Head-Side High-3/4 Close
                        RenderPanel(0, panelH, tgtSide, 90f, 18f, 1.38f);
                        RenderPanel(panelW, panelH, tgtSide, 42f, 24f, 1.38f);
                        RenderPanel(0, 0, tgtClose, -135f, 24f, 0.92f);
                        RenderPanel(panelW, 0, tgtClose, 145f, 34f, 0.85f);

                        combined.SetPixels(0, panelH * 2, outW, headerH, headerPixels);
                        LipsyncPipelineTool.DrawPixelTextTopDown(
                            combined, 10, 11, 2,
                            $"SUPINE RUNTIME ({vTag.ToUpperInvariant()}) | {motionLabels[mIdx]} | F{f + 1:D2}/{framesPerMotion:D2}",
                            new Color32(255, 240, 160, 255));
                        combined.Apply(false);

                        File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{globalFrame:D4}.png"), combined.EncodeToPNG());
                        globalFrame++;
                    }
                }

                string ffArgs = $"-y -framerate {fps} -i \"{Path.Combine(tempFramesDir, "frame_%04d.png")}\" -c:v libx264 -pix_fmt yuv420p -crf 20 -movflags +faststart \"{outMp4Path}\"";
                var psi = new ProcessStartInfo(ffmpegExe, ffArgs)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var proc = Process.Start(psi))
                {
                    string ffErr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();
                    if (proc.ExitCode != 0)
                        throw new InvalidOperationException($"ffmpeg failed (exit={proc.ExitCode}): {ffErr}");
                }

                long bytes = new FileInfo(outMp4Path).Length;
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"ok\",\"variant\":\"" + vTag + "\""
                    + ",\"frames\":" + globalFrame
                    + ",\"fps\":" + fps
                    + ",\"duration_sec\":" + ((float)globalFrame / fps).ToString("F2", CultureInfo.InvariantCulture)
                    + ",\"dent_frames\":" + dentFrames
                    + ",\"file_size_bytes\":" + bytes
                    + ",\"output_mp4\":\"" + outMp4Path.Replace("\\", "/") + "\"}");
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_RUNTIME_PREVIEW_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (supineCtrlRef != null) supineCtrlRef.ForceClearSupineStraddleStates(true);
                foreach (var sb in springBackups)
                {
                    if (sb.sp != null) sb.sp.m_updateType = sb.origType;
                }
                foreach (var smrB in smrBackups)
                {
                    if (smrB.smr != null)
                    {
                        smrB.smr.quality = smrB.origQual;
                        smrB.smr.updateWhenOffscreen = smrB.origOffscreen;
                        smrB.smr.forceMatrixRecalculationPerRender = smrB.origRecalc;
                    }
                }
                foreach (var sw in swappedMats)
                {
                    if (sw.mat != null) { sw.mat.shader = sw.origSh; sw.mat.renderQueue = sw.origQ; }
                }
                if (visualPlugCapsule != null) UnityEngine.Object.DestroyImmediate(visualPlugCapsule);
                if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                if (!string.IsNullOrEmpty(tempFramesDir) && Directory.Exists(tempFramesDir))
                {
                    try { Directory.Delete(tempFramesDir, true); } catch { }
                }
            }
            EditorApplication.Exit(exitCode);
        }

        private static bool ArePartnerRenderersInState(GameObject go, bool expectedEnabled)
        {
            if (go == null) return false;
            var rds = go.GetComponentsInChildren<Renderer>(true);
            if (rds == null || rds.Length == 0) return false;
            for (int i = 0; i < rds.Length; i++)
            {
                if (rds[i] != null && rds[i].enabled != expectedEnabled)
                    return false;
            }
            return true;
        }

        private static Transform[] CachePartnerFullBones(Animator pAnim)
        {
            var arr = new Transform[SupineStraddlePartnerController.FullBoneOrder.Length];
            if (pAnim == null) return arr;
            for (int i = 0; i < arr.Length; i++)
                arr[i] = pAnim.GetBoneTransform(SupineStraddlePartnerController.FullBoneOrder[i]);
            return arr;
        }

        private static SupineStraddleSampleFrame CapturePartnerFrame(
            GameObject partnerGo, Transform[] pBones,
            Vector3 baseOrigW, Quaternion invBaseRotW,
            Vector3 plugBaseW, Vector3 plugAxisW, Quaternion plugRotW)
        {
            var rots = new Quaternion[pBones.Length];
            for (int i = 0; i < pBones.Length; i++)
                rots[i] = pBones[i] != null ? pBones[i].localRotation : Quaternion.identity;

            return new SupineStraddleSampleFrame
            {
                partnerRootLocalPos = invBaseRotW * (partnerGo.transform.position - baseOrigW),
                partnerRootLocalRot = invBaseRotW * partnerGo.transform.rotation,
                hipsLocalPos = pBones[0] != null ? pBones[0].localPosition : Vector3.zero,
                boneLocalRots = rots,
                plugBaseLocal = invBaseRotW * (plugBaseW - baseOrigW),
                plugAxisLocal = (invBaseRotW * plugAxisW).normalized,
                plugRotLocal = invBaseRotW * plugRotW
            };
        }

        private static SupineStraddleSampleFrame CloneFrame(SupineStraddleSampleFrame src)
        {
            return new SupineStraddleSampleFrame
            {
                partnerRootLocalPos = src.partnerRootLocalPos,
                partnerRootLocalRot = src.partnerRootLocalRot,
                hipsLocalPos = src.hipsLocalPos,
                boneLocalRots = src.boneLocalRots != null ? (Quaternion[])src.boneLocalRots.Clone() : Array.Empty<Quaternion>(),
                plugBaseLocal = src.plugBaseLocal,
                plugAxisLocal = src.plugAxisLocal,
                plugRotLocal = src.plugRotLocal
            };
        }

        private static void AuditPartnerMaterials(SkinnedMeshRenderer[] smrs, out int withTex, out int total, out int errShaders)
        {
            withTex = 0; total = 0; errShaders = 0;
            if (smrs == null) return;
            var seen = new HashSet<Material>();
            foreach (var smr in smrs)
            {
                if (smr == null) continue;
                foreach (var m in smr.sharedMaterials)
                {
                    if (m == null || !seen.Add(m)) continue;
                    total++;
                    if (m.shader == null || m.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0) errShaders++;
                    if ((m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)
                        || (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null))
                        withTex++;
                }
            }
        }

        private static void MeasureSupineSternumAndBreastWrap(
            Animator millAnim, SkinnedMeshRenderer millBodySmr, SoftBodyBreastController sb, Mesh tmpBake,
            float zMin, float zMax, float plugCenterY,
            out float sternumTopY, out float breastTopY, out float cleavageGapMm)
        {
            sternumTopY = 0.140f;
            breastTopY = 0.220f;
            cleavageGapMm = 0f;
            if (millBodySmr == null || millBodySmr.sharedMesh == null || sb == null || sb.breastLeft == null || sb.breastRight == null)
                return;

            var bones = millBodySmr.bones;
            var bws = millBodySmr.sharedMesh.boneWeights;
            var lTree = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
            var rTree = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
            var armTree = new HashSet<Transform>();
            if (millAnim != null)
            {
                Transform lSh = millAnim.GetBoneTransform(HumanBodyBones.LeftShoulder) ?? millAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform rSh = millAnim.GetBoneTransform(HumanBodyBones.RightShoulder) ?? millAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                if (lSh != null) foreach (var t in lSh.GetComponentsInChildren<Transform>(true)) armTree.Add(t);
                if (rSh != null) foreach (var t in rSh.GetComponentsInChildren<Transform>(true)) armTree.Add(t);
            }
            var bLSet = new HashSet<int>();
            var bRSet = new HashSet<int>();
            var armSet = new HashSet<int>();
            for (int bi = 0; bi < bones.Length; bi++)
            {
                if (bones[bi] == null) continue;
                if (lTree.Contains(bones[bi])) bLSet.Add(bi);
                if (rTree.Contains(bones[bi])) bRSet.Add(bi);
                if (armTree.Contains(bones[bi])) armSet.Add(bi);
            }

            millBodySmr.BakeMesh(tmpBake, true);
            var vv = tmpBake.vertices;
            var l2w = millBodySmr.transform.localToWorldMatrix;

            float maxSternum = 0f;
            float maxBreast = 0f;
            float maxNegX = -99f;
            float minPosX = 99f;
            bool millLeftPosX = sb.breastLeft.position.x > sb.breastRight.position.x;

            for (int vi = 0; vi < vv.Length && vi < bws.Length; vi++)
            {
                var bw = bws[vi];
                float wArm = (armSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (armSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                           + (armSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (armSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                if (wArm >= 0.30f) continue;

                float wL = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                         + (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                float wR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                         + (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                if (wp.z < zMin || wp.z > zMax) continue;

                if (wL + wR < 0.20f)
                {
                    // Non-breast supine sternum / chest wall / belly under plug corridor
                    if (Mathf.Abs(wp.x) <= 0.045f && wp.y > maxSternum)
                        maxSternum = wp.y;
                }
                else if (wL >= 0.40f || wR >= 0.40f)
                {
                    if (wp.y > maxBreast) maxBreast = wp.y;
                    if (Mathf.Abs(wp.y - plugCenterY) <= 0.035f)
                    {
                        bool isPosSide = (wL >= wR) ? millLeftPosX : !millLeftPosX;
                        if (isPosSide) { if (wp.x < minPosX) minPosX = wp.x; }
                        else { if (wp.x > maxNegX) maxNegX = wp.x; }
                    }
                }
            }
            if (maxSternum > 0.05f) sternumTopY = maxSternum;
            if (maxBreast > 0.05f) breastTopY = maxBreast;
            if (minPosX < 50f && maxNegX > -50f) cleavageGapMm = Mathf.Max(0f, (minPosX - maxNegX) * 1000f);
        }

        private static void MeasureSupineWaistBreastGap(
            Animator millAnim, SkinnedMeshRenderer millBodySmr, SoftBodyBreastController sb,
            Animator partnerAnim, SkinnedMeshRenderer[] partnerSmrs, Mesh tmpBake, float plugTipZ,
            out float breastMinZ, out float breastMaxZ, out float partnerWaistMinZ,
            out float millNeckZ, out float gapMm, out float tipToNeckMm, out float waistBreastPenMm)
        {
            breastMinZ = 0f; breastMaxZ = 0f; partnerWaistMinZ = 0f; millNeckZ = -0.25f; gapMm = 0f; tipToNeckMm = 0f; waistBreastPenMm = 0f;
            if (millAnim != null)
            {
                Transform neckT = millAnim.GetBoneTransform(HumanBodyBones.Neck) ?? millAnim.GetBoneTransform(HumanBodyBones.Head);
                if (neckT != null) millNeckZ = neckT.position.z;
            }
            var breastVerts = new List<Vector3>(512);
            if (millBodySmr != null && millBodySmr.sharedMesh != null && sb != null && sb.breastLeft != null && sb.breastRight != null)
            {
                var bones = millBodySmr.bones;
                var bws = millBodySmr.sharedMesh.boneWeights;
                var bSet = new HashSet<int>();
                var bTree = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                foreach (var t in sb.breastRight.GetComponentsInChildren<Transform>(true)) bTree.Add(t);
                for (int bi = 0; bi < bones.Length; bi++)
                    if (bones[bi] != null && bTree.Contains(bones[bi])) bSet.Add(bi);
                millBodySmr.BakeMesh(tmpBake, true);
                var vv = tmpBake.vertices;
                var l2w = millBodySmr.transform.localToWorldMatrix;
                float bMn = float.MaxValue, bMx = float.MinValue;
                for (int vi = 0; vi < vv.Length && vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wB = (bSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                             + (bSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wB < 0.40f) continue;
                    Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                    breastVerts.Add(wp);
                    if (wp.z < bMn) bMn = wp.z;
                    if (wp.z > bMx) bMx = wp.z;
                }
                if (bMn < 1e5f) { breastMinZ = bMn; breastMaxZ = bMx; }
            }
            var pArmTree = new HashSet<Transform>();
            if (partnerAnim != null)
            {
                Transform lSh = partnerAnim.GetBoneTransform(HumanBodyBones.LeftShoulder) ?? partnerAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform rSh = partnerAnim.GetBoneTransform(HumanBodyBones.RightShoulder) ?? partnerAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                if (lSh != null) foreach (var t in lSh.GetComponentsInChildren<Transform>(true)) pArmTree.Add(t);
                if (rSh != null) foreach (var t in rSh.GetComponentsInChildren<Transform>(true)) pArmTree.Add(t);
            }
            if (partnerSmrs != null)
            {
                float pMn = float.MaxValue;
                float maxOverlapZ = 0f;
                const float xyRadSq = 0.020f * 0.020f;
                foreach (var smr in partnerSmrs)
                {
                    if (smr == null || smr.sharedMesh == null) continue;
                    var pBones = smr.bones;
                    var pBws = smr.sharedMesh.boneWeights;
                    var pArmSet = new HashSet<int>();
                    for (int bi = 0; bi < pBones.Length; bi++)
                        if (pBones[bi] != null && pArmTree.Contains(pBones[bi])) pArmSet.Add(bi);
                    smr.BakeMesh(tmpBake, true);
                    var vv = tmpBake.vertices;
                    var l2w = smr.transform.localToWorldMatrix;
                    for (int vi = 0; vi < vv.Length && vi < pBws.Length; vi++)
                    {
                        var bw = pBws[vi];
                        float wArm = (pArmSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (pArmSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                   + (pArmSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (pArmSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wArm >= 0.25f) continue;
                        Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                        if (Mathf.Abs(wp.x) <= 0.14f && wp.y >= 0.12f && wp.y <= 0.34f)
                        {
                            if (wp.z < pMn) pMn = wp.z;
                            for (int bi = 0; bi < breastVerts.Count; bi++)
                            {
                                Vector3 bv = breastVerts[bi];
                                float dx = wp.x - bv.x;
                                float dy = wp.y - bv.y;
                                if (dx * dx + dy * dy <= xyRadSq)
                                {
                                    float ov = bv.z - wp.z; // >0 means partner waist skin passed headward past breast back surface at same (x,y)!
                                    if (ov > maxOverlapZ) maxOverlapZ = ov;
                                }
                            }
                        }
                    }
                }
                if (pMn < 1e5f) partnerWaistMinZ = pMn;
                waistBreastPenMm = maxOverlapZ * 1000f;
            }
            gapMm = (partnerWaistMinZ - breastMaxZ) * 1000f;
            tipToNeckMm = (plugTipZ - millNeckZ) * 1000f;
        }

        private static float MeasurePartnerMinY(SkinnedMeshRenderer[] smrs, Mesh tmpBake)
        {
            float minY = float.MaxValue;
            if (smrs == null || tmpBake == null) return 999f;
            foreach (var smr in smrs)
            {
                if (smr == null) continue;
                smr.BakeMesh(tmpBake, true);
                var verts = tmpBake.vertices;
                Matrix4x4 l2w = smr.transform.localToWorldMatrix;
                for (int i = 0; i < verts.Length; i++)
                {
                    float y = l2w.MultiplyPoint3x4(verts[i]).y;
                    if (y < minY) minY = y;
                }
            }
            return minY;
        }
        /// <summary>
        /// Captures a 2x2 comparison PNG driven strictly by production SupineStraddlePartnerController
        /// for one body variant (default 0=Cow100), overlaying a cyan 30-deg gaze ray, yellow vertical floor plumb line,
        /// and green Head anchor sphere so the slouched back ("猫背"), 30-deg forward-from-floor sightline,
        /// and 0.0mm common fixed Head position across 04-0 / 04-1 / 04-2 (mid &amp; peak thrust) can be verified at a glance.
        /// </summary>
        public static void CaptureSupineSlouchPreviewImageBatch()
        {
            int exitCode = 1;
            var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();
            var springBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType origType)>();
            var smrBackups = new List<(SkinnedMeshRenderer smr, SkinQuality origQual, bool origOffscreen, bool origRecalc)>();
            SupineStraddlePartnerController supineCtrlRef = null;
            var tmpObjs = new List<UnityEngine.Object>();
            RenderTexture rt = null;
            Texture2D panelTex = null;
            Texture2D combined = null;

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required for CaptureSupineSlouchPreviewImageBatch. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                int vIdx = Mathf.Clamp(int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture), 0, 2);
                float gazeForwardFromFloorDeg = float.Parse(GetArg(args, "-gazeForwardFromFloorDeg", "30.0"), CultureInfo.InvariantCulture);
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                string vTag = vIdx == 0 ? "cow100" : (vIdx == 1 ? "cow0" : "plusxl");
                string outPngArg = GetArg(args, "-outputPng", $"work_unity/previews/supine_slouch_{vTag}_v01.png");
                string outPngPath = Path.IsPathRooted(outPngArg) ? outPngArg : Path.GetFullPath(Path.Combine(projectRoot, outPngArg));

                var ac = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                if (ac == null) throw new FileNotFoundException($"Missing controller: {controllerPath}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null || harness.variantInstances == null || vIdx >= harness.variantInstances.Length)
                    throw new InvalidOperationException($"SoftBodyTestHarness or variant {vIdx} missing.");

                harness.PrepareDeterministicDemo();
                harness.SelectVariant(vIdx);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                GameObject charGo = harness.variantInstances[vIdx];
                SoftBodyContactSource.ClearAllRegistered();

                var anim = charGo.GetComponentInChildren<Animator>(true);
                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var supineCtrl = charGo.GetComponent<SupineStraddlePartnerController>();
                supineCtrlRef = supineCtrl;
                if (supineCtrl == null || !supineCtrl.isCalibrated)
                    throw new InvalidOperationException($"SupineStraddlePartnerController uncalibrated on variant {vIdx}.");

                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                for (int i = 0; i < springBones.Length; i++)
                {
                    springBackups.Add((springBones[i], springBones[i].m_updateType));
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }

                anim.runtimeAnimatorController = ac;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                anim.enabled = true;
                anim.Rebind();
                anim.SetFloat("MotionSpeed", 1.0f);
                supineCtrl.CacheReferences();

                float dt = 1f / 30f;
                void StepState(int mIdx, int steps)
                {
                    anim.SetInteger("PostureMode", 3);
                    anim.SetInteger("MotionIndex", mIdx);
                    for (int i = 0; i < steps; i++)
                    {
                        anim.Update(dt);
                        supineCtrl.StepPreSoftBody();
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }
                }

                StepState(0, 26);
                GameObject pGo = supineCtrl.ActivePartnerInstance;
                GameObject plugGo = supineCtrl.ActivePlugRoot;
                if (pGo == null || plugGo == null)
                    throw new InvalidOperationException("SupineStraddlePartnerController failed to spawn partner/plug.");

                var allSmrs = new List<SkinnedMeshRenderer>();
                allSmrs.AddRange(charGo.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                allSmrs.AddRange(pGo.GetComponentsInChildren<SkinnedMeshRenderer>(true));
                var seenMats = new HashSet<Material>();
                Shader opaqueLil = Shader.Find("lilToon");
                foreach (var smr in allSmrs)
                {
                    if (smr == null) continue;
                    smrBackups.Add((smr, smr.quality, smr.updateWhenOffscreen, smr.forceMatrixRecalculationPerRender));
                    smr.quality = SkinQuality.Bone4;
                    smr.updateWhenOffscreen = true;
                    smr.forceMatrixRecalculationPerRender = true;
                    foreach (var mat in smr.sharedMaterials)
                    {
                        if (mat == null || !seenMats.Add(mat) || mat.shader == null) continue;
                        if (opaqueLil != null && mat.shader.name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            swappedMats.Add((mat, mat.shader, mat.renderQueue));
                            mat.shader = opaqueLil;
                            mat.renderQueue = 2000;
                        }
                    }
                }

                // Visual plug capsule
                float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
                float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
                var plugCap = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                UnityEngine.Object.DestroyImmediate(plugCap.GetComponent<Collider>());
                plugCap.transform.SetParent(plugGo.transform, false);
                plugCap.transform.localPosition = new Vector3(0f, 0f, plugLen * 0.5f);
                plugCap.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                plugCap.transform.localScale = new Vector3(plugRad * 2f, plugLen * 0.5f, plugRad * 2f);
                var plugMat = new Material(Shader.Find("Standard")) { hideFlags = HideFlags.HideAndDontSave, color = new Color(0.92f, 0.72f, 0.64f, 1f) };
                plugCap.GetComponent<Renderer>().sharedMaterial = plugMat;
                tmpObjs.Add(plugCap); tmpObjs.Add(plugMat);

                // Fixed Head anchor visual markers (green sphere + yellow plumb line to floor + cyan 30-deg gaze ray)
                Vector3 headW = supineCtrl.LastHeadWorldPos;
                float gRad = gazeForwardFromFloorDeg * Mathf.Deg2Rad;
                Vector3 gazeDirW = new Vector3(0f, -Mathf.Cos(gRad), -Mathf.Sin(gRad)).normalized;

                GameObject CreateMarkerRod(Vector3 a, Vector3 b, float radius, Color col)
                {
                    var rod = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    UnityEngine.Object.DestroyImmediate(rod.GetComponent<Collider>());
                    Vector3 d = b - a;
                    float len = Mathf.Max(1e-4f, d.magnitude);
                    rod.transform.position = 0.5f * (a + b);
                    rod.transform.rotation = Quaternion.FromToRotation(Vector3.up, d / len);
                    rod.transform.localScale = new Vector3(radius * 2f, len * 0.5f, radius * 2f);
                    var mat = new Material(Shader.Find("Unlit/Color")) { hideFlags = HideFlags.HideAndDontSave, color = col };
                    rod.GetComponent<Renderer>().sharedMaterial = mat;
                    tmpObjs.Add(rod); tmpObjs.Add(mat);
                    return rod;
                }

                var headSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                UnityEngine.Object.DestroyImmediate(headSphere.GetComponent<Collider>());
                headSphere.transform.position = headW;
                headSphere.transform.localScale = Vector3.one * 0.045f;
                var greenMat = new Material(Shader.Find("Unlit/Color")) { hideFlags = HideFlags.HideAndDontSave, color = new Color(0.15f, 0.95f, 0.35f, 1f) };
                headSphere.GetComponent<Renderer>().sharedMaterial = greenMat;
                tmpObjs.Add(headSphere); tmpObjs.Add(greenMat);

                // Yellow vertical plumb line (0 deg from floor normal)
                CreateMarkerRod(headW, new Vector3(headW.x, 0.0f, headW.z), 0.0045f, new Color(0.98f, 0.88f, 0.20f, 1f));
                // Cyan gaze ray (30 deg forward from vertical toward Milltina!)
                float tFloor = Mathf.Abs(gazeDirW.y) > 1e-4f ? (headW.y / -gazeDirW.y) : 1.0f;
                CreateMarkerRod(headW, headW + gazeDirW * tFloor, 0.0060f, new Color(0.15f, 0.92f, 1.00f, 1f));

                var camGo = new GameObject("__SupineSlouchPreviewCam");
                tmpObjs.Add(camGo);
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.13f, 0.14f, 0.17f, 1f);
                cam.fieldOfView = 36f;
                cam.nearClipPlane = 0.03f;
                cam.farClipPlane = 30f;

                int outW = panelW * 2;
                int outH = panelH * 2 + headerH;
                rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                rt.Create();
                cam.targetTexture = rt;
                panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                combined = new Texture2D(outW, outH, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };

                // Staggered GPU warmup (RTX 50-series TDR guard)
                foreach (var s in allSmrs) if (s != null) s.enabled = false;
                cam.transform.position = new Vector3(1.5f, 0.6f, 0f);
                cam.transform.LookAt(new Vector3(0f, 0.42f, -0.05f), Vector3.up);
                cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                foreach (var s in allSmrs)
                {
                    if (s == null) continue;
                    s.enabled = true;
                    cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                }

                Vector3 sideTarget = new Vector3(0f, 0.44f, -0.05f);
                void RenderPanel(int px, int py, Vector3 target, float azDeg, float elDeg, float dist, string tileLabel, int rowFromTop)
                {
                    float azR = azDeg * Mathf.Deg2Rad;
                    float elR = elDeg * Mathf.Deg2Rad;
                    Vector3 dir = new Vector3(Mathf.Sin(azR) * Mathf.Cos(elR), Mathf.Sin(elR), Mathf.Cos(azR) * Mathf.Cos(elR));
                    cam.transform.position = target + dir * dist;
                    cam.transform.LookAt(target, Vector3.up);
                    cam.Render();
                    RenderTexture.active = rt;
                    panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false);
                    panelTex.Apply(false);
                    RenderTexture.active = null;
                    GL.Flush();
                    combined.SetPixels(px, py, panelW, panelH, panelTex.GetPixels());
                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, px + 8, rowFromTop * panelH + headerH + 6, 2, tileLabel, new Color32(235, 245, 255, 255));
                }

                Color[] headerPixels = new Color[outW * headerH];
                Color barCol = new Color(0.11f, 0.12f, 0.15f, 1f);
                for (int i = 0; i < headerPixels.Length; i++) headerPixels[i] = barCol;
                combined.SetPixels(0, panelH * 2, outW, headerH, headerPixels);

                // Tile 0 (Top-Left): 04-0 / 04-1 Right Side Profile (shows hands gripping own waist + 30deg slouch)
                Vector3 headM0 = supineCtrl.LastHeadWorldPos;
                RenderPanel(0, panelH, sideTarget, 90f, 4f, 1.80f, "04-0/1 SIDE (HANDS ON WAIST)", 0);

                // Tile 1 (Top-Right): 04-0 / 04-1 Front-3/4 View (shows hands gripping own waist)
                RenderPanel(panelW, panelH, sideTarget, 42f, 18f, 1.65f, "04-0/1 FRONT-3/4 (WAIST GRAB)", 0);

                // Tile 2 (Bottom-Left): 04-2 Peak Forward Thrust (ph ~= 0.25) Side Profile
                StepState(2, 24);
                float bestMidErr = 999f;
                for (int k = 0; k < 30; k++)
                {
                    StepState(2, 1);
                    float ph = anim.GetCurrentAnimatorStateInfo(0).normalizedTime;
                    ph -= Mathf.Floor(ph);
                    float d0 = Mathf.Min(ph, 1f - ph);
                    if (d0 < bestMidErr) { bestMidErr = d0; if (d0 < 0.03f) break; }
                }
                Vector3 headM2Mid = supineCtrl.LastHeadWorldPos;
                float driftMidMm = Vector3.Distance(headM2Mid, headM0) * 1000f;
                for (int k = 0; k < 30; k++)
                {
                    StepState(2, 1);
                    float ph = anim.GetCurrentAnimatorStateInfo(0).normalizedTime;
                    ph -= Mathf.Floor(ph);
                    if (Mathf.Abs(ph - 0.25f) < 0.04f) break;
                }
                Vector3 headM2Fwd = supineCtrl.LastHeadWorldPos;
                float driftFwdMm = Vector3.Distance(headM2Fwd, headM0) * 1000f;
                RenderPanel(0, 0, sideTarget, 90f, 4f, 1.80f, $"04-2 THRUST SIDE (DRIFT {driftFwdMm:F1}MM)", 1);

                // Tile 3 (Bottom-Right): 04-2 Close Front-3/4 View (shows flush palm+fingers & open armpits)
                RenderPanel(panelW, 0, new Vector3(0f, 0.28f, -0.14f), 42f, 24f, 1.05f, "04-2 CLOSEUP (FLUSH FINGERS)", 1);

                LipsyncPipelineTool.DrawPixelTextTopDown(
                    combined, 10, 11, 2,
                    $"SUPINE SLOUCH ({vTag.ToUpperInvariant()}) | HEAD LOCK ({headM0.y:F2}M,{headM0.z:F2}M) | CYAN={gazeForwardFromFloorDeg:F0}DEG FWD FROM FLOOR",
                    new Color32(255, 240, 160, 255));
                combined.Apply(false);

                string outDir = Path.GetDirectoryName(outPngPath);
                if (!string.IsNullOrEmpty(outDir) && !Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
                File.WriteAllBytes(outPngPath, combined.EncodeToPNG());

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"status\":\"ok\",\"variant\":\"{0}\",\"head_pos\":[{1:F4},{2:F4},{3:F4}],\"drift_mid_mm\":{4:F2},\"drift_fwd_mm\":{5:F2},\"gaze_from_floor_deg\":{6:F1},\"output_png\":\"{7}\"}}",
                    vTag, headM0.x, headM0.y, headM0.z, driftMidMm, driftFwdMm, gazeForwardFromFloorDeg, outPngPath.Replace("\\", "/")));
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_SLOUCH_PNG_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (supineCtrlRef != null) supineCtrlRef.ForceClearSupineStraddleStates(true);
                foreach (var sb in springBackups)
                {
                    if (sb.sp != null) sb.sp.m_updateType = sb.origType;
                }
                foreach (var smrB in smrBackups)
                {
                    if (smrB.smr != null)
                    {
                        smrB.smr.quality = smrB.origQual;
                        smrB.smr.updateWhenOffscreen = smrB.origOffscreen;
                        smrB.smr.forceMatrixRecalculationPerRender = smrB.origRecalc;
                    }
                }
                foreach (var sw in swappedMats)
                {
                    if (sw.mat != null) { sw.mat.shader = sw.origSh; sw.mat.renderQueue = sw.origQ; }
                }
                for (int i = tmpObjs.Count - 1; i >= 0; i--)
                {
                    if (tmpObjs[i] != null) UnityEngine.Object.DestroyImmediate(tmpObjs[i]);
                }
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
            }
            EditorApplication.Exit(exitCode);
        }
    }
}
