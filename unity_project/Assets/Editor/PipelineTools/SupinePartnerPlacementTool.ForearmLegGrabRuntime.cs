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
using VRM;
using VRGame.SoftBody;

namespace VRGame.Editor.PipelineTools
{
    public static partial class SupinePartnerPlacementTool
    {
        private const string ApprovedForearmLegGrabClipPath =
            "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim";

        /// <summary>
        /// Calibrates and wires production runtime ForearmLegGrabPartnerController
        /// (PostureMode=1, MotionIndex=7: PZ1_Seiza_008_ForearmLegGrab) across all 3 body variants
        /// (Cow100 / Cow0 / PlusXL):
        ///   - Exact approved editor placement (SupinePartnerForearmBridgeSolver, plugBaseEmbed=14mm,
        ///     pelvis-attached Hasami reference plug, 4cm * 2/3 = 26.7mm lift stroke x 3 cycles,
        ///     variant-specific waist-ride support surface &amp; GPU underside squish plane)
        ///   - Samples 25 C0-periodic keyframes per variant (index 0 == index 24)
        ///   - Saves calibrated ForearmLegGrabPartnerController onto Milltina_Base.prefab and wires
        ///     enableForearmLegGrabPartner onto CharacterMotionController.controller state PZ1_Seiza_008_ForearmLegGrab.
        /// </summary>
        public static void CalibrateAndWireForearmLegGrabRuntimeBatch()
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

                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null)
                    throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

                var srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(ApprovedForearmLegGrabClipPath);
                if (srcClip == null)
                    throw new FileNotFoundException($"Missing ForearmLegGrab clip: {ApprovedForearmLegGrabClipPath}");

                const float partnerScale = 1.0f;
                const float plugBaseEmbed = 0.014f;
                const float liftCm = 4.0f;
                const float strokeCap = 0.6667f;
                const float strokeCycles = 3.0f;
                const float effectiveLiftM = liftCm * 0.01f * strokeCap;
                const int keyframeCount = 25; // 24 intervals + closing frame (index 0 == index 24)

                float partnerHeadwardShiftM = float.Parse(GetArg(args, "-partnerHeadwardShiftCm", "3.2"), CultureInfo.InvariantCulture) * 0.01f;
                float plugOnlyHeadwardShiftM = float.Parse(GetArg(args, "-plugOnlyHeadwardShiftCm", "3.0"), CultureInfo.InvariantCulture) * 0.01f;
                float plugMinAxisZ = float.Parse(GetArg(args, "-plugMinAxisZ", "0.05"), CultureInfo.InvariantCulture);
                float footSpreadHalfX = float.Parse(GetArg(args, "-footSpreadHalfX", "0.275"), CultureInfo.InvariantCulture);
                float kneeOutwardDeg = float.Parse(GetArg(args, "-kneeOutwardDeg", "10.0"), CultureInfo.InvariantCulture);
                float kneeOutwardHighDeg = float.Parse(GetArg(args, "-kneeOutwardHighDeg", "2.0"), CultureInfo.InvariantCulture);
                bool unifyPartnerAcrossVariants = !string.Equals(GetArg(args, "-unifyPartner", "true"), "false", StringComparison.OrdinalIgnoreCase);
                string flexCow100Arg = GetArg(args, "-thoracicFlexCow100", "auto");
                string flexCow0Arg = GetArg(args, "-thoracicFlexCow0", "auto");
                string flexPlusXLArg = GetArg(args, "-thoracicFlexPlusXL", "auto");
                float grabThighTArg = float.Parse(GetArg(args, "-grabThighT", "0.40"), CultureInfo.InvariantCulture);
                float grabWrapDegArg = float.Parse(GetArg(args, "-grabWrapDeg", "35.0"), CultureInfo.InvariantCulture);
                bool scanArmGrid = string.Equals(GetArg(args, "-scanArmGrid", "false"), "true", StringComparison.OrdinalIgnoreCase);

                Vector3 unifiedRefPlugBase = Vector3.zero;
                Vector3 unifiedRefPlugTip = Vector3.zero;
                Vector3 unifiedRefPlugAxis = Vector3.up;
                float unifiedRefPlugRad = 0.017f;
                float unifiedRefPlugLen = 0.135f;
                bool hasUnifiedPlug = false;

                var calibratedAll = new ForearmLegGrabVariantCalibration[3];
                ForearmLegGrabSampleFrame[] unifiedPartnerFrames = null;
                Vector3 unifiedPartnerScale = Vector3.one;
                int passCount = 0;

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
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                    var savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        savedSbTypes[i] = springBones[i].m_updateType;
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }

                    SupineBridgeSpawnResult spawnRes = default;
                    GameObject tmpPlugRoot = null;
                    PlayableGraph graph = default;

                    try
                    {
                        ctrl.EnsurePreset();
                        ctrl.ApplyBodyShape();
                        ctrl.SyncSpringBoneFromPreset();
                        ctrl.ClearExternalBreastHolds();
                        ctrl.ClearExternalPlugCapsule();
                        ctrl.ClearExternalSupportSurface();
                        gpz.CacheReferences();
                        gpz.CalibrateCleavageSockets(true);

                        // 1) Compute Hasami reference plug & seated Milltina thigh vertices
                        //    Apply user-requested +Z (partner headward) shift so plug clears Milltina's torso cleanly.
                        Vector3 refPlugBase, refPlugTip, refPlugAxis;
                        float refPlugRad, refPlugLen;
                        if (unifyPartnerAcrossVariants && hasUnifiedPlug)
                        {
                            refPlugBase = unifiedRefPlugBase;
                            refPlugTip = unifiedRefPlugTip;
                            refPlugAxis = unifiedRefPlugAxis;
                            refPlugRad = unifiedRefPlugRad;
                            refPlugLen = unifiedRefPlugLen;
                        }
                        else
                        {
                            ComputeSeizaHasamiReferencePlug(
                                charGo, animator,
                                out refPlugBase, out refPlugTip, out refPlugAxis,
                                out refPlugRad, out refPlugLen);
                            // Prevent plug axis from leaning back (-Z) into Milltina's sternum
                            refPlugAxis.x = 0f;
                            if (refPlugAxis.z < plugMinAxisZ) refPlugAxis.z = plugMinAxisZ;
                            if (refPlugAxis.y < 0.2f) refPlugAxis.y = 1.0f;
                            refPlugAxis.Normalize();
                            Vector3 partnerShift = new Vector3(0f, 0f, partnerHeadwardShiftM);
                            refPlugBase += partnerShift;
                            refPlugTip = refPlugBase + refPlugAxis * refPlugLen;
                            if (unifyPartnerAcrossVariants)
                            {
                                unifiedRefPlugBase = refPlugBase;
                                unifiedRefPlugTip = refPlugTip;
                                unifiedRefPlugAxis = refPlugAxis;
                                unifiedRefPlugRad = refPlugRad;
                                unifiedRefPlugLen = refPlugLen;
                                hasUnifiedPlug = true;
                            }
                        }
                        Vector3[] mThighVerts = SampleMilltinaThighSurfaceVerts(charGo, animator, srcClip, out float mThighTopY);

                        var cfg = SupinePartnerForearmBridgeSolver.Config.Default;
                        cfg.PlugBaseEmbedMeters = plugBaseEmbed;
                        cfg.FootSpreadHalfX = footSpreadHalfX;
                        cfg.FootZOffsetFromElbow = -0.045f + partnerHeadwardShiftM;
                        cfg.KneeOutwardDeg = kneeOutwardDeg;
                        cfg.KneeOutwardHighDeg = kneeOutwardHighDeg;
                        cfg.UseTargetPlugAnchor = true;
                        cfg.TargetPlugBaseWorld = refPlugBase;
                        cfg.TargetPlugAxisWorld = refPlugAxis;
                        cfg.TargetLowestButtY = mThighTopY + 0.002f;
                        cfg.MilltinaThighSurfaceVerts = mThighVerts;
                        cfg.ButtOnThighClearanceMeters = 0.002f;

                        // 2) Spawn & calibrate forearm-bridge partner
                        spawnRes = SpawnSupineForearmBridgePartner(
                            charGo, animator, srcClip, partnerPrefabPath, partnerScale, cfg);
                        var solver = spawnRes.Solver;
                        if (solver == null || solver.PartnerAnimator == null)
                            throw new InvalidOperationException($"SupinePartnerForearmBridgeSolver failed on {vTag}.");

                        // 3) Anchor plug rigidly to partner's Hips at the calibrated lowest pose,
                        //    shifting ONLY the plug attachment point headward (+Z) on the fixed partner body!
                        solver.ApplyLowestPose();
                        Vector3 attachedPlugBase = refPlugBase + new Vector3(0f, 0f, plugOnlyHeadwardShiftM);
                        if (Mathf.Abs(plugOnlyHeadwardShiftM) > 1e-4f && spawnRes.Renderers != null && spawnRes.Renderers.Length > 0)
                        {
                            // Keep plug root flush (embedded by plugBaseEmbed) on the partner's skin at the shifted (x, z)
                            var pSurfBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                            float bestSurfY = float.NegativeInfinity;
                            try
                            {
                                foreach (var ps in spawnRes.Renderers)
                                {
                                    if (ps == null) continue;
                                    ps.BakeMesh(pSurfBake, true);
                                    var pv = pSurfBake.vertices;
                                    Matrix4x4 pL2W = ps.transform.localToWorldMatrix;
                                    for (int vi = 0; vi < pv.Length; vi++)
                                    {
                                        Vector3 wp = pL2W.MultiplyPoint3x4(pv[vi]);
                                        if (Mathf.Abs(wp.x - attachedPlugBase.x) <= 0.018f &&
                                            Mathf.Abs(wp.z - attachedPlugBase.z) <= 0.018f &&
                                            wp.y > 0.10f && wp.y < 0.35f)
                                        {
                                            if (wp.y > bestSurfY) bestSurfY = wp.y;
                                        }
                                    }
                                }
                            }
                            finally { UnityEngine.Object.DestroyImmediate(pSurfBake); }
                            if (bestSurfY > 0.10f)
                            {
                                attachedPlugBase.y = bestSurfY - plugBaseEmbed;
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "FOREARM_CALIB_PLUG_ATTACH[{0}]: PartnerRefZ={1:F3} PlugOnlyShift=+{2:F1}cm AttachedBase=({3:F3},{4:F3},{5:F3}) PartnerSurfY={6:F3}",
                                    vTag, refPlugBase.z, plugOnlyHeadwardShiftM * 100f,
                                    attachedPlugBase.x, attachedPlugBase.y, attachedPlugBase.z, bestSurfY));
                            }
                        }
                        tmpPlugRoot = new GameObject("__CalibForearmBridgePlug");
                        tmpPlugRoot.transform.position = attachedPlugBase;
                        tmpPlugRoot.transform.rotation = Quaternion.LookRotation(refPlugAxis, Vector3.forward);
                        Transform pHips = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                        if (pHips != null)
                            tmpPlugRoot.transform.SetParent(pHips, worldPositionStays: true);

                        // Cache partner body bone transforms & Milltina arm+finger bone transforms (38 bones)
                        var pBones = new Transform[ForearmLegGrabPartnerController.BodyBoneOrder.Length];
                        for (int bi = 0; bi < pBones.Length; bi++)
                            pBones[bi] = solver.PartnerAnimator.GetBoneTransform(ForearmLegGrabPartnerController.BodyBoneOrder[bi]);
                        var millArmBones = new Transform[ForearmLegGrabPartnerController.MilltinaArmBoneOrder.Length];
                        for (int ai = 0; ai < millArmBones.Length; ai++)
                            millArmBones[ai] = animator.GetBoneTransform(ForearmLegGrabPartnerController.MilltinaArmBoneOrder[ai]);

                        // Evaluate Milltina at t=0 and auto-solve variant-specific thoracic flexion so plug sits
                        // midway between Milltina's torso front (sternum) and breast tip (Cow0 & Cow100; PlusXL gentle rest).
                        animator.enabled = true;
                        animator.applyRootMotion = false;
                        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        graph = PlayableGraph.Create("ForearmLegGrabCalib");
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                        var aPlay = AnimationClipPlayable.Create(graph, srcClip);
                        aPlay.SetApplyFootIK(true);
                        aPlay.SetApplyPlayableIK(false);
                        aOut.SetSourcePlayable(aPlay);
                        graph.Play();

                        // Variant-specific tight-cleavage breast gather + forward droop:
                        //   - All 3 variants: positive inwardGatherM + tight minSepScale + lateralSqueeze so breasts press snugly together
                        //   - Cow0/Cow100: half forward droop/stretch vs v06; PlusXL: keeps rich forward droop
                        bool isPlusXLShape = ctrl.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL;
                        bool isCow0Shape = ctrl.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow0;
                        float vFwdStretch = isPlusXLShape ? 0.105f : 0.095f;
                        float vFwdSlideM = isPlusXLShape ? 0.0095f : (isCow0Shape ? 0.009f : 0.008f);
                        float vDroopPitchDeg = isPlusXLShape ? 3.0f : 2.5f;
                        float vInwardGatherM = isPlusXLShape ? 0.011f : (isCow0Shape ? 0.011f : 0.009f);
                        float vInwardYawDeg = isPlusXLShape ? 25.0f : (isCow0Shape ? 20.0f : 18.0f);
                        float vMinSepScale = isPlusXLShape ? 0.72f : (isCow0Shape ? 0.77f : 0.78f);
                        float vLateralSqueeze = isPlusXLShape ? 0.18f : 0.14f;
                        ctrl.SetExternalForwardStretch(vFwdStretch, vFwdSlideM, vDroopPitchDeg);
                        ctrl.SetExtraUnderSupportCradle(0f, 0f, vInwardGatherM, vInwardYawDeg, vMinSepScale, vLateralSqueeze);

                        string flexArg = vIdx == 0 ? flexCow100Arg : (vIdx == 1 ? flexCow0Arg : flexPlusXLArg);
                        float solvedLumbarDeg = 0f;
                        float solvedThoracicDeg = 0f;
                        if (!string.Equals(flexArg, "auto", StringComparison.OrdinalIgnoreCase))
                        {
                            solvedThoracicDeg = float.Parse(flexArg, CultureInfo.InvariantCulture);
                        }
                        else if (vIdx == 0 || vIdx == 1)
                        {
                            // Evaluate plug & partner torso top Y at mid-stroke (lift01=0.5) so auto-solved thoracic+lumbar flex
                            // hits PlugFrac ~= 0.50 AND lets Cow0/Cow100 breasts rest directly on partner's torso with zero floating wall!
                            solver.StepLegGrabLiftPose(animator, 0.5f, effectiveLiftM, SupinePartnerForearmBridgeSolver.ThighGrabConfig.Default, out _);
                            Vector3 plugBaseMid = tmpPlugRoot.transform.position;
                            Vector3 plugAxisMid = tmpPlugRoot.transform.forward.normalized;
                            Vector3 plugMidW0 = plugBaseMid + plugAxisMid * (refPlugLen * 0.5f);
                            Vector3 plugTipMid = plugBaseMid + plugAxisMid * refPlugLen;
                            float midPartnerTorsoTopY = solver.MeasurePartnerTorsoTopYUnderArea(
                                new Vector3(plugBaseMid.x, plugBaseMid.y, plugBaseMid.z + 0.015f), 0.095f, 0.065f);
                            float bestErr = float.MaxValue;
                            float bestDeg = 0f;
                            float bestLumbar = 0f;
                            var scanBake = new Mesh { hideFlags = HideFlags.HideAndDontSave };
                            try
                            {
                                var bodySmr = gpz.bodySkinnedMesh;
                                var scanBreastVerts = new List<int>(2048);
                                var scanSternumVerts = new List<int>(2048);
                                CollectBreastAndTorsoVertIndices(bodySmr, animator, ctrl, scanBreastVerts, scanSternumVerts);

                                float maxLumbar = (vIdx == 1) ? 14.0f : 8.0f;
                                float maxThoracic = 24.0f;
                                for (float candLumb = 0f; candLumb <= maxLumbar + 0.01f; candLumb += 2.0f)
                                {
                                    for (float candThor = 0f; candThor <= maxThoracic + 0.01f; candThor += 2.0f)
                                    {
                                        if (candLumb + candThor > 34.01f) continue;
                                        aPlay.SetTime(0.0);
                                        graph.Evaluate(0f);
                                        ForearmLegGrabPartnerController.ApplyMilltinaSpineThoracicFlex(animator, baseRotW, candLumb, candThor);
                                        for (int sw = 0; sw < 8; sw++)
                                        {
                                            foreach (var sp in springBones) sp.ManualUpdate(1f / 30f);
                                            ctrl.StepSoftBody(1f / 30f);
                                        }
                                        MeasureBreastTipAndSternumZ(
                                            bodySmr, scanBake, scanBreastVerts, scanSternumVerts,
                                            plugMidW0, plugBaseMid, plugTipMid, refPlugRad,
                                            out float sternZ, out float tipZ, out float minPlugTorsoMm);
                                        float breastMinYScan = float.PositiveInfinity;
                                        var sbVerts = scanBake.vertices;
                                        Matrix4x4 sbL2W = bodySmr.transform.localToWorldMatrix;
                                        for (int bi = 0; bi < scanBreastVerts.Count; bi++)
                                        {
                                            float wy = sbL2W.MultiplyPoint3x4(sbVerts[scanBreastVerts[bi]]).y;
                                            if (wy < breastMinYScan) breastMinYScan = wy;
                                        }
                                        float span = Mathf.Max(0.015f, tipZ - sternZ);
                                        float frac = (plugMidW0.z - sternZ) / span;
                                        float penCost = minPlugTorsoMm < 13.5f ? (13.5f - minPlugTorsoMm) * 2.5f : 0f;
                                        float restGapErr = Mathf.Max(0f, (breastMinYScan - midPartnerTorsoTopY) - 0.005f) * 3.0f;
                                        float err = Mathf.Abs(frac - 0.50f) + penCost + restGapErr + candLumb * 0.002f;
                                        if (err < bestErr) { bestErr = err; bestDeg = candThor; bestLumbar = candLumb; }
                                    }
                                }
                            }
                            finally { UnityEngine.Object.DestroyImmediate(scanBake); }
                            solver.ApplyLowestPose();
                            solvedThoracicDeg = bestDeg;
                            solvedLumbarDeg = bestLumbar;
                        }
                        else
                        {
                            // PlusXL: gentle forward thoracic flex (4 deg) so heavy breasts drape forward & rest directly on partner's torso
                            solvedThoracicDeg = 4.0f;
                        }

                        aPlay.SetTime(0.0);
                        graph.Evaluate(0f);
                        ForearmLegGrabPartnerController.ApplyMilltinaSpineThoracicFlex(animator, baseRotW, solvedLumbarDeg, solvedThoracicDeg);

                        bool isPlusXL = ctrl.bodyShape == MilltinaNoBraBodyShape.NoBra_Big100_Cow100_PlusXL;
                        float xlT = Mathf.Clamp01((ctrl.rigTuning.collisionRadius - 0.072f) / 0.008f);
                        Vector3 charFwd = charGo.transform.forward;
                        Vector3 anchorL = (xlT > 0.01f && ctrl.breastLeft != null && ctrl.breastLeft.parent != null)
                            ? new Vector3(ctrl.breastLeft.position.x, ctrl.breastLeft.position.y, ctrl.breastLeft.parent.position.z)
                            : (ctrl.breastLeft != null ? ctrl.breastLeft.position : Vector3.zero);
                        Vector3 anchorR = (xlT > 0.01f && ctrl.breastRight != null && ctrl.breastRight.parent != null)
                            ? new Vector3(ctrl.breastRight.position.x, ctrl.breastRight.position.y, ctrl.breastRight.parent.position.z)
                            : (ctrl.breastRight != null ? ctrl.breastRight.position : Vector3.zero);
                        Vector3 moundL = anchorL + charFwd * 0.135f;
                        Vector3 moundR = anchorR + charFwd * 0.135f;
                        Vector3 breastFootprintCenter = 0.5f * (moundL + moundR);

                        var rawWaistY = new float[keyframeCount - 1];
                        var frames = new ForearmLegGrabSampleFrame[keyframeCount];
                        var grabCfg = SupinePartnerForearmBridgeSolver.ThighGrabConfig.Default;
                        // Under-thigh butt-side (尻寄り) arm wrap avoiding knee/shin collision with smooth temporal continuity
                        grabCfg.WrapUpFromUnder = true;
                        grabCfg.GrabThighT = grabThighTArg;
                        grabCfg.GrabWrapDeg = grabWrapDegArg;
                        grabCfg.PalmHalfThicknessM = 0.0145f;
                        grabCfg.FingerRadiusM = 0.0115f;
                        grabCfg.ThumbRadiusM = 0.0140f;
                        grabCfg.ShoulderOutDeg = 0f;
                        grabCfg.ShoulderDownDeg = 0f;

                        if (diagnoseOnly && scanArmGrid)
                        {
                            float[] tCands = new[] { 0.22f, 0.28f, 0.34f, 0.40f };
                            float[] wCands = new[] { 46f, 58f, 70f };
                            foreach (float tc in tCands)
                            {
                                foreach (float wc in wCands)
                                {
                                    var testCfg = grabCfg;
                                    testCfg.GrabThighT = tc;
                                    testCfg.GrabWrapDeg = wc;
                                    solver.ResetElbowHistory();
                                    aPlay.SetTime(0.0);
                                    graph.Evaluate(0f);
                                    ForearmLegGrabPartnerController.ApplyMilltinaSpineThoracicFlex(animator, baseRotW, solvedLumbarDeg, solvedThoracicDeg);
                                    solver.StepLegGrabLiftPose(animator, 0.0f, effectiveLiftM, testCfg, out var gd0);
                                    Vector3 e0 = gd0.RightElbowWorld;
                                    double midT = (0.5 / strokeCycles) * srcClip.length;
                                    aPlay.SetTime(midT);
                                    graph.Evaluate(0f);
                                    ForearmLegGrabPartnerController.ApplyMilltinaSpineThoracicFlex(animator, baseRotW, solvedLumbarDeg, solvedThoracicDeg);
                                    solver.StepLegGrabLiftPose(animator, 1.0f, effectiveLiftM, testCfg, out var gd1);
                                    Vector3 e1 = gd1.RightElbowWorld;
                                    float minFc = Mathf.Min(Mathf.Min(gd0.LeftForearmMinClearMm, gd0.RightForearmMinClearMm), Mathf.Min(gd1.LeftForearmMinClearMm, gd1.RightForearmMinClearMm));
                                    float maxWb = Mathf.Max(Mathf.Max(gd0.LeftWristBendDeg, gd0.RightWristBendDeg), Mathf.Max(gd1.LeftWristBendDeg, gd1.RightWristBendDeg));
                                    float eJumpMm = Vector3.Distance(e0, e1) * 1000f;
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "FOREARM_CALIB_GRID[{0}]: T={1:F2} W={2:F0}deg ForearmClear={3:F1}mm WristBend={4:F1}deg EJump={5:F1}mm E0=({6:F3},{7:F3},{8:F3}) W0=({9:F3},{10:F3},{11:F3})",
                                        vTag, tc, wc, minFc, maxWb, eJumpMm, e0.x, e0.y, e0.z, gd0.RightHandWorld.x, gd0.RightHandWorld.y, gd0.RightHandWorld.z));
                                }
                            }
                        }

                        solver.ResetElbowHistory();
                        float minHipY = float.MaxValue, maxHipY = float.MinValue;
                        Vector3 refLFoot = Vector3.zero, refRFoot = Vector3.zero;
                        float maxFootSlideMm = 0f;
                        float worstForearmClearMm = float.MaxValue;
                        float minPalmClearMm = float.MaxValue;
                        float maxWristBendDeg = 0f;

                        for (int ki = 0; ki < keyframeCount - 1; ki++)
                        {
                            float cycleU = (float)ki / (keyframeCount - 1);
                            float lift01 = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * cycleU));

                            // Evaluate matching clip time inside 1st cycle, apply thoracic flex, then solve wrapped arm pose!
                            double sampleT = (cycleU / strokeCycles) * srcClip.length;
                            aPlay.SetTime(sampleT);
                            graph.Evaluate(0f);
                            ForearmLegGrabPartnerController.ApplyMilltinaSpineThoracicFlex(animator, baseRotW, solvedLumbarDeg, solvedThoracicDeg);

                            solver.StepLegGrabLiftPose(animator, lift01, effectiveLiftM, grabCfg, out var gd);
                            if (ki == 0)
                            {
                                Transform rSh = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                                Transform rEl = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                Transform rWr = animator.GetBoneTransform(HumanBodyBones.RightHand);
                                Transform pHipL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                                Transform pKneeL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "FOREARM_CALIB_ARM[{0}]: S=({1:F3},{2:F3},{3:F3}) E=({4:F3},{5:F3},{6:F3}) W=({7:F3},{8:F3},{9:F3}) | ThighA=({10:F3},{11:F3},{12:F3}) ThighB=({13:F3},{14:F3},{15:F3})",
                                    vTag,
                                    rSh.position.x, rSh.position.y, rSh.position.z,
                                    rEl.position.x, rEl.position.y, rEl.position.z,
                                    rWr.position.x, rWr.position.y, rWr.position.z,
                                    pHipL.position.x, pHipL.position.y, pHipL.position.z,
                                    pKneeL.position.x, pKneeL.position.y, pKneeL.position.z));
                            }
                            worstForearmClearMm = Mathf.Min(worstForearmClearMm, Mathf.Min(gd.LeftForearmMinClearMm, gd.RightForearmMinClearMm));
                            minPalmClearMm = Mathf.Min(minPalmClearMm, Mathf.Min(gd.LeftPalmToThighSurfaceMm, gd.RightPalmToThighSurfaceMm));
                            maxWristBendDeg = Mathf.Max(maxWristBendDeg, Mathf.Max(gd.LeftWristBendDeg, gd.RightWristBendDeg));

                            var rots = new Quaternion[pBones.Length];
                            for (int bi = 0; bi < pBones.Length; bi++)
                                rots[bi] = pBones[bi] != null ? pBones[bi].localRotation : Quaternion.identity;

                            var mArmRots = new Quaternion[millArmBones.Length];
                            for (int ai = 0; ai < millArmBones.Length; ai++)
                                mArmRots[ai] = millArmBones[ai] != null ? millArmBones[ai].localRotation : Quaternion.identity;

                            Vector3 pBaseW = tmpPlugRoot.transform.position;
                            Quaternion pRotW = tmpPlugRoot.transform.rotation;
                            Vector3 pAxisW = tmpPlugRoot.transform.forward.normalized;

                            // Measure partner's true torso/pelvis top Y (strictly excluding thighs) across ALL 3 variants
                            // so Cow0, Cow100, and PlusXL all rest visibly directly on partner's torso with zero floating air-wall!
                            float waistTopY = solver.MeasurePartnerTorsoTopYUnderArea(
                                new Vector3(pBaseW.x, pBaseW.y, pBaseW.z + 0.015f), 0.095f, 0.065f);
                            rawWaistY[ki] = waistTopY;

                            if (pBones[0] != null)
                            {
                                float hy = pBones[0].position.y;
                                if (hy < minHipY) minHipY = hy;
                                if (hy > maxHipY) maxHipY = hy;
                            }
                            if (ki == 0)
                            {
                                if (pBones[8] != null) refLFoot = pBones[8].position;
                                if (pBones[12] != null) refRFoot = pBones[12].position;
                            }
                            else
                            {
                                float sl = Mathf.Max(
                                    pBones[8] != null ? Vector3.Distance(pBones[8].position, refLFoot) * 1000f : 0f,
                                    pBones[12] != null ? Vector3.Distance(pBones[12].position, refRFoot) * 1000f : 0f);
                                if (sl > maxFootSlideMm) maxFootSlideMm = sl;
                            }

                            // Capture exact Milltina wrist/elbow/hand targets in partner's corresponding thigh local space
                            // (pBones[10]=RightUpperLeg [-X] -> Milltina Left arm; pBones[6]=LeftUpperLeg [+X] -> Milltina Right arm)
                            Transform pRThigh = pBones[10];
                            Transform pLThigh = pBones[6];
                            Transform mLHand = millArmBones[3];
                            Transform mRHand = millArmBones[7];
                            bool hasThighLock = pRThigh != null && pLThigh != null && mLHand != null && mRHand != null;

                            frames[ki] = new ForearmLegGrabSampleFrame
                            {
                                partnerRootLocalPos = invBaseRotW * (spawnRes.Instance.transform.position - baseOrigW),
                                partnerRootLocalRot = invBaseRotW * spawnRes.Instance.transform.rotation,
                                hipsLocalPos = pBones[0] != null ? pBones[0].localPosition : Vector3.zero,
                                bodyBoneLocalRots = rots,
                                plugBaseLocal = invBaseRotW * (pBaseW - baseOrigW),
                                plugAxisLocal = (invBaseRotW * pAxisW).normalized,
                                plugRotLocal = invBaseRotW * pRotW,
                                supportSurfaceLocalY = 0f,
                                milltinaArmBoneLocalRots = mArmRots,
                                hasThighLockedArmTargets = hasThighLock,
                                leftWristInPartnerThighLocal = hasThighLock ? pRThigh.InverseTransformPoint(mLHand.position) : Vector3.zero,
                                leftElbowInPartnerThighLocal = hasThighLock ? pRThigh.InverseTransformPoint(gd.LeftElbowWorld) : Vector3.zero,
                                leftHandRotInPartnerThighLocal = hasThighLock ? (Quaternion.Inverse(pRThigh.rotation) * mLHand.rotation) : Quaternion.identity,
                                rightWristInPartnerThighLocal = hasThighLock ? pLThigh.InverseTransformPoint(mRHand.position) : Vector3.zero,
                                rightElbowInPartnerThighLocal = hasThighLock ? pLThigh.InverseTransformPoint(gd.RightElbowWorld) : Vector3.zero,
                                rightHandRotInPartnerThighLocal = hasThighLock ? (Quaternion.Inverse(pLThigh.rotation) * mRHand.rotation) : Quaternion.identity
                            };
                        }

                        // Circular 3-tap smooth on waistTopY for C0 periodic zero-jerk torso rest across all 3 variants
                        int nPer = keyframeCount - 1;
                        float marginY = -0.002f;
                        float minSupY = float.MaxValue, maxSupY = float.MinValue;
                        for (int ki = 0; ki < nPer; ki++)
                        {
                            int prev = (ki - 1 + nPer) % nPer;
                            int next = (ki + 1) % nPer;
                            float smY = 0.25f * rawWaistY[prev] + 0.50f * rawWaistY[ki] + 0.25f * rawWaistY[next];
                            float supLocalY = (smY + marginY) - baseOrigW.y;
                            frames[ki].supportSurfaceLocalY = supLocalY;
                            if (supLocalY < minSupY) minSupY = supLocalY;
                            if (supLocalY > maxSupY) maxSupY = supLocalY;
                        }

                        // Exact C0 wrap: frame[24] == frame[0]
                        frames[keyframeCount - 1] = new ForearmLegGrabSampleFrame
                        {
                            partnerRootLocalPos = frames[0].partnerRootLocalPos,
                            partnerRootLocalRot = frames[0].partnerRootLocalRot,
                            hipsLocalPos = frames[0].hipsLocalPos,
                            bodyBoneLocalRots = (Quaternion[])frames[0].bodyBoneLocalRots.Clone(),
                            plugBaseLocal = frames[0].plugBaseLocal,
                            plugAxisLocal = frames[0].plugAxisLocal,
                            plugRotLocal = frames[0].plugRotLocal,
                            supportSurfaceLocalY = frames[0].supportSurfaceLocalY,
                            milltinaArmBoneLocalRots = (Quaternion[])frames[0].milltinaArmBoneLocalRots.Clone(),
                            hasThighLockedArmTargets = frames[0].hasThighLockedArmTargets,
                            leftWristInPartnerThighLocal = frames[0].leftWristInPartnerThighLocal,
                            leftElbowInPartnerThighLocal = frames[0].leftElbowInPartnerThighLocal,
                            leftHandRotInPartnerThighLocal = frames[0].leftHandRotInPartnerThighLocal,
                            rightWristInPartnerThighLocal = frames[0].rightWristInPartnerThighLocal,
                            rightElbowInPartnerThighLocal = frames[0].rightElbowInPartnerThighLocal,
                            rightHandRotInPartnerThighLocal = frames[0].rightHandRotInPartnerThighLocal
                        };

                        // Unify partner/plug keyframes across all 3 variants (keeping each variant's own thoracic flex, arm wrap & supportY)
                        if (unifyPartnerAcrossVariants)
                        {
                            if (vIdx == 0)
                            {
                                unifiedPartnerFrames = frames;
                                unifiedPartnerScale = spawnRes.Instance.transform.localScale;
                            }
                            else if (unifiedPartnerFrames != null && unifiedPartnerFrames.Length == frames.Length)
                            {
                                for (int ki = 0; ki < frames.Length; ki++)
                                {
                                    frames[ki].partnerRootLocalPos = unifiedPartnerFrames[ki].partnerRootLocalPos;
                                    frames[ki].partnerRootLocalRot = unifiedPartnerFrames[ki].partnerRootLocalRot;
                                    frames[ki].hipsLocalPos = unifiedPartnerFrames[ki].hipsLocalPos;
                                    frames[ki].bodyBoneLocalRots = (Quaternion[])unifiedPartnerFrames[ki].bodyBoneLocalRots.Clone();
                                    frames[ki].plugBaseLocal = unifiedPartnerFrames[ki].plugBaseLocal;
                                    frames[ki].plugAxisLocal = unifiedPartnerFrames[ki].plugAxisLocal;
                                    frames[ki].plugRotLocal = unifiedPartnerFrames[ki].plugRotLocal;
                                }
                            }
                        }

                        calibratedAll[vIdx] = new ForearmLegGrabVariantCalibration
                        {
                            variantIndex = vIdx,
                            variantName = vTag,
                            partnerRootLocalScale = (unifyPartnerAcrossVariants && vIdx > 0) ? unifiedPartnerScale : spawnRes.Instance.transform.localScale,
                            deltaLumbarFlexDeg = solvedLumbarDeg,
                            deltaThoracicFlexDeg = solvedThoracicDeg,
                            plugLengthMeters = refPlugLen,
                            plugRadiusMeters = refPlugRad,
                            plugBreastPushGain = 0.02f,
                            plugBreastSquishGain = 0.0f,
                            supportLiftShare = 0.20f,
                            supportSquishGain = 0.0f,
                            undersideSquishStrength = 1.00f,
                            undersideSquishMaxMeters = isPlusXL ? 0.055f : 0.042f,
                            undersideSquishMarginMeters = 0.002f,
                            undersideSquishSpreadBulge = isPlusXL ? 0.65f : 0.55f,
                            undersideSquishShadeDepth = 0.28f,
                            breastForwardStretch = vFwdStretch,
                            breastForwardSlideMeters = vFwdSlideM,
                            breastDroopPitchDeg = vDroopPitchDeg,
                            breastInwardGatherMeters = vInwardGatherM,
                            breastInwardYawDeg = vInwardYawDeg,
                            breastMinSepScale = vMinSepScale,
                            breastLateralSqueeze = vLateralSqueeze,
                            strokeCycles = strokeCycles,
                            frames = frames
                        };

                        float hipYSpanMm = (maxHipY - minHipY) * 1000f;
                        bool ok = spawnRes.MatsWithTex == spawnRes.MatsTotal && spawnRes.ErrShaders == 0
                            && hipYSpanMm >= 20.0f && maxFootSlideMm <= 1.0f;
                        if (ok) passCount++;

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "FOREARM_CALIB_ENTRY[{0}]: Pass={1} Flex=L{15:F1}+T{11:F1}deg ForearmClear={12:F1}mm PalmClear={13:F1}mm WristBend={14:F1}deg Mats={2}/{3} ErrSh={4} Keys={5} HipYSpan={6:F1}mm FootSlide={7:F2}mm SupportY=[{8:F4}..{9:F4}]m PlugLen={10:F3}m",
                            vTag, ok, spawnRes.MatsWithTex, spawnRes.MatsTotal, spawnRes.ErrShaders,
                            frames.Length, hipYSpanMm, maxFootSlideMm, minSupY, maxSupY, refPlugLen,
                            solvedThoracicDeg, worstForearmClearMm, minPalmClearMm, maxWristBendDeg, solvedLumbarDeg));
                    }
                    finally
                    {
                        if (graph.IsValid()) graph.Destroy();
                        if (tmpPlugRoot != null) UnityEngine.Object.DestroyImmediate(tmpPlugRoot);
                        if (spawnRes.Instance != null) UnityEngine.Object.DestroyImmediate(spawnRes.Instance);
                        for (int i = 0; i < springBones.Length; i++)
                            springBones[i].m_updateType = savedSbTypes[i];
                    }
                }

                int wiredStates = 0;
                if (!diagnoseOnly)
                {
                    GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                    if (prefabRoot == null) throw new FileNotFoundException($"Missing base prefab: {basePrefabPath}");
                    try
                    {
                        var flg = prefabRoot.GetComponent<ForearmLegGrabPartnerController>();
                        if (flg == null) flg = prefabRoot.AddComponent<ForearmLegGrabPartnerController>();
                        flg.animator = prefabRoot.GetComponentInChildren<Animator>(true);
                        flg.softBody = prefabRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                        flg.gpz = prefabRoot.GetComponent<GPZOpenXRContactBridge>() ?? prefabRoot.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                        flg.partnerPrefab = partnerPrefab;
                        flg.autoSpawnPartnerInPlayMode = true;
                        flg.showPartnerMeshInPlayMode = true;
                        flg.isCalibrated = true;
                        flg.calibrations = calibratedAll;
                        PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                    }
                    finally { PrefabUtility.UnloadPrefabContents(prefabRoot); }

                    var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                    if (ac == null) throw new FileNotFoundException($"Missing controller: {controllerPath}");
                    foreach (var cs in ac.layers[0].stateMachine.states)
                    {
                        var st = cs.state;
                        if (st == null) continue;
                        if (st.name.IndexOf("ForearmLegGrab", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        foreach (var bhv in st.behaviours)
                        {
                            if (bhv is SelfHandBreastStateBehaviour sb)
                            {
                                sb.enableForearmLegGrabPartner = true;
                                sb.cleavageSocketMode = CleavageSocketMode.Vertical;
                                EditorUtility.SetDirty(sb);
                                wiredStates++;
                            }
                        }
                    }
                    EditorUtility.SetDirty(ac);
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                    Debug.Log($"FOREARM_CALIB_WIRED: Prefab={basePrefabPath} Variants={calibratedAll.Length} WiredStates={wiredStates}/1");
                }

                string status = (passCount == 3 && (diagnoseOnly || wiredStates == 1)) ? "ok" : "fail";
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"" + status + "\""
                    + ",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                    + ",\"calibrated_variants\":" + calibratedAll.Length
                    + ",\"passed_variants\":" + passCount
                    + ",\"wired_states\":" + wiredStates + "}");
                exitCode = status == "ok" ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("FOREARM_CALIB_ERROR: " + ex);
                exitCode = 1;
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// End-to-end production verification of ForearmLegGrabPartnerController + CharacterMotionController
        /// (PostureMode=1, MotionIndex=7) across all 3 body variants:
        ///   - Material &amp; shader completeness, floor grounding
        ///   - 120F full 3-cycle GPZ Dent (120/120), waist-ride squish active, HipYSpan >= 20mm, FootSlide <= 1.0mm
        ///   - Dynamic parent Transform move + rotate tracking (err &lt;= 0.10mm)
        ///   - Instant showPartnerMeshInPlayMode toggle
        ///   - Clean state exit restoration upon transitioning to Seiza/Kneel.
        /// </summary>
        public static void VerifyForearmLegGrabRuntimeBatch()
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
                const float dt = 1f / 30f;
                int totalChecked = 0;
                int totalPass = 0;
                int exitCleanCount = 0;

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
                    SoftBodyContactSource.ClearAllRegistered();

                    var anim = charGo.GetComponentInChildren<Animator>(true);
                    var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var flgCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                    if (flgCtrl == null || !flgCtrl.isCalibrated)
                        throw new InvalidOperationException($"ForearmLegGrabPartnerController missing or uncalibrated on variant {vIdx}.");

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
                    anim.enabled = true;
                    anim.Rebind();
                    anim.SetFloat("MotionSpeed", 1.0f);
                    flgCtrl.CacheReferences();

                    anim.SetInteger("PostureMode", 1);
                    anim.SetInteger("MotionIndex", 7);

                    for (int w = 0; w < 30; w++)
                    {
                        anim.Update(dt);
                        flgCtrl.StepPreSoftBody();
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }

                    GameObject pGo = flgCtrl.ActivePartnerInstance;
                    GameObject plugGo = flgCtrl.ActivePlugRoot;
                    int pMatsWithTex = 0, pMatsTotal = 0, pErrShaders = 0;
                    float floorMinY = float.PositiveInfinity;
                    if (pGo != null)
                    {
                        var matSet = new HashSet<Material>();
                        var smrs = pGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                        foreach (var s in smrs)
                        {
                            s.BakeMesh(tmpBake, true);
                            var verts = tmpBake.vertices;
                            var l2w = s.transform.localToWorldMatrix;
                            for (int vi = 0; vi < verts.Length; vi++)
                            {
                                float wy = l2w.MultiplyPoint3x4(verts[vi]).y;
                                if (wy < floorMinY) floorMinY = wy;
                            }
                            foreach (var mat in s.sharedMaterials)
                            {
                                if (mat == null) continue;
                                matSet.Add(mat);
                                if (mat.shader == null || mat.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0)
                                    pErrShaders++;
                            }
                        }
                        pMatsTotal = matSet.Count;
                        foreach (var mat in matSet)
                        {
                            if ((mat.HasProperty("_MainTex") && mat.GetTexture("_MainTex") != null) ||
                                (mat.HasProperty("_BaseMap") && mat.GetTexture("_BaseMap") != null))
                                pMatsWithTex++;
                        }
                    }

                    int dentOk = 0;
                    bool activeOk = true;
                    bool squishOk = true;
                    float minHipY = float.MaxValue, maxHipY = float.MinValue;
                    Vector3 refLFoot = flgCtrl.LastLFootWorldPos;
                    Vector3 refRFoot = flgCtrl.LastRFootWorldPos;
                    float maxFootSlideMm = 0f;

                    // Pre-cache Milltina non-breast torso, breast, arm-shaft & hand/finger vertex indices + partner leg/torso vertex indices
                    var millBodySmr = gpz.bodySkinnedMesh;
                    var millTorsoVerts = new List<int>(2048);
                    var millBreastVerts = new List<int>(2048);
                    var millBreastLVerts = new List<int>(1024);
                    var millBreastRVerts = new List<int>(1024);
                    var millArmShaftVerts = new List<int>(1024);
                    var millHandVerts = new List<int>(1024);
                    if (millBodySmr != null && millBodySmr.sharedMesh != null)
                    {
                        var bones = millBodySmr.bones;
                        var bws = millBodySmr.sharedMesh.boneWeights;
                        var breastSet = new HashSet<int>();
                        var breastLSet = new HashSet<int>();
                        var breastRSet = new HashSet<int>();
                        var torsoSet = new HashSet<int>();
                        var armShaftSet = new HashSet<int>();
                        var handSet = new HashSet<int>();
                        var lBTree = ctrl.breastLeft != null ? new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                        var rBTree = ctrl.breastRight != null ? new HashSet<Transform>(ctrl.breastRight.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                        var torsoBones = new HashSet<Transform>();
                        foreach (var hb in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck })
                        {
                            Transform t = anim.GetBoneTransform(hb);
                            if (t != null) torsoBones.Add(t);
                        }
                        var armShaftBones = new HashSet<Transform>();
                        foreach (var hb in new[] { HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm })
                        {
                            Transform t = anim.GetBoneTransform(hb);
                            if (t != null) armShaftBones.Add(t);
                        }
                        var handBones = new HashSet<Transform>();
                        foreach (var hb in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
                        {
                            Transform t = anim.GetBoneTransform(hb);
                            if (t != null)
                                foreach (var ch in t.GetComponentsInChildren<Transform>(true)) handBones.Add(ch);
                        }
                        for (int bi = 0; bi < bones.Length; bi++)
                        {
                            if (bones[bi] == null) continue;
                            if (lBTree.Contains(bones[bi])) { breastSet.Add(bi); breastLSet.Add(bi); }
                            else if (rBTree.Contains(bones[bi])) { breastSet.Add(bi); breastRSet.Add(bi); }
                            else if (handBones.Contains(bones[bi])) handSet.Add(bi);
                            else if (armShaftBones.Contains(bones[bi])) armShaftSet.Add(bi);
                            else if (torsoBones.Contains(bones[bi])) torsoSet.Add(bi);
                        }
                        for (int vi = 0; vi < bws.Length; vi++)
                        {
                            var bw = bws[vi];
                            float wB = (breastSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (breastSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                     + (breastSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (breastSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wBL = (breastLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (breastLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                      + (breastLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (breastLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wBR = (breastRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (breastRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                      + (breastRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (breastRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wT = (torsoSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (torsoSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                     + (torsoSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (torsoSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wAS = (armShaftSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (armShaftSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                      + (armShaftSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (armShaftSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wH = (handSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (handSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                     + (handSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (handSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wB >= 0.35f) millBreastVerts.Add(vi);
                            if (wBL >= 0.50f && wBR < 0.05f) millBreastLVerts.Add(vi);
                            if (wBR >= 0.50f && wBL < 0.05f) millBreastRVerts.Add(vi);
                            if (wT >= 0.45f && wB < 0.10f) millTorsoVerts.Add(vi);
                            if (wAS >= 0.45f && wB < 0.10f && wH < 0.30f) millArmShaftVerts.Add(vi);
                            if (wH >= 0.45f && wB < 0.10f) millHandVerts.Add(vi);
                        }
                    }

                    Animator pAnim = pGo != null ? pGo.GetComponentInChildren<Animator>(true) : null;
                    Transform pLUL = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg) : null;
                    Transform pLLL = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.LeftLowerLeg) : null;
                    Transform pLFt = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.LeftFoot) : null;
                    Transform pRUL = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg) : null;
                    Transform pRLL = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.RightLowerLeg) : null;
                    Transform pRFt = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.RightFoot) : null;
                    Transform pHipsT = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;
                    Transform pSpineT = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.Spine) : null;
                    Transform pChestT = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.Chest) : null;
                    var pSmrs = pGo != null ? pGo.GetComponentsInChildren<SkinnedMeshRenderer>(false) : Array.Empty<SkinnedMeshRenderer>();
                    var partnerLegVertIdxs = new List<int>[pSmrs.Length];
                    var partnerTorsoVertIdxs = new List<int>[pSmrs.Length];
                    for (int ri = 0; ri < pSmrs.Length; ri++)
                    {
                        partnerLegVertIdxs[ri] = new List<int>(1024);
                        partnerTorsoVertIdxs[ri] = new List<int>(1024);
                        var smr = pSmrs[ri];
                        if (smr == null || smr.sharedMesh == null) continue;
                        var bones = smr.bones;
                        var legSet = new HashSet<int>();
                        var pTorsoSet = new HashSet<int>();
                        for (int bi = 0; bi < bones.Length; bi++)
                        {
                            Transform b = bones[bi];
                            if (b == null) continue;
                            if (b == pLUL || b == pLLL || b == pLFt || b == pRUL || b == pRLL || b == pRFt)
                                legSet.Add(bi);
                            if (b == pHipsT || b == pSpineT || b == pChestT)
                                pTorsoSet.Add(bi);
                        }
                        var bws = smr.sharedMesh.boneWeights;
                        for (int vi = 0; vi < bws.Length; vi++)
                        {
                            var bw = bws[vi];
                            float wL = (legSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (legSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                     + (legSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (legSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wL >= 0.45f) partnerLegVertIdxs[ri].Add(vi);
                            float wPT = (pTorsoSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (pTorsoSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                      + (pTorsoSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (pTorsoSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wPT >= 0.45f) partnerTorsoVertIdxs[ri].Add(vi);
                        }
                    }

                    float minPlugTorsoClearMm = float.PositiveInfinity;
                    int maxPlugTorsoPenVerts = 0;
                    Vector3 worstPlugTorsoMillPos = Vector3.zero;
                    float worstPlugTorsoT = 0f;
                    float minLegTorsoClearMm = float.PositiveInfinity;
                    int maxLegTorsoPenVerts = 0;
                    Vector3 worstLegTorsoPartnerPos = Vector3.zero;
                    Vector3 worstLegTorsoMillPos = Vector3.zero;
                    string worstLegTorsoPart = "";
                    float minArmShaftClearMm = float.PositiveInfinity;
                    int maxArmShaftPenVerts = 0;
                    float minHandWrapClearMm = float.PositiveInfinity;
                    int maxHandWrapPenVerts = 0;
                    float maxFrameArmGapMm = float.NegativeInfinity;
                    float maxFrameHandGapMm = float.NegativeInfinity;
                    Vector3 worstLegArmPartnerPos = Vector3.zero;
                    Vector3 worstLegArmMillPos = Vector3.zero;
                    string worstLegArmPart = "";
                    string worstLegArmMillPart = "";
                    float sumPlugFrac = 0f;
                    int plugFracSamples = 0;
                    float sumBreastTorsoGapMm = 0f;
                    int breastTorsoSamples = 0;
                    float sumCleavageGapMm = 0f;
                    int cleavageSamples = 0;
                    float sumFrontCleavageGapMm = 0f;
                    int frontCleavageSamples = 0;
                    Transform mLUA = anim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    Transform mLLA = anim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                    Transform mRUA = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                    Transform mRLA = anim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                    Quaternion prevLUA = Quaternion.identity, prevLLA = Quaternion.identity, prevRUA = Quaternion.identity, prevRLA = Quaternion.identity;
                    float maxArmStepDeg = 0f;

                    for (int f = 0; f < 120; f++)
                    {
                        anim.Update(dt);
                        flgCtrl.StepPreSoftBody();
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();

                        if (f > 0)
                        {
                            if (mLUA != null) maxArmStepDeg = Mathf.Max(maxArmStepDeg, Quaternion.Angle(prevLUA, mLUA.localRotation));
                            if (mLLA != null) maxArmStepDeg = Mathf.Max(maxArmStepDeg, Quaternion.Angle(prevLLA, mLLA.localRotation));
                            if (mRUA != null) maxArmStepDeg = Mathf.Max(maxArmStepDeg, Quaternion.Angle(prevRUA, mRUA.localRotation));
                            if (mRLA != null) maxArmStepDeg = Mathf.Max(maxArmStepDeg, Quaternion.Angle(prevRLA, mRLA.localRotation));
                        }
                        if (mLUA != null) prevLUA = mLUA.localRotation;
                        if (mLLA != null) prevLLA = mLLA.localRotation;
                        if (mRUA != null) prevRUA = mRUA.localRotation;
                        if (mRLA != null) prevRLA = mRLA.localRotation;

                        if (!flgCtrl.ForearmLegGrabActive || pGo == null || !pGo.activeSelf || plugGo == null || !plugGo.activeSelf)
                            activeOk = false;
                        if (!gpz.externalUndersideSquishEnabled) squishOk = false;
                        if (gpz.LastDentActive) dentOk++;

                        float hy = flgCtrl.LastHipsWorldPos.y;
                        if (hy < minHipY) minHipY = hy;
                        if (hy > maxHipY) maxHipY = hy;
                        float sl = Mathf.Max(
                            Vector3.Distance(flgCtrl.LastLFootWorldPos, refLFoot) * 1000f,
                            Vector3.Distance(flgCtrl.LastRFootWorldPos, refRFoot) * 1000f);
                        if (sl > maxFootSlideMm) maxFootSlideMm = sl;

                        // Sample exact 3-item mesh penetration every 6 frames (20 samples across 3 full cycles)
                        if (f % 6 == 0 && millBodySmr != null && pGo != null)
                        {
                            millBodySmr.BakeMesh(tmpBake, true);
                            var mVerts = tmpBake.vertices;
                            var mNorms = tmpBake.normals;
                            Matrix4x4 mL2W = millBodySmr.transform.localToWorldMatrix;

                            Vector3 pBase = flgCtrl.LastPlugBaseWorld;
                            Vector3 pTip = flgCtrl.LastPlugTipWorld;
                            float plugRad = 0.017f;
                            int framePlugPen = 0;

                            // Cache world torso & arm verts/norms for this frame
                            var torsoPosW = new Vector3[millTorsoVerts.Count];
                            var torsoNrmW = new Vector3[millTorsoVerts.Count];
                            for (int ti = 0; ti < millTorsoVerts.Count; ti++)
                            {
                                int vi = millTorsoVerts[ti];
                                Vector3 wp = mL2W.MultiplyPoint3x4(mVerts[vi]);
                                Vector3 wn = mL2W.MultiplyVector(mNorms[vi]).normalized;
                                torsoPosW[ti] = wp;
                                torsoNrmW[ti] = wn;

                                float dMm = (DistPointToSegment(wp, pBase, pTip) - plugRad) * 1000f;
                                if (dMm < minPlugTorsoClearMm)
                                {
                                    minPlugTorsoClearMm = dMm;
                                    worstPlugTorsoMillPos = wp;
                                    Vector3 ab = pTip - pBase;
                                    worstPlugTorsoT = Mathf.Clamp01(Vector3.Dot(wp - pBase, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                                }
                                if (dMm < 0f) framePlugPen++;
                            }
                            if (framePlugPen > maxPlugTorsoPenVerts) maxPlugTorsoPenVerts = framePlugPen;

                            var armShaftPosW = new Vector3[millArmShaftVerts.Count];
                            for (int ai = 0; ai < millArmShaftVerts.Count; ai++)
                                armShaftPosW[ai] = mL2W.MultiplyPoint3x4(mVerts[millArmShaftVerts[ai]]);
                            var handPosW = new Vector3[millHandVerts.Count];
                            for (int hi = 0; hi < millHandVerts.Count; hi++)
                                handPosW[hi] = mL2W.MultiplyPoint3x4(mVerts[millHandVerts[hi]]);

                            // Measure breast tip Z, sternum Z (at breast Y), and lowest breast Y (after GPU squish estimate)
                            Vector3 pMid = 0.5f * (pBase + pTip);
                            float frameBreastMaxZ = float.NegativeInfinity;
                            float frameBreastMinY = float.PositiveInfinity;
                            for (int bi = 0; bi < millBreastVerts.Count; bi++)
                            {
                                Vector3 wp = mL2W.MultiplyPoint3x4(mVerts[millBreastVerts[bi]]);
                                if (wp.z > frameBreastMaxZ) frameBreastMaxZ = wp.z;
                                // Mirror GPU underside squish floor (y cannot drop below supportSurfaceY)
                                float effY = Mathf.Max(wp.y, flgCtrl.LastSupportSurfaceWorldY);
                                if (effY < frameBreastMinY) frameBreastMinY = effY;
                            }
                            if (millBreastLVerts.Count > 0 && millBreastRVerts.Count > 0)
                            {
                                float lMaxX = float.NegativeInfinity;
                                float rMinX = float.PositiveInfinity;
                                float lFrontMaxX = float.NegativeInfinity;
                                float rFrontMinX = float.PositiveInfinity;
                                for (int bi = 0; bi < millBreastLVerts.Count; bi++)
                                {
                                    Vector3 wp = mL2W.MultiplyPoint3x4(mVerts[millBreastLVerts[bi]]);
                                    if (wp.z > pMid.z - 0.05f && wp.x > lMaxX) lMaxX = wp.x;
                                    if (wp.z > pMid.z + 0.025f && wp.x > lFrontMaxX) lFrontMaxX = wp.x;
                                }
                                for (int bi = 0; bi < millBreastRVerts.Count; bi++)
                                {
                                    Vector3 wp = mL2W.MultiplyPoint3x4(mVerts[millBreastRVerts[bi]]);
                                    if (wp.z > pMid.z - 0.05f && wp.x < rMinX) rMinX = wp.x;
                                    if (wp.z > pMid.z + 0.025f && wp.x < rFrontMinX) rFrontMinX = wp.x;
                                }
                                if (lMaxX > -10f && rMinX < 10f)
                                {
                                    sumCleavageGapMm += (rMinX - lMaxX) * 1000f;
                                    cleavageSamples++;
                                }
                                if (lFrontMaxX > -10f && rFrontMinX < 10f)
                                {
                                    sumFrontCleavageGapMm += (rFrontMinX - lFrontMaxX) * 1000f;
                                    frontCleavageSamples++;
                                }
                            }
                            float frameSternZ = float.NegativeInfinity;
                            for (int ti = 0; ti < torsoPosW.Length; ti++)
                            {
                                Vector3 tp = torsoPosW[ti];
                                if (Mathf.Abs(tp.x - pMid.x) < 0.045f && Mathf.Abs(tp.y - pMid.y) < 0.045f && tp.z > frameSternZ)
                                    frameSternZ = tp.z;
                            }
                            if (frameSternZ > -10f && frameBreastMaxZ > frameSternZ + 0.01f)
                            {
                                sumPlugFrac += (pMid.z - frameSternZ) / (frameBreastMaxZ - frameSternZ);
                                plugFracSamples++;
                            }

                            // Audit partner leg vertices against Milltina torso + measure partner torso top Y under breasts
                            Transform mHipsT = anim.GetBoneTransform(HumanBodyBones.Hips);
                            Transform mChestT = anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest);
                            Vector3 spineA = mHipsT != null ? mHipsT.position : Vector3.zero;
                            Vector3 spineB = mChestT != null ? mChestT.position : (spineA + Vector3.up * 0.35f);

                            int frameLegTorsoPen = 0;
                            int frameArmShaftPen = 0;
                            int frameHandWrapPen = 0;
                            var partnerLegPosW = new List<Vector3>(2048);
                            var partnerLegNrmW = new List<Vector3>(2048);
                            float framePartnerTorsoTopY = float.NegativeInfinity;

                            for (int ri = 0; ri < pSmrs.Length; ri++)
                            {
                                var idxs = partnerLegVertIdxs[ri];
                                var tIdxs = partnerTorsoVertIdxs[ri];
                                if (idxs.Count == 0 && tIdxs.Count == 0) continue;
                                pSmrs[ri].BakeMesh(tmpBake, true);
                                var pv = tmpBake.vertices;
                                var pn = tmpBake.normals;
                                Matrix4x4 pL2W = pSmrs[ri].transform.localToWorldMatrix;

                                for (int tk = 0; tk < tIdxs.Count; tk++)
                                {
                                    Vector3 twp = pL2W.MultiplyPoint3x4(pv[tIdxs[tk]]);
                                    if (Mathf.Abs(twp.x - pBase.x) <= 0.095f && Mathf.Abs(twp.z - (pBase.z + 0.015f)) <= 0.065f && twp.y > framePartnerTorsoTopY)
                                        framePartnerTorsoTopY = twp.y;
                                }

                                for (int k = 0; k < idxs.Count; k++)
                                {
                                    int pvi = idxs[k];
                                    Vector3 pwp = pL2W.MultiplyPoint3x4(pv[pvi]);
                                    Vector3 pwn = pL2W.MultiplyVector(pn[pvi]).normalized;
                                    partnerLegPosW.Add(pwp);
                                    partnerLegNrmW.Add(pwn);

                                    // Nearest Milltina torso vertex
                                    float bestT2 = float.MaxValue;
                                    int bestTi = -1;
                                    for (int ti = 0; ti < torsoPosW.Length; ti++)
                                    {
                                        float d2 = (pwp - torsoPosW[ti]).sqrMagnitude;
                                        if (d2 < bestT2) { bestT2 = d2; bestTi = ti; }
                                    }
                                    if (bestTi >= 0)
                                    {
                                        float dist = Mathf.Sqrt(bestT2);
                                        Vector3 delta = pwp - torsoPosW[bestTi];
                                        Vector3 spAB = spineB - spineA;
                                        float spT = Mathf.Clamp01(Vector3.Dot(torsoPosW[bestTi] - spineA, spAB) / Mathf.Max(1e-6f, spAB.sqrMagnitude));
                                        Vector3 spPt = spineA + spAB * spT;
                                        bool insideTorso = dist < 0.030f
                                            && Vector3.Dot(delta, torsoNrmW[bestTi]) < 0f
                                            && (pwp - spPt).sqrMagnitude < (torsoPosW[bestTi] - spPt).sqrMagnitude;
                                        float signedMm = (insideTorso ? -dist : dist) * 1000f;
                                        if (signedMm < minLegTorsoClearMm)
                                        {
                                            minLegTorsoClearMm = signedMm;
                                            worstLegTorsoPartnerPos = pwp;
                                            worstLegTorsoMillPos = torsoPosW[bestTi];
                                            worstLegTorsoPart = ClassifyPartnerLegBone(pwp, pLUL, pLLL, pLFt, pRUL, pRLL, pRFt);
                                        }
                                        if (insideTorso && dist > 0.0015f) frameLegTorsoPen++;
                                    }
                                }
                            }
                            if (framePartnerTorsoTopY > 0.10f && frameBreastMinY < 10f)
                            {
                                sumBreastTorsoGapMm += (frameBreastMinY - framePartnerTorsoTopY) * 1000f;
                                breastTorsoSamples++;
                            }

                            // Audit Milltina UpperArm/Forearm (strict <= -3.5mm) vs Hand/Finger wrap (hugging skin contact <= -6.0mm)
                            float frameArmMinMm = float.PositiveInfinity;
                            float frameHandMinMm = float.PositiveInfinity;
                            for (int ai = 0; ai < armShaftPosW.Length; ai++)
                            {
                                Vector3 awp = armShaftPosW[ai];
                                float bestP2 = float.MaxValue;
                                int bestPi = -1;
                                for (int pi = 0; pi < partnerLegPosW.Count; pi++)
                                {
                                    float d2 = (awp - partnerLegPosW[pi]).sqrMagnitude;
                                    if (d2 < bestP2) { bestP2 = d2; bestPi = pi; }
                                }
                                if (bestPi >= 0)
                                {
                                    float dist = Mathf.Sqrt(bestP2);
                                    Vector3 pwp = partnerLegPosW[bestPi];
                                    Vector3 pwn = partnerLegNrmW[bestPi];
                                    float signedDepthM = Vector3.Dot(awp - pwp, pwn);
                                    bool insideLeg = dist < 0.095f && signedDepthM < 0f;
                                    float signedMm = (insideLeg ? signedDepthM : dist) * 1000f;
                                    if (signedMm < frameArmMinMm) frameArmMinMm = signedMm;
                                    if (signedMm < minArmShaftClearMm)
                                    {
                                        minArmShaftClearMm = signedMm;
                                        worstLegArmPartnerPos = pwp;
                                        worstLegArmMillPos = awp;
                                        worstLegArmPart = ClassifyPartnerLegBone(pwp, pLUL, pLLL, pLFt, pRUL, pRLL, pRFt);
                                        worstLegArmMillPart = ClassifyMilltinaArmBone(awp, anim);
                                    }
                                    if (insideLeg && signedDepthM < -0.0035f) frameArmShaftPen++;
                                }
                            }
                            for (int hi = 0; hi < handPosW.Length; hi++)
                            {
                                Vector3 hwp = handPosW[hi];
                                float bestP2 = float.MaxValue;
                                int bestPi = -1;
                                for (int pi = 0; pi < partnerLegPosW.Count; pi++)
                                {
                                    float d2 = (hwp - partnerLegPosW[pi]).sqrMagnitude;
                                    if (d2 < bestP2) { bestP2 = d2; bestPi = pi; }
                                }
                                if (bestPi >= 0)
                                {
                                    float dist = Mathf.Sqrt(bestP2);
                                    Vector3 pwp = partnerLegPosW[bestPi];
                                    Vector3 pwn = partnerLegNrmW[bestPi];
                                    float signedDepthM = Vector3.Dot(hwp - pwp, pwn);
                                    bool insideLeg = dist < 0.095f && signedDepthM < 0f;
                                    float signedMm = (insideLeg ? signedDepthM : dist) * 1000f;
                                    if (signedMm < frameHandMinMm) frameHandMinMm = signedMm;
                                    if (signedMm < minHandWrapClearMm) minHandWrapClearMm = signedMm;
                                    if (insideLeg && signedDepthM < -0.0060f) frameHandWrapPen++;
                                }
                            }
                            if (frameArmMinMm < 900f && frameArmMinMm > maxFrameArmGapMm) maxFrameArmGapMm = frameArmMinMm;
                            if (frameHandMinMm < 900f && frameHandMinMm > maxFrameHandGapMm) maxFrameHandGapMm = frameHandMinMm;
                            if (vIdx == 0 && (f % 12 == 0))
                            {
                                Transform rHandT = anim.GetBoneTransform(HumanBodyBones.RightHand);
                                Transform rShT = anim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                                var stI = anim.GetCurrentAnimatorStateInfo(0);
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "FOREARM_RUNTIME_TRACE[v0 f={0:D3}]: normT={1:F3} HipsY={2:F4} RSh=({3:F3},{4:F3},{5:F3}) RHand=({6:F3},{7:F3},{8:F3}) ArmMin={9:F1}mm HandMin={10:F1}mm",
                                    f, stI.normalizedTime, flgCtrl.LastHipsWorldPos.y,
                                    rShT != null ? rShT.position.x : 0f, rShT != null ? rShT.position.y : 0f, rShT != null ? rShT.position.z : 0f,
                                    rHandT != null ? rHandT.position.x : 0f, rHandT != null ? rHandT.position.y : 0f, rHandT != null ? rHandT.position.z : 0f,
                                    frameArmMinMm, frameHandMinMm));
                            }
                            if (frameLegTorsoPen > maxLegTorsoPenVerts) maxLegTorsoPenVerts = frameLegTorsoPen;
                            if (frameArmShaftPen > maxArmShaftPenVerts) maxArmShaftPenVerts = frameArmShaftPen;
                            if (frameHandWrapPen > maxHandWrapPenVerts) maxHandWrapPenVerts = frameHandWrapPen;
                        }
                    }

                    // Dynamic parent Transform move + rotate test
                    Vector3 savedPos = charGo.transform.position;
                    Quaternion savedRot = charGo.transform.rotation;
                    Vector3 relPartnerBefore = Quaternion.Inverse(savedRot) * (flgCtrl.LastPartnerWorldPos - savedPos);
                    Vector3 relPlugBefore = Quaternion.Inverse(savedRot) * (flgCtrl.LastPlugBaseWorld - savedPos);
                    Vector3 movedPos = savedPos + new Vector3(1.20f, 0.35f, -0.80f);
                    Quaternion movedRot = Quaternion.Euler(0f, 45f, 0f) * savedRot;
                    charGo.transform.SetPositionAndRotation(movedPos, movedRot);
                    flgCtrl.StepPreSoftBody();
                    Vector3 expectedPartnerW = movedPos + movedRot * relPartnerBefore;
                    Vector3 expectedPlugW = movedPos + movedRot * relPlugBefore;
                    float parentErrMm = Mathf.Max(
                        Vector3.Distance(flgCtrl.LastPartnerWorldPos, expectedPartnerW),
                        Vector3.Distance(flgCtrl.LastPlugBaseWorld, expectedPlugW)) * 1000f;
                    charGo.transform.SetPositionAndRotation(savedPos, savedRot);
                    flgCtrl.StepPreSoftBody();

                    // Instant showPartnerMeshInPlayMode toggle (Renderer.enabled only; GameObject stays active for eye POV)
                    flgCtrl.SetShowPartnerMeshInPlayMode(false);
                    bool hiddenOk = pGo != null && pGo.activeSelf && ArePartnerRenderersInState(pGo, false) && plugGo != null && plugGo.activeSelf;
                    flgCtrl.SetShowPartnerMeshInPlayMode(true);
                    bool shownOk = pGo != null && pGo.activeSelf && ArePartnerRenderersInState(pGo, true);
                    bool toggleOk = hiddenOk && shownOk;

                    float avgPlugFrac = plugFracSamples > 0 ? (sumPlugFrac / plugFracSamples) : -1f;
                    float avgBreastTorsoGapMm = breastTorsoSamples > 0 ? (sumBreastTorsoGapMm / breastTorsoSamples) : 999f;
                    float avgCleavageGapMm = cleavageSamples > 0 ? (sumCleavageGapMm / cleavageSamples) : 999f;
                    float avgFrontCleavageGapMm = frontCleavageSamples > 0 ? (sumFrontCleavageGapMm / frontCleavageSamples) : 999f;
                    float hipYSpanMm = (maxHipY - minHipY) * 1000f;
                    bool matOk = pMatsTotal > 0 && pMatsWithTex == pMatsTotal && pErrShaders == 0;
                    bool floorOk = Mathf.Abs(floorMinY) <= 0.005f;
                    bool clearOk = maxPlugTorsoPenVerts == 0 && maxLegTorsoPenVerts == 0
                        && maxArmShaftPenVerts == 0 && maxHandWrapPenVerts == 0
                        && maxArmStepDeg <= 4.5f && maxFrameHandGapMm <= 2.5f;
                    bool pass = activeOk && matOk && floorOk && dentOk == 120 && squishOk
                        && hipYSpanMm >= 20.0f && maxFootSlideMm <= 1.0f
                        && parentErrMm <= 0.10f && toggleOk && clearOk;
                    totalChecked++;
                    if (pass) totalPass++;

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "FOREARM_RUNTIME_DIAG[v{0}]: Pass={1} Active={2} Mats={3}/{4} ErrSh={5} FloorMinY={6:F2}mm Dent={7}/120 Squish={8} HipYSpan={9:F1}mm FootSlide={10:F2}mm ParentErr={11:F3}mm Toggle={12} SupportY={13:F4}m | PlugTorso={14:F1}mm(Pen={15}) PlugFrac={20:F2} BreastTorsoGap={21:F1}mm CleavageGap={25:F1}mm FrontCleavage={26:F1}mm LegTorso={16:F1}mm(Pen={17}) ArmShaft={18:F1}..{27:F1}mm(Pen={19}) HandWrap={22:F1}..{28:F1}mm(Pen={23}) MaxArmStep={24:F2}deg",
                        vIdx, pass, activeOk, pMatsWithTex, pMatsTotal, pErrShaders,
                        floorMinY * 1000f, dentOk, squishOk, hipYSpanMm, maxFootSlideMm, parentErrMm, toggleOk, flgCtrl.LastSupportSurfaceWorldY,
                        minPlugTorsoClearMm, maxPlugTorsoPenVerts, minLegTorsoClearMm, maxLegTorsoPenVerts,
                        minArmShaftClearMm, maxArmShaftPenVerts, avgPlugFrac, avgBreastTorsoGapMm, minHandWrapClearMm, maxHandWrapPenVerts, maxArmStepDeg, avgCleavageGapMm, avgFrontCleavageGapMm, maxFrameArmGapMm, maxFrameHandGapMm));
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "FOREARM_RUNTIME_DETAIL[v{0}]: PlugBase=({1:F3},{2:F3},{3:F3}) PlugAxis=({4:F2},{5:F2},{6:F2}) PlugHit=({7:F3},{8:F3},{9:F3})@t={10:F2} | LegTorso={11}@P({12:F3},{13:F3},{14:F3})/M({15:F3},{16:F3},{17:F3}) | LegArm={18}vs{25}@P({19:F3},{20:F3},{21:F3})/M({22:F3},{23:F3},{24:F3})",
                        vIdx,
                        flgCtrl.LastPlugBaseWorld.x, flgCtrl.LastPlugBaseWorld.y, flgCtrl.LastPlugBaseWorld.z,
                        flgCtrl.LastPlugAxisWorld.x, flgCtrl.LastPlugAxisWorld.y, flgCtrl.LastPlugAxisWorld.z,
                        worstPlugTorsoMillPos.x, worstPlugTorsoMillPos.y, worstPlugTorsoMillPos.z, worstPlugTorsoT,
                        worstLegTorsoPart, worstLegTorsoPartnerPos.x, worstLegTorsoPartnerPos.y, worstLegTorsoPartnerPos.z,
                        worstLegTorsoMillPos.x, worstLegTorsoMillPos.y, worstLegTorsoMillPos.z,
                        worstLegArmPart, worstLegArmPartnerPos.x, worstLegArmPartnerPos.y, worstLegArmPartnerPos.z,
                        worstLegArmMillPos.x, worstLegArmMillPos.y, worstLegArmMillPos.z, worstLegArmMillPart));

                    // Clean exit verification: transition to Kneel (PostureMode=0, MotionIndex=0)
                    anim.SetInteger("PostureMode", 0);
                    anim.SetInteger("MotionIndex", 0);
                    for (int w = 0; w < 20; w++)
                    {
                        anim.Update(dt);
                        flgCtrl.StepPreSoftBody();
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }

                    bool flgInactive = !flgCtrl.ForearmLegGrabActive && flgCtrl.ActivePartnerInstance == null && flgCtrl.ActivePlugRoot == null;
                    var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                    if (kneelCtrl != null) kneelCtrl.ForceClearKneelStates(true);
                    flgCtrl.ForceClearForearmLegGrabStates(true);
                    bool gpzClean = !gpz.externalUndersideSquishEnabled
                        && gpz.worldPlugTransform == origPlugTf
                        && gpz.enableSoftPlugTilt == origSoftTilt;
                    bool exitClean = flgInactive && gpzClean;
                    if (exitClean) exitCleanCount++;

                    Debug.Log($"FOREARM_RUNTIME_EXIT[v{vIdx}]: Clean={exitClean} Active={flgCtrl.ForearmLegGrabActive} UndersideSquish={gpz.externalUndersideSquishEnabled} PlugRestored={gpz.worldPlugTransform == origPlugTf}");
                    if (!exitClean) throw new InvalidOperationException($"Residual ForearmLegGrab state after exit on variant {vIdx}.");
                }

                bool allOk = (totalPass == totalChecked) && (exitCleanCount == 3);
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"" + (allOk ? "ok" : "fail") + "\""
                    + ",\"checked_variants\":" + totalChecked
                    + ",\"passed_variants\":" + totalPass
                    + ",\"exit_clean_variants\":" + exitCleanCount + "}");
                exitCode = allOk ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("FOREARM_RUNTIME_VERIFY_ERROR: " + ex);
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
        /// ForearmLegGrabPartnerController + CharacterMotionController (PostureMode=1, MotionIndex=7)
        /// for the specified body variant (0=Cow100, 1=Cow0, 2=PlusXL).
        /// </summary>
        public static void RecordForearmLegGrabRuntimePreviewBatch()
        {
            int exitCode = 1;
            var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();
            var springBackups = new List<(VRMSpringBone sp, VRMSpringBone.SpringBoneUpdateType origType)>();
            var smrBackups = new List<(SkinnedMeshRenderer smr, SkinQuality origQual, bool origOffscreen, bool origRecalc)>();
            ForearmLegGrabPartnerController flgCtrlRef = null;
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
                    throw new InvalidOperationException("GPU rendering required for RecordForearmLegGrabRuntimePreviewBatch. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                int vIdx = Mathf.Clamp(int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture), 0, 2);
                int totalFrames = Mathf.Clamp(int.Parse(GetArg(args, "-videoFrames", "120"), CultureInfo.InvariantCulture), 30, 240);
                int fps = Mathf.Clamp(int.Parse(GetArg(args, "-videoFps", "30"), CultureInfo.InvariantCulture), 15, 60);
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                string vTag = vIdx == 0 ? "cow100" : (vIdx == 1 ? "cow0" : "plusxl");
                string outMp4Arg = GetArg(args, "-outputMp4", $"work_unity/previews/seiza008_runtime_{vTag}_v01.mp4");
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
                var flgCtrl = charGo.GetComponent<ForearmLegGrabPartnerController>();
                flgCtrlRef = flgCtrl;
                if (flgCtrl == null || !flgCtrl.isCalibrated)
                    throw new InvalidOperationException($"ForearmLegGrabPartnerController uncalibrated on variant {vIdx}.");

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
                flgCtrl.CacheReferences();

                anim.SetInteger("PostureMode", 1);
                anim.SetInteger("MotionIndex", 7);

                float dt = 1f / fps;
                for (int w = 0; w < 30; w++)
                {
                    anim.Update(dt);
                    flgCtrl.StepPreSoftBody();
                    rig.StepHandFit(dt);
                    foreach (var sp in springBones) sp.ManualUpdate(dt);
                    ctrl.StepSoftBody(dt);
                    gpz.ApplyGPZContactsToRenderer();
                }

                GameObject pGo = flgCtrl.ActivePartnerInstance;
                GameObject plugGo = flgCtrl.ActivePlugRoot;
                if (pGo == null || plugGo == null)
                    throw new InvalidOperationException($"Partner or plug did not activate for Seiza_008 v{vIdx}.");

                var millSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                for (int i = 0; i < millSmrs.Length; i++)
                {
                    smrBackups.Add((millSmrs[i], millSmrs[i].quality, millSmrs[i].updateWhenOffscreen, millSmrs[i].forceMatrixRecalculationPerRender));
                    millSmrs[i].quality = SkinQuality.Bone4;
                    millSmrs[i].forceMatrixRecalculationPerRender = true;
                    millSmrs[i].updateWhenOffscreen = true;
                }
                var partnerSmrs = pGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                for (int i = 0; i < partnerSmrs.Length; i++)
                {
                    smrBackups.Add((partnerSmrs[i], partnerSmrs[i].quality, partnerSmrs[i].updateWhenOffscreen, partnerSmrs[i].forceMatrixRecalculationPerRender));
                    partnerSmrs[i].quality = SkinQuality.Bone4;
                    partnerSmrs[i].forceMatrixRecalculationPerRender = true;
                    partnerSmrs[i].updateWhenOffscreen = true;
                }

                var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(millSmrs);
                if (mSwapped != null) swappedMats.AddRange(mSwapped);
                var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(partnerSmrs);
                if (pSwapped != null) swappedMats.AddRange(pSwapped);

                Shader litSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                plugMat = new Material(litSh) { hideFlags = HideFlags.HideAndDontSave };
                if (plugMat.HasProperty("_BaseColor")) plugMat.SetColor("_BaseColor", new Color(0.84f, 0.78f, 0.76f, 1.0f));
                if (plugMat.HasProperty("_Color")) plugMat.SetColor("_Color", new Color(0.84f, 0.78f, 0.76f, 1.0f));
                if (plugMat.HasProperty("_Smoothness")) plugMat.SetFloat("_Smoothness", 0.25f);

                visualPlugCapsule = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                visualPlugCapsule.name = "__ForearmLegGrabVisualPlug";
                var col = visualPlugCapsule.GetComponent<Collider>();
                if (col != null) UnityEngine.Object.DestroyImmediate(col);
                visualPlugCapsule.GetComponent<MeshRenderer>().sharedMaterial = plugMat;
                visualPlugCapsule.transform.SetParent(plugGo.transform, false);
                visualPlugCapsule.transform.localPosition = new Vector3(0f, 0f, 0.135f * 0.5f);
                visualPlugCapsule.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                visualPlugCapsule.transform.localScale = new Vector3(0.017f * 2f, 0.135f * 0.5f, 0.017f * 2f);

                camGo = new GameObject("__ForearmLegGrabPreviewCam");
                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                cam.fieldOfView = 32f;
                cam.nearClipPlane = 0.04f;
                cam.farClipPlane = 30f;

                rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32) { hideFlags = HideFlags.HideAndDontSave };
                panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                combined = new Texture2D(panelW * 2, panelH * 2 + headerH, TextureFormat.RGB24, false) { hideFlags = HideFlags.HideAndDontSave };
                cam.targetTexture = rt;

                // Progressive GPU warm-up (RTX 50-series TDR guard)
                foreach (var s in millSmrs) s.enabled = false;
                foreach (var ps in partnerSmrs) ps.enabled = false;
                cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                foreach (var s in millSmrs)
                {
                    s.enabled = true;
                    cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                }
                foreach (var ps in partnerSmrs)
                {
                    ps.enabled = true;
                    cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                }

                tempFramesDir = Path.Combine(projectRoot, "work_unity", "previews", "_tmp_seiza008_rt_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                Directory.CreateDirectory(tempFramesDir);

                // Fixed camera targets anchored to Milltina root so plug-only shifts remain visually obvious
                Vector3 millPos0 = charGo.transform.position;
                Vector3 bMid0 = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
                Vector3 fullCenter = new Vector3(millPos0.x, 0.34f, millPos0.z - 0.04f);
                Vector3 cleavClose = new Vector3(millPos0.x, 0.31f, bMid0.z + 0.02f);

                void RenderPanel(int colIdx, int rowFromTop, Vector3 target, float azDeg, float elDeg, float dist, string label)
                {
                    float azR = azDeg * Mathf.Deg2Rad;
                    float elR = elDeg * Mathf.Deg2Rad;
                    Vector3 offset = new Vector3(
                        Mathf.Sin(azR) * Mathf.Cos(elR),
                        Mathf.Sin(elR),
                        Mathf.Cos(azR) * Mathf.Cos(elR)) * dist;
                    cam.transform.position = target + offset;
                    cam.transform.LookAt(target, Vector3.up);
                    cam.Render();
                    RenderTexture.active = rt;
                    panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false);
                    panelTex.Apply(false);
                    RenderTexture.active = null;

                    int dstX = colIdx * panelW;
                    int dstY = (1 - rowFromTop) * panelH;
                    combined.SetPixels32(dstX, dstY, panelW, panelH, panelTex.GetPixels32());
                    LipsyncPipelineTool.FillRect(combined, dstX, rowFromTop * panelH + headerH, panelW, 24, new Color32(16, 18, 24, 220));
                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, dstX + 8, rowFromTop * panelH + headerH + 6, 2, label, new Color32(235, 245, 255, 255));
                }

                int dentFrames = 0;
                for (int f = 0; f < totalFrames; f++)
                {
                    anim.Update(dt);
                    flgCtrl.StepPreSoftBody();
                    rig.StepHandFit(dt);
                    foreach (var sp in springBones) sp.ManualUpdate(dt);
                    ctrl.StepSoftBody(dt);
                    gpz.ApplyGPZContactsToRenderer();
                    if (gpz.LastDentActive) dentFrames++;

                    LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));
                    RenderPanel(0, 0, fullCenter, 86f, 8f, 1.58f, "RIGHT SIDE");
                    RenderPanel(1, 0, fullCenter, 36f, 26f, 1.56f, "FRONT-3/4");
                    RenderPanel(0, 1, cleavClose, 0f, 10f, 0.56f, "FRONT CLEAVAGE");
                    RenderPanel(1, 1, cleavClose, 44f, 18f, 0.68f, "CLOSE-UP 3/4");

                    string header = $"[03-7] PZ1_Seiza_008_ForearmLegGrab | {vTag.ToUpperInvariant()} | F={f + 1:D3}/{totalFrames:D3}";
                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, header, new Color32(255, 240, 160, 255));
                    combined.Apply(false);
                    File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{f:D4}.png"), combined.EncodeToPNG());
                }

                flgCtrl.ForceClearForearmLegGrabStates(true);

                string outDir = Path.GetDirectoryName(outMp4Path);
                if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                string inPattern = Path.Combine(tempFramesDir, "frame_%04d.png");
                var psi = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = ffmpegExe,
                    Arguments = $"-y -framerate {fps} -i \"{inPattern}\" -c:v libx264 -pix_fmt yuv420p -crf 22 -movflags +faststart \"{outMp4Path}\"",
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var proc = System.Diagnostics.Process.Start(psi))
                {
                    string stderr = proc.StandardError.ReadToEnd();
                    proc.WaitForExit();
                    if (proc.ExitCode != 0)
                        throw new InvalidOperationException($"ffmpeg failed (exit={proc.ExitCode}): {stderr}");
                }

                long fileBytes = new FileInfo(outMp4Path).Length;
                string normMp4 = outMp4Path.Replace("\\", "/");
                string durStr = ((float)totalFrames / fps).ToString("F2", CultureInfo.InvariantCulture);
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"ok\""
                    + ",\"variant\":\"" + vTag + "\""
                    + ",\"frames\":" + totalFrames
                    + ",\"fps\":" + fps
                    + ",\"duration_sec\":" + durStr
                    + ",\"dent_frames\":" + dentFrames
                    + ",\"file_size_bytes\":" + fileBytes
                    + ",\"output_mp4\":\"" + normMp4 + "\"}");
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("FOREARM_RUNTIME_PREVIEW_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (flgCtrlRef != null) flgCtrlRef.ForceClearForearmLegGrabStates(true);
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
                foreach (var s in swappedMats)
                {
                    if (s.mat != null && s.origSh != null)
                    {
                        s.mat.shader = s.origSh;
                        s.mat.renderQueue = s.origQ;
                    }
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

        private static void RebakeForearmLegGrabUpperLimbsInPlace(
            Animator animator,
            AnimationClip srcClip,
            SupinePartnerForearmBridgeSolver solver,
            SupinePartnerForearmBridgeSolver.ThighGrabConfig grabCfg,
            float effectiveLiftM,
            float strokeCycles,
            string dstClipAssetPath)
        {
            float fps = Mathf.Max(15f, srcClip.frameRate > 1f ? srcClip.frameRate : 30f);
            int numIntervals = Mathf.Max(30, Mathf.RoundToInt(srcClip.length * fps));
            string[] muscleNames = HumanTrait.MuscleName;
            int muscleCount = muscleNames.Length;
            bool[] isUpperLimbMuscle = new bool[muscleCount];
            for (int m = 0; m < muscleCount; m++)
            {
                string mn = muscleNames[m];
                isUpperLimbMuscle[m] =
                    mn.IndexOf("Shoulder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mn.IndexOf("Arm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mn.IndexOf("Forearm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mn.IndexOf("Hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mn.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mn.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mn.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mn.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    mn.IndexOf("Little", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            float[,] sampledMuscles = new float[numIntervals + 1, muscleCount];
            var poseHandler = new HumanPoseHandler(animator.avatar, animator.transform);
            var hp = new HumanPose();
            var graph = PlayableGraph.Create("RebakeForearmLegGrabUpperLimbs");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                var aPlay = AnimationClipPlayable.Create(graph, srcClip);
                // Match production AnimatorState.iKOnFeet = true on PZ1_Seiza_008_ForearmLegGrab so shoulder height matches 100%!
                aPlay.SetApplyFootIK(true);
                aPlay.SetApplyPlayableIK(false);
                aOut.SetSourcePlayable(aPlay);
                graph.Play();

                float worstForearmClearMm = float.MaxValue;
                float minPalmClearMm = float.MaxValue;
                float maxWristBendDeg = 0f;
                for (int f = 0; f <= numIntervals; f++)
                {
                    float u = (float)f / numIntervals;
                    double sampleT = (f == numIntervals) ? 0.0 : (u * srcClip.length);
                    aPlay.SetTime(sampleT);
                    graph.Evaluate(0f);

                    float lift01 = (f == 0 || f == numIntervals)
                        ? 0f
                        : (0.5f * (1f - Mathf.Cos(2f * Mathf.PI * strokeCycles * u)));
                    solver.StepLegGrabLiftPose(animator, lift01, effectiveLiftM, grabCfg, out var gd);
                    if (f == 0)
                    {
                        Transform mLS = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                        Transform pRUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                        Transform pRLL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                        Transform pRFt = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "FOREARM_CALIB_GEOM_F0: S=({0:F3},{1:F3},{2:F3}) E=({3:F3},{4:F3},{5:F3}) W=({6:F3},{7:F3},{8:F3}) | ThighA=({9:F3},{10:F3},{11:F3}) Knee=({12:F3},{13:F3},{14:F3}) Foot=({15:F3},{16:F3},{17:F3}) | LClear={18:F1}mm LWristBend={19:F1}deg",
                            mLS.position.x, mLS.position.y, mLS.position.z,
                            gd.LeftElbowWorld.x, gd.LeftElbowWorld.y, gd.LeftElbowWorld.z,
                            gd.LeftHandWorld.x, gd.LeftHandWorld.y, gd.LeftHandWorld.z,
                            pRUL.position.x, pRUL.position.y, pRUL.position.z,
                            pRLL.position.x, pRLL.position.y, pRLL.position.z,
                            pRFt.position.x, pRFt.position.y, pRFt.position.z,
                            gd.LeftForearmMinClearMm, gd.LeftWristBendDeg));
                    }
                    worstForearmClearMm = Mathf.Min(worstForearmClearMm, Mathf.Min(gd.LeftForearmMinClearMm, gd.RightForearmMinClearMm));
                    minPalmClearMm = Mathf.Min(minPalmClearMm, Mathf.Min(gd.LeftPalmToThighSurfaceMm, gd.RightPalmToThighSurfaceMm));
                    maxWristBendDeg = Mathf.Max(maxWristBendDeg, Mathf.Max(gd.LeftWristBendDeg, gd.RightWristBendDeg));

                    poseHandler.GetHumanPose(ref hp);
                    for (int m = 0; m < muscleCount; m++)
                        sampledMuscles[f, m] = hp.muscles[m];
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "FOREARM_CALIB_GRAB_SOLVER: WorstForearmClear={0:F1}mm MinPalmClear={1:F1}mm MaxWristBend={2:F1}deg",
                    worstForearmClearMm, minPalmClearMm, maxWristBendDeg));
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                poseHandler.Dispose();
            }

            // Update curves directly on srcClip asset in place so all GUID references in CharacterMotionController stay 100% intact!
            for (int m = 0; m < muscleCount; m++)
            {
                if (!isUpperLimbMuscle[m]) continue;
                var keys = new Keyframe[numIntervals + 1];
                for (int f = 0; f <= numIntervals; f++)
                {
                    float t = f / fps;
                    float val = (f == numIntervals) ? sampledMuscles[0, m] : sampledMuscles[f, m];
                    keys[f] = new Keyframe(t, val);
                }
                var curve = new AnimationCurve(keys);
                for (int k = 0; k < curve.length; k++)
                    AnimationUtility.SetKeyBroken(curve, k, false);
                for (int k = 0; k < curve.length; k++)
                    curve.SmoothTangents(k, 0f);
                srcClip.SetCurve("", typeof(Animator), muscleNames[m], curve);
            }
            EditorUtility.SetDirty(srcClip);
            AssetDatabase.SaveAssets();
            Debug.Log($"FOREARM_CALIB_REBAKE: Updated upper-limb curves in place on {dstClipAssetPath} ({numIntervals + 1} keys @ {fps:F0}fps)");
        }

        private static void DiagnoseForearmLegGrabUpperLimbsOnly(
            Animator animator,
            AnimationClip srcClip,
            SupinePartnerForearmBridgeSolver solver,
            SupinePartnerForearmBridgeSolver.ThighGrabConfig grabCfg,
            float effectiveLiftM,
            float strokeCycles)
        {
            var graph = PlayableGraph.Create("DiagForearmLegGrabUpperLimbs");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                var aPlay = AnimationClipPlayable.Create(graph, srcClip);
                aPlay.SetApplyFootIK(true);
                aPlay.SetApplyPlayableIK(false);
                aOut.SetSourcePlayable(aPlay);
                graph.Play();
                float worstClear = float.MaxValue, minPalm = float.MaxValue, maxWB = 0f;
                for (int f = 0; f <= 24; f++)
                {
                    float u = f / 24f;
                    aPlay.SetTime((u / strokeCycles) * srcClip.length);
                    graph.Evaluate(0f);
                    float lift01 = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * u));
                    solver.StepLegGrabLiftPose(animator, lift01, effectiveLiftM, grabCfg, out var gd);
                    if (f == 0 || f == 12)
                    {
                        Transform mLS = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                        Transform pRUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                        Transform pRLL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                        Transform pRFt = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "FOREARM_CALIB_GEOM_F{20}: S=({0:F3},{1:F3},{2:F3}) E=({3:F3},{4:F3},{5:F3}) W=({6:F3},{7:F3},{8:F3}) | ThighA=({9:F3},{10:F3},{11:F3}) Knee=({12:F3},{13:F3},{14:F3}) Foot=({15:F3},{16:F3},{17:F3}) | LClear={18:F1}mm LWristBend={19:F1}deg",
                            mLS.position.x, mLS.position.y, mLS.position.z,
                            gd.LeftElbowWorld.x, gd.LeftElbowWorld.y, gd.LeftElbowWorld.z,
                            gd.LeftHandWorld.x, gd.LeftHandWorld.y, gd.LeftHandWorld.z,
                            pRUL.position.x, pRUL.position.y, pRUL.position.z,
                            pRLL.position.x, pRLL.position.y, pRLL.position.z,
                            pRFt.position.x, pRFt.position.y, pRFt.position.z,
                            gd.LeftForearmMinClearMm, gd.LeftWristBendDeg, f));
                    }
                    worstClear = Mathf.Min(worstClear, Mathf.Min(gd.LeftForearmMinClearMm, gd.RightForearmMinClearMm));
                    minPalm = Mathf.Min(minPalm, Mathf.Min(gd.LeftPalmToThighSurfaceMm, gd.RightPalmToThighSurfaceMm));
                    maxWB = Mathf.Max(maxWB, Mathf.Max(gd.LeftWristBendDeg, gd.RightWristBendDeg));
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "FOREARM_CALIB_GRAB_SOLVER: WorstForearmClear={0:F1}mm MinPalmClear={1:F1}mm MaxWristBend={2:F1}deg",
                    worstClear, minPalm, maxWB));
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
            }
        }

        private static string ClassifyPartnerLegBone(
            Vector3 p, Transform lul, Transform lll, Transform lft, Transform rul, Transform rll, Transform rft)
        {
            string best = "Unknown";
            float bestD = float.MaxValue;
            void Check(Transform a, Transform b, string name)
            {
                if (a == null || b == null) return;
                float d = DistPointToSegment(p, a.position, b.position);
                if (d < bestD) { bestD = d; best = name; }
            }
            Check(lul, lll, "L_Thigh");
            Check(lll, lft, "L_Shin");
            Check(rul, rll, "R_Thigh");
            Check(rll, rft, "R_Shin");
            return best;
        }

        private static string ClassifyMilltinaArmBone(Vector3 p, Animator anim)
        {
            if (anim == null) return "Unknown";
            string best = "Unknown";
            float bestD = float.MaxValue;
            void CheckSeg(HumanBodyBones a, HumanBodyBones b, string name)
            {
                Transform ta = anim.GetBoneTransform(a);
                Transform tb = anim.GetBoneTransform(b);
                if (ta == null || tb == null) return;
                float d = DistPointToSegment(p, ta.position, tb.position);
                if (d < bestD) { bestD = d; best = name; }
            }
            void CheckPt(HumanBodyBones a, string name)
            {
                Transform ta = anim.GetBoneTransform(a);
                if (ta == null) return;
                float d = Vector3.Distance(p, ta.position);
                if (d < bestD) { bestD = d; best = name; }
            }
            CheckSeg(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, "L_UpperArm");
            CheckSeg(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, "L_Forearm");
            CheckPt(HumanBodyBones.LeftHand, "L_Hand");
            CheckPt(HumanBodyBones.LeftMiddleProximal, "L_Fingers");
            CheckSeg(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, "R_UpperArm");
            CheckSeg(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, "R_Forearm");
            CheckPt(HumanBodyBones.RightHand, "R_Hand");
            CheckPt(HumanBodyBones.RightMiddleProximal, "R_Fingers");
            return best;
        }

        private static void CollectBreastAndTorsoVertIndices(
            SkinnedMeshRenderer bodySmr,
            Animator anim,
            SoftBodyBreastController ctrl,
            List<int> breastVerts,
            List<int> torsoVerts)
        {
            if (bodySmr == null || bodySmr.sharedMesh == null || anim == null || ctrl == null) return;
            var bones = bodySmr.bones;
            var bws = bodySmr.sharedMesh.boneWeights;
            var breastSet = new HashSet<int>();
            var torsoSet = new HashSet<int>();
            var lTree = ctrl.breastLeft != null ? new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
            var rTree = ctrl.breastRight != null ? new HashSet<Transform>(ctrl.breastRight.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
            var torsoBones = new HashSet<Transform>();
            foreach (var hb in new[] { HumanBodyBones.Hips, HumanBodyBones.Spine, HumanBodyBones.Chest, HumanBodyBones.UpperChest, HumanBodyBones.Neck })
            {
                Transform t = anim.GetBoneTransform(hb);
                if (t != null) torsoBones.Add(t);
            }
            for (int bi = 0; bi < bones.Length; bi++)
            {
                if (bones[bi] == null) continue;
                if (lTree.Contains(bones[bi]) || rTree.Contains(bones[bi])) breastSet.Add(bi);
                else if (torsoBones.Contains(bones[bi])) torsoSet.Add(bi);
            }
            for (int vi = 0; vi < bws.Length; vi++)
            {
                var bw = bws[vi];
                float wB = (breastSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (breastSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                         + (breastSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (breastSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                float wT = (torsoSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (torsoSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                         + (torsoSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (torsoSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                if (wB >= 0.35f) breastVerts.Add(vi);
                if (wT >= 0.45f && wB < 0.10f) torsoVerts.Add(vi);
            }
        }

        private static void MeasureBreastTipAndSternumZ(
            SkinnedMeshRenderer bodySmr,
            Mesh tmpBake,
            List<int> breastVerts,
            List<int> torsoVerts,
            Vector3 plugMidW,
            Vector3 plugBaseW,
            Vector3 plugTipW,
            float plugRadM,
            out float sternumZ,
            out float breastTipZ,
            out float minPlugTorsoMm)
        {
            sternumZ = float.NegativeInfinity;
            breastTipZ = float.NegativeInfinity;
            minPlugTorsoMm = float.PositiveInfinity;
            if (bodySmr == null || tmpBake == null) return;

            bool prevR = bodySmr.forceMatrixRecalculationPerRender;
            bool prevO = bodySmr.updateWhenOffscreen;
            bodySmr.forceMatrixRecalculationPerRender = true;
            bodySmr.updateWhenOffscreen = true;
            bodySmr.BakeMesh(tmpBake, true);
            bodySmr.forceMatrixRecalculationPerRender = prevR;
            bodySmr.updateWhenOffscreen = prevO;

            var verts = tmpBake.vertices;
            Matrix4x4 l2w = bodySmr.transform.localToWorldMatrix;
            for (int i = 0; i < breastVerts.Count; i++)
            {
                Vector3 wp = l2w.MultiplyPoint3x4(verts[breastVerts[i]]);
                if (wp.z > breastTipZ) breastTipZ = wp.z;
            }
            for (int i = 0; i < torsoVerts.Count; i++)
            {
                Vector3 wp = l2w.MultiplyPoint3x4(verts[torsoVerts[i]]);
                if (Mathf.Abs(wp.x - plugMidW.x) < 0.045f && Mathf.Abs(wp.y - plugMidW.y) < 0.045f && wp.z > sternumZ)
                    sternumZ = wp.z;
                float dMm = (DistPointToSegment(wp, plugBaseW, plugTipW) - plugRadM) * 1000f;
                if (dMm < minPlugTorsoMm) minPlugTorsoMm = dMm;
            }
        }
    }
}
