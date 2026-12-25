using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;
using VRGame.SoftBody;
using VRM;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SupinePartnerPlacementTool
    {
        /// <summary>
        /// Calibrates and wires production runtime Kneel02PartnerController (PostureMode=0, MotionIndex=6..7:
        /// 02-0 RightBreastGrab / 02-1 LeftBreastGrab) across all 3 body variants (Cow100 / Cow0 / PlusXL):
        ///   - Exact approved v09 calibration (Scale=1.00, Lean=0deg, AutoLegSpreadToGround, 13.5cm plug,
        ///     3.0cm partner embed, +-30deg yaw, [-18..+32]mm stroke, lockPartnerNeck=true 0.00mm/0.00deg,
        ///     3-joint exact-skin finger conform on all 3 variants, PlusXL Breast_R.001 tip anchor &amp; GPZ_Real lower-breast guard)
        ///   - Saves calibrated Kneel02PartnerController onto Milltina_Base.prefab (propagates to all 3 Variants)
        ///   - Wires enableKneel02Partner &amp; kneel02MotionIndex onto CharacterMotionController.controller states 6 &amp; 7.
        /// </summary>
        public static void CalibrateAndWireKneel02RuntimeBatch()
        {
            int exitCode = 1;
            GameObject partnerGo = null;
            GameObject extRigHost = null;
            GameObject plugRoot = null;
            UprightStandingPartnerSolver solver = null;
            ExternalTwoHandBreastGrabRig extHandsRig = null;

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string scenePath = GetArg(args, "-scenePath", "Assets/Scenes/MilltinaMotionTest.unity");
                string basePrefabPath = GetArg(args, "-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);

                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null)
                    throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

                const float dt = 1f / 30f;
                const float plugLengthCm = 13.5f;
                const float plugBaseShiftCm = 3.2f;
                const float closeContactEmbedCm = 1.8f;
                const float plugEmbedInPartnerCm = 3.0f;
                const float plugYawRightDeg = 30.0f;
                const float maxClavicleTiltDeg = 26.0f;
                const float maxArmReachScale = 1.12f;
                const int sampleFrames = 50; // full 1.67s clip @ 30fps
                const int keyframeStride = 2; // 25 evenly spaced periodic keyframes

                var calibratedAll = new Kneel02MotionCalibration[6];
                var clipAssets = new AnimationClip[2];
                for (int mIdx = 0; mIdx < 2; mIdx++)
                {
                    clipAssets[mIdx] = AssetDatabase.LoadAssetAtPath<AnimationClip>(ApprovedKneel02Clips[mIdx].clipPath);
                    if (clipAssets[mIdx] == null)
                        throw new FileNotFoundException($"Missing 02-series clip: {ApprovedKneel02Clips[mIdx].clipPath}");
                }

                for (int vIdx = 0; vIdx < 3; vIdx++)
                {
                    string vTag = vIdx == 0 ? "cow100" : (vIdx == 1 ? "cow0" : "plusxl");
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

                    var animator = charGo.GetComponentInChildren<Animator>(true);
                    var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }

                    animator.enabled = true;
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                    ctrl.EnsurePreset();
                    ctrl.ApplyBodyShape();
                    ctrl.SyncSpringBoneFromPreset();
                    ctrl.ClearExternalBreastHolds();

                    // Snapshot clean rest breast transforms so 02-1 never inherits 02-0 opposite-breast yaw
                    Vector3 restBLPos = ctrl.breastLeft != null ? ctrl.breastLeft.localPosition : Vector3.zero;
                    Quaternion restBLRot = ctrl.breastLeft != null ? ctrl.breastLeft.localRotation : Quaternion.identity;
                    Vector3 restBLScale = ctrl.breastLeft != null ? ctrl.breastLeft.localScale : Vector3.one;
                    Vector3 restBRPos = ctrl.breastRight != null ? ctrl.breastRight.localPosition : Vector3.zero;
                    Quaternion restBRRot = ctrl.breastRight != null ? ctrl.breastRight.localRotation : Quaternion.identity;
                    Vector3 restBRScale = ctrl.breastRight != null ? ctrl.breastRight.localScale : Vector3.one;
                    Quaternion restTipLRot = ctrl.breastTipLeft != null ? ctrl.breastTipLeft.localRotation : Quaternion.identity;
                    Quaternion restTipRRot = ctrl.breastTipRight != null ? ctrl.breastTipRight.localRotation : Quaternion.identity;

                    rig.CacheReferences();
                    rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                    gpz.CacheReferences();
                    gpz.CalibrateCleavageSockets(true);
                    gpz.nipplePlugLengthMeters = plugLengthCm * 0.01f;
                    gpz.nippleDentReachMeters = Mathf.Max(gpz.nippleDentReachMeters, gpz.nipplePlugLengthMeters + 0.045f);
                    bool isPlusXL = ctrl.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL;
                    if (isPlusXL)
                    {
                        gpz.realMaxDepthMeters = 0.032f;
                        gpz.realSoftnessMeters = 0.014f;
                        gpz.realBreastFadeStartMeters = 0.010f;
                        gpz.realBreastFadeEndMeters = 0.026f;
                    }

                    var bodySmr = gpz.bodySkinnedMesh;
                    Transform millHeadBone = animator.GetBoneTransform(HumanBodyBones.Head);

                    partnerGo = UnityEngine.Object.Instantiate(partnerPrefab);
                    partnerGo.name = $"__Kneel02CalibPartner_{vTag}";
                    solver = new UprightStandingPartnerSolver();
                    if (!solver.Initialize(partnerGo))
                        throw new InvalidOperationException($"Failed to initialize UprightStandingPartnerSolver for {vTag}");
                    var partnerAnim = solver.PartnerAnimator;

                    for (int mIdx = 0; mIdx < 2; mIdx++)
                    {
                        var entry = ApprovedKneel02Clips[mIdx];
                        var clip = clipAssets[mIdx];

                        if (extHandsRig != null) { extHandsRig.Cleanup(); extHandsRig = null; }
                        if (extRigHost != null) { UnityEngine.Object.DestroyImmediate(extRigHost); extRigHost = null; }
                        if (plugRoot != null) { UnityEngine.Object.DestroyImmediate(plugRoot); plugRoot = null; }

                        PlayableGraph graph = default;
                        try
                        {
                            animator.Rebind();
                            ctrl.ClearExternalBreastHolds();
                            if (ctrl.breastLeft != null) { ctrl.breastLeft.localPosition = restBLPos; ctrl.breastLeft.localRotation = restBLRot; ctrl.breastLeft.localScale = restBLScale; }
                            if (ctrl.breastRight != null) { ctrl.breastRight.localPosition = restBRPos; ctrl.breastRight.localRotation = restBRRot; ctrl.breastRight.localScale = restBRScale; }
                            if (ctrl.breastTipLeft != null) ctrl.breastTipLeft.localRotation = restTipLRot;
                            if (ctrl.breastTipRight != null) ctrl.breastTipRight.localRotation = restTipRRot;

                            var extHoldParams = ExternalBreastHoldParams.CreateTwoHandLiftDefault(1.0f);
                            ctrl.SetExternalBreastHold(entry.isLeftBreast, extHoldParams);

                            CleavageSocketMode nipMode = entry.isLeftBreast ? CleavageSocketMode.NippleLeft : CleavageSocketMode.NippleRight;
                            gpz.activeSocketMode = nipMode;
                            gpz.SetExternalTwoHandBreastGrab(true, entry.isLeftBreast, 1.0f, true);
                            gpz.CalibrateNippleSockets(true);

                            extRigHost = new GameObject($"__Kneel02CalibExtHands_{vTag}_{mIdx}");
                            extHandsRig = extRigHost.AddComponent<ExternalTwoHandBreastGrabRig>();
                            extHandsRig.grabBackDepthMeters = 0.006f;
                            extHandsRig.handScaleOverride = 0f;
                            extHandsRig.oppositeOutwardMeters = 0.017f;
                            extHandsRig.oppositeOutwardYawDeg = 22.0f;
                            extHandsRig.enableOppositeBreastOutwardSpread = true;
                            extHandsRig.useExactSkinFingerConformAllVariants = true;
                            extHandsRig.maskToHandsOnly = true;
                            if (!extHandsRig.Initialize(ctrl, bodySmr, gpz, partnerPrefab, false, entry.isLeftBreast))
                                throw new InvalidOperationException($"Failed to init ExternalTwoHandBreastGrabRig for {vTag} {entry.idLabel}");
                            if (extHandsRig.HandsSkinnedMesh != null) extHandsRig.HandsSkinnedMesh.enabled = false;

                            graph = PlayableGraph.Create($"Kneel02Calib_{vTag}_{mIdx}");
                            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var clipPlayable = AnimationClipPlayable.Create(graph, clip);
                            var animOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                            animOut.SetSourcePlayable(clipPlayable);

                            float clipLen = Mathf.Max(0.1f, clip.length);
                            for (int sw = 0; sw < 12; sw++)
                            {
                                clipPlayable.SetTime(0f);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                            }
                            if (isPlusXL) gpz.CalibrateNippleSockets(true);

                            float nipScanMinZ = float.MaxValue, nipScanMaxZ = float.MinValue;
                            var scanNips = new List<(Vector3 nipW, Vector3 insDirW)>(24);
                            for (int sf = 0; sf < 24; sf++)
                            {
                                clipPlayable.SetTime((sf / 24f) * clipLen);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                if (gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 scanNipW, out Vector3 scanInsDirW))
                                {
                                    scanNips.Add((scanNipW, scanInsDirW));
                                    if (scanNipW.z < nipScanMinZ) nipScanMinZ = scanNipW.z;
                                    if (scanNipW.z > nipScanMaxZ) nipScanMaxZ = scanNipW.z;
                                }
                            }

                            extHandsRig.ResetFittedPose();
                            for (int wf = 0; wf < 18; wf++)
                            {
                                clipPlayable.SetTime(0f);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                extHandsRig.StepHandsPose();
                            }

                            if (!gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 liveNipW, out Vector3 liveInsDirW))
                                throw new InvalidOperationException($"Failed live nipple socket query for {vTag} {entry.idLabel}");

                            void ComputeCyclePlugAndPartnerAnchor(
                                Vector3 nipW, Vector3 insDirW, float phase01,
                                out Vector3 pBaseOut, out Vector3 pAnchorOut, out Vector3 tiltedAxisOut)
                            {
                                float signedYaw = entry.isLeftBreast ? -plugYawRightDeg : plugYawRightDeg;
                                Vector3 ax = (Quaternion.AngleAxis(signedYaw, Vector3.up) * insDirW.normalized).normalized;
                                if (isPlusXL && ax.y < -0.18f)
                                {
                                    ax.y = -0.18f;
                                    ax.Normalize();
                                }
                                tiltedAxisOut = ax;
                                float farGapM = plugBaseShiftCm * 0.01f;
                                float closeEmbedM = closeContactEmbedCm * 0.01f;
                                float embedPartnerM = plugEmbedInPartnerCm * 0.01f;
                                float t01 = Mathf.Clamp01(phase01);
                                Vector3 farAnchor = nipW - ax * farGapM;
                                Vector3 closeAnchor = nipW + ax * closeEmbedM;
                                pAnchorOut = Vector3.Lerp(farAnchor, closeAnchor, t01);
                                pBaseOut = pAnchorOut - ax * embedPartnerM;
                            }

                            float uFwd = Mathf.Clamp01((liveNipW.z - nipScanMinZ) / Mathf.Max(0.001f, nipScanMaxZ - nipScanMinZ));
                            ComputeCyclePlugAndPartnerAnchor(liveNipW, liveInsDirW, uFwd,
                                out Vector3 plugBaseW, out Vector3 partnerAnchorBaseW, out Vector3 plugAxisW);
                            Vector3 initAnchorFromPlug = partnerAnchorBaseW - plugBaseW;

                            float minCycleY = partnerAnchorBaseW.y, maxCycleY = partnerAnchorBaseW.y;
                            float minCycleZ = partnerAnchorBaseW.z, maxCycleZ = partnerAnchorBaseW.z;
                            float minCycleX = partnerAnchorBaseW.x, maxCycleX = partnerAnchorBaseW.x;
                            for (int si = 0; si < scanNips.Count; si++)
                            {
                                float su = Mathf.Clamp01((scanNips[si].nipW.z - nipScanMinZ) / Mathf.Max(0.001f, nipScanMaxZ - nipScanMinZ));
                                ComputeCyclePlugAndPartnerAnchor(scanNips[si].nipW, scanNips[si].insDirW, su,
                                    out Vector3 sPlugB, out _, out _);
                                Vector3 sAnc = sPlugB + initAnchorFromPlug;
                                if (sAnc.y < minCycleY) minCycleY = sAnc.y;
                                if (sAnc.y > maxCycleY) maxCycleY = sAnc.y;
                                if (sAnc.z < minCycleZ) minCycleZ = sAnc.z;
                                if (sAnc.z > maxCycleZ) maxCycleZ = sAnc.z;
                                if (sAnc.x < minCycleX) minCycleX = sAnc.x;
                                if (sAnc.x > maxCycleX) maxCycleX = sAnc.x;
                            }
                            Vector3 plantedCalibAnchorW = new Vector3(
                                0.5f * (minCycleX + maxCycleX),
                                maxCycleY + 0.015f,
                                0.5f * (minCycleZ + maxCycleZ));
                            Vector3 midCycleAnchorW = new Vector3(
                                0.5f * (minCycleX + maxCycleX),
                                0.5f * (minCycleY + maxCycleY),
                                0.5f * (minCycleZ + maxCycleZ));

                            plugRoot = new GameObject($"__Kneel02CalibPlug_{vTag}_{mIdx}");
                            plugRoot.transform.SetPositionAndRotation(plugBaseW, Quaternion.LookRotation(plugAxisW, Vector3.up));
                            gpz.worldPlugTransform = plugRoot.transform;

                            if (!extHandsRig.TryGetSolvedHandPose(true, out var solvedL) ||
                                !extHandsRig.TryGetSolvedHandPose(false, out var solvedR))
                                throw new InvalidOperationException($"Failed solved hand poses for {vTag} {entry.idLabel}");

                            Vector3? millHeadPos = millHeadBone != null ? (Vector3?)millHeadBone.position : null;
                            var baseCfg = UprightStandingPartnerSolver.Config.Default;
                            baseCfg.PartnerScale = 1.0f;
                            baseCfg.AutoScaleToGround = false;
                            baseCfg.AutoLegSpreadToGround = true;
                            baseCfg.MaxAutoLegSpreadDeg = 68.0f;
                            baseCfg.TargetGroundY = 0.0f;
                            baseCfg.CrotchUpOffsetM = 0.03f;
                            baseCfg.ArmDownDeg = 68.0f;
                            baseCfg.ElbowFlexDeg = 20.0f;

                            // Optimize slight upright torso yaw (-8..+8 deg) for balanced arm reach
                            var bestCfg = baseCfg;
                            float bestScore = float.MaxValue;
                            for (float tryYaw = -8f; tryYaw <= 8.01f; tryYaw += 2f)
                            {
                                var cfgY = baseCfg;
                                cfgY.SpineYawDeg = tryYaw;
                                solver.SolveAndPlace(partnerAnchorBaseW, plugAxisW, cfgY);
                                solver.ConnectArmsToTargetHands(solvedL, solvedR, out var aL, out var aR,
                                    applySolvedHandScale: true, maxClavicleTiltDeg: maxClavicleTiltDeg,
                                    avoidHeadPosWorld: millHeadPos, maxArmReachScale: maxArmReachScale);
                                float err = aL.WristPosErrMm + aR.WristPosErrMm;
                                float rMax = Mathf.Max(aL.ReachRatio, aR.ReachRatio);
                                float sc = err * 50f + Mathf.Max(0f, rMax - 0.88f) * 80f + Mathf.Abs(aL.ReachRatio - aR.ReachRatio) * 18f
                                    + (aL.WristFlexDeg + aR.WristFlexDeg) * 0.08f + Mathf.Abs(tryYaw) * 0.05f;
                                if (sc < bestScore) { bestScore = sc; bestCfg = cfgY; }
                            }

                            solver.SolveAndPlace(plantedCalibAnchorW, plugAxisW, bestCfg);
                            solver.CapturePlantedFeetAnchor(plantedCalibAnchorW, midCycleAnchorW);
                            solver.StepHipsFollowTargetWithPlantedFeet(partnerAnchorBaseW, out _, out _, lockNeckWorld: true);
                            solver.ConnectArmsToTargetHands(solvedL, solvedR, out var bestArmL, out var bestArmR,
                                applySolvedHandScale: true, maxClavicleTiltDeg: maxClavicleTiltDeg,
                                avoidHeadPosWorld: millHeadPos, maxArmReachScale: maxArmReachScale);

                            // Pre-sample full 1-cycle (50 frames) raw trajectories
                            var rawNipArr = new Vector3[sampleFrames];
                            var rawInsDirArr = new Vector3[sampleFrames];
                            var rawUArr = new float[sampleFrames];
                            var rawHandPosL = new Vector3[sampleFrames];
                            var rawHandRotL = new Quaternion[sampleFrames];
                            var rawHandPosR = new Vector3[sampleFrames];
                            var rawHandRotR = new Quaternion[sampleFrames];

                            for (int pw = 0; pw < 12; pw++)
                            {
                                clipPlayable.SetTime(0f);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                extHandsRig.StepHandsPose();
                            }
                            for (int fi = 0; fi < sampleFrames; fi++)
                            {
                                clipPlayable.SetTime((fi / (float)sampleFrames) * clipLen);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                extHandsRig.StepHandsPose();

                                if (!gpz.GetLiveCleavageSocketWorld(nipMode, out Vector3 fNipW, out Vector3 fInsW))
                                { fNipW = liveNipW; fInsW = liveInsDirW; }
                                rawNipArr[fi] = fNipW;
                                rawInsDirArr[fi] = fInsW;
                                rawUArr[fi] = Mathf.Clamp01((fNipW.z - nipScanMinZ) / Mathf.Max(0.001f, nipScanMaxZ - nipScanMinZ));

                                if (extHandsRig.TryGetSolvedHandPose(true, out var hL) && extHandsRig.TryGetSolvedHandPose(false, out var hR))
                                {
                                    rawHandPosL[fi] = hL.HandWorldPos; rawHandRotL[fi] = hL.HandWorldRot;
                                    rawHandPosR[fi] = hR.HandWorldPos; rawHandRotR[fi] = hR.HandWorldRot;
                                }
                                else
                                {
                                    rawHandPosL[fi] = solvedL.HandWorldPos; rawHandRotL[fi] = solvedL.HandWorldRot;
                                    rawHandPosR[fi] = solvedR.HandWorldPos; rawHandRotR[fi] = solvedR.HandWorldRot;
                                }
                            }

                            // Circular Gaussian smoothing (exact periodic loop seam!) on u(fi), nipples, and hands
                            float[] SmoothPeriodicFloat(float[] src, float sigma, int rad, int passes)
                            {
                                var cur = (float[])src.Clone();
                                var buf = new float[sampleFrames];
                                float[] wts = new float[rad * 2 + 1];
                                float wSum = 0f;
                                for (int k = -rad; k <= rad; k++) { wts[k + rad] = Mathf.Exp(-(k * k) / (2f * sigma * sigma)); wSum += wts[k + rad]; }
                                for (int k = 0; k < wts.Length; k++) wts[k] /= wSum;
                                for (int p = 0; p < passes; p++)
                                {
                                    for (int fi = 0; fi < sampleFrames; fi++)
                                    {
                                        float acc = 0f;
                                        for (int k = -rad; k <= rad; k++)
                                            acc += cur[((fi + k) % sampleFrames + sampleFrames) % sampleFrames] * wts[k + rad];
                                        buf[fi] = acc;
                                    }
                                    Array.Copy(buf, cur, sampleFrames);
                                }
                                return cur;
                            }
                            Vector3[] SmoothPeriodicVec(Vector3[] src, float sigma, int rad, int passes)
                            {
                                var cur = (Vector3[])src.Clone();
                                var buf = new Vector3[sampleFrames];
                                float[] wts = new float[rad * 2 + 1];
                                float wSum = 0f;
                                for (int k = -rad; k <= rad; k++) { wts[k + rad] = Mathf.Exp(-(k * k) / (2f * sigma * sigma)); wSum += wts[k + rad]; }
                                for (int k = 0; k < wts.Length; k++) wts[k] /= wSum;
                                for (int p = 0; p < passes; p++)
                                {
                                    for (int fi = 0; fi < sampleFrames; fi++)
                                    {
                                        Vector3 acc = Vector3.zero;
                                        for (int k = -rad; k <= rad; k++)
                                            acc += cur[((fi + k) % sampleFrames + sampleFrames) % sampleFrames] * wts[k + rad];
                                        buf[fi] = acc;
                                    }
                                    Array.Copy(buf, cur, sampleFrames);
                                }
                                return cur;
                            }
                            Quaternion[] SmoothPeriodicQuat(Quaternion[] src, float sigma, int rad, int passes)
                            {
                                var cur = (Quaternion[])src.Clone();
                                var buf = new Quaternion[sampleFrames];
                                float[] wts = new float[rad * 2 + 1];
                                float wSum = 0f;
                                for (int k = -rad; k <= rad; k++) { wts[k + rad] = Mathf.Exp(-(k * k) / (2f * sigma * sigma)); wSum += wts[k + rad]; }
                                for (int k = 0; k < wts.Length; k++) wts[k] /= wSum;
                                for (int p = 0; p < passes; p++)
                                {
                                    for (int fi = 0; fi < sampleFrames; fi++)
                                    {
                                        Quaternion qRef = cur[fi];
                                        Vector4 acc = Vector4.zero;
                                        for (int k = -rad; k <= rad; k++)
                                        {
                                            Quaternion q = cur[((fi + k) % sampleFrames + sampleFrames) % sampleFrames];
                                            float sgn = (qRef.x * q.x + qRef.y * q.y + qRef.z * q.z + qRef.w * q.w) < 0f ? -1f : 1f;
                                            float w = wts[k + rad] * sgn;
                                            acc.x += q.x * w; acc.y += q.y * w; acc.z += q.z * w; acc.w += q.w * w;
                                        }
                                        float mag = Mathf.Sqrt(acc.x * acc.x + acc.y * acc.y + acc.z * acc.z + acc.w * acc.w);
                                        buf[fi] = mag > 1e-6f ? new Quaternion(acc.x / mag, acc.y / mag, acc.z / mag, acc.w / mag) : qRef;
                                    }
                                    Array.Copy(buf, cur, sampleFrames);
                                }
                                return cur;
                            }

                            var smUArr = SmoothPeriodicFloat(rawUArr, 2.2f, 5, 2);
                            float smUMin = float.MaxValue, smUMax = float.MinValue;
                            for (int fi = 0; fi < sampleFrames; fi++)
                            {
                                if (smUArr[fi] < smUMin) smUMin = smUArr[fi];
                                if (smUArr[fi] > smUMax) smUMax = smUArr[fi];
                            }
                            float smUSpan = Mathf.Max(0.01f, smUMax - smUMin);
                            for (int fi = 0; fi < sampleFrames; fi++)
                                smUArr[fi] = Mathf.Clamp01((smUArr[fi] - smUMin) / smUSpan);

                            var smNipArr = SmoothPeriodicVec(rawNipArr, 2.0f, 4, 2);
                            var smAxisArr = SmoothPeriodicVec(rawInsDirArr, 2.2f, 5, 2);
                            var smPlugBaseArr = new Vector3[sampleFrames];
                            int furthestIdx = 0;
                            float minU = float.MaxValue;
                            for (int fi = 0; fi < sampleFrames; fi++)
                            {
                                Vector3 bDir = smAxisArr[fi].sqrMagnitude > 1e-6f ? smAxisArr[fi].normalized : liveInsDirW.normalized;
                                ComputeCyclePlugAndPartnerAnchor(smNipArr[fi], bDir, smUArr[fi],
                                    out smPlugBaseArr[fi], out _, out Vector3 tAx);
                                smAxisArr[fi] = tAx;
                                if (smUArr[fi] < minU) { minU = smUArr[fi]; furthestIdx = fi; }
                            }
                            var smHandPosL = SmoothPeriodicVec(rawHandPosL, 1.8f, 4, 2);
                            var smHandPosR = SmoothPeriodicVec(rawHandPosR, 1.8f, 4, 2);
                            var smHandRotL = SmoothPeriodicQuat(rawHandRotL, 1.8f, 4, 2);
                            var smHandRotR = SmoothPeriodicQuat(rawHandRotR, 1.8f, 4, 2);

                            // Compute constant fixedArmScaleL/R at furthest frame
                            solver.StepHipsFollowTargetWithPlantedFeet(smPlugBaseArr[furthestIdx] + initAnchorFromPlug, out _, out _, lockNeckWorld: true);
                            var farHL = solvedL; farHL.HandWorldPos = smHandPosL[furthestIdx]; farHL.HandWorldRot = smHandRotL[furthestIdx];
                            var farHR = solvedR; farHR.HandWorldPos = smHandPosR[furthestIdx]; farHR.HandWorldRot = smHandRotR[furthestIdx];
                            solver.ResetArmSwivelContinuity();
                            solver.ConnectArmsToTargetHands(farHL, farHR, out var farAL, out var farAR,
                                applySolvedHandScale: true, maxClavicleTiltDeg: maxClavicleTiltDeg,
                                avoidHeadPosWorld: millHeadPos, maxArmReachScale: Mathf.Max(maxArmReachScale, 1.18f));
                            float fixedArmScaleL = Mathf.Clamp(Mathf.Max(bestArmL.AppliedArmLengthScale, farAL.AppliedArmLengthScale) + 0.015f, 1.0f, 1.20f);
                            float fixedArmScaleR = Mathf.Clamp(Mathf.Max(bestArmR.AppliedArmLengthScale, farAR.AppliedArmLengthScale) + 0.015f, 1.0f, 1.20f);
                            solver.StepHipsFollowTargetWithPlantedFeet(partnerAnchorBaseW, out _, out _, lockNeckWorld: true);
                            solver.ResetArmSwivelContinuity();

                            // Re-settle Milltina at t=0 before authoritative capture pass
                            for (int rw = 0; rw < 12; rw++)
                            {
                                clipPlayable.SetTime(0f);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                extHandsRig.StepHandsPose();
                            }

                            var pBodyBones = new Transform[Kneel02PartnerController.BodyBoneOrder.Length];
                            for (int bi = 0; bi < pBodyBones.Length; bi++)
                                pBodyBones[bi] = partnerAnim.GetBoneTransform(Kneel02PartnerController.BodyBoneOrder[bi]);

                            int keyCount = sampleFrames / keyframeStride;
                            var keyframes = new Kneel02SampleFrame[keyCount];
                            PartnerBonePose[] staticFingers = null;
                            Vector3 lUASc = Vector3.one, lLASc = Vector3.one, rUASc = Vector3.one, rLASc = Vector3.one, lHSc = Vector3.one, rHSc = Vector3.one;
                            var tmpFingerW = new List<Vector3>(8);

                            float maxSlide = 0f, maxNeckMm = 0f, maxNeckDeg = 0f, maxWristMm = 0f;
                            Vector3 refNeckP = solver.CurrentNeckWorldPos;
                            Quaternion refNeckR = solver.CurrentNeckWorldRot;

                            for (int fi = 0; fi < sampleFrames; fi++)
                            {
                                clipPlayable.SetTime((fi / (float)sampleFrames) * clipLen);
                                graph.Evaluate(0f);
                                for (int si = 0; si < springBones.Length; si++) springBones[si].ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                extHandsRig.StepHandsPose();

                                Vector3 fPlugBaseW = smPlugBaseArr[fi];
                                Vector3 fPlugAxisW = smAxisArr[fi];
                                plugRoot.transform.SetPositionAndRotation(fPlugBaseW, Quaternion.LookRotation(fPlugAxisW, Vector3.up));

                                solver.StepHipsFollowTargetWithPlantedFeet(fPlugBaseW + initAnchorFromPlug, out float fSlide, out _, lockNeckWorld: true);
                                if (fSlide > maxSlide) maxSlide = fSlide;
                                float nMm = Vector3.Distance(solver.CurrentNeckWorldPos, refNeckP) * 1000f;
                                float nDeg = Quaternion.Angle(solver.CurrentNeckWorldRot, refNeckR);
                                if (nMm > maxNeckMm) maxNeckMm = nMm;
                                if (nDeg > maxNeckDeg) maxNeckDeg = nDeg;

                                if (extHandsRig.TryGetSolvedHandPose(true, out var fHL) && extHandsRig.TryGetSolvedHandPose(false, out var fHR))
                                {
                                    fHL.HandWorldPos = smHandPosL[fi]; fHL.HandWorldRot = smHandRotL[fi];
                                    fHR.HandWorldPos = smHandPosR[fi]; fHR.HandWorldRot = smHandRotR[fi];
                                    Vector3? fHeadP = millHeadBone != null ? (Vector3?)millHeadBone.position : null;
                                    solver.ConnectArmsToTargetHands(fHL, fHR, out var fAL, out var fAR,
                                        applySolvedHandScale: true, maxClavicleTiltDeg: maxClavicleTiltDeg,
                                        avoidHeadPosWorld: fHeadP, maxArmReachScale: maxArmReachScale,
                                        fixedArmScaleL: fixedArmScaleL, fixedArmScaleR: fixedArmScaleR);
                                    maxWristMm = Mathf.Max(maxWristMm, Mathf.Max(fAL.WristPosErrMm, fAR.WristPosErrMm));
                                }

                                if (staticFingers == null)
                                {
                                    staticFingers = CaptureBonePoses(partnerAnim, Kneel02PartnerController.FingerBoneOrder);
                                    Transform lua = partnerAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                                    Transform lla = partnerAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                                    Transform rua = partnerAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                                    Transform rla = partnerAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                    Transform lh = partnerAnim.GetBoneTransform(HumanBodyBones.LeftHand);
                                    Transform rh = partnerAnim.GetBoneTransform(HumanBodyBones.RightHand);
                                    if (lua != null) lUASc = lua.localScale;
                                    if (lla != null) lLASc = lla.localScale;
                                    if (rua != null) rUASc = rua.localScale;
                                    if (rla != null) rLASc = rla.localScale;
                                    if (lh != null) lHSc = lh.localScale;
                                    if (rh != null) rHSc = rh.localScale;
                                }

                                if (fi % keyframeStride == 0)
                                {
                                    int ki = fi / keyframeStride;
                                    var rots = new Quaternion[pBodyBones.Length];
                                    for (int bi = 0; bi < pBodyBones.Length; bi++)
                                        rots[bi] = pBodyBones[bi] != null ? pBodyBones[bi].localRotation : Quaternion.identity;

                                    bool hasLive = gpz.TryGetExternalTwoHandLiveContacts(
                                        out Vector3 mW, out Vector3 oPW, out Vector3 oNW, out Vector3 iPW, out Vector3 iNW, tmpFingerW);
                                    var fLoc = new Vector3[tmpFingerW.Count];
                                    for (int k = 0; k < tmpFingerW.Count; k++)
                                        fLoc[k] = invBaseRotW * (tmpFingerW[k] - baseOrigW);

                                    keyframes[ki] = new Kneel02SampleFrame
                                    {
                                        partnerRootLocalPos = invBaseRotW * (partnerGo.transform.position - baseOrigW),
                                        partnerRootLocalRot = invBaseRotW * partnerGo.transform.rotation,
                                        hipsLocalPos = pBodyBones[0] != null ? pBodyBones[0].localPosition : Vector3.zero,
                                        spineLocalPos = pBodyBones[1] != null ? pBodyBones[1].localPosition : Vector3.zero,
                                        chestLocalPos = pBodyBones[2] != null ? pBodyBones[2].localPosition : Vector3.zero,
                                        upperChestLocalPos = pBodyBones[3] != null ? pBodyBones[3].localPosition : Vector3.zero,
                                        neckLocalPos = pBodyBones[4] != null ? pBodyBones[4].localPosition : Vector3.zero,
                                        bodyBoneLocalRots = rots,
                                        plugBaseLocal = invBaseRotW * (fPlugBaseW - baseOrigW),
                                        plugAxisLocal = (invBaseRotW * fPlugAxisW).normalized,
                                        hasLiveContacts = hasLive,
                                        liveMoundLocal = hasLive ? invBaseRotW * (mW - baseOrigW) : Vector3.zero,
                                        liveOuterPalmLocal = hasLive ? invBaseRotW * (oPW - baseOrigW) : Vector3.zero,
                                        liveOuterPalmNrmLocal = hasLive ? (invBaseRotW * oNW).normalized : Vector3.right,
                                        liveInnerPalmLocal = hasLive ? invBaseRotW * (iPW - baseOrigW) : Vector3.zero,
                                        liveInnerPalmNrmLocal = hasLive ? (invBaseRotW * iNW).normalized : Vector3.left,
                                        liveFingerPtsLocal = fLoc
                                    };
                                }
                            }

                            calibratedAll[vIdx * 2 + mIdx] = new Kneel02MotionCalibration
                            {
                                label = $"{entry.idLabel}_{vTag}",
                                variantIndex = vIdx,
                                motionIndex = mIdx,
                                isLeftBreast = entry.isLeftBreast,
                                plugLengthMeters = plugLengthCm * 0.01f,
                                plugRadiusMeters = gpz.nipplePlugRadiusMeters,
                                nippleDentReachMeters = gpz.nippleDentReachMeters,
                                overrideRealDentParams = isPlusXL,
                                realMaxDepthMeters = 0.032f,
                                realSoftnessMeters = 0.014f,
                                realBreastFadeStartMeters = 0.010f,
                                realBreastFadeEndMeters = 0.026f,
                                lUpperArmLocalScale = lUASc,
                                lLowerArmLocalScale = lLASc,
                                rUpperArmLocalScale = rUASc,
                                rLowerArmLocalScale = rLASc,
                                lHandLocalScale = lHSc,
                                rHandLocalScale = rHSc,
                                staticFingerPoses = staticFingers ?? Array.Empty<PartnerBonePose>(),
                                frames = keyframes
                            };

                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "KNEEL02_CALIB_ENTRY[{0} {1}]: Keys={2} Fingers={3} FootSlide={4:F2}mm NeckDrift=({5:F2}mm,{6:F2}deg) WristErr={7:F2}mm PlusXLGuard={8}",
                                entry.idLabel, vTag, keyframes.Length, (staticFingers != null ? staticFingers.Length : 0),
                                maxSlide, maxNeckMm, maxNeckDeg, maxWristMm, isPlusXL));
                        }
                        finally
                        {
                            if (graph.IsValid()) graph.Destroy();
                        }
                    }

                    if (extHandsRig != null) { extHandsRig.Cleanup(); extHandsRig = null; }
                    if (extRigHost != null) { UnityEngine.Object.DestroyImmediate(extRigHost); extRigHost = null; }
                    if (plugRoot != null) { UnityEngine.Object.DestroyImmediate(plugRoot); plugRoot = null; }
                    if (solver != null) { solver.Dispose(); solver = null; }
                    if (partnerGo != null) { UnityEngine.Object.DestroyImmediate(partnerGo); partnerGo = null; }
                }

                if (!diagnoseOnly)
                {
                    // 1) Save calibrated Kneel02PartnerController onto Milltina_Base.prefab (propagates to all 3 Variants!)
                    GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                    if (prefabRoot == null) throw new FileNotFoundException($"Missing base prefab: {basePrefabPath}");
                    try
                    {
                        var k02 = prefabRoot.GetComponent<Kneel02PartnerController>();
                        if (k02 == null) k02 = prefabRoot.AddComponent<Kneel02PartnerController>();
                        k02.animator = prefabRoot.GetComponentInChildren<Animator>(true);
                        k02.softBody = prefabRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                        k02.gpz = prefabRoot.GetComponent<GPZOpenXRContactBridge>();
                        k02.partnerPrefab = partnerPrefab;
                        k02.autoSpawnPartnerInPlayMode = true;
                        k02.showPartnerMeshInPlayMode = true;
                        k02.withdrawOutDurationSec = 0.57f;
                        k02.withdrawSwitchHoldSec = 0.63f;
                        k02.withdrawInDurationSec = 0.54f;
                        k02.isCalibrated = true;
                        k02.calibrations = calibratedAll;
                        PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                    }
                    finally { PrefabUtility.UnloadPrefabContents(prefabRoot); }

                    // 2) Wire enableKneel02Partner onto CharacterMotionController.controller PostureMode=0 states (MotionIndex 6 & 7)
                    var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                    int wiredStates = 0;
                    if (ac != null && ac.layers.Length > 0)
                    {
                        var sm = ac.layers[0].stateMachine;
                        foreach (var cs in sm.states)
                        {
                            var st = cs.state;
                            if (st == null || st.motion == null) continue;
                            int matched02 = -1;
                            for (int m = 0; m < 2; m++)
                            {
                                if (st.motion == clipAssets[m] || string.Equals(st.name, clipAssets[m].name, StringComparison.OrdinalIgnoreCase))
                                {
                                    matched02 = m;
                                    break;
                                }
                            }
                            if (matched02 < 0) continue;
                            var bhv = Array.Find(st.behaviours, b => b is SelfHandBreastStateBehaviour) as SelfHandBreastStateBehaviour;
                            if (bhv == null) bhv = st.AddStateMachineBehaviour<SelfHandBreastStateBehaviour>();
                            bhv.enableExternalBreastGrab = true;
                            bhv.externalGrabIsLeft = ApprovedKneel02Clips[matched02].isLeftBreast;
                            bhv.externalGrabEnableFingerDimples = true;
                            bhv.oppositeOutwardMeters = 0.017f;
                            bhv.oppositeOutwardYawDeg = 22.0f;
                            bhv.enableKneel02Partner = true;
                            bhv.kneel02MotionIndex = matched02;
                            bhv.cleavageSocketMode = bhv.externalGrabIsLeft ? CleavageSocketMode.NippleLeft : CleavageSocketMode.NippleRight;
                            EditorUtility.SetDirty(bhv);
                            wiredStates++;
                        }
                        EditorUtility.SetDirty(ac);
                    }
                    AssetDatabase.SaveAssets();
                    Debug.Log($"KNEEL02_CALIB_WIRED: BasePrefab={basePrefabPath} Controller={controllerPath} WiredStates={wiredStates}/2");
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"status\":\"ok\",\"diagnose_only\":{0},\"entries_calibrated\":6,\"base_prefab\":\"{1}\"}}",
                    diagnoseOnly ? "true" : "false", basePrefabPath));
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEEL02_CALIB_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (extHandsRig != null) extHandsRig.Cleanup();
                if (extRigHost != null) UnityEngine.Object.DestroyImmediate(extRigHost);
                if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                if (solver != null) solver.Dispose();
                if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// End-to-end production runtime verification driving the ACTUAL CharacterMotionController.controller +
        /// SelfHandBreastStateBehaviour + Kneel02PartnerController + SoftBodyBreastController + GPZOpenXRContactBridge
        /// across all 3 variants x 2 motions (02-0 / 02-1) plus clean exit transitions to 01-0 and Seiza!
        /// </summary>
        public static void VerifyKneel02RuntimeBatch()
        {
            int exitCode = 1;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", "Assets/Scenes/MilltinaMotionTest.unity");
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                var ac = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(controllerPath);
                if (ac == null) throw new FileNotFoundException($"Missing controller: {controllerPath}");

                const float dt = 1f / 30f;
                int totalChecked = 0;
                int totalPass = 0;

                for (int vIdx = 0; vIdx < 3; vIdx++)
                {
                    Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                    if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                    var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                    if (harness == null) throw new InvalidOperationException("SoftBodyTestHarness not found.");
                    harness.PrepareDeterministicDemo();
                    int safeIdx = Mathf.Clamp(vIdx, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                    harness.SelectVariant(safeIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    GameObject charGo = harness.variantInstances[safeIdx];
                    if (charGo == null) throw new InvalidOperationException($"ActiveInstance null for variant {vIdx}.");
                    SoftBodyContactSource.ClearAllRegistered();

                    var anim = charGo.GetComponentInChildren<Animator>(true);
                    var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var k02Ctrl = charGo.GetComponent<Kneel02PartnerController>();
                    if (k02Ctrl == null || !k02Ctrl.isCalibrated)
                        throw new InvalidOperationException($"Kneel02PartnerController missing or uncalibrated on variant {vIdx}.");

                    float origRealMaxDepth = gpz.realMaxDepthMeters;
                    float origPlugLen = gpz.nipplePlugLengthMeters;
                    Vector3 origCharPos = charGo.transform.position;
                    Quaternion origCharRot = charGo.transform.rotation;
                    bool hasM0PartnerRef = false;
                    Vector3 m0PartnerNeckW = Vector3.zero;
                    Quaternion m0PartnerNeckRotW = Quaternion.identity;
                    Vector3 m0PartnerFootMidW = Vector3.zero;

                    var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }

                    anim.runtimeAnimatorController = ac;
                    anim.applyRootMotion = false;
                    anim.enabled = true;
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    k02Ctrl.CacheReferences();

                    for (int mIdx = 0; mIdx < 2; mIdx++)
                    {
                        int animMotionIdx = 6 + mIdx; // 6 = 02-0 (RightBreastGrab), 7 = 02-1 (LeftBreastGrab)
                        anim.SetInteger("PostureMode", 0);
                        anim.SetInteger("MotionIndex", animMotionIdx);

                        // Transition & settle 30 frames (matches PlayMode order: Animator -> HandRig [11500] -> Spring -> SoftBody [12000] -> Kneel02 [12450] -> GPZ [12600])
                        for (int w = 0; w < 30; w++)
                        {
                            anim.Update(dt);
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            k02Ctrl.StepPostSoftBody();
                            gpz.ApplyGPZContactsToRenderer();
                        }

                        int dentOk = 0;
                        bool activeOk = true;
                        Vector3 refNeckP = k02Ctrl.LastNeckWorldPos;
                        Quaternion refNeckR = k02Ctrl.LastNeckWorldRot;
                        Vector3 refLFoot = k02Ctrl.LastLFootWorldPos;
                        Vector3 refRFoot = k02Ctrl.LastRFootWorldPos;
                        float maxNeckMm = 0f, maxNeckDeg = 0f, maxFootSlideMm = 0f;
                        float minHipZ = float.MaxValue, maxHipZ = float.MinValue;

                        for (int f = 0; f < 50; f++)
                        {
                            anim.Update(dt);
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            k02Ctrl.StepPostSoftBody();
                            gpz.ApplyGPZContactsToRenderer();

                            if (!k02Ctrl.Kneel02PartnerActive || k02Ctrl.ActiveMotionIndex != mIdx) activeOk = false;
                            if (gpz.LastDentActive) dentOk++;
                            float nMm = Vector3.Distance(k02Ctrl.LastNeckWorldPos, refNeckP) * 1000f;
                            float nDeg = Quaternion.Angle(k02Ctrl.LastNeckWorldRot, refNeckR);
                            if (nMm > maxNeckMm) maxNeckMm = nMm;
                            if (nDeg > maxNeckDeg) maxNeckDeg = nDeg;
                            float fs = Mathf.Max(
                                Vector3.Distance(k02Ctrl.LastLFootWorldPos, refLFoot) * 1000f,
                                Vector3.Distance(k02Ctrl.LastRFootWorldPos, refRFoot) * 1000f);
                            if (fs > maxFootSlideMm) maxFootSlideMm = fs;
                            float hz = k02Ctrl.LastHipsWorldPos.z;
                            if (hz < minHipZ) minHipZ = hz;
                            if (hz > maxHipZ) maxHipZ = hz;
                        }

                        float hipZSpanMm = (maxHipZ - minHipZ) * 1000f;
                        float partnerCrossNeckMm = 0f, partnerCrossNeckDeg = 0f, partnerCrossFootMm = 0f;
                        Vector3 curFootMidW = 0.5f * (k02Ctrl.LastLFootWorldPos + k02Ctrl.LastRFootWorldPos);
                        if (!hasM0PartnerRef)
                        {
                            m0PartnerNeckW = k02Ctrl.LastNeckWorldPos;
                            m0PartnerNeckRotW = k02Ctrl.LastNeckWorldRot;
                            m0PartnerFootMidW = curFootMidW;
                            hasM0PartnerRef = true;
                        }
                        else
                        {
                            partnerCrossNeckMm = Vector3.Distance(k02Ctrl.LastNeckWorldPos, m0PartnerNeckW) * 1000f;
                            partnerCrossNeckDeg = Quaternion.Angle(k02Ctrl.LastNeckWorldRot, m0PartnerNeckRotW);
                            partnerCrossFootMm = Vector3.Distance(curFootMidW, m0PartnerFootMidW) * 1000f;
                        }
                        bool partnerFixedAcrossSwitch = partnerCrossNeckMm <= 5.0f && partnerCrossFootMm <= 10.0f && partnerCrossNeckDeg <= 18.0f;
                        bool guardOk = (vIdx != 2) || Mathf.Abs(gpz.realMaxDepthMeters - 0.032f) < 0.001f;
                        bool pass = activeOk && dentOk == 50 && maxNeckMm <= 0.5f && maxNeckDeg <= 0.1f
                            && maxFootSlideMm <= 1.0f && hipZSpanMm >= 24.0f && guardOk && partnerFixedAcrossSwitch;
                        totalChecked++;
                        if (pass) totalPass++;

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "KNEEL02_RUNTIME_DIAG[v{0} 02-{1}]: Pass={2} Active={3} Dent={4}/50 NeckDrift=({5:F2}mm,{6:F2}deg) FootSlide={7:F2}mm HipZSpan={8:F1}mm PartnerFixed=(neck:{13:F2}mm/{14:F2}deg,foot:{15:F2}mm) PlusXLGuard={9} PlugBase=({10:F4},{11:F4},{12:F4})",
                            vIdx, mIdx, pass, activeOk, dentOk, maxNeckMm, maxNeckDeg, maxFootSlideMm, hipZSpanMm, guardOk,
                            k02Ctrl.LastPlugBaseWorld.x, k02Ctrl.LastPlugBaseWorld.y, k02Ctrl.LastPlugBaseWorld.z,
                            partnerCrossNeckMm, partnerCrossNeckDeg, partnerCrossFootMm));
                    }

                    // Clean exit verification: transition to Kneel A (PostureMode=0, MotionIndex=0) and Seiza (PostureMode=1, MotionIndex=0)
                    // and confirm 100% restored Milltina root position & GPZ state!
                    anim.SetInteger("PostureMode", 0);
                    anim.SetInteger("MotionIndex", 0);
                    for (int w = 0; w < 15; w++)
                    {
                        anim.Update(dt);
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }
                    float exitPosErrMm = Vector3.Distance(charGo.transform.position, origCharPos) * 1000f;
                    float exitRotErrDeg = Quaternion.Angle(charGo.transform.rotation, origCharRot);

                    anim.SetInteger("PostureMode", 1);
                    anim.SetInteger("MotionIndex", 0);
                    for (int w = 0; w < 15; w++)
                    {
                        anim.Update(dt);
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }
                    bool exitClean = !k02Ctrl.Kneel02PartnerActive
                        && exitPosErrMm <= 0.1f && exitRotErrDeg <= 0.1f
                        && Mathf.Abs(gpz.realMaxDepthMeters - origRealMaxDepth) < 0.001f
                        && Mathf.Abs(gpz.nipplePlugLengthMeters - origPlugLen) < 0.001f;
                    Debug.Log($"KNEEL02_RUNTIME_EXIT[v{vIdx}]: Clean={exitClean} Active={k02Ctrl.Kneel02PartnerActive} ExitMillErr=({exitPosErrMm:F2}mm,{exitRotErrDeg:F2}deg) RealDepth={gpz.realMaxDepthMeters:F3} PlugLen={gpz.nipplePlugLengthMeters:F3}");
                    if (!exitClean) throw new InvalidOperationException($"Residual Kneel02 state after exit on variant {vIdx}.");
                    k02Ctrl.ForceClearKneel02States(true);
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"status\":\"{0}\",\"checked_pairs\":{1},\"passed_pairs\":{2}}}",
                    totalPass == totalChecked ? "ok" : "fail", totalChecked, totalPass));
                exitCode = (totalPass == totalChecked) ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEEL02_RUNTIME_VERIFY_ERROR: " + ex);
                exitCode = 1;
            }
            EditorApplication.Exit(exitCode);
        }
    }
}
