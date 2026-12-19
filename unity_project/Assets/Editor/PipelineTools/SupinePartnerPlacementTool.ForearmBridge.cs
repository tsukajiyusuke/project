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
        public struct SupineBridgeSpawnResult
        {
            public GameObject Instance;
            public SkinnedMeshRenderer[] Renderers;
            public SupinePartnerForearmBridgeSolver Solver;
            public int MatsWithTex;
            public int MatsTotal;
            public int ErrShaders;
            public Vector3 BoundsMin;
            public Vector3 BoundsMax;
            public Vector3 MilltinaLeftElbowAvg;
            public Vector3 MilltinaLeftHandAvg;
            public Vector3 MilltinaRightElbowAvg;
            public Vector3 MilltinaRightHandAvg;
        }

        /// <summary>
        /// Spawns, validates materials, calibrates forearm-bridge anchors from Milltina's clip, and returns an initialized solver.
        /// Caller is responsible for destroying res.Instance in a finally block.
        /// </summary>
        public static SupineBridgeSpawnResult SpawnSupineForearmBridgePartner(
            GameObject milltinaGo,
            Animator milltinaAnimator,
            AnimationClip referenceClip,
            string partnerPrefabPath,
            float partnerScale,
            SupinePartnerForearmBridgeSolver.Config config)
        {
            var res = new SupineBridgeSpawnResult();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
            if (prefab == null)
                throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

            bool prevEnabled = milltinaAnimator.enabled;
            bool prevRootMotion = milltinaAnimator.applyRootMotion;
            AnimatorCullingMode prevCulling = milltinaAnimator.cullingMode;

            GameObject partnerGo = null;
            Mesh tmpBake = null;
            bool succeeded = false;
            try
            {
                milltinaAnimator.enabled = true;
                milltinaAnimator.applyRootMotion = false;
                milltinaAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform mLElbow = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform mLHand  = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform mRElbow = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform mRHand  = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                if (mLElbow == null || mLHand == null || mRElbow == null || mRHand == null)
                    throw new InvalidOperationException("Milltina Animator is missing forearm/hand bones.");

                SkinnedMeshRenderer milltinaBodySmr = null;
                foreach (var s in milltinaGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) { milltinaBodySmr = s; break; }
                }

                // Sample Milltina's forearm average segment across the clip + measure actual forearm radius
                Vector3 lElbSum = Vector3.zero, lHndSum = Vector3.zero;
                Vector3 rElbSum = Vector3.zero, rHndSum = Vector3.zero;
                float measuredForearmRad = config.ForearmRadiusMeters;
                tmpBake = new Mesh();

                var scanGraph = PlayableGraph.Create("SupineBridgeScanForearms");
                try
                {
                    scanGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var scanOut = AnimationPlayableOutput.Create(scanGraph, "Anim", milltinaAnimator);
                    var scanPlay = AnimationClipPlayable.Create(scanGraph, referenceClip);
                    scanPlay.SetApplyFootIK(true);
                    scanPlay.SetApplyPlayableIK(false);
                    scanOut.SetSourcePlayable(scanPlay);
                    scanGraph.Play();

                    float clipLen = Mathf.Max(0.05f, referenceClip.length);
                    int nSamples = 16;
                    for (int i = 0; i < nSamples; i++)
                    {
                        scanPlay.SetTime((double)i / nSamples * clipLen);
                        scanGraph.Evaluate(0f);
                        lElbSum += mLElbow.position;
                        lHndSum += mLHand.position;
                        rElbSum += mRElbow.position;
                        rHndSum += mRHand.position;

                        if (i == 0 && milltinaBodySmr != null)
                        {
                            bool prevR = milltinaBodySmr.forceMatrixRecalculationPerRender;
                            bool prevO = milltinaBodySmr.updateWhenOffscreen;
                            milltinaBodySmr.forceMatrixRecalculationPerRender = true;
                            milltinaBodySmr.updateWhenOffscreen = true;
                            var verts = BakeMilltinaWorldVerts(milltinaBodySmr, tmpBake);
                            milltinaBodySmr.forceMatrixRecalculationPerRender = prevR;
                            milltinaBodySmr.updateWhenOffscreen = prevO;

                            Vector3 segL = mLHand.position - mLElbow.position;
                            Vector3 segR = mRHand.position - mRElbow.position;
                            float maxArmR = 0f;
                            for (int vi = 0; vi < verts.Length; vi++)
                            {
                                Vector3 v = verts[vi];
                                float tL = Vector3.Dot(v - mLElbow.position, segL) / Mathf.Max(1e-5f, segL.sqrMagnitude);
                                if (tL >= 0.35f && tL <= 0.75f)
                                {
                                    Vector3 p = mLElbow.position + segL * tL;
                                    float d = Vector3.Distance(v, p);
                                    if (d < 0.048f && v.y > p.y && (v.y - p.y) > maxArmR) maxArmR = v.y - p.y;
                                }
                                float tR = Vector3.Dot(v - mRElbow.position, segR) / Mathf.Max(1e-5f, segR.sqrMagnitude);
                                if (tR >= 0.35f && tR <= 0.75f)
                                {
                                    Vector3 p = mRElbow.position + segR * tR;
                                    float d = Vector3.Distance(v, p);
                                    if (d < 0.048f && v.y > p.y && (v.y - p.y) > maxArmR) maxArmR = v.y - p.y;
                                }
                            }
                            if (maxArmR > 0.015f && maxArmR < 0.045f) measuredForearmRad = maxArmR;
                        }
                    }

                    res.MilltinaLeftElbowAvg  = lElbSum / nSamples;
                    res.MilltinaLeftHandAvg   = lHndSum / nSamples;
                    res.MilltinaRightElbowAvg = rElbSum / nSamples;
                    res.MilltinaRightHandAvg  = rHndSum / nSamples;

                    // Instantiate partner & run Material/Texture gate
                    partnerGo = UnityEngine.Object.Instantiate(prefab);
                    partnerGo.name = "__PreviewSupineBridgePartner";
                    partnerGo.transform.position = Vector3.zero;
                    partnerGo.transform.rotation = Quaternion.identity;
                    float appliedScale = partnerScale > 0.05f ? partnerScale : 1.0f;
                    partnerGo.transform.localScale = Vector3.one * appliedScale;

                    var pSmrs = partnerGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                    if (pSmrs.Length == 0)
                        throw new InvalidOperationException($"No active SkinnedMeshRenderer found on partner prefab: {partnerPrefabPath}");

                    int pTotalMats = 0, pMatsWithTex = 0, pErrShaders = 0;
                    var seenMats = new HashSet<Material>();
                    foreach (var s in pSmrs)
                    {
                        s.forceMatrixRecalculationPerRender = true;
                        s.updateWhenOffscreen = true;
                        s.quality = SkinQuality.Bone4;
                        foreach (var m in s.sharedMaterials)
                        {
                            if (m == null || !seenMats.Add(m)) continue;
                            pTotalMats++;
                            if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") pErrShaders++;
                            if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                                (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                                pMatsWithTex++;
                        }
                    }
                    res.MatsWithTex = pMatsWithTex;
                    res.MatsTotal = pTotalMats;
                    res.ErrShaders = pErrShaders;
                    if (pErrShaders > 0 || pMatsWithTex < pTotalMats)
                        throw new InvalidOperationException($"Partner Material/Texture gate failed: {pMatsWithTex}/{pTotalMats}, ErrShaders={pErrShaders}");

                    var solver = new SupinePartnerForearmBridgeSolver();
                    solver.Initialize(
                        partnerGo,
                        res.MilltinaLeftElbowAvg, res.MilltinaLeftHandAvg,
                        res.MilltinaRightElbowAvg, res.MilltinaRightHandAvg,
                        measuredForearmRad, config);

                    // Compute union AABB across clip phases so camera framing covers the full bridge stroke
                    Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                    Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                    for (int k = 0; k < 8; k++)
                    {
                        scanPlay.SetTime((double)k / 8.0 * clipLen);
                        scanGraph.Evaluate(0f);
                        solver.StepPose(milltinaAnimator);
                        foreach (var s in pSmrs)
                        {
                            var verts = BakeWorldVerts(s, tmpBake);
                            int step = Mathf.Max(1, verts.Length / 400);
                            for (int vi = 0; vi < verts.Length; vi += step)
                            {
                                bMin = Vector3.Min(bMin, verts[vi]);
                                bMax = Vector3.Max(bMax, verts[vi]);
                            }
                        }
                    }

                    res.Instance = partnerGo;
                    res.Renderers = pSmrs;
                    res.Solver = solver;
                    res.BoundsMin = bMin;
                    res.BoundsMax = bMax;
                    succeeded = true;
                    return res;
                }
                finally
                {
                    if (scanGraph.IsValid()) scanGraph.Destroy();
                }
            }
            finally
            {
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                milltinaAnimator.enabled = prevEnabled;
                milltinaAnimator.applyRootMotion = prevRootMotion;
                milltinaAnimator.cullingMode = prevCulling;
                if (!succeeded && partnerGo != null)
                    UnityEngine.Object.DestroyImmediate(partnerGo);
            }
        }

        public const string DefaultSeizaHasamiClipPath = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_007_Hasami_ArmSqueeze.anim";

        /// <summary>
        /// Computes the exact world-fixed Normal plug pose used for approved Seiza Hasami (PZ1_Seiza_007_Hasami_ArmSqueeze),
        /// matching MotionAnimatorIntegrationTool.VerifySingleVariantCleavageSockets (PostureMode=1, MotionIndex=6, LateralArmSqueeze).
        /// </summary>
        public static void ComputeSeizaHasamiReferencePlug(
            GameObject charGo,
            Animator animator,
            out Vector3 plugBaseW,
            out Vector3 plugTipW,
            out Vector3 plugAxisW,
            out float plugRadiusM,
            out float plugLengthM,
            string hasamiClipPath = DefaultSeizaHasamiClipPath)
        {
            var hasamiClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(hasamiClipPath);
            if (hasamiClip == null) throw new FileNotFoundException($"Hasami reference clip not found: {hasamiClipPath}");

            var sb = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
            var rig = charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
            var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
            var springs = charGo.GetComponentsInChildren<VRMSpringBone>(true);
            if (sb == null || rig == null || gpz == null)
                throw new InvalidOperationException("Character missing SoftBodyBreastController / SelfHandBreastRigController / GPZOpenXRContactBridge.");

            var savedSpringTypes = new VRMSpringBone.SpringBoneUpdateType[springs.Length];
            for (int i = 0; i < springs.Length; i++) savedSpringTypes[i] = springs[i].m_updateType;
            bool prevAnimEnabled = animator.enabled;
            bool prevRootMotion = animator.applyRootMotion;
            AnimatorCullingMode prevCulling = animator.cullingMode;
            Mesh tmpBake = new Mesh();

            try
            {
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                foreach (var sp in springs) { sp.m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }

                sb.EnsurePreset();
                sb.ApplyBodyShape();
                sb.SyncSpringBoneFromPreset();
                sb.ClearExternalBreastHolds();
                sb.ClearExternalPlugCapsule();
                sb.StepSoftBody(1f / 30f);
                rig.CacheReferences();
                rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences();
                gpz.CalibrateCleavageSockets(true);

                // Cache Milltina upright rest-pose torso/head orientations & zero-twist leg frames for 90-deg upright kneel
                Transform mHipsT = animator.GetBoneTransform(HumanBodyBones.Hips);
                Transform mSpineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                Transform mChestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                Transform mUChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                Transform mNeckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                Transform mHeadT = animator.GetBoneTransform(HumanBodyBones.Head);
                Transform mLULT = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform mRULT = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                Transform mLLLT = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform mRLLT = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform mLFootT = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform mRFootT = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform mLToesT = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform mRToesT = animator.GetBoneTransform(HumanBodyBones.RightToes);

                Quaternion restHipsRot = mHipsT != null ? mHipsT.rotation : Quaternion.identity;
                Quaternion restSpineRot = mSpineT != null ? mSpineT.rotation : Quaternion.identity;
                Quaternion restChestRot = mChestT != null ? mChestT.rotation : Quaternion.identity;
                Quaternion restUChestRot = mUChestT != null ? mUChestT.rotation : Quaternion.identity;
                Quaternion restNeckRot = mNeckT != null ? mNeckT.rotation : Quaternion.identity;
                Quaternion restHeadRot = mHeadT != null ? mHeadT.rotation : Quaternion.identity;
                float mThighLenL = (mLULT != null && mLLLT != null) ? Vector3.Distance(mLULT.position, mLLLT.position) : 0.30f;
                float mThighLenR = (mRULT != null && mRLLT != null) ? Vector3.Distance(mRULT.position, mRLLT.position) : 0.30f;
                float mThighLenAvg = 0.5f * (mThighLenL + mThighLenR);

                Quaternion ComputeInvRestKneelLimb(Transform a, Transform b)
                {
                    if (a == null || b == null) return Quaternion.identity;
                    Vector3 d = (b.position - a.position).normalized;
                    Vector3 f = Vector3.Cross(d, Vector3.right).normalized;
                    if (f.sqrMagnitude < 1e-5f) f = Vector3.forward;
                    return Quaternion.Inverse(Quaternion.LookRotation(f, -d)) * a.rotation;
                }
                Quaternion ComputeInvRestKneelFoot(Transform ft, Transform toes)
                {
                    if (ft == null) return Quaternion.identity;
                    Vector3 fwd0 = toes != null ? (toes.position - ft.position) : Vector3.forward;
                    if (fwd0.sqrMagnitude < 1e-5f) fwd0 = Vector3.forward;
                    else fwd0.Normalize();
                    Vector3 up0 = Vector3.ProjectOnPlane(Vector3.up, fwd0);
                    if (up0.sqrMagnitude < 1e-5f) up0 = Vector3.up;
                    else up0.Normalize();
                    return Quaternion.Inverse(Quaternion.LookRotation(fwd0, up0)) * ft.rotation;
                }

                Quaternion invRestUL_L = ComputeInvRestKneelLimb(mLULT, mLLLT);
                Quaternion invRestUL_R = ComputeInvRestKneelLimb(mRULT, mRLLT);
                Quaternion invRestLL_L = ComputeInvRestKneelLimb(mLLLT, mLFootT);
                Quaternion invRestLL_R = ComputeInvRestKneelLimb(mRLLT, mRFootT);
                Quaternion invRestFoot_L = ComputeInvRestKneelFoot(mLFootT, mLToesT);
                Quaternion invRestFoot_R = ComputeInvRestKneelFoot(mRFootT, mRToesT);
                Quaternion restLocalToes_L = (mLFootT != null && mLToesT != null) ? Quaternion.Inverse(mLFootT.rotation) * mLToesT.rotation : Quaternion.identity;
                Quaternion restLocalToes_R = (mRFootT != null && mRToesT != null) ? Quaternion.Inverse(mRFootT.rotation) * mRToesT.rotation : Quaternion.identity;

                float dt = 1f / 30f;
                int cycleFrames = 120;
                float clipLen = Mathf.Max(0.05f, hasamiClip.length);
                CleavageSocketMode mode = CleavageSocketMode.Normal;
                float stateLiftGain = 1.85f;
                float stateUnderLift = 0.002f;
                float stateSqueeze = 0.92f;

                var graph = PlayableGraph.Create("SeizaHasamiRefPlug");
                try
                {
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                    var aPlay = AnimationClipPlayable.Create(graph, hasamiClip);
                    aPlay.SetApplyFootIK(true);
                    aPlay.SetApplyPlayableIK(false);
                    aOut.SetSourcePlayable(aPlay);
                    graph.Play();

                    rig.SetContactModeOverride(true, HandContactMode.LateralArmSqueeze);
                    rig.ResetWeightsImmediate(1f, 1f, stateSqueeze, stateLiftGain, 1.0f, stateUnderLift);
                    rig.SetInteractionTargets(1f, 1f, stateSqueeze, stateLiftGain, 10f, 1.0f, stateUnderLift, mode);
                    gpz.activeSocketMode = mode;
                    sb.ResetSimulationState();

                    for (int w = 0; w < 15; w++)
                    {
                        aPlay.SetTime((w * dt) % clipLen);
                        graph.Evaluate(0f);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                    }

                    Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                    var sampledPos = new Vector3[cycleFrames];
                    for (int f = 0; f < cycleFrames; f++)
                    {
                        aPlay.SetTime(((15 + f) * dt) % clipLen);
                        graph.Evaluate(0f);
                        rig.StepHandFit(dt);
                        foreach (var sp in springs) sp.ManualUpdate(dt);
                        sb.StepSoftBody(dt);
                        gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sPos, out Vector3 sDir);
                        sampledPos[f] = sPos;
                        sumPos += sPos;
                        sumDir += sDir;
                    }

                    Vector3 meanPos = sumPos / cycleFrames;
                    Vector3 avgInsertDir = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : Vector3.up;
                    avgInsertDir.x = 0f;
                    if (avgInsertDir.sqrMagnitude < 1e-6f) avgInsertDir = Vector3.up;
                    avgInsertDir.Normalize();

                    float minProj = 999f;
                    int maxFwdZFrame = 0, maxBackZFrame = 0;
                    float bestFwdZ = -999f, bestBackZ = 999f;
                    for (int f = 0; f < cycleFrames; f++)
                    {
                        float p = Vector3.Dot(sampledPos[f] - meanPos, avgInsertDir);
                        if (p < minProj) minProj = p;
                        if (sampledPos[f].z > bestFwdZ) { bestFwdZ = sampledPos[f].z; maxFwdZFrame = f; }
                        if (sampledPos[f].z < bestBackZ) { bestBackZ = sampledPos[f].z; maxBackZFrame = f; }
                    }

                    SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                    var bVerts = new List<int>();
                    if (bodySmr != null && bodySmr.sharedMesh != null)
                    {
                        var bones = bodySmr.bones;
                        var bSet = new HashSet<int>();
                        var tL = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                        var tR = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                        for (int bi = 0; bi < bones.Length; bi++)
                            if (bones[bi] != null && (tL.Contains(bones[bi]) || tR.Contains(bones[bi]))) bSet.Add(bi);
                        var bws = bodySmr.sharedMesh.boneWeights;
                        for (int vi = 0; vi < bws.Length; vi++)
                        {
                            var bw = bws[vi];
                            float wB = (bSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (bSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wB >= 0.25f) bVerts.Add(vi);
                        }
                    }

                    float baseInset = 0.008f;
                    Vector3 nomBase = meanPos + avgInsertDir * (minProj + baseInset);
                    float worstBotStZ = -999f, worstMidStZ = -999f, worstTopStZ = -999f;
                    float worstBackCleavFrontZ = 999f;

                    bool prevRecalc = bodySmr != null && bodySmr.forceMatrixRecalculationPerRender;
                    bool prevOff = bodySmr != null && bodySmr.updateWhenOffscreen;
                    if (bodySmr != null)
                    {
                        bodySmr.forceMatrixRecalculationPerRender = true;
                        bodySmr.updateWhenOffscreen = true;
                    }
                    try
                    {
                        for (int f = 0; f < cycleFrames; f++)
                        {
                            aPlay.SetTime(((15 + f) * dt) % clipLen);
                            graph.Evaluate(0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springs) sp.ManualUpdate(dt);
                            sb.StepSoftBody(dt);
                            if (bodySmr != null && (f % 4 == 0 || f == maxFwdZFrame || f == maxBackZFrame))
                            {
                                GPZOpenXRContactBridge.SampleSternumAndLowerCleavageZ(
                                    bodySmr, tmpBake, sb.chestBone, bVerts,
                                    nomBase.x, nomBase.y, gpz.plugLengthMeters,
                                    out float bSt, out float mSt, out float tSt, out float lcFront);
                                if (bSt < 900f && bSt > worstBotStZ) worstBotStZ = bSt;
                                if (mSt < 900f && mSt > worstMidStZ) worstMidStZ = mSt;
                                if (tSt < 900f && tSt > worstTopStZ) worstTopStZ = tSt;
                                if (lcFront > -900f && lcFront < worstBackCleavFrontZ) worstBackCleavFrontZ = lcFront;
                            }
                        }
                    }
                    finally
                    {
                        if (bodySmr != null)
                        {
                            bodySmr.forceMatrixRecalculationPerRender = prevRecalc;
                            bodySmr.updateWhenOffscreen = prevOff;
                        }
                    }

                    bool isShallow12 = (sb.rigTuning.breastsCowWeight < 50f);
                    float extraDepthInset = 0.012f; // MotionIndex=6 >= 4
                    GPZOpenXRContactBridge.ComputeForwardTiltedNormalPlug(
                        nomBase.x, nomBase.y, nomBase.z,
                        gpz.plugLengthMeters, gpz.plugRadiusMeters,
                        worstBotStZ, worstMidStZ, worstTopStZ, worstBackCleavFrontZ,
                        out plugBaseW, out plugTipW, out plugAxisW, extraDepthInset, isShallow12);
                    plugRadiusM = gpz.plugRadiusMeters;
                    plugLengthM = gpz.plugLengthMeters;
                }
                finally
                {
                    if (graph.IsValid()) graph.Destroy();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
                rig.ClearContactModeOverride();
                rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                sb.ClearExternalBreastHolds();
                sb.ClearExternalPlugCapsule();
                sb.ClearExternalSupportSurface();
                sb.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 0f);
                SoftBodyContactSource.ClearAllRegistered();
                gpz.activeSocketMode = CleavageSocketMode.None;
                animator.enabled = prevAnimEnabled;
                animator.applyRootMotion = prevRootMotion;
                animator.cullingMode = prevCulling;
                for (int i = 0; i < springs.Length; i++)
                    if (springs[i] != null) springs[i].m_updateType = savedSpringTypes[i];
            }
        }

        /// <summary>
        /// Samples Milltina's seated thigh top surface vertices (and summary height) using actual baked body mesh.
        /// </summary>
        public static Vector3[] SampleMilltinaThighSurfaceVerts(
            GameObject charGo,
            Animator animator,
            AnimationClip clip,
            out float buttZoneTopY)
        {
            buttZoneTopY = 0.145f;
            var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
            SkinnedMeshRenderer bodySmr = gpz != null ? gpz.bodySkinnedMesh : null;
            if (bodySmr == null)
            {
                foreach (var s in charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) { bodySmr = s; break; }
                }
            }
            if (bodySmr == null) return Array.Empty<Vector3>();

            bool prevAnimEnabled = animator.enabled;
            bool prevRootMotion = animator.applyRootMotion;
            AnimatorCullingMode prevCulling = animator.cullingMode;
            bool prevRecalc = bodySmr.forceMatrixRecalculationPerRender;
            bool prevOff = bodySmr.updateWhenOffscreen;
            Mesh tmpBake = new Mesh();
            var graph = PlayableGraph.Create("SampleMilltinaThighSurface");
            try
            {
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                bodySmr.forceMatrixRecalculationPerRender = true;
                bodySmr.updateWhenOffscreen = true;

                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                var aPlay = AnimationClipPlayable.Create(graph, clip);
                aPlay.SetApplyFootIK(true);
                aPlay.SetApplyPlayableIK(false);
                aOut.SetSourcePlayable(aPlay);
                graph.Play();
                aPlay.SetTime(0.0);
                graph.Evaluate(0f);

                Transform lUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform rUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                Transform lKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform rKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);

                var legBoneSet = new HashSet<int>();
                var thighTransforms = new HashSet<Transform>();
                void AddThighTree(Transform root, Transform stopAt)
                {
                    if (root == null || root == stopAt) return;
                    thighTransforms.Add(root);
                    for (int c = 0; c < root.childCount; c++) AddThighTree(root.GetChild(c), stopAt);
                }
                AddThighTree(lUpperLeg, lKnee);
                AddThighTree(rUpperLeg, rKnee);

                var bones = bodySmr.bones;
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] != null && thighTransforms.Contains(bones[bi])) legBoneSet.Add(bi);
                }
                var bws = bodySmr.sharedMesh != null ? bodySmr.sharedMesh.boneWeights : null;
                var verts = BakeMilltinaWorldVerts(bodySmr, tmpBake);

                // Quantize into 1.2cm XZ grid keeping the highest thigh top vertex per cell (fast & exact sloped surface!)
                var cellTop = new Dictionary<long, Vector3>(256);
                float midZoneTop = 0f;
                for (int i = 0; i < verts.Length; i++)
                {
                    if (bws != null && i < bws.Length && legBoneSet.Count > 0)
                    {
                        var bw = bws[i];
                        float wLeg = (legBoneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                     (legBoneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                     (legBoneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                     (legBoneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        // Exclude hip-root belly bleed: require thigh weight >= 0.55 and z ahead of hips (-0.12m)
                        if (wLeg < 0.55f) continue;
                    }
                    Vector3 v = verts[i];
                    if (v.z < -0.115f || v.z > 0.11f || Mathf.Abs(v.x) > 0.17f || v.y < 0.04f || v.y > 0.25f) continue;
                    // Measure true mid-thigh top directly under the partner's buttocks (Z in [-0.01 .. +0.02])
                    if (v.z >= -0.01f && v.z <= 0.02f && v.y > midZoneTop) midZoneTop = v.y;
                    int gx = Mathf.RoundToInt(v.x / 0.012f);
                    int gz = Mathf.RoundToInt(v.z / 0.012f);
                    long key = ((long)gx << 32) ^ (uint)gz;
                    if (!cellTop.TryGetValue(key, out Vector3 prev) || v.y > prev.y)
                        cellTop[key] = v;
                }
                var result = new Vector3[cellTop.Count];
                int idx = 0;
                foreach (var kv in cellTop) result[idx++] = kv.Value;
                buttZoneTopY = midZoneTop > 0.05f ? midZoneTop : 0.145f;

                // Print exact sagittal Y-profile of Milltina's seated thigh top across Z slices
                var sbProf = new System.Text.StringBuilder();
                for (int zi = -5; zi <= 3; zi++)
                {
                    float zc = zi * 0.02f;
                    float yMax = -1f;
                    foreach (var v in result)
                        if (Mathf.Abs(v.z - zc) <= 0.012f && v.y > yMax) yMax = v.y;
                    if (yMax > 0f) sbProf.AppendFormat(CultureInfo.InvariantCulture, " z={0:+0.00;-0.00}:{1:F3}", zc, yMax);
                }
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SUPINE_BRIDGE_THIGH_TOP: Body={0} GridCells={1} MidThighTopY(Z=-0.06..0.04)={2:F4}m | ProfileY:{3}",
                    bodySmr.name, result.Length, buttZoneTopY, sbProf.ToString()));
                return result;
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                UnityEngine.Object.DestroyImmediate(tmpBake);
                bodySmr.forceMatrixRecalculationPerRender = prevRecalc;
                bodySmr.updateWhenOffscreen = prevOff;
                animator.enabled = prevAnimEnabled;
                animator.applyRootMotion = prevRootMotion;
                animator.cullingMode = prevCulling;
            }
        }

        /// <summary>
        /// Batch diagnostic for the forearm-cradled supine partner bridge: verifies upper-back lock,
        /// planted foot-sole lock, thigh-to-forearm vertical/lateral contact, hip vertical tracking,
        /// knee flexion, spine arch, floor grounding, and Milltina-vs-partner clearances across the clip.
        /// </summary>
        public static void DiagnoseSupineForearmBridgeBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string clipPath = GetArg(args, "-clipPath", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                float partnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                bool alignHasamiPlug = string.Equals(GetArg(args, "-alignHasamiPlug", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string hasamiClipPath = GetArg(args, "-hasamiClipPath", DefaultSeizaHasamiClipPath);
                float plugBaseEmbed = float.Parse(GetArg(args, "-supinePlugBaseEmbed", "0.014"), CultureInfo.InvariantCulture);
                bool enableMilltinaLegGrab = string.Equals(GetArg(args, "-enableMilltinaLegGrab", "false"), "true", StringComparison.OrdinalIgnoreCase);
                var grabCfg = SupinePartnerForearmBridgeSolver.ThighGrabConfig.Default;
                grabCfg.GrabThighT = float.Parse(GetArg(args, "-grabThighT", grabCfg.GrabThighT.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.GrabWrapDeg = float.Parse(GetArg(args, "-grabWrapDeg", grabCfg.GrabWrapDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.ElbowOutDeg = float.Parse(GetArg(args, "-grabElbowOutDeg", grabCfg.ElbowOutDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.ShoulderOutDeg = float.Parse(GetArg(args, "-grabShoulderOutDeg", grabCfg.ShoulderOutDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

                var cfg = SupinePartnerForearmBridgeSolver.Config.Default;
                cfg.ForearmContactT = float.Parse(GetArg(args, "-supineForearmContactT", cfg.ForearmContactT.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.ContactClearanceMeters = float.Parse(GetArg(args, "-supineThighClearMm", (cfg.ContactClearanceMeters * 1000f).ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture) * 0.001f;
                cfg.FootSpreadHalfX = float.Parse(GetArg(args, "-supineFootSpreadHalfX", cfg.FootSpreadHalfX.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.FootZOffsetFromElbow = float.Parse(GetArg(args, "-supineFootZOffset", cfg.FootZOffsetFromElbow.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.HipsZOffsetFromArmMid = float.Parse(GetArg(args, "-supineHipsZOffset", cfg.HipsZOffsetFromArmMid.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.KneeOutwardDeg = float.Parse(GetArg(args, "-supineKneeOutwardDeg", cfg.KneeOutwardDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.ToeOutwardDeg = float.Parse(GetArg(args, "-supineToeOutwardDeg", cfg.ToeOutwardDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.ArmDownDeg = float.Parse(GetArg(args, "-armDownDeg", cfg.ArmDownDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip == null) throw new FileNotFoundException($"AnimationClip not found: {clipPath}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                GameObject charGo = null;
                if (harness != null)
                {
                    harness.PrepareDeterministicDemo();
                    int safeIdx = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                    harness.SelectVariant(safeIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    if (harness.variantInstances != null && harness.variantInstances.Length > safeIdx)
                        charGo = harness.variantInstances[safeIdx];
                }
                var animator = charGo != null
                    ? charGo.GetComponentInChildren<Animator>(true)
                    : UnityEngine.Object.FindFirstObjectByType<Animator>();
                if (animator == null) throw new InvalidOperationException("No Animator found on character.");
                if (charGo == null) charGo = animator.gameObject;

                Vector3 hasamiPlugBase = Vector3.zero, hasamiPlugTip = Vector3.zero, hasamiPlugAxis = Vector3.up;
                float hasamiPlugRad = 0.017f, hasamiPlugLen = 0.135f;
                if (alignHasamiPlug)
                {
                    ComputeSeizaHasamiReferencePlug(
                        charGo, animator,
                        out hasamiPlugBase, out hasamiPlugTip, out hasamiPlugAxis,
                        out hasamiPlugRad, out hasamiPlugLen, hasamiClipPath);
                }
                Vector3[] milltinaThighVerts = SampleMilltinaThighSurfaceVerts(charGo, animator, clip, out float milltinaThighTopY);
                if (alignHasamiPlug)
                {
                    cfg.UseTargetPlugAnchor = true;
                    cfg.TargetPlugBaseWorld = hasamiPlugBase;
                    cfg.TargetPlugAxisWorld = hasamiPlugAxis;
                    cfg.PlugBaseEmbedMeters = plugBaseEmbed;
                    cfg.TargetLowestButtY = milltinaThighTopY + 0.002f;
                    cfg.MilltinaThighSurfaceVerts = milltinaThighVerts;
                    cfg.ButtOnThighClearanceMeters = 0.002f;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_BRIDGE_HASAMI_REF: PlugBase=({0:F4},{1:F4},{2:F4}) PlugTip=({3:F4},{4:F4},{5:F4}) Axis=({6:F3},{7:F3},{8:F3}) Len={9:F1}mm Rad={10:F1}mm | MilltinaMidThighTopY={11:F4}m",
                        hasamiPlugBase.x, hasamiPlugBase.y, hasamiPlugBase.z,
                        hasamiPlugTip.x, hasamiPlugTip.y, hasamiPlugTip.z,
                        hasamiPlugAxis.x, hasamiPlugAxis.y, hasamiPlugAxis.z,
                        hasamiPlugLen * 1000f, hasamiPlugRad * 1000f, milltinaThighTopY));
                }

                SupineBridgeSpawnResult spawnRes = default;
                Mesh tmpBake = new Mesh();
                try
                {
                    spawnRes = SpawnSupineForearmBridgePartner(charGo, animator, clip, partnerPrefabPath, partnerScale, cfg);
                    var solver = spawnRes.Solver;
                    if (alignHasamiPlug)
                    {
                        Vector3 err = solver.CalibratedCrotchPlus3cmWorld - hasamiPlugBase;
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_BRIDGE_ALIGN: SolvedMinArch={0:F2}deg PelvisTilt={1:+0.0;-0.0}deg CrotchApex=({2:F4},{3:F4},{4:F4}) CrotchPlus3=({5:F4},{6:F4},{7:F4}) ErrVsPlugBase=({8:+0.0;-0.0},{9:+0.0;-0.0},{10:+0.0;-0.0})mm | LowestButtMinY={11:F4}m ButtToThighSurfaceGap={12:+0.0;-0.0}mm WorstButt=({13:F3},{14:F3},{15:F3}) WorstThigh=({16:F3},{17:F3},{18:F3})",
                            solver.SolvedMinArchDeg, solver.SolvedPelvisTiltDeg,
                            solver.CalibratedCrotchApexWorld.x, solver.CalibratedCrotchApexWorld.y, solver.CalibratedCrotchApexWorld.z,
                            solver.CalibratedCrotchPlus3cmWorld.x, solver.CalibratedCrotchPlus3cmWorld.y, solver.CalibratedCrotchPlus3cmWorld.z,
                            err.x * 1000f, err.y * 1000f, err.z * 1000f,
                            solver.CalibratedLowestButtMinY, solver.CalibratedButtToThighGapMm,
                            solver.CalibratedButtWorstVert.x, solver.CalibratedButtWorstVert.y, solver.CalibratedButtWorstVert.z,
                            solver.CalibratedThighWorstVert.x, solver.CalibratedThighWorstVert.y, solver.CalibratedThighWorstVert.z));
                    }

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_BRIDGE_INIT: Partner={0} Height={1:F3}m Mats={2}/{3} Err={4} | Len(Thigh={5:F3},Shin={6:F3},Back={7:F3})m Rad(Thigh={8:F1},Arm={9:F1})mm | M_LElb=({10:F3},{11:F3},{12:F3}) M_LHnd=({13:F3},{14:F3},{15:F3}) | AnchorUB=({16:F3},{17:F3},{18:F3}) FootNegX=({19:F3},{20:F3},{21:F3}) FootPosX=({22:F3},{23:F3},{24:F3})",
                        Path.GetFileName(partnerPrefabPath), solver.NativeHeightM,
                        spawnRes.MatsWithTex, spawnRes.MatsTotal, spawnRes.ErrShaders,
                        solver.ThighLengthM, solver.ShinLengthM, solver.BackLengthM,
                        solver.MeasuredThighRadiusM * 1000f, solver.MeasuredForearmRadiusM * 1000f,
                        spawnRes.MilltinaLeftElbowAvg.x, spawnRes.MilltinaLeftElbowAvg.y, spawnRes.MilltinaLeftElbowAvg.z,
                        spawnRes.MilltinaLeftHandAvg.x, spawnRes.MilltinaLeftHandAvg.y, spawnRes.MilltinaLeftHandAvg.z,
                        solver.FixedUpperBackPos.x, solver.FixedUpperBackPos.y, solver.FixedUpperBackPos.z,
                        solver.FixedNegXFootPos.x, solver.FixedNegXFootPos.y, solver.FixedNegXFootPos.z,
                        solver.FixedPosXFootPos.x, solver.FixedPosXFootPos.y, solver.FixedPosXFootPos.z));

                    // Evaluate across full motion cycle
                    animator.enabled = true;
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                    var graph = PlayableGraph.Create("SupineBridgeAudit");
                    float archMin = 999f, archMax = -999f;
                    float hipsYMin = 999f, hipsYMax = -999f;
                    float armYMin = 999f, armYMax = -999f;
                    float ubPosDriftMax = 0f, ubRotDriftMax = 0f, footDriftMax = 0f;
                    float kneeFlexMin = 999f, kneeFlexMax = -999f, legReachMax = 0f;
                    float gapMin = 999f, gapMax = -999f, latMax = 0f;
                    float overallMinY = 999f, footSoleMinY = 999f, upperBackMinY = 999f, buttMinY = 999f;
                    float minKneeClearMm = 999f;
                    Vector3 kneeLMin = new Vector3(999f, 999f, 999f), kneeLMax = new Vector3(-999f, -999f, -999f);

                    try
                    {
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                        var aPlay = AnimationClipPlayable.Create(graph, clip);
                        aPlay.SetApplyFootIK(true);
                        aPlay.SetApplyPlayableIK(false);
                        aOut.SetSourcePlayable(aPlay);
                        graph.Play();

                        Transform mLKnee = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                        Transform mRKnee = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                        Transform mLElbT = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                        Transform mLHndT = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                        Transform mRElbT = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                        Transform mRHndT = animator.GetBoneTransform(HumanBodyBones.RightHand);
                        float clipLen = Mathf.Max(0.05f, clip.length);
                        int auditN = 30;
                        Vector3 closestKneeVert = Vector3.zero;

                        // Collect Milltina forearm/hand vertices and partner thigh vertices for exact mesh-to-mesh penetration audit
                        var gpzRef = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                        SkinnedMeshRenderer millBodySmr = gpzRef != null ? gpzRef.bodySkinnedMesh : null;
                        var millArmVertIdxs = new List<int>();
                        if (millBodySmr != null && millBodySmr.sharedMesh != null)
                        {
                            var armBoneSet = new HashSet<int>();
                            var armTransforms = new HashSet<Transform>();
                            void AddTree(Transform r)
                            {
                                if (r == null) return;
                                armTransforms.Add(r);
                                for (int c = 0; c < r.childCount; c++) AddTree(r.GetChild(c));
                            }
                            AddTree(mLElbT);
                            AddTree(mRElbT);
                            var mbones = millBodySmr.bones;
                            for (int bi = 0; bi < mbones.Length; bi++)
                                if (mbones[bi] != null && armTransforms.Contains(mbones[bi])) armBoneSet.Add(bi);
                            var mbws = millBodySmr.sharedMesh.boneWeights;
                            for (int vi = 0; vi < mbws.Length; vi++)
                            {
                                var bw = mbws[vi];
                                float w = (armBoneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                          (armBoneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                          (armBoneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                          (armBoneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                if (w >= 0.45f) millArmVertIdxs.Add(vi);
                            }
                        }

                        var partnerThighVertIdxs = new List<int>[spawnRes.Renderers.Length];
                        Transform pLUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                        Transform pRUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                        for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                        {
                            partnerThighVertIdxs[ri] = new List<int>();
                            var ps = spawnRes.Renderers[ri];
                            if (ps == null || ps.sharedMesh == null) continue;
                            var pbones = ps.bones;
                            var thighSet = new HashSet<int>();
                            for (int bi = 0; bi < pbones.Length; bi++)
                                if (pbones[bi] == pLUL || pbones[bi] == pRUL) thighSet.Add(bi);
                            var pbws = ps.sharedMesh.boneWeights;
                            for (int vi = 0; vi < pbws.Length; vi++)
                            {
                                var bw = pbws[vi];
                                float w = (thighSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                          (thighSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                          (thighSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                          (thighSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                if (w >= 0.45f) partnerThighVertIdxs[ri].Add(vi);
                            }
                        }

                        float maxArmPenInThighMm = 0f;
                        int worstPenFrame = -1;
                        int totalPenSamples = 0;
                        float lowestFrameArmPenMm = 0f;
                        Mesh millTmpBake = new Mesh();

                        try
                        {
                        for (int i = 0; i < auditN; i++)
                        {
                            aPlay.SetTime((double)i / auditN * clipLen);
                            graph.Evaluate(0f);
                            if (i == 0 && alignHasamiPlug)
                            {
                                float lowestArmGapMm = solver.EvaluateForearmGapAtLowestButtPoseMm(animator);
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SUPINE_BRIDGE_LOWEST_ARM_CHECK: AtSolvedMinArch({0:F2}deg) ForearmGapAtLowestFrame={1:+0.0;-0.0}mm (negative = forearm penetrates thigh)",
                                    solver.SolvedMinArchDeg, lowestArmGapMm));
                                if (enableMilltinaLegGrab)
                                {
                                    aPlay.SetTime(0.0);
                                    graph.Evaluate(0f);
                                    solver.ApplyLowestPose();
                                    var gd = solver.ApplyMilltinaThighGrabPose(animator, grabCfg);
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SUPINE_BRIDGE_LEG_GRAB: Reach(L={0:F3},R={1:F3}) WristBend(L={2:F1},R={3:F1})deg ForearmClearMin(L={4:+0.0;-0.0},R={5:+0.0;-0.0})mm | PalmSurf(L={6:+0.0;-0.0},R={7:+0.0;-0.0})mm ThumbGap(L={8:+0.0;-0.0},R={9:+0.0;-0.0})mm 4FingersGap(L=[{10:+0.0;-0.0}..{11:+0.0;-0.0}],R=[{12:+0.0;-0.0}..{13:+0.0;-0.0}])mm | LElbow=({14:F3},{15:F3},{16:F3}) LHand=({17:F3},{18:F3},{19:F3})",
                                        gd.LeftArmReachRatio, gd.RightArmReachRatio,
                                        gd.LeftWristBendDeg, gd.RightWristBendDeg,
                                        gd.LeftForearmMinClearMm, gd.RightForearmMinClearMm,
                                        gd.LeftPalmToThighSurfaceMm, gd.RightPalmToThighSurfaceMm,
                                        gd.LeftThumbTipGapMm, gd.RightThumbTipGapMm,
                                        gd.LeftFingersMinGapMm, gd.LeftFingersMaxGapMm,
                                        gd.RightFingersMinGapMm, gd.RightFingersMaxGapMm,
                                        gd.LeftElbowWorld.x, gd.LeftElbowWorld.y, gd.LeftElbowWorld.z,
                                        gd.LeftHandWorld.x, gd.LeftHandWorld.y, gd.LeftHandWorld.z));
                                    float testLiftM = 0.04f * (2f / 3f);
                                    aPlay.SetTime(0.0);
                                    graph.Evaluate(0f);
                                    var fdLow = solver.StepLegGrabLiftPose(animator, 0f, testLiftM, grabCfg, out var gdLow);
                                    aPlay.SetTime(0.0);
                                    graph.Evaluate(0f);
                                    var fdTop = solver.StepLegGrabLiftPose(animator, 1f, testLiftM, grabCfg, out var gdTop);
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SUPINE_BRIDGE_LIFT_4CM: PelvisLift={0:F1}mm HandLift={1:F1}mm Arch=[{2:F1}..{3:F1}]deg KneeFlex=[{4:F1}..{5:F1}]deg | TopFixed(UB={6:F3}mm Foot={7:F3}mm) | TopGrab(Reach={8:F3} ForearmClear={9:+0.0;-0.0}mm Wrist={10:F1}deg Palm={11:+0.0;-0.0}mm Thumb={12:+0.0;-0.0}mm 4F=[{13:+0.0;-0.0}..{14:+0.0;-0.0}]mm)",
                                        (fdTop.HipsY - fdLow.HipsY) * 1000f,
                                        (gdTop.LeftHandWorld.y - gdLow.LeftHandWorld.y) * 1000f,
                                        fdLow.ArchDeg, fdTop.ArchDeg,
                                        fdLow.LeftKneeFlexDeg, fdTop.LeftKneeFlexDeg,
                                        fdTop.UpperBackPosDriftMm, Mathf.Max(fdTop.LeftFootPosDriftMm, fdTop.RightFootPosDriftMm),
                                        gdTop.LeftArmReachRatio, gdTop.LeftForearmMinClearMm, gdTop.LeftWristBendDeg,
                                        gdTop.LeftPalmToThighSurfaceMm, gdTop.LeftThumbTipGapMm,
                                        gdTop.LeftFingersMinGapMm, gdTop.LeftFingersMaxGapMm));

                                    // Verify CPU SoftBody + GPU GPZ_Squish breast-on-waist ride across 0 -> 2/3 (2.67cm) lift
                                    var ctrlDiag = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                                    var gpzDiag = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                                    if (ctrlDiag != null && ctrlDiag.breastLeft != null && ctrlDiag.breastRight != null)
                                    {
                                        ctrlDiag.ResetSimulationState();
                                        float dtDiag = 1f / 30f;
                                        float waistLowY = 0f, waistTopY = 0f;
                                        float bLowY = 0f, bTopY = 0f;
                                        Quaternion rotLowL = Quaternion.identity, rotTopL = Quaternion.identity;
                                        float penLowMm = 0f, penTopMm = 0f;
                                        float sqLow = 1f, sqTop = 1f;
                                        Vector3 moundLowL = Vector3.zero;
                                        float xlDiagT = Mathf.Clamp01((ctrlDiag.rigTuning.collisionRadius - 0.072f) / 0.008f);
                                        // Settle at lowest (lift01=0)
                                        for (int s = 0; s < 18; s++)
                                        {
                                            aPlay.SetTime(0.0);
                                            graph.Evaluate(0f);
                                            solver.StepLegGrabLiftPose(animator, 0f, testLiftM, grabCfg, out _);
                                            Vector3 charFwd = charGo != null ? charGo.transform.forward : Vector3.forward;
                                            Vector3 aL = (xlDiagT > 0.01f && ctrlDiag.breastLeft.parent != null)
                                                ? new Vector3(ctrlDiag.breastLeft.position.x, ctrlDiag.breastLeft.position.y, ctrlDiag.breastLeft.parent.position.z)
                                                : ctrlDiag.breastLeft.position;
                                            Vector3 aR = (xlDiagT > 0.01f && ctrlDiag.breastRight.parent != null)
                                                ? new Vector3(ctrlDiag.breastRight.position.x, ctrlDiag.breastRight.position.y, ctrlDiag.breastRight.parent.position.z)
                                                : ctrlDiag.breastRight.position;
                                            moundLowL = aL + charFwd * 0.135f;
                                            Vector3 moundLowR = aR + charFwd * 0.135f;
                                            waistLowY = solver.MeasurePelvisTopSurfaceYUnderBreasts(moundLowL, moundLowR, out _, out _);
                                            float padDiag = Mathf.Lerp(0.001f, 0.005f, xlDiagT);
                                            ctrlDiag.SetExternalSupportSurface(waistLowY + padDiag, 0.85f, 0.0f);
                                            ctrlDiag.StepSoftBody(dtDiag);
                                            if (gpzDiag != null)
                                            {
                                                gpzDiag.SetExternalUndersideSquishPlane(true, waistLowY + padDiag,
                                                    Mathf.Lerp(0.80f, 1.00f, xlDiagT), Mathf.Lerp(0.026f, 0.076f, xlDiagT),
                                                    Mathf.Lerp(0.022f, 0.018f, xlDiagT), Mathf.Lerp(0.42f, 0.56f, xlDiagT), 0.24f);
                                                gpzDiag.ApplyGPZContactsToRenderer();
                                            }
                                        }
                                        bLowY = 0.5f * (ctrlDiag.breastLeft.position.y + ctrlDiag.breastRight.position.y);
                                        rotLowL = ctrlDiag.breastLeft.rotation;
                                        penLowMm = 0.5f * (ctrlDiag.LastSupportPenL + ctrlDiag.LastSupportPenR) * 1000f;
                                        sqLow = gpzDiag != null ? gpzDiag.LastSquishDistL : 1f;
                                        // Ramp smoothly to 2/3 top (lift01=1) and settle
                                        for (int s = 1; s <= 24; s++)
                                        {
                                            float l01 = Mathf.Clamp01(s / 15f);
                                            aPlay.SetTime(0.0);
                                            graph.Evaluate(0f);
                                            solver.StepLegGrabLiftPose(animator, l01, testLiftM, grabCfg, out _);
                                            Vector3 charFwd = charGo != null ? charGo.transform.forward : Vector3.forward;
                                            Vector3 aTL = (xlDiagT > 0.01f && ctrlDiag.breastLeft.parent != null)
                                                ? new Vector3(ctrlDiag.breastLeft.position.x, ctrlDiag.breastLeft.position.y, ctrlDiag.breastLeft.parent.position.z)
                                                : ctrlDiag.breastLeft.position;
                                            Vector3 aTR = (xlDiagT > 0.01f && ctrlDiag.breastRight.parent != null)
                                                ? new Vector3(ctrlDiag.breastRight.position.x, ctrlDiag.breastRight.position.y, ctrlDiag.breastRight.parent.position.z)
                                                : ctrlDiag.breastRight.position;
                                            Vector3 moundTL = aTL + charFwd * 0.135f;
                                            Vector3 moundTR = aTR + charFwd * 0.135f;
                                            waistTopY = solver.MeasurePelvisTopSurfaceYUnderBreasts(moundTL, moundTR, out _, out _);
                                            float padDiagT = Mathf.Lerp(0.001f, 0.005f, xlDiagT);
                                            ctrlDiag.SetExternalSupportSurface(waistTopY + padDiagT, 0.85f, 0.0f);
                                            ctrlDiag.StepSoftBody(dtDiag);
                                            if (gpzDiag != null)
                                            {
                                                gpzDiag.SetExternalUndersideSquishPlane(true, waistTopY + padDiagT,
                                                    Mathf.Lerp(0.80f, 1.00f, xlDiagT), Mathf.Lerp(0.026f, 0.076f, xlDiagT),
                                                    Mathf.Lerp(0.022f, 0.018f, xlDiagT), Mathf.Lerp(0.42f, 0.56f, xlDiagT), 0.24f);
                                                gpzDiag.ApplyGPZContactsToRenderer();
                                            }
                                        }
                                        bTopY = 0.5f * (ctrlDiag.breastLeft.position.y + ctrlDiag.breastRight.position.y);
                                        rotTopL = ctrlDiag.breastLeft.rotation;
                                        float rotDeltaDeg = Quaternion.Angle(rotLowL, rotTopL);
                                        penTopMm = 0.5f * (ctrlDiag.LastSupportPenL + ctrlDiag.LastSupportPenR) * 1000f;
                                        sqTop = gpzDiag != null ? gpzDiag.LastSquishDistL : 1f;
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SUPINE_BRIDGE_BREAST_RIDE: MoundL=({0:F3},{1:F3},{2:F3}) WaistTopY=[{3:F3}..{4:F3}]m(span={5:F1}mm) BreastBoneY=[{6:F3}..{7:F3}]m(rootLift={8:+0.0;-0.0}mm rotDelta={9:F1}deg) | SupportPen=[{10:F1}..{11:F1}]mm | GPZ_SquishDistL=[{12:F3}..{13:F3}] MaxSquish={14:F2}",
                                            moundLowL.x, moundLowL.y, moundLowL.z,
                                            waistLowY, waistTopY, (waistTopY - waistLowY) * 1000f,
                                            bLowY, bTopY, (bTopY - bLowY) * 1000f, rotDeltaDeg,
                                            penLowMm, penTopMm, sqLow, sqTop, Mathf.Max(ctrlDiag.LastLeftSquish, ctrlDiag.LastRightSquish)));

                                        // Full 60-frame steady-state cosine stroke jitter/jerk audit (0 -> 2/3 -> 0)
                                        float prevWY = waistLowY, prevPrevWY = waistLowY;
                                        float prevBY = bLowY, prevPrevBY = bLowY;
                                        float maxWaistStepMm = 0f, maxWaistJerkMm = 0f;
                                        float maxBreastStepMm = 0f, maxBreastJerkMm = 0f;
                                        float smWaistDiag = waistLowY;
                                        for (int jf = 0; jf < 60; jf++)
                                        {
                                            float l01 = 0.5f * (1f - Mathf.Cos(2f * Mathf.PI * jf / 40f));
                                            aPlay.SetTime(0.0);
                                            graph.Evaluate(0f);
                                            solver.StepLegGrabLiftPose(animator, l01, testLiftM, grabCfg, out _);
                                            Vector3 charFwd = charGo != null ? charGo.transform.forward : Vector3.forward;
                                            Vector3 jL = (xlDiagT > 0.01f && ctrlDiag.breastLeft.parent != null)
                                                ? new Vector3(ctrlDiag.breastLeft.position.x, ctrlDiag.breastLeft.position.y, ctrlDiag.breastLeft.parent.position.z)
                                                : ctrlDiag.breastLeft.position;
                                            Vector3 jR = (xlDiagT > 0.01f && ctrlDiag.breastRight.parent != null)
                                                ? new Vector3(ctrlDiag.breastRight.position.x, ctrlDiag.breastRight.position.y, ctrlDiag.breastRight.parent.position.z)
                                                : ctrlDiag.breastRight.position;
                                            float rawWY = solver.MeasurePelvisTopSurfaceYUnderBreasts(jL + charFwd * 0.135f, jR + charFwd * 0.135f, out _, out _);
                                            smWaistDiag = Mathf.Lerp(smWaistDiag, rawWY, 1f - Mathf.Exp(-14f * dtDiag));
                                            ctrlDiag.SetExternalSupportSurface(smWaistDiag + 0.001f, 0.85f, 0.0f);
                                            ctrlDiag.StepSoftBody(dtDiag);
                                            float curBY = 0.5f * (ctrlDiag.breastLeft.position.y + ctrlDiag.breastRight.position.y);
                                            if (jf >= 20)
                                            {
                                                float ws = Mathf.Abs(smWaistDiag - prevWY) * 1000f;
                                                float wj = Mathf.Abs((smWaistDiag - 2f * prevWY + prevPrevWY)) * 1000f;
                                                float bs = Mathf.Abs(curBY - prevBY) * 1000f;
                                                float bj = Mathf.Abs((curBY - 2f * prevBY + prevPrevBY)) * 1000f;
                                                if (ws > maxWaistStepMm) maxWaistStepMm = ws;
                                                if (wj > maxWaistJerkMm) maxWaistJerkMm = wj;
                                                if (bs > maxBreastStepMm) maxBreastStepMm = bs;
                                                if (bj > maxBreastJerkMm) maxBreastJerkMm = bj;
                                            }
                                            prevPrevWY = prevWY; prevWY = smWaistDiag;
                                            prevPrevBY = prevBY; prevBY = curBY;
                                        }
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SUPINE_BRIDGE_BREAST_JITTER: Waist(MaxStep={0:F2}mm MaxJerk={1:F2}mm/f2) Breast(MaxStep={2:F2}mm MaxJerk={3:F2}mm/f2)",
                                            maxWaistStepMm, maxWaistJerkMm, maxBreastStepMm, maxBreastJerkMm));
                                        ctrlDiag.ClearExternalSupportSurface();
                                        if (gpzDiag != null) gpzDiag.SetExternalUndersideSquishPlane(false);
                                    }
                                    // Restore unmodified clip pose before evaluating solver.StepPose(animator)
                                    aPlay.SetTime((double)i / auditN * clipLen);
                                    graph.Evaluate(0f);
                                }
                            }
                            var fd = solver.StepPose(animator);
                            if (i == 0 || i == 7 || i == 15 || i == 22)
                            {
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SUPINE_BRIDGE_SAMPLE[f={0:D02}]: Arch={1:F1} HipsY={2:F3} Z={3:F3} | L(Gap={4:F1}mm Lat={5:F1}mm KneeY={6:F3} Z={7:F3}) R(Gap={8:F1}mm Lat={9:F1}mm KneeY={10:F3} Z={11:F3}) | M_HndY(L={12:F3},R={13:F3}) M_ElbY(L={14:F3},R={15:F3})",
                                    i, fd.ArchDeg, fd.HipsY, fd.HipsZ,
                                    fd.LeftThighToArmGapMm, fd.LeftThighToArmLatOffsetMm, fd.LeftKneeWorld.y, fd.LeftKneeWorld.z,
                                    fd.RightThighToArmGapMm, fd.RightThighToArmLatOffsetMm, fd.RightKneeWorld.y, fd.RightKneeWorld.z,
                                    mLHndT.position.y, mRHndT.position.y, mLElbT.position.y, mRElbT.position.y));
                            }

                            archMin = Mathf.Min(archMin, fd.ArchDeg);
                            archMax = Mathf.Max(archMax, fd.ArchDeg);
                            hipsYMin = Mathf.Min(hipsYMin, fd.HipsY);
                            hipsYMax = Mathf.Max(hipsYMax, fd.HipsY);
                            armYMin = Mathf.Min(armYMin, fd.ForearmContactAvgY);
                            armYMax = Mathf.Max(armYMax, fd.ForearmContactAvgY);
                            ubPosDriftMax = Mathf.Max(ubPosDriftMax, fd.UpperBackPosDriftMm);
                            ubRotDriftMax = Mathf.Max(ubRotDriftMax, fd.UpperBackRotDriftDeg);
                            footDriftMax = Mathf.Max(footDriftMax, Mathf.Max(fd.LeftFootPosDriftMm, fd.RightFootPosDriftMm));
                            kneeFlexMin = Mathf.Min(kneeFlexMin, Mathf.Min(fd.LeftKneeFlexDeg, fd.RightKneeFlexDeg));
                            kneeFlexMax = Mathf.Max(kneeFlexMax, Mathf.Max(fd.LeftKneeFlexDeg, fd.RightKneeFlexDeg));
                            legReachMax = Mathf.Max(legReachMax, Mathf.Max(fd.LeftLegReachRatio, fd.RightLegReachRatio));
                            gapMin = Mathf.Min(gapMin, Mathf.Min(fd.LeftThighToArmGapMm, fd.RightThighToArmGapMm));
                            gapMax = Mathf.Max(gapMax, Mathf.Max(fd.LeftThighToArmGapMm, fd.RightThighToArmGapMm));
                            latMax = Mathf.Max(latMax, Mathf.Max(fd.LeftThighToArmLatOffsetMm, fd.RightThighToArmLatOffsetMm));
                            kneeLMin = Vector3.Min(kneeLMin, fd.LeftKneeWorld);
                            kneeLMax = Vector3.Max(kneeLMax, fd.LeftKneeWorld);

                            // Bake partner & Milltina meshes at key phases (including lowest f=0 and peak frames)
                            if (i % 3 == 0)
                            {
                                Vector3[] millVerts = null;
                                if (millBodySmr != null && millArmVertIdxs.Count > 0)
                                {
                                    bool pR = millBodySmr.forceMatrixRecalculationPerRender;
                                    bool pO = millBodySmr.updateWhenOffscreen;
                                    millBodySmr.forceMatrixRecalculationPerRender = true;
                                    millBodySmr.updateWhenOffscreen = true;
                                    millVerts = BakeMilltinaWorldVerts(millBodySmr, millTmpBake);
                                    millBodySmr.forceMatrixRecalculationPerRender = pR;
                                    millBodySmr.updateWhenOffscreen = pO;
                                }

                                // Collect partner thigh underside surface cell minY in XZ to detect Milltina forearm verts above thigh underside
                                var thighCellMinY = new Dictionary<long, float>(128);
                                var thighCellMaxY = new Dictionary<long, float>(128);

                                for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                                {
                                    var ps = spawnRes.Renderers[ri];
                                    var verts = BakeWorldVerts(ps, tmpBake);
                                    for (int vi = 0; vi < verts.Length; vi++)
                                    {
                                        Vector3 v = verts[vi];
                                        if (v.y < overallMinY) overallMinY = v.y;
                                        if (Mathf.Abs(v.z - solver.FixedNegXFootPos.z) < 0.16f && Mathf.Abs(v.x) > 0.16f)
                                            if (v.y < footSoleMinY) footSoleMinY = v.y;
                                        if (Mathf.Abs(v.z - solver.FixedUpperBackPos.z) < 0.16f)
                                            if (v.y < upperBackMinY) upperBackMinY = v.y;
                                        if (Mathf.Abs(v.z - fd.HipsZ) < 0.12f && Mathf.Abs(v.x) < 0.14f && v.y > fd.HipsY - 0.16f)
                                            if (v.y < buttMinY) buttMinY = v.y;

                                        if (mLKnee != null && v.y < 0.18f)
                                        {
                                            float dLK = (Vector3.Distance(v, mLKnee.position) - 0.055f) * 1000f;
                                            if (dLK < minKneeClearMm) { minKneeClearMm = dLK; closestKneeVert = v; }
                                        }
                                        if (mRKnee != null && v.y < 0.18f)
                                        {
                                            float dRK = (Vector3.Distance(v, mRKnee.position) - 0.055f) * 1000f;
                                            if (dRK < minKneeClearMm) { minKneeClearMm = dRK; closestKneeVert = v; }
                                        }
                                    }
                                    var tIdxs = partnerThighVertIdxs[ri];
                                    for (int k = 0; k < tIdxs.Count; k++)
                                    {
                                        Vector3 tv = verts[tIdxs[k]];
                                        int gx = Mathf.RoundToInt(tv.x / 0.015f);
                                        int gz = Mathf.RoundToInt(tv.z / 0.015f);
                                        long key = ((long)gx << 32) ^ (uint)gz;
                                        if (!thighCellMinY.TryGetValue(key, out float cMin) || tv.y < cMin) thighCellMinY[key] = tv.y;
                                        if (!thighCellMaxY.TryGetValue(key, out float cMax) || tv.y > cMax) thighCellMaxY[key] = tv.y;
                                    }
                                }

                                if (millVerts != null && thighCellMinY.Count > 0)
                                {
                                    float frameMaxPen = 0f;
                                    for (int k = 0; k < millArmVertIdxs.Count; k++)
                                    {
                                        Vector3 av = millVerts[millArmVertIdxs[k]];
                                        int gx = Mathf.RoundToInt(av.x / 0.015f);
                                        int gz = Mathf.RoundToInt(av.z / 0.015f);
                                        long key = ((long)gx << 32) ^ (uint)gz;
                                        if (thighCellMinY.TryGetValue(key, out float tBot) && thighCellMaxY.TryGetValue(key, out float tTop))
                                        {
                                            if (av.y > tBot && av.y < tTop)
                                            {
                                                float penMm = (av.y - tBot) * 1000f;
                                                if (penMm > frameMaxPen) frameMaxPen = penMm;
                                            }
                                        }
                                    }
                                    if (i == 0) lowestFrameArmPenMm = frameMaxPen;
                                    if (frameMaxPen > 0.5f) totalPenSamples++;
                                    if (frameMaxPen > maxArmPenInThighMm) { maxArmPenInThighMm = frameMaxPen; worstPenFrame = i; }
                                }
                            }
                        }
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_BRIDGE_ARM_THIGH_MESH: MaxArmPenInThigh={0:F1}mm (at f={1}) LowestFrameArmPen={2:F1}mm PenSampledFrames={3}",
                            maxArmPenInThighMm, worstPenFrame, lowestFrameArmPenMm, totalPenSamples));
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(millTmpBake);
                        }
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_BRIDGE_KNEE_CLOSEST: MinClear={0:F1}mm PartnerVert=({1:F3},{2:F3},{3:F3}) M_LKnee=({4:F3},{5:F3},{6:F3})",
                            minKneeClearMm, closestKneeVert.x, closestKneeVert.y, closestKneeVert.z,
                            mLKnee != null ? mLKnee.position.x : 0f, mLKnee != null ? mLKnee.position.y : 0f, mLKnee != null ? mLKnee.position.z : 0f));
                    }
                    finally
                    {
                        if (graph.IsValid()) graph.Destroy();
                    }

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_BRIDGE_DIAG: ArchDeg=[{0:F1}..{1:F1}] HipsY=[{2:F3}..{3:F3}]m(span={4:F1}mm) ArmY=[{5:F3}..{6:F3}]m(span={7:F1}mm) | FixedLock(UBPos={8:F3}mm UBRot={9:F3}deg FootPos={10:F3}mm) | KneeFlex=[{11:F1}..{12:F1}]deg LegReachMax={13:F3} | ThighToArm(Gap=[{14:F1}..{15:F1}]mm LatMax={16:F1}mm) | PartnerLKneeY=[{17:F3}..{18:F3}]m X=[{19:F3}..{20:F3}]m Z=[{21:F3}..{22:F3}]m",
                        archMin, archMax, hipsYMin, hipsYMax, (hipsYMax - hipsYMin) * 1000f,
                        armYMin, armYMax, (armYMax - armYMin) * 1000f,
                        ubPosDriftMax, ubRotDriftMax, footDriftMax,
                        kneeFlexMin, kneeFlexMax, legReachMax,
                        gapMin, gapMax, latMax,
                        kneeLMin.y, kneeLMax.y, kneeLMin.x, kneeLMax.x, kneeLMin.z, kneeLMax.z));

                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_BRIDGE_MESH: OverallMinY={0:F4}m FootSoleMinY={1:F4}m UpperBackMinY={2:F4}m ButtMinY={3:F4}m MilltinaKneeClearMin={4:F1}mm",
                        overallMinY, footSoleMinY, upperBackMinY, buttMinY, minKneeClearMm));

                    string json = "{"
                        + "\"status\":\"ok\""
                        + ",\"mats_with_tex\":" + spawnRes.MatsWithTex.ToString(CultureInfo.InvariantCulture)
                        + ",\"mats_total\":" + spawnRes.MatsTotal.ToString(CultureInfo.InvariantCulture)
                        + ",\"err_shaders\":" + spawnRes.ErrShaders.ToString(CultureInfo.InvariantCulture)
                        + ",\"arch_min_deg\":" + archMin.ToString("F2", CultureInfo.InvariantCulture)
                        + ",\"arch_max_deg\":" + archMax.ToString("F2", CultureInfo.InvariantCulture)
                        + ",\"hips_y_span_mm\":" + ((hipsYMax - hipsYMin) * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"arm_y_span_mm\":" + ((armYMax - armYMin) * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"ub_pos_drift_mm\":" + ubPosDriftMax.ToString("F3", CultureInfo.InvariantCulture)
                        + ",\"foot_pos_drift_mm\":" + footDriftMax.ToString("F3", CultureInfo.InvariantCulture)
                        + ",\"knee_flex_min_deg\":" + kneeFlexMin.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"knee_flex_max_deg\":" + kneeFlexMax.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"leg_reach_max\":" + legReachMax.ToString("F3", CultureInfo.InvariantCulture)
                        + ",\"thigh_arm_gap_min_mm\":" + gapMin.ToString("F2", CultureInfo.InvariantCulture)
                        + ",\"thigh_arm_gap_max_mm\":" + gapMax.ToString("F2", CultureInfo.InvariantCulture)
                        + ",\"thigh_arm_lat_max_mm\":" + latMax.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"foot_sole_min_y\":" + footSoleMinY.ToString("F4", CultureInfo.InvariantCulture)
                        + ",\"upper_back_min_y\":" + upperBackMinY.ToString("F4", CultureInfo.InvariantCulture)
                        + ",\"butt_min_y\":" + buttMinY.ToString("F4", CultureInfo.InvariantCulture)
                        + ",\"milltina_knee_clear_mm\":" + minKneeClearMm.ToString("F1", CultureInfo.InvariantCulture)
                        + "}";
                    Debug.Log("RESULT_JSON:" + json);
                }
                finally
                {
                    if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                    spawnRes.Solver?.Dispose();
                    if (spawnRes.Instance != null) UnityEngine.Object.DestroyImmediate(spawnRes.Instance);
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_BRIDGE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Captures a static 3-panel GPU verification PNG (Side Full-Body | Front-3/4 Full-Body | Side Close-Up on Butt/Thigh/PlugRoot)
        /// at the exact lowest pose (f=0) with the Seiza Hasami reference plug aligned to crotch-apex + 3cm.
        /// Requires -Graphics (no -nographics). Emits SUPINE_BRIDGE_IMAGE_DIAG and RESULT_JSON:.
        /// </summary>
        public static void CaptureSupineForearmBridgeImageBatch()
        {
            try
            {
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required for CaptureSupineForearmBridgeImageBatch. Run with -Graphics.");

                string[] args = Environment.GetCommandLineArgs();
                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string clipPath = GetArg(args, "-clipPath", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                string hasamiClipPath = GetArg(args, "-hasamiClipPath", DefaultSeizaHasamiClipPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                float partnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                string outPngArg = GetArg(args, "-outputPng", "work_unity/previews/seiza_forearm_lowest_static.png");
                string outPngPath = Path.IsPathRooted(outPngArg) ? outPngArg : Path.GetFullPath(Path.Combine(projectRoot, outPngArg));
                int panelW = int.Parse(GetArg(args, "-panelW", "540"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "560"), CultureInfo.InvariantCulture);
                bool showPlug = !string.Equals(GetArg(args, "-showHasamiRefPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);
                float plugBaseEmbed = float.Parse(GetArg(args, "-supinePlugBaseEmbed", "0.014"), CultureInfo.InvariantCulture);
                bool enableMilltinaLegGrab = string.Equals(GetArg(args, "-enableMilltinaLegGrab", "false"), "true", StringComparison.OrdinalIgnoreCase);
                var grabCfg = SupinePartnerForearmBridgeSolver.ThighGrabConfig.Default;
                grabCfg.GrabThighT = float.Parse(GetArg(args, "-grabThighT", grabCfg.GrabThighT.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.GrabWrapDeg = float.Parse(GetArg(args, "-grabWrapDeg", grabCfg.GrabWrapDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.ElbowOutDeg = float.Parse(GetArg(args, "-grabElbowOutDeg", grabCfg.ElbowOutDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                grabCfg.ShoulderOutDeg = float.Parse(GetArg(args, "-grabShoulderOutDeg", grabCfg.ShoulderOutDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

                var cfg = SupinePartnerForearmBridgeSolver.Config.Default;
                cfg.ForearmContactT = float.Parse(GetArg(args, "-supineForearmContactT", cfg.ForearmContactT.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.FootSpreadHalfX = float.Parse(GetArg(args, "-supineFootSpreadHalfX", cfg.FootSpreadHalfX.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.FootZOffsetFromElbow = float.Parse(GetArg(args, "-supineFootZOffset", cfg.FootZOffsetFromElbow.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                cfg.KneeOutwardDeg = float.Parse(GetArg(args, "-supineKneeOutwardDeg", cfg.KneeOutwardDeg.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip == null) throw new FileNotFoundException($"AnimationClip not found: {clipPath}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                GameObject charGo = null;
                if (harness != null)
                {
                    harness.PrepareDeterministicDemo();
                    int safeIdx = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                    harness.SelectVariant(safeIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    if (harness.variantInstances != null && harness.variantInstances.Length > safeIdx)
                        charGo = harness.variantInstances[safeIdx];
                }
                var animator = charGo != null
                    ? charGo.GetComponentInChildren<Animator>(true)
                    : UnityEngine.Object.FindFirstObjectByType<Animator>();
                if (animator == null) throw new InvalidOperationException("No Animator found on character.");
                if (charGo == null) charGo = animator.gameObject;

                var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var savedRecalc = new bool[smrs.Length];
                var savedOff = new bool[smrs.Length];
                for (int i = 0; i < smrs.Length; i++)
                {
                    savedRecalc[i] = smrs[i].forceMatrixRecalculationPerRender;
                    savedOff[i] = smrs[i].updateWhenOffscreen;
                    smrs[i].forceMatrixRecalculationPerRender = true;
                    smrs[i].updateWhenOffscreen = true;
                }

                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                var savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                for (int i = 0; i < springBones.Length; i++)
                {
                    savedSbTypes[i] = springBones[i].m_updateType;
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }

                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                bool prevAnimEnabled = animator.enabled;
                bool prevRootMotion = animator.applyRootMotion;
                AnimatorCullingMode prevCulling = animator.cullingMode;

                SupineBridgeSpawnResult spawnRes = default;
                GameObject plugRoot = null;
                Material plugMat = null;
                GameObject camGo = null;
                RenderTexture rt = null;
                Texture2D panelTex = null;
                Texture2D combined = null;
                var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();
                PlayableGraph graph = default;

                try
                {
                    if (ctrl != null)
                    {
                        ctrl.EnsurePreset();
                        ctrl.ApplyBodyShape();
                        ctrl.SyncSpringBoneFromPreset();
                        ctrl.ClearExternalBreastHolds();
                        ctrl.ClearExternalPlugCapsule();
                        ctrl.StepSoftBody(1f / 30f);
                    }
                    if (gpz != null)
                    {
                        gpz.CacheReferences();
                        gpz.CalibrateCleavageSockets(true);
                    }

                    // 1) Compute exact Seiza Hasami reference plug while upright, then sample Milltina seated thigh surface
                    ComputeSeizaHasamiReferencePlug(
                        charGo, animator,
                        out Vector3 refPlugBase, out Vector3 refPlugTip, out Vector3 refPlugAxis,
                        out float refPlugRad, out float refPlugLen, hasamiClipPath);
                    Vector3[] mThighVerts = SampleMilltinaThighSurfaceVerts(charGo, animator, clip, out float mThighTopY);

                    cfg.UseTargetPlugAnchor = true;
                    cfg.TargetPlugBaseWorld = refPlugBase;
                    cfg.TargetPlugAxisWorld = refPlugAxis;
                    cfg.PlugBaseEmbedMeters = plugBaseEmbed;
                    cfg.TargetLowestButtY = mThighTopY + 0.002f;
                    cfg.MilltinaThighSurfaceVerts = mThighVerts;
                    cfg.ButtOnThighClearanceMeters = 0.002f;

                    spawnRes = SpawnSupineForearmBridgePartner(charGo, animator, clip, partnerPrefabPath, partnerScale, cfg);
                    var solver = spawnRes.Solver;

                    var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(smrs);
                    if (mSwapped != null) swappedMats.AddRange(mSwapped);
                    var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(spawnRes.Renderers);
                    if (pSwapped != null) swappedMats.AddRange(pSwapped);

                    for (int i = 0; i < smrs.Length; i++)
                    {
                        smrs[i].forceMatrixRecalculationPerRender = true;
                        smrs[i].updateWhenOffscreen = true;
                    }

                    // 2) Pose Milltina cleanly at lowest motion frame (t = 0.0) & partner at calibrated lowest butt-on-thigh pose
                    animator.enabled = true;
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    graph = PlayableGraph.Create("SupineBridgeStaticShot");
                    graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                    var aPlay = AnimationClipPlayable.Create(graph, clip);
                    aPlay.SetApplyFootIK(true);
                    aPlay.SetApplyPlayableIK(false);
                    aOut.SetSourcePlayable(aPlay);
                    graph.Play();

                    aPlay.SetTime(0.0);
                    graph.Evaluate(0f);
                    if (ctrl != null) ctrl.ResetSimulationState();
                    for (int w = 0; w < 20; w++)
                    {
                        aPlay.SetTime(0.0);
                        graph.Evaluate(0f);
                        foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(1f / 30f);
                        if (ctrl != null) ctrl.StepSoftBody(1f / 30f);
                    }
                    solver.ApplyLowestPose();
                    if (enableMilltinaLegGrab)
                    {
                        var gd = solver.ApplyMilltinaThighGrabPose(animator, grabCfg);
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_BRIDGE_LEG_GRAB: Reach(L={0:F3},R={1:F3}) WristBend(L={2:F1},R={3:F1})deg ForearmClearMin(L={4:+0.0;-0.0},R={5:+0.0;-0.0})mm PalmSurf(L={6:+0.0;-0.0},R={7:+0.0;-0.0})mm ThumbGap(L={8:+0.0;-0.0},R={9:+0.0;-0.0})mm 4FingersGap(L=[{10:+0.0;-0.0}..{11:+0.0;-0.0}],R=[{12:+0.0;-0.0}..{13:+0.0;-0.0}])mm",
                            gd.LeftArmReachRatio, gd.RightArmReachRatio,
                            gd.LeftWristBendDeg, gd.RightWristBendDeg,
                            gd.LeftForearmMinClearMm, gd.RightForearmMinClearMm,
                            gd.LeftPalmToThighSurfaceMm, gd.RightPalmToThighSurfaceMm,
                            gd.LeftThumbTipGapMm, gd.RightThumbTipGapMm,
                            gd.LeftFingersMinGapMm, gd.LeftFingersMaxGapMm,
                            gd.RightFingersMinGapMm, gd.RightFingersMaxGapMm));
                    }

                    if (showPlug)
                    {
                        var plugInfo = new SupineVerticalPlugResult
                        {
                            PlugBaseWorld = refPlugBase,
                            PlugTipWorld = refPlugTip,
                            PlugAxisWorld = refPlugAxis,
                            PlugRotationWorld = Quaternion.LookRotation(refPlugAxis, Vector3.forward),
                            PlugLengthM = refPlugLen,
                            PlugRadiusM = refPlugRad
                        };
                        plugRoot = CreateSupineVerticalPlugVisual(plugInfo, out plugMat);
                    }

                    // 3) Render 3 crisp panels (Side Full-Body | Front-3/4 Full-Body | Close-Up Side on Butt/Thigh/PlugRoot)
                    camGo = new GameObject("__SupineBridgeStaticCam");
                    var cam = camGo.AddComponent<Camera>();
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                    cam.fieldOfView = 32f;
                    cam.nearClipPlane = 0.04f;
                    cam.farClipPlane = 30f;

                    rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                    panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                    combined = new Texture2D(panelW * 3, panelH, TextureFormat.RGB24, false);
                    cam.targetTexture = rt;

                    // Progressive GPU warm-up for RTX 50-series stability
                    foreach (var s in smrs) s.enabled = false;
                    foreach (var ps in spawnRes.Renderers) ps.enabled = false;
                    cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var s in smrs)
                    {
                        s.enabled = true;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }
                    foreach (var ps in spawnRes.Renderers)
                    {
                        ps.enabled = true;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }

                    Vector3 fullCenter = new Vector3(-0.01f, 0.31f, -0.02f);
                    Vector3 closeCenter = new Vector3(refPlugBase.x, 0.5f * (refPlugBase.y + solver.CalibratedLowestButtMinY), refPlugBase.z);

                    void RenderPanel(int slot, Vector3 target, float azDeg, float elDeg, float dist)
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
                        combined.SetPixels(slot * panelW, 0, panelW, panelH, panelTex.GetPixels());
                    }

                    // Panel 0: True Side Full-Body (Az=88, El=8, Dist=2.15m)
                    RenderPanel(0, fullCenter, 88f, 8f, 2.15f);
                    // Panel 1: Front-3/4 Full-Body (Az=38, El=16, Dist=2.20m)
                    RenderPanel(1, fullCenter, 38f, 16f, 2.20f);
                    // Panel 2: Side Close-Up on Butt-on-Thigh & Crotch+3cm-to-PlugBase (Az=82, El=5, Dist=0.92m)
                    RenderPanel(2, closeCenter, 82f, 5f, 0.92f);

                    combined.Apply(false);
                    string outDir = Path.GetDirectoryName(outPngPath);
                    if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);
                    File.WriteAllBytes(outPngPath, combined.EncodeToPNG());

                    Vector3 err = solver.CalibratedCrotchPlus3cmWorld - refPlugBase;
                    string normOut = outPngPath.Replace("\\", "/");
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_BRIDGE_IMAGE_DIAG: Out={0} Size={1}x{2} | SolvedArch={3:F2}deg PelvisTilt={4:+0.0;-0.0}deg | CrotchPlus3Err=({5:+0.0;-0.0},{6:+0.0;-0.0},{7:+0.0;-0.0})mm | ButtToThighGap={8:+0.0;-0.0}mm LowestButtMinY={9:F4}m",
                        normOut, combined.width, combined.height,
                        solver.SolvedMinArchDeg, solver.SolvedPelvisTiltDeg,
                        err.x * 1000f, err.y * 1000f, err.z * 1000f,
                        solver.CalibratedButtToThighGapMm, solver.CalibratedLowestButtMinY));

                    string json = "{"
                        + "\"status\":\"ok\""
                        + ",\"output_png\":\"" + normOut + "\""
                        + ",\"width\":" + combined.width.ToString(CultureInfo.InvariantCulture)
                        + ",\"height\":" + combined.height.ToString(CultureInfo.InvariantCulture)
                        + ",\"err_x_mm\":" + (err.x * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"err_y_mm\":" + (err.y * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"err_z_mm\":" + (err.z * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"butt_to_thigh_gap_mm\":" + solver.CalibratedButtToThighGapMm.ToString("F1", CultureInfo.InvariantCulture)
                        + ",\"solved_arch_deg\":" + solver.SolvedMinArchDeg.ToString("F2", CultureInfo.InvariantCulture)
                        + ",\"solved_pelvis_tilt_deg\":" + solver.SolvedPelvisTiltDeg.ToString("F2", CultureInfo.InvariantCulture)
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
                    spawnRes.Solver?.Dispose();
                    if (spawnRes.Instance != null) UnityEngine.Object.DestroyImmediate(spawnRes.Instance);
                    for (int i = 0; i < smrs.Length; i++)
                    {
                        if (smrs[i] != null)
                        {
                            smrs[i].forceMatrixRecalculationPerRender = savedRecalc[i];
                            smrs[i].updateWhenOffscreen = savedOff[i];
                        }
                    }
                    for (int i = 0; i < springBones.Length; i++)
                        if (springBones[i] != null) springBones[i].m_updateType = savedSbTypes[i];
                    animator.enabled = prevAnimEnabled;
                    animator.applyRootMotion = prevRootMotion;
                    animator.cullingMode = prevCulling;
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_BRIDGE_IMAGE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Reusable batchmode entry point: bakes the approved under-thigh leg-grab & cyclic 2/3-cut elbow-bend
        /// lift motion onto the fixed Seiza lower-body clip, preserving RootT/RootQ, FootIK goals, and Seiza legs
        /// bit-for-bit while writing smooth closed-loop Humanoid muscle curves for shoulders, arms, hands, and all 5 fingers.
        /// </summary>
        public static void BakeLegGrabLiftClipBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string clipPath = GetArg(args, "-clipPath", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim");
                string outputFolder = GetArg(args, "-outputFolder", "Assets/GameCharacters/Common/Motions/Seiza_Forearm_Derived");
                string clipName = GetArg(args, "-clipName", "Seiza_Forearm_v03_LegGrab_2Thirds");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                float partnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                float plugBaseEmbed = float.Parse(GetArg(args, "-supinePlugBaseEmbed", "0.014"), CultureInfo.InvariantCulture);
                float liftCm = float.Parse(GetArg(args, "-supineLiftCm", "4.0"), CultureInfo.InvariantCulture);
                float strokeCap = float.Parse(GetArg(args, "-supineStrokeCap", "0.6667"), CultureInfo.InvariantCulture);
                float strokeCycles = float.Parse(GetArg(args, "-supineStrokeCycles", "3.0"), CultureInfo.InvariantCulture);

                var srcClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (srcClip == null) throw new FileNotFoundException($"Source AnimationClip not found: {clipPath}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                GameObject charGo = null;
                if (harness != null)
                {
                    harness.PrepareDeterministicDemo();
                    int safeIdx = Mathf.Clamp(variantIndex, 0, Mathf.Max(0, harness.variantInstances.Length - 1));
                    harness.SelectVariant(safeIdx);
                    if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                    if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);
                    if (harness.variantInstances != null && harness.variantInstances.Length > safeIdx)
                        charGo = harness.variantInstances[safeIdx];
                }
                var animator = charGo != null
                    ? charGo.GetComponentInChildren<Animator>(true)
                    : UnityEngine.Object.FindFirstObjectByType<Animator>();
                if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
                    throw new InvalidOperationException("No valid Humanoid Animator found on character.");
                if (charGo == null) charGo = animator.gameObject;

                var cfg = SupinePartnerForearmBridgeSolver.Config.Default;
                cfg.PlugBaseEmbedMeters = plugBaseEmbed;
                ComputeSeizaHasamiReferencePlug(charGo, animator,
                    out Vector3 refPlugBase, out _, out Vector3 refPlugAxis, out _, out _);
                Vector3[] mThighVerts = SampleMilltinaThighSurfaceVerts(charGo, animator, srcClip, out float mThighTopY);
                cfg.UseTargetPlugAnchor = true;
                cfg.TargetPlugBaseWorld = refPlugBase;
                cfg.TargetPlugAxisWorld = refPlugAxis;
                cfg.TargetLowestButtY = mThighTopY + 0.002f;
                cfg.MilltinaThighSurfaceVerts = mThighVerts;
                cfg.ButtOnThighClearanceMeters = 0.002f;

                bool prevAnimEnabled = animator.enabled;
                bool prevRootMotion = animator.applyRootMotion;
                AnimatorCullingMode prevCulling = animator.cullingMode;
                SupineBridgeSpawnResult spawnRes = default;
                HumanPoseHandler poseHandler = null;
                PlayableGraph graph = default;

                float fps = Mathf.Max(15f, srcClip.frameRate > 1f ? srcClip.frameRate : 30f);
                int numIntervals = Mathf.Max(30, Mathf.RoundToInt(srcClip.length * fps));
                float clipLen = numIntervals / fps;

                string[] muscleNames = HumanTrait.MuscleName;
                int muscleCount = muscleNames.Length;
                bool[] isUpperLimbMuscle = new bool[muscleCount];
                int bakedMuscleCount = 0;
                for (int m = 0; m < muscleCount; m++)
                {
                    string mn = muscleNames[m];
                    bool match =
                        mn.IndexOf("Shoulder", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Arm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Forearm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Hand", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Index", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Middle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Ring", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        mn.IndexOf("Little", StringComparison.OrdinalIgnoreCase) >= 0;
                    isUpperLimbMuscle[m] = match;
                    if (match) bakedMuscleCount++;
                }

                float[,] sampledMuscles = new float[numIntervals + 1, muscleCount];
                Vector3[] liveLeftHands = new Vector3[numIntervals + 1];
                Vector3[] liveRightHands = new Vector3[numIntervals + 1];

                try
                {
                    animator.enabled = true;
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                    spawnRes = SpawnSupineForearmBridgePartner(charGo, animator, srcClip, partnerPrefabPath, partnerScale, cfg);
                    var solver = spawnRes.Solver;
                    var grabCfg = SupinePartnerForearmBridgeSolver.ThighGrabConfig.Default;
                    float effectiveLiftM = Mathf.Max(0f, liftCm * 0.01f * Mathf.Clamp(strokeCap, 0.1f, 1.0f));

                    poseHandler = new HumanPoseHandler(animator.avatar, animator.transform);
                    var hp = new HumanPose();
                    graph = PlayableGraph.Create("BakeLegGrabLiftGraph");
                    var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                    var aPlay = AnimationClipPlayable.Create(graph, srcClip);
                    aPlay.SetApplyFootIK(false);
                    aPlay.SetApplyPlayableIK(false);
                    aOut.SetSourcePlayable(aPlay);
                    graph.Play();

                    for (int f = 0; f <= numIntervals; f++)
                    {
                        float u = (float)f / numIntervals;
                        double sampleT = (f == numIntervals) ? 0.0 : (u * srcClip.length);
                        aPlay.SetTime(sampleT);
                        graph.Evaluate(0f);

                        // Periodic exact cosine closure: f=0 and f=numIntervals both evaluate lift01 == 0.0
                        float lift01 = (f == 0 || f == numIntervals)
                            ? 0f
                            : (0.5f * (1f - Mathf.Cos(2f * Mathf.PI * strokeCycles * u)));
                        solver.StepLegGrabLiftPose(animator, lift01, effectiveLiftM, grabCfg, out var gd);
                        liveLeftHands[f] = gd.LeftHandWorld;
                        liveRightHands[f] = gd.RightHandWorld;

                        poseHandler.GetHumanPose(ref hp);
                        for (int m = 0; m < muscleCount; m++)
                            sampledMuscles[f, m] = hp.muscles[m];
                    }
                }
                finally
                {
                    if (graph.IsValid()) graph.Destroy();
                    poseHandler?.Dispose();
                    spawnRes.Solver?.Dispose();
                    if (spawnRes.Instance != null) UnityEngine.Object.DestroyImmediate(spawnRes.Instance);
                    animator.enabled = prevAnimEnabled;
                    animator.applyRootMotion = prevRootMotion;
                    animator.cullingMode = prevCulling;
                }

                // Clone source clip so RootT/RootQ, Seiza lower-body muscles, FootIK goals, and clip settings stay 100% intact!
                var outClip = UnityEngine.Object.Instantiate(srcClip);
                outClip.name = clipName;
                outClip.frameRate = fps;

                for (int m = 0; m < muscleCount; m++)
                {
                    if (!isUpperLimbMuscle[m]) continue;
                    var keys = new Keyframe[numIntervals + 1];
                    for (int f = 0; f <= numIntervals; f++)
                    {
                        float t = f / fps;
                        // Guarantee exact periodic closure at f=numIntervals
                        float val = (f == numIntervals) ? sampledMuscles[0, m] : sampledMuscles[f, m];
                        keys[f] = new Keyframe(t, val);
                    }
                    var curve = new AnimationCurve(keys);
                    for (int k = 0; k < curve.length; k++)
                        AnimationUtility.SetKeyBroken(curve, k, false);
                    for (int k = 0; k < curve.length; k++)
                        curve.SmoothTangents(k, 0f);
                    outClip.SetCurve("", typeof(Animator), muscleNames[m], curve);
                }

                var settings = AnimationUtility.GetAnimationClipSettings(srcClip);
                settings.loopTime = true;
                settings.loopBlend = true;
                settings.keepOriginalOrientation = true;
                settings.keepOriginalPositionY = true;
                settings.keepOriginalPositionXZ = true;
                AnimationUtility.SetAnimationClipSettings(outClip, settings);

                EnsureAssetFolder(outputFolder);
                string outAnimPath = $"{outputFolder.TrimEnd('/')}/{clipName}.anim";
                if (AssetDatabase.LoadAssetAtPath<AnimationClip>(outAnimPath) != null)
                    AssetDatabase.DeleteAsset(outAnimPath);
                AssetDatabase.CreateAsset(outClip, outAnimPath);
                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var savedClip = AssetDatabase.LoadAssetAtPath<AnimationClip>(outAnimPath);
                if (savedClip == null || !savedClip.isHumanMotion)
                    throw new InvalidOperationException($"Baked clip failed Humanoid check: {outAnimPath}");

                // Verification pass: re-sample saved .anim clip and verify fidelity, loop seam, and Seiza lower-body lock!
                float maxWristErrMm = 0f;
                float minHandY = float.MaxValue, maxHandY = float.MinValue;
                float loopSeamMm = 0f;
                float maxFootDriftMm = 0f;
                var vGraph = PlayableGraph.Create("VerifyLegGrabBakeGraph");
                try
                {
                    var vOut = AnimationPlayableOutput.Create(vGraph, "Anim", animator);
                    var vPlay = AnimationClipPlayable.Create(vGraph, savedClip);
                    vPlay.SetApplyFootIK(true);
                    vPlay.SetApplyPlayableIK(false);
                    vOut.SetSourcePlayable(vPlay);
                    vGraph.Play();

                    Transform tLH = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                    Transform tRH = animator.GetBoneTransform(HumanBodyBones.RightHand);
                    Transform tLF = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform tRF = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                    Vector3 f0LH = Vector3.zero, f0RH = Vector3.zero, f0LF = Vector3.zero, f0RF = Vector3.zero;
                    for (int f = 0; f <= numIntervals; f++)
                    {
                        vPlay.SetTime(f / fps);
                        vGraph.Evaluate(0f);
                        if (f == 0)
                        {
                            f0LH = tLH.position; f0RH = tRH.position;
                            f0LF = tLF.position; f0RF = tRF.position;
                        }
                        if (f == numIntervals)
                        {
                            loopSeamMm = Mathf.Max(Vector3.Distance(tLH.position, f0LH), Vector3.Distance(tRH.position, f0RH)) * 1000f;
                        }
                        float errL = Vector3.Distance(tLH.position, liveLeftHands[f]) * 1000f;
                        float errR = Vector3.Distance(tRH.position, liveRightHands[f]) * 1000f;
                        maxWristErrMm = Mathf.Max(maxWristErrMm, Mathf.Max(errL, errR));
                        float avgHY = 0.5f * (tLH.position.y + tRH.position.y);
                        if (avgHY < minHandY) minHandY = avgHY;
                        if (avgHY > maxHandY) maxHandY = avgHY;
                        float fd = Mathf.Max(Vector3.Distance(tLF.position, f0LF), Vector3.Distance(tRF.position, f0RF)) * 1000f;
                        if (fd > maxFootDriftMm) maxFootDriftMm = fd;
                    }
                }
                finally
                {
                    if (vGraph.IsValid()) vGraph.Destroy();
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "LEG_GRAB_BAKE_DIAG: Out={0} IsHuman={1} Frames={2} Fps={3:F1} Dur={4:F3}s BakedMuscles={5} | HandLiftSpan={6:F1}mm MaxWristErrVsLive={7:F2}mm LoopSeam={8:F3}mm FootDrift={9:F3}mm",
                    outAnimPath, savedClip.isHumanMotion, numIntervals + 1, fps, savedClip.length, bakedMuscleCount,
                    (maxHandY - minHandY) * 1000f, maxWristErrMm, loopSeamMm, maxFootDriftMm));

                string json = "{"
                    + "\"status\":\"ok\""
                    + ",\"output_clip\":\"" + outAnimPath + "\""
                    + ",\"is_human\":" + (savedClip.isHumanMotion ? "true" : "false")
                    + ",\"frames\":" + (numIntervals + 1).ToString(CultureInfo.InvariantCulture)
                    + ",\"fps\":" + fps.ToString("F1", CultureInfo.InvariantCulture)
                    + ",\"duration_sec\":" + savedClip.length.ToString("F3", CultureInfo.InvariantCulture)
                    + ",\"hand_lift_span_mm\":" + ((maxHandY - minHandY) * 1000f).ToString("F1", CultureInfo.InvariantCulture)
                    + ",\"max_wrist_err_mm\":" + maxWristErrMm.ToString("F2", CultureInfo.InvariantCulture)
                    + ",\"loop_seam_mm\":" + loopSeamMm.ToString("F3", CultureInfo.InvariantCulture)
                    + ",\"foot_drift_mm\":" + maxFootDriftMm.ToString("F3", CultureInfo.InvariantCulture)
                    + "}";
                Debug.Log("RESULT_JSON:" + json);

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("LEG_GRAB_BAKE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }
    }
}
