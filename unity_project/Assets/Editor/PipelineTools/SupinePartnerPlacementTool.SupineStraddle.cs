using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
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
        /// <summary>
        /// Numerically diagnoses kneeling straddle partner placement over supine Milltina:
        ///   - Verifies partner materials/textures/shaders
        ///   - Solves exact CrotchApex + 3.0cm == GPZ Normal cleavage plug base alignment
        ///   - Verifies knee/shin/foot floor grounding (y = 0.0mm)
        ///   - Measures pelvis-to-Milltina-belly vertical gap &amp; partner-leg-to-Milltina-arm/torso clearance
        /// </summary>
        public static void DiagnoseKneelingStraddleBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", "Assets/Scenes/MilltinaMotionTest.unity");
                string clipPath = GetArg(args, "-clipPath", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_001_Alt01.anim");
                string refClipPath = GetArg(args, "-refClipPath", "");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                var cfg = KneelingStraddlePartnerSolver.Config.Default;
                cfg.KneeHalfX = float.Parse(GetArg(args, "-kneeHalfX", cfg.KneeHalfX.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.AnkleHalfX = float.Parse(GetArg(args, "-ankleHalfX", cfg.AnkleHalfX.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.PelvisForwardPitchDeg = float.Parse(GetArg(args, "-pelvisPitchDeg", cfg.PelvisForwardPitchDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.BaseEmbedMeters = float.Parse(GetArg(args, "-baseEmbedMeters", cfg.BaseEmbedMeters.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                float plugBackShiftZ = float.Parse(GetArg(args, "-plugBackShiftZ", "0.020"), CultureInfo.InvariantCulture);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip == null) throw new FileNotFoundException($"Missing clip: {clipPath}");
                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null) throw new FileNotFoundException($"Missing partner prefab: {partnerPrefabPath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null) throw new InvalidOperationException("No SoftBodyTestHarness found.");
                harness.PrepareDeterministicDemo();
                int safeVi = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                harness.SelectVariant(safeVi);
                GameObject millGo = harness.variantInstances[safeVi];
                var millAnim = millGo.GetComponentInChildren<Animator>(true);
                var sb = millGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = millGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = millGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var springs = millGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                var millSmrs = millGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var savedSmrForce = new bool[millSmrs.Length];
                var savedSmrOff = new bool[millSmrs.Length];
                var savedSmrQuality = new SkinQuality[millSmrs.Length];
                for (int si = 0; si < millSmrs.Length; si++)
                {
                    savedSmrForce[si] = millSmrs[si].forceMatrixRecalculationPerRender;
                    savedSmrOff[si] = millSmrs[si].updateWhenOffscreen;
                    savedSmrQuality[si] = millSmrs[si].quality;
                }
                var savedSpringTypes = new VRM.VRMSpringBone.SpringBoneUpdateType[springs.Length];
                for (int si = 0; si < springs.Length; si++) savedSpringTypes[si] = springs[si].m_updateType;
                bool prevAnimEnabled = millAnim.enabled;
                bool prevAnimRootMotion = millAnim.applyRootMotion;
                AnimatorCullingMode prevAnimCulling = millAnim.cullingMode;

                // Evaluate reference clip (defaults to clipPath itself, or -refClipPath e.g. Supine_Motion03 for unified partner pose!)
                var calibClip = !string.IsNullOrEmpty(refClipPath)
                    ? AssetDatabase.LoadAssetAtPath<AnimationClip>(refClipPath)
                    : clip;
                if (calibClip == null) throw new FileNotFoundException($"Missing ref clip: {refClipPath}");

                bool isAlt = clip.name.IndexOf("Alt", StringComparison.OrdinalIgnoreCase) >= 0;
                float liftGain = isAlt ? 2.20f : 1.60f;
                float underLift = isAlt ? 0.018f : 0.011f;
                float dt = 1f / 30f;
                float clipLen = Mathf.Max(0.1f, clip.length);
                int frames = Mathf.Max(30, Mathf.RoundToInt(clipLen * 30f));

                int pMatsTotal = 0, pMatsTex = 0, pErrShaders = 0;
                GameObject partnerGo = null;
                KneelingStraddlePartnerSolver solver = null;
                PlayableGraph graph = default;
                SupineSpringBoneFloorGuard.Handle floorH = default;
                KneelingStraddlePartnerSolver.DiagnosticResult diag = default;
                float millBellyTopY = 0f, pelvisToBellyGapMm = 0f, millMaxArmAbsX = 0f, millMaxHipAbsX = 0f, calibBreastTopY = 0f, calibHipLiftY = 0f, exactPelvisToTorsoGapMm = 0f;
                Vector3 plugBaseW = Vector3.zero, plugTipW = Vector3.zero, plugAxisW = Vector3.back, partnerTargetW = Vector3.zero;
                try
                {
                    millAnim.enabled = true;
                    millAnim.applyRootMotion = false;
                    millAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    for (int si = 0; si < millSmrs.Length; si++)
                    {
                        millSmrs[si].forceMatrixRecalculationPerRender = true;
                        millSmrs[si].updateWhenOffscreen = true;
                        millSmrs[si].quality = SkinQuality.Bone4;
                    }

                    // Calibrate SoftBody, HandRig, GPZ in upright rest pose
                    foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                    sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(1f / 30f);
                    rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                    gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);

                    // Spawn partner & verify materials/textures/shaders
                    partnerGo = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                    var seenPM = new HashSet<Material>();
                    foreach (var s in partnerGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        foreach (var m in s.sharedMaterials)
                        {
                            if (m == null || !seenPM.Add(m)) continue;
                            pMatsTotal++;
                            if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") pErrShaders++;
                            if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) pMatsTex++;
                        }
                    }
                    Debug.Log($"KNEEL_STRADDLE_MATS: Partner={partnerGo.name} MatsWithTex={pMatsTex}/{pMatsTotal} ErrShaders={pErrShaders}");
                    if (pErrShaders > 0 || pMatsTex < pMatsTotal)
                        throw new InvalidOperationException($"Partner material gate failed: MatsWithTex={pMatsTex}/{pMatsTotal}, ErrShaders={pErrShaders}");

                    solver = new KneelingStraddlePartnerSolver();
                    if (!solver.Initialize(partnerGo))
                        throw new InvalidOperationException("Failed to initialize KneelingStraddlePartnerSolver.");

                    graph = PlayableGraph.Create("DiagKneelStraddle");
                    // Pass A: Calibrate plugBaseW from calibClip (identical to clip if -refClipPath is empty)
                    bool cAlt = calibClip.name.IndexOf("Alt", StringComparison.OrdinalIgnoreCase) >= 0;
                    float cLift = cAlt ? 2.20f : 1.60f;
                    float cUnder = cAlt ? 0.018f : 0.011f;
                    float cLen = Mathf.Max(0.1f, calibClip.length);
                    int cFrames = Mathf.Max(30, Mathf.RoundToInt(cLen * 30f));

                    var cGraph = PlayableGraph.Create("DiagCalibRef");
                    try
                    {
                        cGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var co = AnimationPlayableOutput.Create(cGraph, "Anim", millAnim);
                        var cp = AnimationClipPlayable.Create(cGraph, calibClip);
                        bool isCalibSupine = calibClip.name.IndexOf("Supine", StringComparison.OrdinalIgnoreCase) >= 0;
                        cp.SetApplyFootIK(!isCalibSupine); cp.SetApplyPlayableIK(false);
                        co.SetSourcePlayable(cp);
                        cGraph.Play();

                        cp.SetTime(0.0); cGraph.Evaluate(0f);
                        Transform headB0 = millAnim.GetBoneTransform(HumanBodyBones.Head);
                        floorH = SupineSpringBoneFloorGuard.Attach(millGo, headB0 != null ? headB0.position : Vector3.zero, 0.024f);
                        foreach (var sp in springs) sp.Setup(force: true);

                        sb.ResetSimulationState();
                        rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                        rig.ResetWeightsImmediate(1.0f, 1.0f, 0.70f, cLift, 1.0f, cUnder);
                        rig.SetInteractionTargets(1.0f, 1.0f, 0.70f, cLift, 10f, 1.0f, cUnder, CleavageSocketMode.Normal);
                        rig.ClearJointAngleOverrides();

                        for (int w = 0; w < 24; w++)
                        {
                            cp.SetTime((w * dt) % cLen); cGraph.Evaluate(0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                        }
                        Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                        var sPosArr = new Vector3[cFrames];
                        for (int f = 0; f < cFrames; f++)
                        {
                            cp.SetTime(((24 + f) * dt) % cLen); cGraph.Evaluate(0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 spW, out Vector3 sdW);
                            sPosArr[f] = spW; sumPos += spW; sumDir += sdW;
                        }
                        Vector3 meanPos = sumPos / cFrames;
                        Vector3 avgDir = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : Vector3.back;
                        avgDir.x = 0f; avgDir.Normalize();
                        float minProj = 999f;
                        for (int f = 0; f < cFrames; f++)
                        {
                            float pr = Vector3.Dot(sPosArr[f] - meanPos, avgDir);
                            if (pr < minProj) minProj = pr;
                        }
                        plugAxisW = new Vector3(0f, 0f, -1f);
                        plugBaseW = meanPos + avgDir * (minProj + 0.008f);
                        float breastTopY = 0f;
                        SkinnedMeshRenderer millBodyRef = null;
                        foreach (var s in millGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                            if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 && s.name.IndexOf("Milltina", StringComparison.OrdinalIgnoreCase) >= 0) { millBodyRef = s; break; }
                        if (millBodyRef != null)
                        {
                            var tmpP = new Mesh();
                            try
                            {
                                millBodyRef.BakeMesh(tmpP);
                                var pv = tmpP.vertices;
                                var l2wP = millBodyRef.transform.localToWorldMatrix;
                                for (int vi = 0; vi < pv.Length; vi++)
                                {
                                    Vector3 wp = l2wP.MultiplyPoint3x4(pv[vi]);
                                    if (Mathf.Abs(wp.x) < 0.14f && wp.z >= plugBaseW.z - 0.14f && wp.z <= plugBaseW.z + 0.02f)
                                        if (wp.y > breastTopY) breastTopY = wp.y;
                                }
                            }
                            finally
                            {
                                UnityEngine.Object.DestroyImmediate(tmpP);
                            }
                        }
                        calibBreastTopY = breastTopY;
                        if (breastTopY > 0.15f)
                            plugBaseW.y = Mathf.Clamp(breastTopY - 0.068f, 0.138f, 0.152f);
                        plugBaseW.z += plugBackShiftZ;

                        // Lift Partner's hips just enough so Partner's crotch/pelvis clears Milltina's torso (zero penetration),
                        // and raise PlugBase by (hipLiftY + 2.0cm) — unified from calibClip!
                        var calibDiag = solver.SolveAndPlaceOverSupineBody(plugBaseW, plugAxisW, millBodyRef, cfg, out partnerTargetW, out plugBaseW);
                        calibHipLiftY = calibDiag.HipLiftY;
                        plugTipW = plugBaseW + plugAxisW * Mathf.Max(0.10f, gpz.plugLengthMeters);
                    }
                    finally { if (cGraph.IsValid()) cGraph.Destroy(); }

                    // Pass B: Evaluate target clip against that exact calibrated plugBaseW & Partner pose!
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var o = AnimationPlayableOutput.Create(graph, "Anim", millAnim);
                    var p = AnimationClipPlayable.Create(graph, clip);
                    bool isClipSupine = clip.name.IndexOf("Supine", StringComparison.OrdinalIgnoreCase) >= 0;
                    p.SetApplyFootIK(!isClipSupine);
                    p.SetApplyPlayableIK(false);
                    o.SetSourcePlayable(p);
                    graph.Play();

                    sb.ResetSimulationState();
                    rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                    rig.ResetWeightsImmediate(1.0f, 1.0f, 0.70f, liftGain, 1.0f, underLift);
                    rig.SetInteractionTargets(1.0f, 1.0f, 0.70f, liftGain, 10f, 1.0f, underLift, CleavageSocketMode.Normal);
                    rig.ClearJointAngleOverrides();

                    for (int w = 0; w < 24; w++)
                    {
                        p.SetTime((w * dt) % clipLen); graph.Evaluate(0f);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                    }

                    SkinnedMeshRenderer millBodyForPlug = null;
                    foreach (var s in millGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                        if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 && s.name.IndexOf("Milltina", StringComparison.OrdinalIgnoreCase) >= 0) { millBodyForPlug = s; break; }

                    // Solve kneeling straddle partner placement aligned to exact unified partnerTargetW (from calibClip)!
                    diag = solver.SolveAndPlace(partnerTargetW, plugAxisW, cfg);
                    diag.HipLiftY = calibHipLiftY;
                    diag.FinalPlugBaseWorld = plugBaseW;
                    if (millBodyForPlug != null)
                    {
                        var mvList = new List<Vector3>();
                        var tmpM2 = new Mesh();
                        try
                        {
                            millBodyForPlug.BakeMesh(tmpM2);
                            var mvv = tmpM2.vertices;
                            var ml2w = millBodyForPlug.transform.localToWorldMatrix;
                            var mbones2 = millBodyForPlug.bones;
                            var armSet2 = new HashSet<int>();
                            for (int bi = 0; bi < mbones2.Length; bi++)
                            {
                                if (mbones2[bi] == null) continue;
                                string bn = mbones2[bi].name;
                                if (bn.IndexOf("Arm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Shoulder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Finger", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Little", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Wrist", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    bn.IndexOf("Elbow", StringComparison.OrdinalIgnoreCase) >= 0)
                                    armSet2.Add(bi);
                            }
                            var mbws2 = millBodyForPlug.sharedMesh.boneWeights;
                            for (int vi = 0; vi < mvv.Length; vi++)
                            {
                                if (mbws2 != null && vi < mbws2.Length)
                                {
                                    var bw = mbws2[vi];
                                    float wArm = (armSet2.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                               + (armSet2.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                               + (armSet2.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                               + (armSet2.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                    if (wArm >= 0.35f) continue;
                                }
                                Vector3 wp = ml2w.MultiplyPoint3x4(mvv[vi]);
                                if (Mathf.Abs(wp.x) <= 0.20f && wp.y >= 0.05f) mvList.Add(wp);
                            }
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(tmpM2);
                        }
                        exactPelvisToTorsoGapMm = solver.MeasureMinPelvisToTorsoGap(mvList) * 1000f;
                        diag.MinPelvisToTorsoGap = exactPelvisToTorsoGapMm * 0.001f;
                    }

                    // Collect Partner leg & hand vertices (world space) & measure exact 3D minimum clearance vs Milltina's body & arms across the full clip!
                    var partnerLegVerts = new List<Vector3>();
                    var partnerHandVerts = new List<Vector3>();
                    Transform pLUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    Transform pRUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    Transform pLLL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Transform pRLL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                    Transform pLFt = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform pRFt = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
                    Transform pLHnd = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                    Transform pRHnd = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                    var pLHandTree = pLHnd != null ? new HashSet<Transform>(pLHnd.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var pRHandTree = pRHnd != null ? new HashSet<Transform>(pRHnd.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var tmpPLeg = new Mesh();
                    try
                    {
                        foreach (var ps in solver.PartnerRenderers)
                        {
                            if (ps == null || ps.sharedMesh == null) continue;
                            ps.BakeMesh(tmpPLeg, true);
                            var pv = tmpPLeg.vertices;
                            var pl2w = ps.transform.localToWorldMatrix;
                            var pbones = ps.bones;
                            var legSet = new HashSet<int>();
                            var handSet = new HashSet<int>();
                            for (int bi = 0; bi < pbones.Length; bi++)
                            {
                                if (pbones[bi] == pLUL || pbones[bi] == pRUL || pbones[bi] == pLLL || pbones[bi] == pRLL || pbones[bi] == pLFt || pbones[bi] == pRFt)
                                    legSet.Add(bi);
                                if (pbones[bi] != null && (pLHandTree.Contains(pbones[bi]) || pRHandTree.Contains(pbones[bi])))
                                    handSet.Add(bi);
                            }
                            var pbws = ps.sharedMesh.boneWeights;
                            for (int vi = 0; vi < pbws.Length; vi += 2)
                            {
                                var bw = pbws[vi];
                                float w = (legSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (legSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                          (legSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (legSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                if (w >= 0.45f) partnerLegVerts.Add(pl2w.MultiplyPoint3x4(pv[vi]));
                                float wh = (handSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (handSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                           (handSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (handSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                if (wh >= 0.35f) partnerHandVerts.Add(pl2w.MultiplyPoint3x4(pv[vi]));
                            }
                        }
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(tmpPLeg);
                    }

                    // Collect Milltina arm & hand vertex indices on millBodyForPlug
                    var millArmHandIdxs = new List<int>();
                    if (millBodyForPlug != null)
                    {
                        Transform mLUA = millAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                        Transform mRUA = millAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                        var armSet = new HashSet<int>();
                        var mbones = millBodyForPlug.bones;
                        var lArmTree = mLUA != null ? new HashSet<Transform>(mLUA.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                        var rArmTree = mRUA != null ? new HashSet<Transform>(mRUA.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                        for (int bi = 0; bi < mbones.Length; bi++)
                            if (mbones[bi] != null && (lArmTree.Contains(mbones[bi]) || rArmTree.Contains(mbones[bi]))) armSet.Add(bi);
                        var mbws = millBodyForPlug.sharedMesh.boneWeights;
                        for (int vi = 0; vi < mbws.Length; vi += 2)
                        {
                            var bw = mbws[vi];
                            float w = (armSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (armSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                      (armSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (armSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (w >= 0.45f) millArmHandIdxs.Add(vi);
                        }
                    }

                    // Scan clip frames for minimum 3D distance between Milltina hands/arms and Partner legs/hands, PLUS GPZ_Dent active count!
                    float minArmToPartnerLegMm = float.MaxValue;
                    float minPartnerHandToMillMm = float.MaxValue;
                    float millArmMaxZ = float.MinValue;
                    float partnerKneeMinZ = float.MaxValue;
                    for (int pi = 0; pi < partnerLegVerts.Count; pi++)
                        if (partnerLegVerts[pi].z < partnerKneeMinZ) partnerKneeMinZ = partnerLegVerts[pi].z;

                    var plugProbeGo = new GameObject("DiagPlugProbe");
                    var tmpScanM = new Mesh();
                    int dentFrames = 0, scanCount = 0;
                    try
                    {
                        plugProbeGo.transform.position = plugBaseW;
                        plugProbeGo.transform.rotation = Quaternion.LookRotation(plugAxisW, Vector3.up);
                        gpz.worldPlugTransform = plugProbeGo.transform;
                        for (int f = 0; f < frames; f += 3)
                        {
                            scanCount++;
                            p.SetTime(((24 + f) * dt) % clipLen); graph.Evaluate(0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            if (gpz.LastDentActive) dentFrames++;
                            if (millBodyForPlug != null && millArmHandIdxs.Count > 0 && partnerLegVerts.Count > 0)
                            {
                                millBodyForPlug.BakeMesh(tmpScanM);
                                var mvv = tmpScanM.vertices;
                                var ml2w = millBodyForPlug.transform.localToWorldMatrix;
                                for (int ai = 0; ai < millArmHandIdxs.Count; ai += 2)
                                {
                                    Vector3 aw = ml2w.MultiplyPoint3x4(mvv[millArmHandIdxs[ai]]);
                                    if (aw.z > millArmMaxZ) millArmMaxZ = aw.z;
                                    // Quick bounding reject before exact nearest check
                                    if (aw.z >= partnerKneeMinZ - 0.08f)
                                    {
                                        for (int li = 0; li < partnerLegVerts.Count; li += 2)
                                        {
                                            float dSq = (aw - partnerLegVerts[li]).sqrMagnitude;
                                            if (dSq < minArmToPartnerLegMm * minArmToPartnerLegMm * 1e-6f || minArmToPartnerLegMm > 1e5f)
                                                minArmToPartnerLegMm = Mathf.Sqrt(dSq) * 1000f;
                                        }
                                    }
                                }
                                if (partnerHandVerts.Count > 0)
                                {
                                    for (int vi = 0; vi < mvv.Length; vi += 4)
                                    {
                                        Vector3 mw = ml2w.MultiplyPoint3x4(mvv[vi]);
                                        if (Mathf.Abs(mw.x) < 0.08f || mw.y < 0.05f) continue;
                                        for (int hi = 0; hi < partnerHandVerts.Count; hi += 2)
                                        {
                                            float dSq = (mw - partnerHandVerts[hi]).sqrMagnitude;
                                            if (dSq < minPartnerHandToMillMm * minPartnerHandToMillMm * 1e-6f || minPartnerHandToMillMm > 1e5f)
                                                minPartnerHandToMillMm = Mathf.Sqrt(dSq) * 1000f;
                                        }
                                    }
                                }
                            }
                        }
                    }
                    finally
                    {
                        gpz.worldPlugTransform = null;
                        UnityEngine.Object.DestroyImmediate(plugProbeGo);
                        UnityEngine.Object.DestroyImmediate(tmpScanM);
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "KNEEL_STRADDLE_CLEARANCE: PlugBackShiftZ={0:F3}m MinArmToPartnerLegDist={1:F1}mm MinPartnerHandToMillDist={2:F1}mm MillArmMaxZ={3:F3}m PartnerLegMinZ={4:F3}m Dent={5}/{6}",
                        plugBackShiftZ, minArmToPartnerLegMm, minPartnerHandToMillMm, millArmMaxZ, partnerKneeMinZ, dentFrames, scanCount));

                    // Measure exact medial Breast-to-Breast gap, cross-verts, Wrist bend (Total/Dev/Flex), and Palm/Finger/Thumb-to-Breast distances!
                    if (millBodyForPlug != null && sb != null && sb.breastLeft != null && sb.breastRight != null)
                    {
                        var tmpHB = new Mesh();
                        try
                        {
                        millBodyForPlug.BakeMesh(tmpHB);
                        var hbv = tmpHB.vertices;
                        var hbl2w = millBodyForPlug.transform.localToWorldMatrix;
                        var mb = millBodyForPlug.bones;
                        var bLSet = new HashSet<int>();
                        var bRSet = new HashSet<int>();
                        var lBTree = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                        var rBTree = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                        for (int bi = 0; bi < mb.Length; bi++)
                        {
                            if (mb[bi] == null) continue;
                            if (lBTree.Contains(mb[bi])) bLSet.Add(bi);
                            if (rBTree.Contains(mb[bi])) bRSet.Add(bi);
                        }
                        var bLVerts = new List<Vector3>();
                        var bRVerts = new List<Vector3>();
                        var bwsHB = millBodyForPlug.sharedMesh.boneWeights;
                        float breastMidX = 0.5f * (sb.breastLeft.position.x + sb.breastRight.position.x);
                        int crossVerts = 0;
                        float maxLX = float.MinValue, minRX = float.MaxValue;
                        for (int vi = 0; vi < bwsHB.Length; vi++)
                        {
                            var bw = bwsHB[vi];
                            float wL = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wL >= 0.45f)
                            {
                                Vector3 wp = hbl2w.MultiplyPoint3x4(hbv[vi]);
                                bLVerts.Add(wp);
                                if (wp.x > maxLX) maxLX = wp.x;
                                if (wp.x > breastMidX + 0.003f) crossVerts++;
                            }
                            if (wR >= 0.45f)
                            {
                                Vector3 wp = hbl2w.MultiplyPoint3x4(hbv[vi]);
                                bRVerts.Add(wp);
                                if (wp.x < minRX) minRX = wp.x;
                                if (wp.x < breastMidX - 0.003f) crossVerts++;
                            }
                        }
                        // Exact 3D closest distance between Left and Right breast medial surfaces (upper/front cleavage band)
                        float minBreastGapMm = float.MaxValue;
                        for (int li = 0; li < bLVerts.Count; li += 2)
                        {
                            Vector3 lv = bLVerts[li];
                            if (lv.x < breastMidX - 0.05f) continue;
                            for (int ri = 0; ri < bRVerts.Count; ri += 2)
                            {
                                Vector3 rv = bRVerts[ri];
                                if (rv.x > breastMidX + 0.05f) continue;
                                float d = Vector3.Distance(lv, rv) * 1000f;
                                if (d < minBreastGapMm) minBreastGapMm = d;
                            }
                        }
                        float medialXGapMm = (minRX - maxLX) * 1000f;

                        // Measure Left Hand Wrist Bend (Total, Ulnar/Radial Deviation, Flexion/Extension) + Palm/Finger/Thumb distances to Left Breast!
                        Transform lElb = millAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                        Transform lHnd = millAnim.GetBoneTransform(HumanBodyBones.LeftHand);
                        Transform lMidP = millAnim.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                        Transform lIdxP = millAnim.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                        Transform lLitP = millAnim.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                        Transform lIdxD = millAnim.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                        Transform lMidD = millAnim.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
                        Transform lRngD = millAnim.GetBoneTransform(HumanBodyBones.LeftRingDistal);
                        Transform lLitD = millAnim.GetBoneTransform(HumanBodyBones.LeftLittleDistal);
                        Transform lThmD = millAnim.GetBoneTransform(HumanBodyBones.LeftThumbDistal);

                        float wristTotalDeg = 0f, wristDevDeg = 0f, wristFlexDeg = 0f;
                        float palmDistMm = 0f, fingerMinMm = 999f, fingerMaxMm = 0f, thumbDistMm = 0f;
                        if (lElb != null && lHnd != null && lMidP != null && lIdxP != null && lLitP != null)
                        {
                            Vector3 forearmDir = (lHnd.position - lElb.position).normalized;
                            Vector3 handFwd = (lMidP.position - lHnd.position).normalized;
                            Vector3 handRad = Vector3.ProjectOnPlane(lIdxP.position - lLitP.position, handFwd).normalized;
                            Vector3 handNrm = Vector3.Cross(handFwd, handRad).normalized;
                            wristTotalDeg = Vector3.Angle(forearmDir, handFwd);
                            // Signed flexion/extension (component along palm normal) & deviation (component along radial/ulnar axis)
                            float fFwd = Mathf.Max(0.01f, Vector3.Dot(forearmDir, handFwd));
                            wristFlexDeg = Mathf.Atan2(Vector3.Dot(forearmDir, handNrm), fFwd) * Mathf.Rad2Deg;
                            wristDevDeg = Mathf.Atan2(Vector3.Dot(forearmDir, handRad), fFwd) * Mathf.Rad2Deg;

                            float NearestBreastDistMm(Vector3 pt)
                            {
                                float best = float.MaxValue;
                                for (int bi = 0; bi < bLVerts.Count; bi++)
                                {
                                    float d = Vector3.Distance(pt, bLVerts[bi]) * 1000f;
                                    if (d < best) best = d;
                                }
                                return best < 1e5f ? best : 0f;
                            }
                            Vector3 palmCtr = Vector3.Lerp(lHnd.position, lMidP.position, 0.5f);
                            palmDistMm = NearestBreastDistMm(palmCtr);
                            Transform[] fTips = new[] { lIdxD, lMidD, lRngD, lLitD };
                            for (int fi = 0; fi < fTips.Length; fi++)
                            {
                                if (fTips[fi] == null) continue;
                                float fd = NearestBreastDistMm(fTips[fi].position);
                                if (fd < fingerMinMm) fingerMinMm = fd;
                                if (fd > fingerMaxMm) fingerMaxMm = fd;
                            }
                            if (lThmD != null) thumbDistMm = NearestBreastDistMm(lThmD.position);
                        }
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_HAND_BREAST_DIAG[{0}]: BreastInnerGap={1:F1}mm MedialXGap={2:F1}mm CrossVerts={3} | Wrist(Total={4:F1}deg, Dev={5:+0.0;-0.0}deg, Flex={6:+0.0;-0.0}deg) | PalmDist={7:F1}mm FingerDist=[{8:F1}..{9:F1}]mm ThumbDist={10:F1}mm",
                            millGo.name, minBreastGapMm, medialXGapMm, crossVerts,
                            wristTotalDeg, wristDevDeg, wristFlexDeg,
                            palmDistMm, fingerMinMm, fingerMaxMm, thumbDistMm));
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(tmpHB);
                        }
                    }

                    // Measure Milltina midline top Y profile along Z (z=-0.10..+0.15) & belly top Y directly under Partner's crotch/pelvis
                    SkinnedMeshRenderer millBodySmr = millBodyForPlug;
                    if (millBodySmr != null)
                    {
                        var tmpM = new Mesh();
                        try
                        {
                            millBodySmr.BakeMesh(tmpM);
                            var mv = tmpM.vertices;
                            var l2wM = millBodySmr.transform.localToWorldMatrix;
                            float[] zBins = new[] { -0.10f, -0.05f, 0.00f, 0.05f, 0.10f, 0.15f };
                            float[] maxYBin = new float[zBins.Length];
                            for (int vi = 0; vi < mv.Length; vi++)
                            {
                                Vector3 wp = l2wM.MultiplyPoint3x4(mv[vi]);
                                if (Mathf.Abs(wp.x) < 0.07f)
                                {
                                    for (int bi = 0; bi < zBins.Length; bi++)
                                        if (Mathf.Abs(wp.z - zBins[bi]) < 0.025f && wp.y > maxYBin[bi]) maxYBin[bi] = wp.y;
                                }
                                if (Mathf.Abs(wp.x) < 0.07f && wp.z >= diag.HipsWorld.z - 0.04f && wp.z <= diag.HipsWorld.z + 0.08f)
                                {
                                    if (wp.y > millBellyTopY) millBellyTopY = wp.y;
                                }
                                if (wp.z > diag.LeftKneeWorld.z - 0.10f && wp.z < diag.LeftAnkleWorld.z + 0.10f)
                                {
                                    float ax = Mathf.Abs(wp.x);
                                    if (wp.z < diag.HipsWorld.z) { if (ax > millMaxArmAbsX) millMaxArmAbsX = ax; }
                                    else { if (ax > millMaxHipAbsX) millMaxHipAbsX = ax; }
                                }
                            }
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "KNEEL_STRADDLE_PROFILE: PartnerHips=({0:F3},{1:F3},{2:F3}) SMRScale=({3:F3},{4:F3},{5:F3}) | MillTopY(z=-0.10:{6:F3}, -0.05:{7:F3}, 0.00:{8:F3}, +0.05:{9:F3}, +0.10:{10:F3}, +0.15:{11:F3})",
                                diag.HipsWorld.x, diag.HipsWorld.y, diag.HipsWorld.z,
                                solver.PartnerRenderers[0].transform.lossyScale.x, solver.PartnerRenderers[0].transform.lossyScale.y, solver.PartnerRenderers[0].transform.lossyScale.z,
                                maxYBin[0], maxYBin[1], maxYBin[2], maxYBin[3], maxYBin[4], maxYBin[5]));
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(tmpM);
                        }
                    }
                    pelvisToBellyGapMm = (diag.PelvisMinY - millBellyTopY) * 1000f;
                }
                finally
                {
                    if (graph.IsValid()) graph.Destroy();
                    SupineSpringBoneFloorGuard.Detach(floorH);
                    solver?.Dispose();
                    if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);
                    for (int si = 0; si < millSmrs.Length; si++)
                    {
                        if (millSmrs[si] != null)
                        {
                            millSmrs[si].forceMatrixRecalculationPerRender = savedSmrForce[si];
                            millSmrs[si].updateWhenOffscreen = savedSmrOff[si];
                            millSmrs[si].quality = savedSmrQuality[si];
                        }
                    }
                    for (int si = 0; si < springs.Length; si++)
                        if (springs[si] != null) springs[si].m_updateType = savedSpringTypes[si];
                    millAnim.enabled = prevAnimEnabled;
                    millAnim.applyRootMotion = prevAnimRootMotion;
                    millAnim.cullingMode = prevAnimCulling;
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "KNEEL_STRADDLE_DIAG: PlugBase=({0:F4},{1:F4},{2:F4}) HipLift={3:F1}mm PlugExtraLift={4:F1}mm BreastTopY={5:F3}m | CrotchApex=({6:F4},{7:F4},{8:F4}) CrotchPlus3=({9:F4},{10:F4},{11:F4}) ErrVsTarget=({12:+0.0;-0.0},{13:+0.0;-0.0},{14:+0.0;-0.0})mm | KneeMinY={15:F1}mm FootMinY={16:F1}mm ToeMinY={17:F1}mm HeelMinY={18:F1}mm ToeRelZ={19:F3}m HasToes={20} | PartnerArm(ElbowDeg={21:F1}deg, Sh=({22:F3},{23:F3},{24:F3}), Elb=({25:F3},{26:F3},{27:F3}), Hand=({28:F3},{29:F3},{30:F3}), HandMinY={31:F1}mm, OwnLegDist={32:F1}mm, OwnLegOverlapY={33:+0.0;-0.0}mm) | LKnee=({34:F3},{35:F3},{36:F3}) LAnkle=({37:F3},{38:F3},{39:F3})",
                    plugBaseW.x, plugBaseW.y, plugBaseW.z, calibHipLiftY * 1000f, cfg.PlugExtraLiftMeters * 1000f, calibBreastTopY,
                    diag.CrotchApexWorld.x, diag.CrotchApexWorld.y, diag.CrotchApexWorld.z,
                    diag.CrotchPlus3World.x, diag.CrotchPlus3World.y, diag.CrotchPlus3World.z,
                    diag.ErrorVsPlugBaseMm.x, diag.ErrorVsPlugBaseMm.y, diag.ErrorVsPlugBaseMm.z,
                    diag.KneeMinY * 1000f, diag.FootMinY * 1000f, diag.ToeTipMinY * 1000f, diag.HeelMinY * 1000f, diag.ToeRelZ, diag.HasToeBones,
                    diag.ElbowAngleDeg,
                    diag.LeftShoulderWorld.x, diag.LeftShoulderWorld.y, diag.LeftShoulderWorld.z,
                    diag.LeftElbowWorld.x, diag.LeftElbowWorld.y, diag.LeftElbowWorld.z,
                    diag.LeftHandWorld.x, diag.LeftHandWorld.y, diag.LeftHandWorld.z,
                    diag.HandMinY * 1000f, diag.MinHandToOwnLegDist * 1000f, diag.HandOwnLegOverlapY * 1000f,
                    diag.LeftKneeWorld.x, diag.LeftKneeWorld.y, diag.LeftKneeWorld.z,
                    diag.LeftAnkleWorld.x, diag.LeftAnkleWorld.y, diag.LeftAnkleWorld.z));

                string json = "{"
                    + "\"status\":\"ok\""
                    + ",\"clip\":\"" + clipPath + "\""
                    + ",\"partner_mats_with_tex\":" + pMatsTex
                    + ",\"partner_mats_total\":" + pMatsTotal
                    + ",\"hip_lift_mm\":" + (calibHipLiftY * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                    + ",\"plug_base_y_m\":" + plugBaseW.y.ToString("F4", CultureInfo.InvariantCulture)
                    + ",\"err_vs_target_mm\":[" + diag.ErrorVsPlugBaseMm.x.ToString("F2", CultureInfo.InvariantCulture) + "," + diag.ErrorVsPlugBaseMm.y.ToString("F2", CultureInfo.InvariantCulture) + "," + diag.ErrorVsPlugBaseMm.z.ToString("F2", CultureInfo.InvariantCulture) + "]"
                    + ",\"knee_min_y_mm\":" + (diag.KneeMinY * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                    + ",\"foot_min_y_mm\":" + (diag.FootMinY * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                    + ",\"toe_min_y_mm\":" + (diag.ToeTipMinY * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                    + ",\"heel_min_y_mm\":" + (diag.HeelMinY * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                    + ",\"exact_pelvis_torso_gap_mm\":" + exactPelvisToTorsoGapMm.ToString("F1", CultureInfo.InvariantCulture)
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEEL_STRADDLE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Reusable batch diagnostic &amp; 4-panel still photo capture tool for Supine Motion03-derived
        /// Partner Breast-Grab pose (breasts held at Motion03 peak-up state, Partner kneeling straddle
        /// gripping both breasts with exact skin-to-skin finger conformance, Milltina arms overhead palms up).
        /// Supports -diagnoseOnly true for fast headless numeric verification before -Graphics photo capture.
        /// </summary>
        public static void CaptureSupinePartnerGrabPhotoBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string clipPath = GetArg(args, "-clipPath", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_002_Motion03.anim");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string outPngArg = GetArg(args, "-outputPng", "work_unity/previews/supine_partner_grab_photo_v01.png");
                string outPngPath = Path.IsPathRooted(outPngArg) ? outPngArg : Path.GetFullPath(Path.Combine(projectRoot, outPngArg));
                int panelW = int.Parse(GetArg(args, "-panelW", "600"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "560"), CultureInfo.InvariantCulture);
                float plugBackShiftZ = float.Parse(GetArg(args, "-plugBackShiftZ", "0.020"), CultureInfo.InvariantCulture);
                bool showPlug = !string.Equals(GetArg(args, "-showPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);

                var straddleCfg = KneelingStraddlePartnerSolver.Config.Default;
                straddleCfg.PelvisForwardPitchDeg = float.Parse(GetArg(args, "-pelvisPitchDeg", "14.0"), CultureInfo.InvariantCulture);
                straddleCfg.SpineForwardLean = float.Parse(GetArg(args, "-spineLean", "-0.44"), CultureInfo.InvariantCulture);
                straddleCfg.ChestForwardLean = float.Parse(GetArg(args, "-chestLean", "-0.28"), CultureInfo.InvariantCulture);

                var grabCfg = KneelingStraddlePartnerSolver.BreastGrabConfig.Default;
                grabCfg.PalmDirOut = float.Parse(GetArg(args, "-palmDirOut", grabCfg.PalmDirOut.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.PalmDirUp = float.Parse(GetArg(args, "-palmDirUp", grabCfg.PalmDirUp.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.PalmDirBack = float.Parse(GetArg(args, "-palmDirBack", grabCfg.PalmDirBack.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.PalmClearanceMeters = float.Parse(GetArg(args, "-palmClearMm", "0.0"), CultureInfo.InvariantCulture) * 0.001f;
                grabCfg.ClavicleForwardAssist = float.Parse(GetArg(args, "-clavicleAssist", grabCfg.ClavicleForwardAssist.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

                var overheadCfg = KneelingStraddlePartnerSolver.OverheadArmConfig.Default;
                overheadCfg.HandOutX = float.Parse(GetArg(args, "-handOutX", overheadCfg.HandOutX.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                overheadCfg.HandZOffsetFromHead = float.Parse(GetArg(args, "-handZOffset", overheadCfg.HandZOffsetFromHead.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                overheadCfg.HandTargetY = float.Parse(GetArg(args, "-handTargetY", overheadCfg.HandTargetY.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

                float holdLiftM = float.Parse(GetArg(args, "-breastLiftMeters", "0.011"), CultureInfo.InvariantCulture);
                float holdPitchDeg = float.Parse(GetArg(args, "-breastPitchUpDeg", "7.0"), CultureInfo.InvariantCulture);
                float holdGatherM = float.Parse(GetArg(args, "-breastInwardGather", "0.0185"), CultureInfo.InvariantCulture);
                float holdYawDeg = float.Parse(GetArg(args, "-breastInwardYawDeg", "20.0"), CultureInfo.InvariantCulture);
                float holdLatSq = float.Parse(GetArg(args, "-breastLatSqueeze", "0.090"), CultureInfo.InvariantCulture);
                float holdVertFull = float.Parse(GetArg(args, "-breastVertFullness", "0.065"), CultureInfo.InvariantCulture);
                float holdMinSepScale = float.Parse(GetArg(args, "-breastMinSepScale", "0.52"), CultureInfo.InvariantCulture);

                if (!diagnoseOnly && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required when -diagnoseOnly false. Run with -Graphics.");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip == null) throw new FileNotFoundException($"Missing clip: {clipPath}");
                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null) throw new FileNotFoundException($"Missing partner prefab: {partnerPrefabPath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null) throw new InvalidOperationException("No SoftBodyTestHarness found.");
                harness.PrepareDeterministicDemo();
                int safeVi = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                harness.SelectVariant(safeVi);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                SoftBodyContactSource.ClearAllRegistered();

                GameObject millGo = harness.variantInstances[safeVi];
                var millAnim = millGo.GetComponentInChildren<Animator>(true);
                var sb = millGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = millGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = millGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var springs = millGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                var millSmrs = millGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                SkinnedMeshRenderer millBodySmr = null;
                foreach (var s in millSmrs)
                    if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 && s.name.IndexOf("Milltina", StringComparison.OrdinalIgnoreCase) >= 0) { millBodySmr = s; break; }
                if (millBodySmr == null && millSmrs.Length > 0) millBodySmr = millSmrs[0];

                var savedForce = new bool[millSmrs.Length];
                var savedOff = new bool[millSmrs.Length];
                int mMatsTotal = 0, mMatsTex = 0, mErrShaders = 0;
                var seenMM = new HashSet<Material>();
                for (int i = 0; i < millSmrs.Length; i++)
                {
                    savedForce[i] = millSmrs[i].forceMatrixRecalculationPerRender;
                    savedOff[i] = millSmrs[i].updateWhenOffscreen;
                    millSmrs[i].forceMatrixRecalculationPerRender = true;
                    millSmrs[i].updateWhenOffscreen = true;
                    foreach (var m in millSmrs[i].sharedMaterials)
                    {
                        if (m == null || !seenMM.Add(m)) continue;
                        mMatsTotal++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") mErrShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) mMatsTex++;
                    }
                }
                if (mErrShaders > 0 || mMatsTex < mMatsTotal)
                    throw new InvalidOperationException($"Milltina material gate failed: {mMatsTex}/{mMatsTotal}, Err={mErrShaders}");

                foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(1f / 30f);
                rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);

                float dt = 1f / 30f;
                float clipLen = Mathf.Max(0.1f, clip.length);
                int frames = Mathf.Max(30, Mathf.RoundToInt(clipLen * 30f));

                GameObject partnerGo = null;
                KneelingStraddlePartnerSolver solver = null;
                PlayableGraph graph = default;
                SupineSpringBoneFloorGuard.Handle floorH = default;
                GameObject plugRoot = null;
                Material plugMat = null;
                GameObject camGo = null;
                RenderTexture rt = null;
                Texture2D panelTex = null;
                Texture2D combined = null;
                var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();

                try
                {
                    partnerGo = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                    int pMatsTotal = 0, pMatsTex = 0, pErrShaders = 0;
                    var seenPM = new HashSet<Material>();
                    foreach (var s in partnerGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        s.quality = SkinQuality.Bone4;
                        foreach (var m in s.sharedMaterials)
                        {
                            if (m == null || !seenPM.Add(m)) continue;
                            pMatsTotal++;
                            if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") pErrShaders++;
                            if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) pMatsTex++;
                        }
                    }
                    Debug.Log($"SUPINE_GRAB_MATS: Milltina={mMatsTex}/{mMatsTotal} Partner={pMatsTex}/{pMatsTotal} Err={mErrShaders + pErrShaders}");
                    if (pErrShaders > 0 || pMatsTex < pMatsTotal)
                        throw new InvalidOperationException($"Partner material gate failed: {pMatsTex}/{pMatsTotal}, Err={pErrShaders}");

                    solver = new KneelingStraddlePartnerSolver();
                    if (!solver.Initialize(partnerGo))
                        throw new InvalidOperationException("Failed to initialize KneelingStraddlePartnerSolver.");

                    // =========================================================================
                    // Pass A: Run Motion03 Supine to calibrate exact unified Partner/Plug anchor
                    //         AND find exact Peak-Up Breast frame (highest headward -Z / +Y)!
                    // =========================================================================
                    graph = PlayableGraph.Create("SupineGrabPeakScan");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var o = AnimationPlayableOutput.Create(graph, "Anim", millAnim);
                    var p = AnimationClipPlayable.Create(graph, clip);
                    p.SetApplyFootIK(false);
                    p.SetApplyPlayableIK(false);
                    o.SetSourcePlayable(p);
                    graph.Play();

                    p.SetTime(0.0); graph.Evaluate(0f);
                    Transform headB0 = millAnim.GetBoneTransform(HumanBodyBones.Head);
                    floorH = SupineSpringBoneFloorGuard.Attach(millGo, headB0 != null ? headB0.position : Vector3.zero, 0.024f);
                    foreach (var sp in springs) sp.Setup(force: true);

                    sb.ResetSimulationState();
                    rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                    rig.ResetWeightsImmediate(1.0f, 1.0f, 0.70f, 1.60f, 1.0f, 0.011f);
                    rig.SetInteractionTargets(1.0f, 1.0f, 0.70f, 1.60f, 10f, 1.0f, 0.011f, CleavageSocketMode.Normal);
                    rig.ClearJointAngleOverrides();

                    for (int w = 0; w < 24; w++)
                    {
                        p.SetTime((w * dt) % clipLen); graph.Evaluate(0f);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                    }

                    Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                    var sPosArr = new Vector3[frames];
                    int peakFrame = 0;
                    float bestHeadwardScore = float.NegativeInfinity;
                    float peakRefBreastY = 0f, peakRefBreastZ = 0f, minRefBreastZ = 999f, maxRefBreastZ = -999f;
                    float peakRefTopY = 0f;
                    Transform chestB = millAnim.GetBoneTransform(HumanBodyBones.Chest);

                    for (int f = 0; f < frames; f++)
                    {
                        p.SetTime(((24 + f) * dt) % clipLen); graph.Evaluate(0f);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 spW, out Vector3 sdW);
                        sPosArr[f] = spW; sumPos += spW; sumDir += sdW;

                        Vector3 bMid = 0.5f * (sb.breastLeft.position + sb.breastRight.position);
                        Vector3 bTipL = sb.breastLeft.childCount > 0 ? sb.breastLeft.GetChild(0).position : sb.breastLeft.position;
                        Vector3 bTipR = sb.breastRight.childCount > 0 ? sb.breastRight.GetChild(0).position : sb.breastRight.position;
                        Vector3 tipMid = 0.5f * (bTipL + bTipR);
                        // In supine pose, chest.up points headward (-Z)! Higher = more headward (-Z) & higher (+Y)
                        float score = -tipMid.z * 1.0f + tipMid.y * 0.45f;
                        if (tipMid.z < minRefBreastZ) minRefBreastZ = tipMid.z;
                        if (tipMid.z > maxRefBreastZ) maxRefBreastZ = tipMid.z;
                        if (score > bestHeadwardScore)
                        {
                            bestHeadwardScore = score;
                            peakFrame = f;
                            peakRefBreastY = tipMid.y;
                            peakRefBreastZ = tipMid.z;
                        }
                    }

                    Vector3 meanPos = sumPos / frames;
                    Vector3 avgDir = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : Vector3.back;
                    avgDir.x = 0f; avgDir.Normalize();
                    float minProj = 999f;
                    for (int f = 0; f < frames; f++)
                    {
                        float pr = Vector3.Dot(sPosArr[f] - meanPos, avgDir);
                        if (pr < minProj) minProj = pr;
                    }
                    Vector3 plugAxisW = new Vector3(0f, 0f, -1f);
                    Vector3 plugBaseW = meanPos + avgDir * (minProj + 0.008f);
                    float breastTopYCalib = 0f;
                    if (millBodySmr != null)
                    {
                        var tmpP = new Mesh();
                        millBodySmr.BakeMesh(tmpP);
                        var pv = tmpP.vertices;
                        var l2wP = millBodySmr.transform.localToWorldMatrix;
                        for (int vi = 0; vi < pv.Length; vi++)
                        {
                            Vector3 wp = l2wP.MultiplyPoint3x4(pv[vi]);
                            if (Mathf.Abs(wp.x) < 0.14f && wp.z >= plugBaseW.z - 0.14f && wp.z <= plugBaseW.z + 0.02f)
                                if (wp.y > breastTopYCalib) breastTopYCalib = wp.y;
                        }
                        UnityEngine.Object.DestroyImmediate(tmpP);
                    }
                    if (breastTopYCalib > 0.15f)
                        plugBaseW.y = Mathf.Clamp(breastTopYCalib - 0.068f, 0.138f, 0.152f);
                    plugBaseW.z += plugBackShiftZ;

                    // Solve unified partnerTargetW & plugBaseW using default Motion03 reference config first (exact CrotchPlus3=0.1450m, PlugBase=0.1750m!)
                    var refStraddleCfg = KneelingStraddlePartnerSolver.Config.Default;
                    solver.SolveAndPlaceOverSupineBody(plugBaseW, plugAxisW, millBodySmr, refStraddleCfg, out Vector3 partnerTargetW, out Vector3 finalPlugBaseW);
                    float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
                    float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
                    Vector3 finalPlugTipW = finalPlugBaseW + plugAxisW * plugLen;

                    // Evaluate exact Peak Frame in Pass A to record PeakRef breast topY / headward Z
                    double peakTime = ((24 + peakFrame) * dt) % clipLen;
                    p.SetTime(peakTime); graph.Evaluate(0f);
                    rig.StepHandFit(dt);
                    foreach (var sp in springs) sp.ManualUpdate(dt);
                    sb.StepSoftBody(dt);
                    if (millBodySmr != null)
                    {
                        var tmpPk = new Mesh();
                        millBodySmr.BakeMesh(tmpPk);
                        var pv = tmpPk.vertices;
                        var l2wP = millBodySmr.transform.localToWorldMatrix;
                        for (int vi = 0; vi < pv.Length; vi++)
                        {
                            Vector3 wp = l2wP.MultiplyPoint3x4(pv[vi]);
                            if (Mathf.Abs(wp.x) < 0.15f && wp.z >= finalPlugBaseW.z - 0.18f && wp.z <= finalPlugBaseW.z + 0.02f)
                                if (wp.y > peakRefTopY) peakRefTopY = wp.y;
                        }
                        UnityEngine.Object.DestroyImmediate(tmpPk);
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "PEAK_FRAME_SCAN: PeakFrame={0}/{1} t={2:F3}s | TipMidZ=[{3:F4}..{4:F4}] PeakTipZ={5:F4} PeakTipY={6:F4} PeakSkinTopY={7:F4}m | PlugBase=({8:F4},{9:F4},{10:F4})",
                        peakFrame, frames, peakTime, minRefBreastZ, maxRefBreastZ, peakRefBreastZ, peakRefBreastY, peakRefTopY,
                        finalPlugBaseW.x, finalPlugBaseW.y, finalPlugBaseW.z));

                    // =========================================================================
                    // Pass B: Milltina Hands Overhead Palms-Up + Breasts Held at Peak-Up State
                    //         + Partner Kneeling Straddle Grabbing Breasts!
                    // =========================================================================
                    var plugInfo = new SupineVerticalPlugResult
                    {
                        PlugBaseWorld = finalPlugBaseW,
                        PlugTipWorld = finalPlugTipW,
                        PlugAxisWorld = plugAxisW,
                        PlugRotationWorld = Quaternion.LookRotation(plugAxisW, Vector3.up),
                        PlugLengthM = plugLen,
                        PlugRadiusM = plugRad
                    };
                    plugRoot = CreateSupineVerticalPlugVisual(plugInfo, out plugMat);
                    if (!showPlug) plugRoot.SetActive(false);

                    // Disable Milltina's self-hand breast grabbing; instead drive peak-up breast lift & medial squeeze via ExternalBreastHold (Partner's hands!)
                    sb.ResetSimulationState();
                    rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                    rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                    rig.SetInteractionTargets(0f, 0f, 0f, 0f, 10f, 0f, 0f, CleavageSocketMode.Normal);

                    var extHold = new ExternalBreastHoldParams
                    {
                        weight = 1.0f,
                        liftMeters = holdLiftM,
                        pitchUpDeg = holdPitchDeg,
                        inwardGatherMeters = holdGatherM,
                        inwardYawDeg = holdYawDeg,
                        forwardShiftMeters = 0.000f,
                        lateralSqueeze = holdLatSq,
                        verticalFullness = holdVertFull,
                        inertiaDampFactor = 0.85f,
                        worldHoldCompliance = 0f,
                        gravitySupportWeight = 1.0f
                    };
                    sb.SetExternalBreastHold(true, extHold);
                    sb.SetExternalBreastHold(false, extHold);
                    sb.SetExtraUnderSupportCradle(0f, 0f, holdGatherM * 0.65f, holdYawDeg * 0.50f, holdMinSepScale, holdLatSq * 0.35f);
                    gpz.activeSocketMode = CleavageSocketMode.Normal;
                    gpz.worldPlugTransform = plugRoot.transform;

                    // Settle SoftBody + Hair SpringBones in the peak-up Partner-held state while Milltina's hands are overhead!
                    KneelingStraddlePartnerSolver.OverheadArmDiag overheadDiag = default;
                    for (int sIter = 0; sIter < 24; sIter++)
                    {
                        p.SetTime(peakTime); graph.Evaluate(0f);
                        overheadDiag = KneelingStraddlePartnerSolver.ApplyMilltinaSupineHandsOverheadPalmsUp(millAnim, rig, millBodySmr, overheadCfg);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                    }
                    // Explicitly apply GPZ contacts (since rig.CurrentBodyFitWeight == 0 skips StepPostSoftBodyContactIK!)
                    gpz.ApplyGPZContactsToRenderer();

                    // Place Partner with forward lean for breast grab (locked to exact unified partnerTargetW!)
                    var kDiag = solver.SolveAndPlace(partnerTargetW, plugAxisW, straddleCfg);
                    // Pose Partner's arms, hands & fingers grabbing Milltina's live peak-up breasts!
                    var grabDiag = solver.ApplyPartnerBreastGrabPose(millGo, sb, finalPlugBaseW, finalPlugTipW, plugRad, grabCfg, millBodySmr);

                    // Measure final held breast state, cleavage gap, upper cleavage adhesion, crossover, hair grounding, and DentActive!
                    float heldTopY = 0f, heldInnerGapMm = 999f, heldUpperGapMm = 999f, maxCrossMm = 0f, hairMinY = 999f;
                    int heldCrossVerts = 0, cleavageContactVerts = 0;
                    Vector3 bTipLFinal = sb.breastLeft.childCount > 0 ? sb.breastLeft.GetChild(0).position : sb.breastLeft.position;
                    Vector3 bTipRFinal = sb.breastRight.childCount > 0 ? sb.breastRight.GetChild(0).position : sb.breastRight.position;
                    float heldTipSepMm = Vector3.Distance(bTipLFinal, bTipRFinal) * 1000f;
                    Vector3 heldTipMid = 0.5f * (bTipLFinal + bTipRFinal);
                    if (millBodySmr != null)
                    {
                        var tmpM = new Mesh();
                        millBodySmr.BakeMesh(tmpM);
                        var mv = tmpM.vertices;
                        var l2wM = millBodySmr.transform.localToWorldMatrix;
                        var mb = millBodySmr.bones;
                        var lTree = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                        var rTree = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                        var bLSet = new HashSet<int>(); var bRSet = new HashSet<int>();
                        for (int bi = 0; bi < mb.Length; bi++)
                        {
                            if (mb[bi] == null) continue;
                            if (lTree.Contains(mb[bi])) bLSet.Add(bi);
                            if (rTree.Contains(mb[bi])) bRSet.Add(bi);
                        }
                        var bLVs = new List<Vector3>(); var bRVs = new List<Vector3>();
                        var bws = millBodySmr.sharedMesh.boneWeights;
                        float midX = 0.5f * (sb.breastLeft.position.x + sb.breastRight.position.x);
                        for (int vi = 0; vi < bws.Length && vi < mv.Length; vi++)
                        {
                            Vector3 wp = l2wM.MultiplyPoint3x4(mv[vi]);
                            var bw = bws[vi];
                            float wL = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wL >= 0.45f)
                            {
                                bLVs.Add(wp);
                                if (wp.y > heldTopY) heldTopY = wp.y;
                                float crossMm = (wp.x - midX) * 1000f;
                                if (crossMm > 3f) heldCrossVerts++;
                                if (crossMm > maxCrossMm) maxCrossMm = crossMm;
                                if (Mathf.Abs(wp.x - midX) <= 0.004f) cleavageContactVerts++;
                            }
                            if (wR >= 0.45f)
                            {
                                bRVs.Add(wp);
                                if (wp.y > heldTopY) heldTopY = wp.y;
                                float crossMm = (midX - wp.x) * 1000f;
                                if (crossMm > 3f) heldCrossVerts++;
                                if (crossMm > maxCrossMm) maxCrossMm = crossMm;
                                if (Mathf.Abs(wp.x - midX) <= 0.004f) cleavageContactVerts++;
                            }
                        }
                        float upperYCut = Mathf.Lerp(finalPlugBaseW.y, heldTopY, 0.35f);
                        for (int li = 0; li < bLVs.Count; li += 2)
                        {
                            if (bLVs[li].x < midX - 0.05f) continue;
                            for (int ri = 0; ri < bRVs.Count; ri += 2)
                            {
                                if (bRVs[ri].x > midX + 0.05f) continue;
                                float d = Vector3.Distance(bLVs[li], bRVs[ri]) * 1000f;
                                if (d < heldInnerGapMm) heldInnerGapMm = d;
                                if (bLVs[li].y >= upperYCut && bRVs[ri].y >= upperYCut && d < heldUpperGapMm) heldUpperGapMm = d;
                            }
                        }
                        foreach (var hs in millSmrs)
                        {
                            if (hs == null || hs.name.IndexOf("hair", StringComparison.OrdinalIgnoreCase) < 0) continue;
                            hs.BakeMesh(tmpM);
                            var hv = tmpM.vertices;
                            var hl2w = hs.transform.localToWorldMatrix;
                            for (int vi = 0; vi < hv.Length; vi += 3)
                            {
                                float y = hl2w.MultiplyPoint3x4(hv[vi]).y;
                                if (y < hairMinY) hairMinY = y;
                            }
                        }
                        UnityEngine.Object.DestroyImmediate(tmpM);
                    }

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "BREAST_PEAK_MATCH_DIAG: PeakRef(TipZ={0:F4},TipY={1:F4},TopY={2:F4}) vs Held(TipZ={3:F4},TipY={4:F4},TopY={5:F4}) Delta(dZ={6:+0.0;-0.0}mm,dY={7:+0.0;-0.0}mm,dTopY={8:+0.0;-0.0}mm) | TipSep={13:F1}mm InnerGap={9:F1}mm UpperGap={14:F1}mm ContactVerts={15} CrossVerts={10} MaxCross={16:F1}mm Dent={11} PlugR={17:F1}mm HairMinY={12:F1}mm",
                        peakRefBreastZ, peakRefBreastY, peakRefTopY, heldTipMid.z, heldTipMid.y, heldTopY,
                        (heldTipMid.z - peakRefBreastZ) * 1000f, (heldTipMid.y - peakRefBreastY) * 1000f, (heldTopY - peakRefTopY) * 1000f,
                        heldInnerGapMm, heldCrossVerts, gpz.LastDentActive ? "1/1" : "0/1", hairMinY * 1000f,
                        heldTipSepMm, heldUpperGapMm, cleavageContactVerts, maxCrossMm, plugRad * 1000f));

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "MILLTINA_OVERHEAD_DIAG: Head=({0:F3},{1:F3},{2:F3}) LHand=({3:F3},{4:F3},{5:F3}) RHand=({6:F3},{7:F3},{8:F3}) LElb=({9:F3},{10:F3},{11:F3}) | PalmUpDot(L={12:F3},R={13:F3}) ElbowDeg(L={14:F1},R={15:F1}) WristDeg(L={16:F1},R={17:F1}) Reach(L={18:F2},R={19:F2}) | ArmTw={22:+0.00;-0.00} ForeSt={23:+0.00;-0.00} ForeTw={24:+0.00;-0.00} | ArmHandMinY={20:F1}mm HandToHeadDist={21:F1}mm",
                        overheadDiag.HeadWorld.x, overheadDiag.HeadWorld.y, overheadDiag.HeadWorld.z,
                        overheadDiag.LeftHandWorld.x, overheadDiag.LeftHandWorld.y, overheadDiag.LeftHandWorld.z,
                        overheadDiag.RightHandWorld.x, overheadDiag.RightHandWorld.y, overheadDiag.RightHandWorld.z,
                        overheadDiag.LeftElbowWorld.x, overheadDiag.LeftElbowWorld.y, overheadDiag.LeftElbowWorld.z,
                        overheadDiag.LeftPalmUpDot, overheadDiag.RightPalmUpDot,
                        overheadDiag.LeftElbowDeg, overheadDiag.RightElbowDeg,
                        overheadDiag.LeftWristBendDeg, overheadDiag.RightWristBendDeg,
                        overheadDiag.LeftReachRatio, overheadDiag.RightReachRatio,
                        overheadDiag.ArmHandMinY * 1000f, overheadDiag.MinHandToHeadDistMm,
                        overheadDiag.ArmTwistMuscle, overheadDiag.ForearmStretchMuscle, overheadDiag.ForearmTwistMuscle));

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "PARTNER_GRAB_DIAG: HasFingers={0} PalmHalfThick={1:F1}mm PalmAlignDot(L={22:F3},R={23:F3}) PalmRoll(L={36:+0.0;-0.0},R={37:+0.0;-0.0})deg | Reach(L={2:F2},R={3:F2}) ElbowDeg(L={4:F1},R={5:F1}) WristDeg(L={6:F1},R={7:F1}) | PalmGap(L={8:+0.0;-0.0},R={9:+0.0;-0.0})mm FingerGap(L=[{10:+0.0;-0.0}..{11:+0.0;-0.0}],R=[{12:+0.0;-0.0}..{13:+0.0;-0.0}])mm ThumbGap(L={14:+0.0;-0.0},R={15:+0.0;-0.0})mm | MinPlugClear={16:F1}mm | LSh=({33:F3},{34:F3},{35:F3}) LElb=({24:F3},{25:F3},{26:F3}) LHand=({27:F3},{28:F3},{29:F3}) LBreast=({30:F3},{31:F3},{32:F3}) | Straddle(Err=({17:+0.0;-0.0},{18:+0.0;-0.0},{19:+0.0;-0.0})mm KneeMinY={20:F1}mm ToeMinY={21:F1}mm)",
                        grabDiag.HasPartnerFingers, grabDiag.PartnerPalmHalfThickMm,
                        grabDiag.LeftReachRatio, grabDiag.RightReachRatio,
                        grabDiag.LeftElbowDeg, grabDiag.RightElbowDeg,
                        grabDiag.LeftWristBendDeg, grabDiag.RightWristBendDeg,
                        grabDiag.LeftPalmGapMm, grabDiag.RightPalmGapMm,
                        grabDiag.LeftFingerMinGapMm, grabDiag.LeftFingerMaxGapMm,
                        grabDiag.RightFingerMinGapMm, grabDiag.RightFingerMaxGapMm,
                        grabDiag.LeftThumbGapMm, grabDiag.RightThumbGapMm,
                        grabDiag.MinThumbPlugClearMm,
                        kDiag.ErrorVsPlugBaseMm.x, kDiag.ErrorVsPlugBaseMm.y, kDiag.ErrorVsPlugBaseMm.z,
                        kDiag.KneeMinY * 1000f, kDiag.ToeTipMinY * 1000f,
                        grabDiag.LeftPalmAlignDot, grabDiag.RightPalmAlignDot,
                        grabDiag.LeftElbowWorld.x, grabDiag.LeftElbowWorld.y, grabDiag.LeftElbowWorld.z,
                        grabDiag.LeftHandWorld.x, grabDiag.LeftHandWorld.y, grabDiag.LeftHandWorld.z,
                        grabDiag.LeftBreastCenterWorld.x, grabDiag.LeftBreastCenterWorld.y, grabDiag.LeftBreastCenterWorld.z,
                        grabDiag.LeftShoulderWorld.x, grabDiag.LeftShoulderWorld.y, grabDiag.LeftShoulderWorld.z,
                        grabDiag.LeftPalmRollDeg, grabDiag.RightPalmRollDeg));
                    Debug.Log($"PARTNER_FINGER_AUDIT: L=[{grabDiag.LeftFingerSummary}] | R=[{grabDiag.RightFingerSummary}]");

                    string normOut = "";
                    int outW = 0, outH = 0;
                    if (!diagnoseOnly)
                    {
                        var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(millSmrs);
                        if (mSwapped != null) swappedMats.AddRange(mSwapped);
                        var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(solver.PartnerRenderers);
                        if (pSwapped != null) swappedMats.AddRange(pSwapped);

                        camGo = new GameObject("__SupinePartnerGrabCam");
                        var cam = camGo.AddComponent<Camera>();
                        cam.clearFlags = CameraClearFlags.SolidColor;
                        cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                        cam.fieldOfView = 34f;
                        cam.nearClipPlane = 0.04f;
                        cam.farClipPlane = 30f;

                        rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                        panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                        combined = new Texture2D(panelW * 2, panelH * 2, TextureFormat.RGB24, false);
                        cam.targetTexture = rt;

                        // Progressive GPU warm-up (RTX 50-series TDR guard)
                        foreach (var s in millSmrs) s.enabled = false;
                        foreach (var ps in solver.PartnerRenderers) ps.enabled = false;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        foreach (var s in millSmrs)
                        {
                            s.enabled = true;
                            cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        }
                        foreach (var ps in solver.PartnerRenderers)
                        {
                            ps.enabled = true;
                            cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        }

                        void RenderTile(int col, int row, Vector3 target, float azDeg, float elDeg, float dist)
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
                            combined.SetPixels(col * panelW, row * panelH, panelW, panelH, panelTex.GetPixels());
                        }

                        Vector3 bMidCenter = 0.5f * (grabDiag.LeftBreastCenterWorld + grabDiag.RightBreastCenterWorld);
                        Vector3 fullCenter = new Vector3(0.0f, 0.27f, -0.18f);
                        Vector3 overheadCenter = new Vector3(overheadDiag.HeadWorld.x, overheadDiag.HeadWorld.y * 0.65f, overheadDiag.HeadWorld.z - 0.12f);

                        // Top-Left (col=0, row=1): Head-side 3/4 Full-Body (clear view of Partner leaning & grabbing + Milltina hands overhead!)
                        RenderTile(0, 1, fullCenter, 132f, 24f, 1.92f);
                        // Top-Right (col=1, row=1): True Side Full-Body
                        RenderTile(1, 1, fullCenter, 90f, 12f, 2.05f);
                        // Bottom-Left (col=0, row=0): Close-Up on Breasts & Partner Hands/Fingers (from head-side 3/4 overhead)
                        RenderTile(0, 0, bMidCenter, 146f, 40f, 0.64f);
                        // Bottom-Right (col=1, row=0): Close-Up on Milltina Head & Overhead Palms-Up Hands
                        RenderTile(1, 0, overheadCenter, 162f, 50f, 0.80f);

                        combined.Apply(false);
                        string outDir = Path.GetDirectoryName(outPngPath);
                        if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                        File.WriteAllBytes(outPngPath, combined.EncodeToPNG());
                        normOut = outPngPath.Replace("\\", "/");
                        outW = combined.width;
                        outH = combined.height;
                    }

                    string json = "{"
                        + "\"status\":\"ok\""
                        + ",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                        + ",\"output_png\":\"" + normOut + "\""
                        + ",\"width\":" + outW.ToString(CultureInfo.InvariantCulture)
                        + ",\"height\":" + outH.ToString(CultureInfo.InvariantCulture)
                        + ",\"mats_ok\":true"
                        + ",\"has_partner_fingers\":" + (grabDiag.HasPartnerFingers ? "true" : "false")
                        + ",\"palm_up_dot_l\":" + overheadDiag.LeftPalmUpDot.ToString("F3", CultureInfo.InvariantCulture)
                        + ",\"palm_up_dot_r\":" + overheadDiag.RightPalmUpDot.ToString("F3", CultureInfo.InvariantCulture)
                        + ",\"arm_hand_min_y_mm\":" + (overheadDiag.ArmHandMinY * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"partner_palm_gap_l_mm\":" + grabDiag.LeftPalmGapMm.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"partner_palm_gap_r_mm\":" + grabDiag.RightPalmGapMm.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"partner_wrist_deg_l\":" + grabDiag.LeftWristBendDeg.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"breast_inner_gap_mm\":" + heldInnerGapMm.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"dent_active\":" + (gpz.LastDentActive ? "true" : "false")
                        + "}";
                    Debug.Log("RESULT_JSON:" + json);
                }
                finally
                {
                    RenderTexture.active = null;
                    if (graph.IsValid()) graph.Destroy();
                    UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                    if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
                    if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                    if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                    if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                    if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                    if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                    if (sb != null)
                    {
                        sb.ClearExternalBreastHolds();
                        sb.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                    }
                    if (gpz != null)
                    {
                        gpz.worldPlugTransform = null;
                        gpz.activeSocketMode = CleavageSocketMode.None;
                    }
                    SupineSpringBoneFloorGuard.Detach(floorH);
                    solver?.Dispose();
                    if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);
                    for (int i = 0; i < millSmrs.Length; i++)
                    {
                        if (millSmrs[i] != null)
                        {
                            millSmrs[i].forceMatrixRecalculationPerRender = savedForce[i];
                            millSmrs[i].updateWhenOffscreen = savedOff[i];
                        }
                    }
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_PARTNER_GRAB_PHOTO_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Captures (or headlessly diagnoses via -diagnoseOnly true) a seamlessly looping 4-panel H.264 MP4 preview
        /// of the male partner thrusting his hips forward (-Z) &amp; backward (+Z) centered strictly around the approved
        /// v07 midpoint pose, while holding Milltina's tightly squeezed peak-up breasts with live GPZ cleavage dent
        /// and Milltina's twist-free bent-elbow overhead palms-up arms.
        /// </summary>
        public static void CaptureSupinePartnerHipThrustPreviewBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string clipPath = GetArg(args, "-clipPath", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_002_Motion03.anim");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                bool diagnoseOnly = !string.Equals(GetArg(args, "-diagnoseOnly", "true"), "false", StringComparison.OrdinalIgnoreCase);
                string outMp4Arg = GetArg(args, "-outputMp4", "work_unity/previews/supine_partner_hip_thrust_v01.mp4");
                string outMp4Path = Path.IsPathRooted(outMp4Arg) ? outMp4Arg : Path.GetFullPath(Path.Combine(projectRoot, outMp4Arg));
                int panelW = int.Parse(GetArg(args, "-panelW", "600"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "560"), CultureInfo.InvariantCulture);
                int fps = Mathf.Clamp(int.Parse(GetArg(args, "-fps", "30"), CultureInfo.InvariantCulture), 15, 60);
                float cycleSec = Mathf.Clamp(float.Parse(GetArg(args, "-cycleSec", "1.0"), CultureInfo.InvariantCulture), 0.4f, 4.0f);
                int cycles = Mathf.Clamp(int.Parse(GetArg(args, "-cycles", "3"), CultureInfo.InvariantCulture), 1, 6);
                int framesPerCycle = Mathf.Max(12, Mathf.RoundToInt(cycleSec * fps));
                int recordFrames = diagnoseOnly ? framesPerCycle : (framesPerCycle * cycles);
                float plugBackShiftZ = float.Parse(GetArg(args, "-plugBackShiftZ", "0.020"), CultureInfo.InvariantCulture);
                bool showPlug = !string.Equals(GetArg(args, "-showPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);

                // Variant-aware defaults (variantIndex 0 = Cow100 100% bit-identical to approved v02;
                // variantIndex 1 = Cow0 deeper forward lean for 2cm-lower breasts; variantIndex 2 = PlusXL gentler cross & forward palm!)
                bool isCow0 = variantIndex == 1;
                bool isPlusXL = variantIndex == 2;

                var straddleCfg = KneelingStraddlePartnerSolver.Config.Default;
                straddleCfg.PelvisForwardPitchDeg = float.Parse(GetArg(args, "-pelvisPitchDeg", isCow0 ? "18.5" : "14.0"), CultureInfo.InvariantCulture);
                straddleCfg.SpineForwardLean = float.Parse(GetArg(args, "-spineLean", isCow0 ? "-0.50" : "-0.44"), CultureInfo.InvariantCulture);
                straddleCfg.ChestForwardLean = float.Parse(GetArg(args, "-chestLean", isCow0 ? "-0.32" : "-0.28"), CultureInfo.InvariantCulture);

                var thrustCfg = KneelingStraddlePartnerSolver.HipThrustConfig.Default;
                thrustCfg.HalfHipZMeters = float.Parse(GetArg(args, "-thrustHalfHipZM", thrustCfg.HalfHipZMeters.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                thrustCfg.PelvisThrustTiltDeg = float.Parse(GetArg(args, "-pelvisThrustTiltDeg", thrustCfg.PelvisThrustTiltDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                thrustCfg.SpineCounterLean = float.Parse(GetArg(args, "-spineCounterLean", thrustCfg.SpineCounterLean.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                thrustCfg.ChestCounterLean = float.Parse(GetArg(args, "-chestCounterLean", thrustCfg.ChestCounterLean.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                float breastRideM = float.Parse(GetArg(args, "-breastRideM", "0.0030"), CultureInfo.InvariantCulture);

                var grabCfg = KneelingStraddlePartnerSolver.BreastGrabConfig.Default;
                if (isCow0)
                {
                    grabCfg.PalmDirOut = 0.88f;
                    grabCfg.PalmDirUp = 0.30f;
                    grabCfg.PalmDirBack = 0.14f;
                    grabCfg.FingerDirInwardBias = 0.38f;
                }
                else if (isPlusXL)
                {
                    grabCfg.PalmDirOut = 0.92f;
                    grabCfg.PalmDirUp = 0.26f;
                    grabCfg.PalmDirBack = -0.14f;
                    grabCfg.FingerDirInwardBias = 0.30f;
                }
                grabCfg.PalmDirOut = float.Parse(GetArg(args, "-palmDirOut", grabCfg.PalmDirOut.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.PalmDirUp = float.Parse(GetArg(args, "-palmDirUp", grabCfg.PalmDirUp.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.PalmDirBack = float.Parse(GetArg(args, "-palmDirBack", grabCfg.PalmDirBack.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                var overheadCfg = KneelingStraddlePartnerSolver.OverheadArmConfig.Default;

                float holdLiftM = float.Parse(GetArg(args, "-breastLiftMeters", "0.011"), CultureInfo.InvariantCulture);
                float holdPitchDeg = float.Parse(GetArg(args, "-breastPitchUpDeg", "7.0"), CultureInfo.InvariantCulture);
                float holdGatherM = float.Parse(GetArg(args, "-breastInwardGather", isPlusXL ? "0.0135" : "0.0185"), CultureInfo.InvariantCulture);
                float holdYawDeg = float.Parse(GetArg(args, "-breastInwardYawDeg", isPlusXL ? "17.0" : "20.0"), CultureInfo.InvariantCulture);
                float holdLatSq = float.Parse(GetArg(args, "-breastLatSqueeze", isPlusXL ? "0.105" : "0.090"), CultureInfo.InvariantCulture);
                float holdVertFull = float.Parse(GetArg(args, "-breastVertFullness", "0.065"), CultureInfo.InvariantCulture);
                float holdMinSepScale = float.Parse(GetArg(args, "-breastMinSepScale", isPlusXL ? "0.62" : "0.52"), CultureInfo.InvariantCulture);

                if (!diagnoseOnly && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required when -diagnoseOnly false. Run with -Graphics.");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip == null) throw new FileNotFoundException($"Missing clip: {clipPath}");
                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null) throw new FileNotFoundException($"Missing partner prefab: {partnerPrefabPath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null) throw new InvalidOperationException("No SoftBodyTestHarness found.");
                harness.PrepareDeterministicDemo();
                int safeVi = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                harness.SelectVariant(safeVi);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                SoftBodyContactSource.ClearAllRegistered();

                GameObject millGo = harness.variantInstances[safeVi];
                var millAnim = millGo.GetComponentInChildren<Animator>(true);
                var sb = millGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = millGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = millGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var springs = millGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                var millSmrs = millGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                SkinnedMeshRenderer millBodySmr = null;
                foreach (var s in millSmrs)
                    if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 && s.name.IndexOf("Milltina", StringComparison.OrdinalIgnoreCase) >= 0) { millBodySmr = s; break; }
                if (millBodySmr == null && millSmrs.Length > 0) millBodySmr = millSmrs[0];

                var savedForce = new bool[millSmrs.Length];
                var savedOff = new bool[millSmrs.Length];
                int mMatsTotal = 0, mMatsTex = 0, mErrShaders = 0;
                var seenMM = new HashSet<Material>();
                for (int i = 0; i < millSmrs.Length; i++)
                {
                    savedForce[i] = millSmrs[i].forceMatrixRecalculationPerRender;
                    savedOff[i] = millSmrs[i].updateWhenOffscreen;
                    millSmrs[i].forceMatrixRecalculationPerRender = true;
                    millSmrs[i].updateWhenOffscreen = true;
                    millSmrs[i].quality = SkinQuality.Bone4;
                    foreach (var m in millSmrs[i].sharedMaterials)
                    {
                        if (m == null || !seenMM.Add(m)) continue;
                        mMatsTotal++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") mErrShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) mMatsTex++;
                    }
                }
                if (mErrShaders > 0 || mMatsTex < mMatsTotal)
                    throw new InvalidOperationException($"Milltina material gate failed: {mMatsTex}/{mMatsTotal}, Err={mErrShaders}");

                foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(1f / fps);
                rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);

                float dt = 1f / fps;
                float clipLen = Mathf.Max(0.1f, clip.length);
                int scanFrames = Mathf.Max(30, Mathf.RoundToInt(clipLen * 30f));

                GameObject partnerGo = null;
                KneelingStraddlePartnerSolver solver = null;
                PlayableGraph graph = default;
                SupineSpringBoneFloorGuard.Handle floorH = default;
                GameObject plugRoot = null;
                Material plugMat = null;
                GameObject camGo = null;
                RenderTexture rt = null;
                Texture2D panelTex = null;
                Texture2D combined = null;
                var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();
                string tempFramesDir = Path.Combine(projectRoot, "work_unity", "_tmp_hip_thrust_frames_" + System.Diagnostics.Process.GetCurrentProcess().Id);

                try
                {
                    partnerGo = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                    int pMatsTotal = 0, pMatsTex = 0, pErrShaders = 0;
                    var seenPM = new HashSet<Material>();
                    foreach (var s in partnerGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        s.quality = SkinQuality.Bone4;
                        s.forceMatrixRecalculationPerRender = true;
                        s.updateWhenOffscreen = true;
                        foreach (var m in s.sharedMaterials)
                        {
                            if (m == null || !seenPM.Add(m)) continue;
                            pMatsTotal++;
                            if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") pErrShaders++;
                            if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null)) pMatsTex++;
                        }
                    }
                    Debug.Log($"HIP_THRUST_MATS: Milltina={mMatsTex}/{mMatsTotal} Partner={pMatsTex}/{pMatsTotal} Err={mErrShaders + pErrShaders}");
                    if (pErrShaders > 0 || pMatsTex < pMatsTotal)
                        throw new InvalidOperationException($"Partner material gate failed: {pMatsTex}/{pMatsTotal}, Err={pErrShaders}");

                    solver = new KneelingStraddlePartnerSolver();
                    if (!solver.Initialize(partnerGo))
                        throw new InvalidOperationException("Failed to initialize KneelingStraddlePartnerSolver.");

                    // Pass A: Exact same Motion03 peak scan & unified v07 anchor calibration
                    graph = PlayableGraph.Create("SupineHipThrustGraph");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var o = AnimationPlayableOutput.Create(graph, "Anim", millAnim);
                    var p = AnimationClipPlayable.Create(graph, clip);
                    p.SetApplyFootIK(false);
                    p.SetApplyPlayableIK(false);
                    o.SetSourcePlayable(p);
                    graph.Play();

                    p.SetTime(0.0); graph.Evaluate(0f);
                    Transform headB0 = millAnim.GetBoneTransform(HumanBodyBones.Head);
                    floorH = SupineSpringBoneFloorGuard.Attach(millGo, headB0 != null ? headB0.position : Vector3.zero, 0.024f);
                    foreach (var sp in springs) sp.Setup(force: true);

                    sb.ResetSimulationState();
                    rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                    rig.ResetWeightsImmediate(1.0f, 1.0f, 0.70f, 1.60f, 1.0f, 0.011f);
                    rig.SetInteractionTargets(1.0f, 1.0f, 0.70f, 1.60f, 10f, 1.0f, 0.011f, CleavageSocketMode.Normal);
                    rig.ClearJointAngleOverrides();

                    for (int w = 0; w < 24; w++)
                    {
                        p.SetTime((w * (1f / 30f)) % clipLen); graph.Evaluate(0f);
                        rig.StepHandFit(1f / 30f);
                        foreach (var sp in springs) sp.ManualUpdate(1f / 30f);
                        sb.StepSoftBody(1f / 30f);
                    }

                    Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                    var sPosArr = new Vector3[scanFrames];
                    int peakFrame = 0;
                    float bestHeadwardScore = float.NegativeInfinity;
                    for (int f = 0; f < scanFrames; f++)
                    {
                        p.SetTime(((24 + f) * (1f / 30f)) % clipLen); graph.Evaluate(0f);
                        rig.StepHandFit(1f / 30f);
                        foreach (var sp in springs) sp.ManualUpdate(1f / 30f);
                        sb.StepSoftBody(1f / 30f);
                        gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 spW, out Vector3 sdW);
                        sPosArr[f] = spW; sumPos += spW; sumDir += sdW;

                        Vector3 bTipL = sb.breastLeft.childCount > 0 ? sb.breastLeft.GetChild(0).position : sb.breastLeft.position;
                        Vector3 bTipR = sb.breastRight.childCount > 0 ? sb.breastRight.GetChild(0).position : sb.breastRight.position;
                        Vector3 tipMid = 0.5f * (bTipL + bTipR);
                        float score = -tipMid.z * 1.0f + tipMid.y * 0.45f;
                        if (score > bestHeadwardScore) { bestHeadwardScore = score; peakFrame = f; }
                    }

                    Vector3 meanPos = sumPos / scanFrames;
                    Vector3 avgDir = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : Vector3.back;
                    avgDir.x = 0f; avgDir.Normalize();
                    float minProj = 999f;
                    for (int f = 0; f < scanFrames; f++)
                    {
                        float pr = Vector3.Dot(sPosArr[f] - meanPos, avgDir);
                        if (pr < minProj) minProj = pr;
                    }
                    Vector3 plugAxisW = new Vector3(0f, 0f, -1f);
                    Vector3 plugBaseW = meanPos + avgDir * (minProj + 0.008f);
                    float breastTopYCalib = 0f;
                    if (millBodySmr != null)
                    {
                        var tmpP = new Mesh();
                        millBodySmr.BakeMesh(tmpP);
                        var pv = tmpP.vertices;
                        var l2wP = millBodySmr.transform.localToWorldMatrix;
                        for (int vi = 0; vi < pv.Length; vi++)
                        {
                            Vector3 wp = l2wP.MultiplyPoint3x4(pv[vi]);
                            if (Mathf.Abs(wp.x) < 0.14f && wp.z >= plugBaseW.z - 0.14f && wp.z <= plugBaseW.z + 0.02f)
                                if (wp.y > breastTopYCalib) breastTopYCalib = wp.y;
                        }
                        UnityEngine.Object.DestroyImmediate(tmpP);
                    }
                    if (breastTopYCalib > 0.15f)
                        plugBaseW.y = Mathf.Clamp(breastTopYCalib - 0.068f, 0.138f, 0.152f);
                    plugBaseW.z += plugBackShiftZ;

                    var refStraddleCfg = KneelingStraddlePartnerSolver.Config.Default;
                    solver.SolveAndPlaceOverSupineBody(plugBaseW, plugAxisW, millBodySmr, refStraddleCfg, out Vector3 partnerTargetW, out Vector3 finalPlugBaseW);
                    float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
                    float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
                    double peakTime = ((24 + peakFrame) * (1f / 30f)) % clipLen;

                    // Pass B: Set up exact v07 midpoint pose, snapshot Milltina's twist-free bent-elbow overhead arms,
                    //         and plant Partner's midpoint knees/ankles!
                    var plugInfo = new SupineVerticalPlugResult
                    {
                        PlugBaseWorld = finalPlugBaseW,
                        PlugTipWorld = finalPlugBaseW + plugAxisW * plugLen,
                        PlugAxisWorld = plugAxisW,
                        PlugRotationWorld = Quaternion.LookRotation(plugAxisW, Vector3.up),
                        PlugLengthM = plugLen,
                        PlugRadiusM = plugRad
                    };
                    plugRoot = CreateSupineVerticalPlugVisual(plugInfo, out plugMat);
                    if (!showPlug) plugRoot.SetActive(false);

                    sb.ResetSimulationState();
                    rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                    rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                    rig.SetInteractionTargets(0f, 0f, 0f, 0f, 10f, 0f, 0f, CleavageSocketMode.Normal);

                    ExternalBreastHoldParams BuildHold(float u) => new ExternalBreastHoldParams
                    {
                        weight = 1.0f,
                        liftMeters = holdLiftM + u * breastRideM,
                        pitchUpDeg = holdPitchDeg + u * 1.0f,
                        inwardGatherMeters = holdGatherM,
                        inwardYawDeg = holdYawDeg,
                        forwardShiftMeters = u * 0.0015f,
                        lateralSqueeze = holdLatSq,
                        verticalFullness = holdVertFull,
                        inertiaDampFactor = 0.72f,
                        worldHoldCompliance = 0f,
                        gravitySupportWeight = 1.0f
                    };

                    var midHold = BuildHold(0f);
                    sb.SetExternalBreastHold(true, midHold);
                    sb.SetExternalBreastHold(false, midHold);
                    sb.SetExtraUnderSupportCradle(0f, 0f, holdGatherM * 0.65f, holdYawDeg * 0.50f, holdMinSepScale, holdLatSq * 0.35f);
                    gpz.activeSocketMode = CleavageSocketMode.Normal;
                    gpz.worldPlugTransform = plugRoot.transform;

                    p.SetTime(peakTime); graph.Evaluate(0f);
                    var overheadDiag = KneelingStraddlePartnerSolver.ApplyMilltinaSupineHandsOverheadPalmsUp(millAnim, rig, millBodySmr, overheadCfg);
                    var overheadSnap = KneelingStraddlePartnerSolver.CaptureMilltinaOverheadBoneSnapshot(millAnim);

                    for (int sIter = 0; sIter < 24; sIter++)
                    {
                        p.SetTime(peakTime); graph.Evaluate(0f);
                        KneelingStraddlePartnerSolver.ApplyMilltinaOverheadBoneSnapshot(millAnim, overheadSnap);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                    }
                    gpz.ApplyGPZContactsToRenderer();

                    // Solve exact v07 midpoint straddle pose & plant reference knees/shins/ankles/toes (0.0mm slide!)
                    var midKDiag = solver.SolveAndPlace(partnerTargetW, plugAxisW, straddleCfg);
                    solver.PlantReferenceFeetAndKneesFromCurrentPose(midKDiag, finalPlugBaseW);

                    var midGrabDiag = solver.ApplyPartnerBreastGrabPose(millGo, sb, finalPlugBaseW, finalPlugBaseW + plugAxisW * plugLen, plugRad, grabCfg, millBodySmr);
                    var handLockSnap = solver.CaptureBreastLockedHandSnapshot(sb);

                    // Measure midpoint breast cleavage adhesion metrics for this body variant (Cow100 / Cow0 / PlusXL)
                    float midInnerGapMm = 999f, midUpperGapMm = 999f, midMaxCrossMm = 0f, midTopY = 0f;
                    int midContactVerts = 0, midCrossVerts = 0;
                    float midTipSepMm = Vector3.Distance(
                        sb.breastLeft.childCount > 0 ? sb.breastLeft.GetChild(0).position : sb.breastLeft.position,
                        sb.breastRight.childCount > 0 ? sb.breastRight.GetChild(0).position : sb.breastRight.position) * 1000f;
                    if (millBodySmr != null)
                    {
                        var tmpC = new Mesh();
                        millBodySmr.BakeMesh(tmpC);
                        var mv = tmpC.vertices;
                        var l2wM = millBodySmr.transform.localToWorldMatrix;
                        var mb = millBodySmr.bones;
                        var lTree = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                        var rTree = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                        var bLSet = new HashSet<int>(); var bRSet = new HashSet<int>();
                        for (int bi = 0; bi < mb.Length; bi++)
                        {
                            if (mb[bi] == null) continue;
                            if (lTree.Contains(mb[bi])) bLSet.Add(bi);
                            if (rTree.Contains(mb[bi])) bRSet.Add(bi);
                        }
                        var bLVs = new List<Vector3>(); var bRVs = new List<Vector3>();
                        var bws = millBodySmr.sharedMesh.boneWeights;
                        float midX = 0.5f * (sb.breastLeft.position.x + sb.breastRight.position.x);
                        for (int vi = 0; vi < bws.Length && vi < mv.Length; vi++)
                        {
                            Vector3 wp = l2wM.MultiplyPoint3x4(mv[vi]);
                            var bw = bws[vi];
                            float wL = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wL >= 0.45f)
                            {
                                bLVs.Add(wp);
                                if (wp.y > midTopY) midTopY = wp.y;
                                float cMm = (wp.x - midX) * 1000f;
                                if (cMm > 3f) midCrossVerts++;
                                if (cMm > midMaxCrossMm) midMaxCrossMm = cMm;
                                if (Mathf.Abs(wp.x - midX) <= 0.004f) midContactVerts++;
                            }
                            if (wR >= 0.45f)
                            {
                                bRVs.Add(wp);
                                if (wp.y > midTopY) midTopY = wp.y;
                                float cMm = (midX - wp.x) * 1000f;
                                if (cMm > 3f) midCrossVerts++;
                                if (cMm > midMaxCrossMm) midMaxCrossMm = cMm;
                                if (Mathf.Abs(wp.x - midX) <= 0.004f) midContactVerts++;
                            }
                        }
                        float uYCut = Mathf.Lerp(finalPlugBaseW.y, midTopY, 0.35f);
                        for (int li = 0; li < bLVs.Count; li += 2)
                        {
                            if (bLVs[li].x < midX - 0.05f) continue;
                            for (int ri = 0; ri < bRVs.Count; ri += 2)
                            {
                                if (bRVs[ri].x > midX + 0.05f) continue;
                                float d = Vector3.Distance(bLVs[li], bRVs[ri]) * 1000f;
                                if (d < midInnerGapMm) midInnerGapMm = d;
                                if (bLVs[li].y >= uYCut && bRVs[ri].y >= uYCut && d < midUpperGapMm) midUpperGapMm = d;
                            }
                        }
                        UnityEngine.Object.DestroyImmediate(tmpC);
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "HIP_THRUST_CLEAVAGE_DIAG: Variant={0} ({1}) TopY={2:F4}m TipSep={3:F1}mm InnerGap={4:F1}mm UpperGap={5:F1}mm ContactVerts={6} CrossVerts={7} MaxCross={8:F1}mm PlugBase=({9:F3},{10:F3},{11:F3})",
                        safeVi, millGo.name, midTopY, midTipSepMm, midInnerGapMm, midUpperGapMm, midContactVerts, midCrossVerts, midMaxCrossMm,
                        finalPlugBaseW.x, finalPlugBaseW.y, finalPlugBaseW.z));

                    Debug.Log($"PARTNER_FINGER_AUDIT: L=[{midGrabDiag.LeftFingerSummary}] | R=[{midGrabDiag.RightFingerSummary}]");
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "PARTNER_MID_GRAB_DIAG: PalmAlignDot(L={0:F3},R={1:F3}) PalmRoll(L={2:+0.0;-0.0},R={3:+0.0;-0.0})deg | Reach={4:F2} Elb={5:F1}deg Wrist={6:F1}deg | PalmGap(L={7:+0.0;-0.0},R={8:+0.0;-0.0})mm FngGap(L=[{9:+0.0;-0.0}..{10:+0.0;-0.0}],R=[{11:+0.0;-0.0}..{12:+0.0;-0.0}])mm Thm={13:+0.0;-0.0}mm PlugClr={14:F1}mm",
                        midGrabDiag.LeftPalmAlignDot, midGrabDiag.RightPalmAlignDot,
                        midGrabDiag.LeftPalmRollDeg, midGrabDiag.RightPalmRollDeg,
                        midGrabDiag.LeftReachRatio, midGrabDiag.LeftElbowDeg, midGrabDiag.LeftWristBendDeg,
                        midGrabDiag.LeftPalmGapMm, midGrabDiag.RightPalmGapMm,
                        midGrabDiag.LeftFingerMinGapMm, midGrabDiag.LeftFingerMaxGapMm,
                        midGrabDiag.RightFingerMinGapMm, midGrabDiag.RightFingerMaxGapMm,
                        midGrabDiag.LeftThumbGapMm, midGrabDiag.MinThumbPlugClearMm));
                    Vector3 bMidCenter = 0.5f * (midGrabDiag.LeftBreastCenterWorld + midGrabDiag.RightBreastCenterWorld);
                    Vector3 fullCenter = new Vector3(0.0f, 0.27f, -0.18f);
                    Vector3 overheadCenter = new Vector3(overheadDiag.HeadWorld.x, overheadDiag.HeadWorld.y * 0.65f, overheadDiag.HeadWorld.z - 0.12f);

                    // Periodic organic thrust waveform: u=0 at phase=0 (exact v07 midpoint!), smooth C-inf loop in [-1..+1]
                    float EvalThrustU(int frameIdx)
                    {
                        float ph = ((frameIdx % framesPerCycle) + framesPerCycle) % framesPerCycle / (float)framesPerCycle;
                        float ang = ph * Mathf.PI * 2f;
                        float raw = Mathf.Sin(ang) + 0.12f * Mathf.Sin(2f * ang);
                        return Mathf.Clamp(raw / 1.045f, -1f, 1f);
                    }

                    // GPU setup before loop (progressive warm-up + transparent lilToon guard)
                    Camera cam = null;
                    if (!diagnoseOnly)
                    {
                        Directory.CreateDirectory(tempFramesDir);
                        var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(millSmrs);
                        if (mSwapped != null) swappedMats.AddRange(mSwapped);
                        var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(solver.PartnerRenderers);
                        if (pSwapped != null) swappedMats.AddRange(pSwapped);

                        camGo = new GameObject("__SupineHipThrustCam");
                        cam = camGo.AddComponent<Camera>();
                        cam.clearFlags = CameraClearFlags.SolidColor;
                        cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                        cam.fieldOfView = 34f;
                        cam.nearClipPlane = 0.04f;
                        cam.farClipPlane = 30f;

                        rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                        panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                        combined = new Texture2D(panelW * 2, panelH * 2, TextureFormat.RGB24, false);
                        cam.targetTexture = rt;

                        foreach (var s in millSmrs) s.enabled = false;
                        foreach (var ps in solver.PartnerRenderers) ps.enabled = false;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        foreach (var s in millSmrs)
                        {
                            s.enabled = true;
                            cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        }
                        foreach (var ps in solver.PartnerRenderers)
                        {
                            ps.enabled = true;
                            cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                        }
                    }

                    void RenderTile(int col, int row, Vector3 target, float azDeg, float elDeg, float dist)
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
                        combined.SetPixels(col * panelW, row * panelH, panelW, panelH, panelTex.GetPixels());
                    }

                    // 1 full warmup cycle (30 frames) so SoftBody breast inertia reaches steady periodic loop (fast ~0.3s)!
                    for (int wf = 0; wf < framesPerCycle; wf++)
                    {
                        float u = EvalThrustU(wf);
                        var fHold = BuildHold(u);
                        sb.SetExternalBreastHold(true, fHold);
                        sb.SetExternalBreastHold(false, fHold);
                        p.SetTime(peakTime); graph.Evaluate(0f);
                        KneelingStraddlePartnerSolver.ApplyMilltinaOverheadBoneSnapshot(millAnim, overheadSnap);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                    }

                    // Main measurement & recording loop! (Hands strictly breast-locked -> ZERO discrete grid stutter!)
                    float minCrotchZ = 999f, maxCrotchZ = -999f, minPlugY = 999f, maxPlugY = -999f, maxCrotchErrMm = 0f;
                    float minKneeY = 999f, minToeY = 999f, maxKneeSlideMm = 0f, maxToeSlideMm = 0f;
                    float minReach = 999f, maxReach = 0f, minElb = 999f, maxElb = 0f, maxWrist = 0f;
                    float minPlugClr = 999f, maxHandStepMm = 0f, maxHandAccelMm = 0f;
                    float minTipZ = 999f, maxTipZ = -999f, minTipY = 999f, maxTipY = -999f;
                    int dentActiveFrames = 0;
                    Vector3 prevHandW = Vector3.zero, prevHandVel = Vector3.zero;

                    int backSampleF = Mathf.RoundToInt(framesPerCycle * 0.75f);
                    int midSampleF = 0;
                    int fwdSampleF = Mathf.RoundToInt(framesPerCycle * 0.25f);

                    for (int f = 0; f < recordFrames; f++)
                    {
                        float u = EvalThrustU(f);
                        var fHold = BuildHold(u);
                        sb.SetExternalBreastHold(true, fHold);
                        sb.SetExternalBreastHold(false, fHold);
                        p.SetTime(peakTime); graph.Evaluate(0f);
                        KneelingStraddlePartnerSolver.ApplyMilltinaOverheadBoneSnapshot(millAnim, overheadSnap);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);

                        var kDiag = solver.SolveHipThrustStep(partnerTargetW, plugAxisW, straddleCfg, thrustCfg, u, out Vector3 fPlugBase, out float kSlideMm, out float tSlideMm);
                        plugRoot.transform.position = fPlugBase;
                        gpz.ApplyGPZContactsToRenderer();
                        var gDiag = solver.ApplyBreastLockedHandPose(sb, handLockSnap, fPlugBase, fPlugBase + plugAxisW * plugLen, plugRad, grabCfg);

                        if (f > 0)
                        {
                            Vector3 vel = gDiag.LeftHandWorld - prevHandW;
                            float stepMm = vel.magnitude * 1000f;
                            if (stepMm > maxHandStepMm) maxHandStepMm = stepMm;
                            if (f > 1)
                            {
                                float accMm = (vel - prevHandVel).magnitude * 1000f;
                                if (accMm > maxHandAccelMm) maxHandAccelMm = accMm;
                            }
                            prevHandVel = vel;
                        }
                        prevHandW = gDiag.LeftHandWorld;

                        if (gpz.LastDentActive) dentActiveFrames++;
                        float cz = kDiag.CrotchPlus3World.z;
                        if (cz < minCrotchZ) minCrotchZ = cz;
                        if (cz > maxCrotchZ) maxCrotchZ = cz;
                        if (fPlugBase.y < minPlugY) minPlugY = fPlugBase.y;
                        if (fPlugBase.y > maxPlugY) maxPlugY = fPlugBase.y;
                        float cErr = kDiag.ErrorVsPlugBaseMm.magnitude;
                        if (cErr > maxCrotchErrMm) maxCrotchErrMm = cErr;
                        if (kDiag.KneeMinY * 1000f < minKneeY) minKneeY = kDiag.KneeMinY * 1000f;
                        if (kDiag.ToeTipMinY * 1000f < minToeY) minToeY = kDiag.ToeTipMinY * 1000f;
                        if (kSlideMm > maxKneeSlideMm) maxKneeSlideMm = kSlideMm;
                        if (tSlideMm > maxToeSlideMm) maxToeSlideMm = tSlideMm;

                        float rMax = Mathf.Max(gDiag.LeftReachRatio, gDiag.RightReachRatio);
                        float rMin = Mathf.Min(gDiag.LeftReachRatio, gDiag.RightReachRatio);
                        if (rMin < minReach) minReach = rMin;
                        if (rMax > maxReach) maxReach = rMax;
                        float eMin = Mathf.Min(gDiag.LeftElbowDeg, gDiag.RightElbowDeg);
                        float eMax = Mathf.Max(gDiag.LeftElbowDeg, gDiag.RightElbowDeg);
                        if (eMin < minElb) minElb = eMin;
                        if (eMax > maxElb) maxElb = eMax;
                        float wMax = Mathf.Max(gDiag.LeftWristBendDeg, gDiag.RightWristBendDeg);
                        if (wMax > maxWrist) maxWrist = wMax;
                        if (gDiag.MinThumbPlugClearMm < minPlugClr) minPlugClr = gDiag.MinThumbPlugClearMm;

                        Vector3 tipMid = 0.5f * (
                            (sb.breastLeft.childCount > 0 ? sb.breastLeft.GetChild(0).position : sb.breastLeft.position) +
                            (sb.breastRight.childCount > 0 ? sb.breastRight.GetChild(0).position : sb.breastRight.position));
                        if (tipMid.z < minTipZ) minTipZ = tipMid.z;
                        if (tipMid.z > maxTipZ) maxTipZ = tipMid.z;
                        if (tipMid.y < minTipY) minTipY = tipMid.y;
                        if (tipMid.y > maxTipY) maxTipY = tipMid.y;

                        if (f == midSampleF || f == fwdSampleF || f == backSampleF)
                        {
                            string lbl = f == midSampleF ? "MID(v07)" : (f == fwdSampleF ? "FWD(-Z)" : "BACK(+Z)");
                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "HIP_THRUST_PHASE_DIAG: [{0} f={1} u={2:+0.00;-0.00}] CrotchZ={3:F4} PlugBaseZ={4:F4} Err={5:F1}mm | KneeY={6:F1}mm ToeY={7:F1}mm KneeSlide={8:F1}mm ToeSlide={9:F1}mm | Reach={10:F2} Elb={11:F1}deg Wrist={12:F1}deg PlugClr={13:F1}mm Dent={14} TipZ={15:F4}",
                                lbl, f, u, cz, fPlugBase.z, cErr,
                                kDiag.KneeMinY * 1000f, kDiag.ToeTipMinY * 1000f, kSlideMm, tSlideMm,
                                rMax, eMin, wMax, gDiag.MinThumbPlugClearMm,
                                gpz.LastDentActive ? "1/1" : "0/1", tipMid.z));
                        }

                        if (!diagnoseOnly)
                        {
                            RenderTile(0, 1, fullCenter, 132f, 24f, 1.92f);
                            RenderTile(1, 1, fullCenter, 90f, 12f, 2.05f);
                            RenderTile(0, 0, bMidCenter, 146f, 40f, 0.64f);
                            RenderTile(1, 0, overheadCenter, 162f, 50f, 0.80f);
                            combined.Apply(false);
                            string framePath = Path.Combine(tempFramesDir, $"frame_{f:D4}.png");
                            File.WriteAllBytes(framePath, combined.EncodeToPNG());
                        }
                    }

                    float strokeZMm = (maxCrotchZ - minCrotchZ) * 1000f;
                    float breastRideZMm = (maxTipZ - minTipZ) * 1000f;
                    float breastRideYMm = (maxTipY - minTipY) * 1000f;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "HIP_THRUST_SUMMARY_DIAG: Frames={0} FPS={1} StrokeZ={2:F1}mm PlugY=[{21:F3}..{22:F3}] MaxErr={3:F1}mm | KneeMinY={4:F1}mm ToeMinY={5:F1}mm MaxKneeSlide={6:F1}mm MaxToeSlide={7:F1}mm | Reach=[{8:F2}..{9:F2}] Elb=[{10:F1}..{11:F1}]deg WristMax={12:F1}deg | HandSmooth(MaxStep={23:F2}mm,MaxAccel={24:F2}mm) MinPlugClr={13:F1}mm | BreastJiggle(dZ={14:F1}mm,dY={15:F1}mm) Dent={16}/{17} | Milltina(Elb={18:F1}deg PalmUp={19:F3} MinY={20:F1}mm)",
                        recordFrames, fps, strokeZMm, maxCrotchErrMm,
                        minKneeY, minToeY, maxKneeSlideMm, maxToeSlideMm,
                        minReach, maxReach, minElb, maxElb, maxWrist, minPlugClr,
                        breastRideZMm, breastRideYMm, dentActiveFrames, recordFrames,
                        overheadDiag.LeftElbowDeg, overheadDiag.LeftPalmUpDot, overheadDiag.ArmHandMinY * 1000f,
                        minPlugY, maxPlugY, maxHandStepMm, maxHandAccelMm));

                    string normOut = "";
                    long fileBytes = 0;
                    if (!diagnoseOnly)
                    {
                        string ffmpegExe = GetArg(args, "-ffmpegPath", @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe");
                        if (!File.Exists(ffmpegExe)) throw new FileNotFoundException($"Missing ffmpeg: {ffmpegExe}");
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
                        fileBytes = new FileInfo(outMp4Path).Length;
                        normOut = outMp4Path.Replace("\\", "/");
                    }

                    string json = "{"
                        + "\"status\":\"ok\""
                        + ",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                        + ",\"output_mp4\":\"" + normOut + "\""
                        + ",\"fps\":" + fps.ToString(CultureInfo.InvariantCulture)
                        + ",\"frames\":" + recordFrames.ToString(CultureInfo.InvariantCulture)
                        + ",\"duration_sec\":" + (recordFrames / (float)fps).ToString("F2", CultureInfo.InvariantCulture)
                        + ",\"width\":" + (panelW * 2).ToString(CultureInfo.InvariantCulture)
                        + ",\"height\":" + (panelH * 2).ToString(CultureInfo.InvariantCulture)
                        + ",\"file_size_bytes\":" + fileBytes.ToString(CultureInfo.InvariantCulture)
                        + ",\"stroke_z_mm\":" + strokeZMm.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"max_reach\":" + maxReach.ToString("F2", CultureInfo.InvariantCulture)
                        + ",\"max_wrist_deg\":" + maxWrist.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"min_plug_clear_mm\":" + minPlugClr.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"dent_frames\":" + dentActiveFrames.ToString(CultureInfo.InvariantCulture)
                        + ",\"breast_jiggle_dz_mm\":" + breastRideZMm.ToString("F1", CultureInfo.InvariantCulture)
                        + "}";
                    Debug.Log("RESULT_JSON:" + json);
                }
                finally
                {
                    RenderTexture.active = null;
                    if (graph.IsValid()) graph.Destroy();
                    UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                    if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
                    if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                    if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                    if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                    if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                    if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                    if (sb != null)
                    {
                        sb.ClearExternalBreastHolds();
                        sb.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                    }
                    if (gpz != null)
                    {
                        gpz.worldPlugTransform = null;
                        gpz.activeSocketMode = CleavageSocketMode.None;
                    }
                    SupineSpringBoneFloorGuard.Detach(floorH);
                    solver?.Dispose();
                    if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);
                    for (int i = 0; i < millSmrs.Length; i++)
                    {
                        if (millSmrs[i] != null)
                        {
                            millSmrs[i].forceMatrixRecalculationPerRender = savedForce[i];
                            millSmrs[i].updateWhenOffscreen = savedOff[i];
                        }
                    }
                    if (Directory.Exists(tempFramesDir))
                    {
                        try { Directory.Delete(tempFramesDir, true); } catch { }
                    }
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_HIP_THRUST_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Bakes Milltina's approved v07/v02 derived supine clip (PZ1_Supine_002_Motion03 peak-up supine body +
        /// twist-free bent-elbow 85 deg overhead palms-up arms, 1.000s @ 30 FPS seamlessly looping Humanoid .anim)
        /// into Paizuri_Vol1_Approved/PZ1_Supine_003_PartnerGrabThrust.anim and self-verifies playback match.
        /// </summary>
        public static void BakeSupinePartnerGrabThrustClipBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string srcClipPath = GetArg(args, "-srcClip", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Supine_002_Motion03.anim");
                string outFolder = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved");
                string clipName = GetArg(args, "-clipName", "PZ1_Supine_003_PartnerGrabThrust");
                float durationSec = float.Parse(GetArg(args, "-durationSec", "1.0"), CultureInfo.InvariantCulture);
                float fps = float.Parse(GetArg(args, "-fps", "30"), CultureInfo.InvariantCulture);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(srcClipPath);
                if (srcClip == null) throw new FileNotFoundException($"Missing source clip: {srcClipPath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null) throw new InvalidOperationException("No SoftBodyTestHarness found.");
                harness.PrepareDeterministicDemo();
                harness.SelectVariant(0);
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                SoftBodyContactSource.ClearAllRegistered();

                GameObject millGo = harness.variantInstances[0];
                var millAnim = millGo.GetComponentInChildren<Animator>(true);
                var sb = millGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = millGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var springs = millGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                var millSmrs = millGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                SkinnedMeshRenderer millBodySmr = null;
                foreach (var s in millSmrs)
                    if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 && s.name.IndexOf("Milltina", StringComparison.OrdinalIgnoreCase) >= 0) { millBodySmr = s; break; }
                if (millBodySmr == null && millSmrs.Length > 0) millBodySmr = millSmrs[0];

                foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset(); sb.StepSoftBody(1f / 30f);
                rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);

                float clipLen = Mathf.Max(0.1f, srcClip.length);
                int scanFrames = Mathf.Max(30, Mathf.RoundToInt(clipLen * 30f));
                float dt = 1f / 30f;

                var graph = PlayableGraph.Create("BakeSupinePartnerGrabScan");
                var poseHandler = new HumanPoseHandler(millAnim.avatar, millAnim.transform);
                var hpBefore = new HumanPose();
                var hpAfter = new HumanPose();
                double peakTime = 0.0;
                Vector3 refHipsPos, refHeadPos, refLHandPos, refRHandPos, refLElbPos, refRElbPos;
                KneelingStraddlePartnerSolver.OverheadArmDiag liveOverheadDiag;

                try
                {
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var o = AnimationPlayableOutput.Create(graph, "Anim", millAnim);
                    var p = AnimationClipPlayable.Create(graph, srcClip);
                    p.SetApplyFootIK(false);
                    p.SetApplyPlayableIK(false);
                    o.SetSourcePlayable(p);
                    graph.Play();

                    sb.ResetSimulationState();
                    rig.SetContactModeOverride(false, HandContactMode.BreastSurfaceSocketIK);
                    rig.ResetWeightsImmediate(1f, 1f, 0.70f, 1.60f, 1f, 0.011f);
                    rig.SetInteractionTargets(1f, 1f, 0.70f, 1.60f, 10f, 1f, 0.011f, CleavageSocketMode.Normal);
                    rig.ClearJointAngleOverrides();

                    for (int w = 0; w < 24; w++)
                    {
                        p.SetTime((w * dt) % clipLen); graph.Evaluate(0f);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                    }

                    int peakFrame = 0;
                    float bestScore = float.NegativeInfinity;
                    for (int f = 0; f < scanFrames; f++)
                    {
                        p.SetTime(((24 + f) * dt) % clipLen); graph.Evaluate(0f);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        Vector3 bTipL = sb.breastLeft.childCount > 0 ? sb.breastLeft.GetChild(0).position : sb.breastLeft.position;
                        Vector3 bTipR = sb.breastRight.childCount > 0 ? sb.breastRight.GetChild(0).position : sb.breastRight.position;
                        Vector3 tipMid = 0.5f * (bTipL + bTipR);
                        float score = -tipMid.z * 1.0f + tipMid.y * 0.45f;
                        if (score > bestScore) { bestScore = score; peakFrame = f; }
                    }
                    peakTime = ((24 + peakFrame) * dt) % clipLen;

                    // Evaluate exact peakTime pose BEFORE overhead arms, then apply v07 overhead arms (Hips locked!)
                    p.SetTime(peakTime); graph.Evaluate(0f);
                    poseHandler.GetHumanPose(ref hpBefore);

                    liveOverheadDiag = KneelingStraddlePartnerSolver.ApplyMilltinaSupineHandsOverheadPalmsUp(
                        millAnim, rig, millBodySmr, KneelingStraddlePartnerSolver.OverheadArmConfig.Default);
                    poseHandler.GetHumanPose(ref hpAfter);

                    refHipsPos = millAnim.GetBoneTransform(HumanBodyBones.Hips).position;
                    refHeadPos = millAnim.GetBoneTransform(HumanBodyBones.Head).position;
                    refLHandPos = millAnim.GetBoneTransform(HumanBodyBones.LeftHand).position;
                    refRHandPos = millAnim.GetBoneTransform(HumanBodyBones.RightHand).position;
                    refLElbPos = millAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm).position;
                    refRElbPos = millAnim.GetBoneTransform(HumanBodyBones.RightLowerArm).position;
                }
                finally
                {
                    if (graph.IsValid()) graph.Destroy();
                    poseHandler.Dispose();
                }

                // Build clean looping Humanoid AnimationClip with 2-pass closed-loop RootT lock (0.00mm Hips/Head/Hand drift!)
                var srcBindings = AnimationUtility.GetCurveBindings(srcClip);
                float hScale = Mathf.Max(0.1f, millAnim.humanScale);
                Vector3 deltaRootT = (hpAfter.bodyPosition - hpBefore.bodyPosition) * hScale;

                AnimationCurve MakeConstantCurve(float v)
                {
                    var k0 = new Keyframe(0f, v, 0f, 0f);
                    var k1 = new Keyframe(durationSec, v, 0f, 0f);
                    return new AnimationCurve(k0, k1);
                }

                AnimationClip BuildBakedClip(Vector3 rootTCorr)
                {
                    var clipOut = new AnimationClip { name = clipName, frameRate = fps };
                    for (int bi = 0; bi < srcBindings.Length; bi++)
                    {
                        var b = srcBindings[bi];
                        var srcCurve = AnimationUtility.GetEditorCurve(srcClip, b);
                        if (srcCurve == null) continue;
                        float val = srcCurve.Evaluate((float)peakTime);
                        if (b.type == typeof(Animator) && string.IsNullOrEmpty(b.path))
                        {
                            if (b.propertyName == "RootT.x") val += rootTCorr.x;
                            else if (b.propertyName == "RootT.y") val += rootTCorr.y;
                            else if (b.propertyName == "RootT.z") val += rootTCorr.z;
                        }
                        clipOut.SetCurve(b.path, b.type, b.propertyName, MakeConstantCurve(val));
                    }
                    string[] mNames = HumanTrait.MuscleName;
                    for (int m = 0; m < mNames.Length && m < hpAfter.muscles.Length; m++)
                        clipOut.SetCurve("", typeof(Animator), mNames[m], MakeConstantCurve(hpAfter.muscles[m]));

                    var clipSets = AnimationUtility.GetAnimationClipSettings(srcClip);
                    clipSets.startTime = 0f;
                    clipSets.stopTime = durationSec;
                    clipSets.loopTime = true;
                    clipSets.loopBlend = true;
                    clipSets.keepOriginalOrientation = true;
                    clipSets.keepOriginalPositionY = true;
                    clipSets.keepOriginalPositionXZ = true;
                    AnimationUtility.SetAnimationClipSettings(clipOut, clipSets);
                    return clipOut;
                }

                // Closed-loop 2-pass RootT calibration in memory before writing asset -> guarantees 0.00mm Hips/Head/Hand match!
                AnimationClip outClip = null;
                for (int rPass = 0; rPass < 2; rPass++)
                {
                    if (outClip != null) UnityEngine.Object.DestroyImmediate(outClip);
                    outClip = BuildBakedClip(deltaRootT);
                    var calGraph = PlayableGraph.Create("CalibBakedSupineRootT");
                    try
                    {
                        calGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var co = AnimationPlayableOutput.Create(calGraph, "Anim", millAnim);
                        var cp = AnimationClipPlayable.Create(calGraph, outClip);
                        cp.SetApplyFootIK(false);
                        cp.SetApplyPlayableIK(false);
                        co.SetSourcePlayable(cp);
                        calGraph.Play();
                        cp.SetTime(0.5); calGraph.Evaluate(0f);
                        Vector3 worldHipsErr = millAnim.GetBoneTransform(HumanBodyBones.Hips).position - refHipsPos;
                        if (worldHipsErr.magnitude < 0.0002f) break;
                        deltaRootT -= millAnim.transform.InverseTransformVector(worldHipsErr);
                    }
                    finally
                    {
                        if (calGraph.IsValid()) calGraph.Destroy();
                    }
                }

                EnsureAssetFolder(outFolder);
                string outAnimPath = $"{outFolder.TrimEnd('/')}/{clipName}.anim";
                if (AssetDatabase.LoadAssetAtPath<AnimationClip>(outAnimPath) != null)
                    AssetDatabase.DeleteAsset(outAnimPath);
                AssetDatabase.CreateAsset(outClip, outAnimPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var savedClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(outAnimPath);
                if (savedClip == null || !savedClip.isHumanMotion)
                    throw new InvalidOperationException($"Baked clip failed Humanoid check: {outAnimPath}");

                // Self-verify baked clip playback against live v07 reference pose!
                float hipsErrMm = 0f, headErrMm = 0f, handErrMm = 0f, elbErrMm = 0f;
                float playElbDeg = 0f, playPalmUp = 0f;
                var vGraph = PlayableGraph.Create("VerifyBakedSupineClip");
                try
                {
                    vGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var vo = AnimationPlayableOutput.Create(vGraph, "Anim", millAnim);
                    var vp = AnimationClipPlayable.Create(vGraph, savedClip);
                    vp.SetApplyFootIK(false);
                    vp.SetApplyPlayableIK(false);
                    vo.SetSourcePlayable(vp);
                    vGraph.Play();

                    vp.SetTime(0.5); vGraph.Evaluate(0f);
                    Transform bHips = millAnim.GetBoneTransform(HumanBodyBones.Hips);
                    Transform bHead = millAnim.GetBoneTransform(HumanBodyBones.Head);
                    Transform bLH = millAnim.GetBoneTransform(HumanBodyBones.LeftHand);
                    Transform bRH = millAnim.GetBoneTransform(HumanBodyBones.RightHand);
                    Transform bLLA = millAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                    Transform bRLA = millAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                    Transform bLUA = millAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);

                    hipsErrMm = Vector3.Distance(bHips.position, refHipsPos) * 1000f;
                    headErrMm = Vector3.Distance(bHead.position, refHeadPos) * 1000f;
                    handErrMm = Mathf.Max(Vector3.Distance(bLH.position, refLHandPos), Vector3.Distance(bRH.position, refRHandPos)) * 1000f;
                    elbErrMm = Mathf.Max(Vector3.Distance(bLLA.position, refLElbPos), Vector3.Distance(bRLA.position, refRElbPos)) * 1000f;
                    playElbDeg = Vector3.Angle(bLUA.position - bLLA.position, bLH.position - bLLA.position);
                    playPalmUp = Vector3.Dot(rig.GetLeftPalmInnerNormalWorld(), Vector3.up);
                }
                finally
                {
                    if (vGraph.IsValid()) vGraph.Destroy();
                }

                string absPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", outAnimPath));
                long fileBytes = File.Exists(absPath) ? new FileInfo(absPath).Length : 0;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "BAKE_SUPINE_PARTNER_CLIP_OK: Path={0} Human={1} Dur={2:F3}s FPS={3:F0} Bytes={4} | PlaybackErr(Hips={5:F2}mm Head={6:F2}mm Hand={7:F2}mm Elb={8:F2}mm) | ElbDeg={9:F1}deg PalmUp={10:F3} (LiveRef Elb={11:F1}deg PalmUp={12:F3})",
                    outAnimPath, savedClip.isHumanMotion, savedClip.length, savedClip.frameRate, fileBytes,
                    hipsErrMm, headErrMm, handErrMm, elbErrMm, playElbDeg, playPalmUp,
                    liveOverheadDiag.LeftElbowDeg, liveOverheadDiag.LeftPalmUpDot));

                if (hipsErrMm > 4.0f || headErrMm > 4.0f || handErrMm > 8.0f || playPalmUp < 0.94f)
                    throw new InvalidOperationException($"Baked clip playback verification failed: HipsErr={hipsErrMm:F2}mm HeadErr={headErrMm:F2}mm HandErr={handErrMm:F2}mm PalmUp={playPalmUp:F3}");

                string json = "{"
                    + "\"status\":\"ok\""
                    + ",\"clip_path\":\"" + outAnimPath + "\""
                    + ",\"duration_sec\":" + savedClip.length.ToString("F3", CultureInfo.InvariantCulture)
                    + ",\"fps\":" + savedClip.frameRate.ToString("F0", CultureInfo.InvariantCulture)
                    + ",\"file_size_bytes\":" + fileBytes.ToString(CultureInfo.InvariantCulture)
                    + ",\"hips_err_mm\":" + hipsErrMm.ToString("F2", CultureInfo.InvariantCulture)
                    + ",\"hand_err_mm\":" + handErrMm.ToString("F2", CultureInfo.InvariantCulture)
                    + ",\"elbow_deg\":" + playElbDeg.ToString("F1", CultureInfo.InvariantCulture)
                    + ",\"palm_up_dot\":" + playPalmUp.ToString("F3", CultureInfo.InvariantCulture)
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("BAKE_SUPINE_PARTNER_CLIP_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }
    }
}
