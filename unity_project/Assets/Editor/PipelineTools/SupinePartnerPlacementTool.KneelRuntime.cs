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
        private static readonly HumanBodyBones[] s_KneelPartnerPoseBones = new[]
        {
            HumanBodyBones.Hips,
            HumanBodyBones.Spine,
            HumanBodyBones.Chest,
            HumanBodyBones.UpperChest,
            HumanBodyBones.Neck,
            HumanBodyBones.LeftUpperLeg,
            HumanBodyBones.LeftLowerLeg,
            HumanBodyBones.LeftFoot,
            HumanBodyBones.LeftToes,
            HumanBodyBones.RightUpperLeg,
            HumanBodyBones.RightLowerLeg,
            HumanBodyBones.RightFoot,
            HumanBodyBones.RightToes,
            HumanBodyBones.LeftShoulder,
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm,
            HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm,
            HumanBodyBones.RightHand
        };

        private static readonly HumanBodyBones[] s_KneelPeakUpperBones = new[]
        {
            HumanBodyBones.Spine,
            HumanBodyBones.Chest,
            HumanBodyBones.UpperChest,
            HumanBodyBones.Neck,
            HumanBodyBones.Head,
            HumanBodyBones.LeftShoulder,
            HumanBodyBones.LeftUpperArm,
            HumanBodyBones.LeftLowerArm,
            HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder,
            HumanBodyBones.RightUpperArm,
            HumanBodyBones.RightLowerArm,
            HumanBodyBones.RightHand
        };

        private static bool FitPartnerBodyCapsulesHelper(
            GameObject partnerGo,
            Vector3 crotchApexW,
            List<Vector3> pClosedPos,
            List<Vector3> pClosedNrm,
            float marginM,
            float smoothK,
            out Vector4[] capA,
            out Vector4[] capB,
            out int capCount,
            out float fitMaxExceedM)
        {
            capA = new Vector4[8];
            capB = new Vector4[8];
            capCount = 0;
            fitMaxExceedM = 0f;

            var pAnim = partnerGo != null ? partnerGo.GetComponentInChildren<Animator>(true) : null;
            if (pAnim == null || pClosedPos == null || pClosedPos.Count == 0) return false;
            Transform pHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
            Transform pChest = pAnim.GetBoneTransform(HumanBodyBones.Chest) ?? pAnim.GetBoneTransform(HumanBodyBones.Spine);
            Transform pLUL = pAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform pLLL = pAnim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform pRUL = pAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform pRLL = pAnim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            if (pHips == null || pChest == null || pLUL == null || pLLL == null || pRUL == null || pRLL == null)
                return false;

            float cx = pHips.position.x, cz = pHips.position.z, hy = pHips.position.y, cy = pChest.position.y;
            float cLowY = crotchApexW.y + 0.005f;
            float abTopY = Mathf.Min(cy + 0.02f, 0.72f);
            float abMidZ = 0.5f * (pHips.position.z + pChest.position.z);

            Vector3[] segA = new Vector3[8]
            {
                new Vector3(cx, cLowY, cz + 0.008f),
                new Vector3(cx - 0.062f, cLowY + 0.010f, cz + 0.014f),
                new Vector3(cx + 0.062f, cLowY + 0.010f, cz + 0.014f),
                new Vector3(cx, hy + 0.06f, abMidZ + 0.008f),
                new Vector3(cx - 0.068f, hy + 0.06f, abMidZ + 0.014f),
                new Vector3(cx + 0.068f, hy + 0.06f, abMidZ + 0.014f),
                pLUL.position + new Vector3(0f, 0f, 0.010f),
                pRUL.position + new Vector3(0f, 0f, 0.010f)
            };
            Vector3[] segB = new Vector3[8]
            {
                new Vector3(cx, hy + 0.06f, cz + 0.008f),
                new Vector3(cx - 0.066f, hy + 0.06f, cz + 0.014f),
                new Vector3(cx + 0.066f, hy + 0.06f, cz + 0.014f),
                new Vector3(cx, abTopY, abMidZ + 0.008f),
                new Vector3(cx - 0.072f, abTopY, abMidZ + 0.014f),
                new Vector3(cx + 0.072f, abTopY, abMidZ + 0.014f),
                Vector3.Lerp(pLUL.position, pLLL.position, 0.68f) + new Vector3(0f, 0f, 0.010f),
                Vector3.Lerp(pRUL.position, pRLL.position, 0.68f) + new Vector3(0f, 0f, 0.010f)
            };
            float[] capR = new float[8] { 0.036f, 0.036f, 0.036f, 0.036f, 0.036f, 0.036f, 0.036f, 0.036f };
            for (int i = 0; i < 8; i++)
            {
                capA[i] = new Vector4(segA[i].x, segA[i].y, segA[i].z, 0f);
                capB[i] = new Vector4(segB[i].x, segB[i].y, segB[i].z, capR[i]);
            }

            var frontVerts = new List<Vector3>(1024);
            for (int k = 0; k < pClosedPos.Count; k++)
            {
                Vector3 q = pClosedPos[k];
                if (q.y < 0.28f || q.y > 0.72f) continue;
                if (q.z > cz + 0.005f) continue;
                if (pClosedNrm[k].z > 0.15f) continue;
                float minSegD = float.MaxValue;
                for (int ci = 0; ci < 8; ci++)
                {
                    Vector3 pa = q - segA[ci], ba = segB[ci] - segA[ci];
                    float h = Mathf.Clamp01(Vector3.Dot(pa, ba) / Mathf.Max(Vector3.Dot(ba, ba), 1e-6f));
                    float sd = (pa - ba * h).magnitude;
                    if (sd < minSegD) minSegD = sd;
                }
                if (minSegD <= 0.115f) frontVerts.Add(q);
            }

            for (int it = 0; it < 16; it++)
            {
                float[] maxEx = new float[8];
                fitMaxExceedM = 0f;
                for (int k = 0; k < frontVerts.Count; k++)
                {
                    Vector3 q = frontVerts[k];
                    float dSdf = GPZOpenXRContactBridge.EvaluateBodyCapSDF(q, capA, capB, 8, smoothK);
                    float ex = dSdf + marginM;
                    if (ex <= 0f) continue;
                    if (ex > fitMaxExceedM) fitMaxExceedM = ex;
                    int bestIdx = 0;
                    float bestDi = float.MaxValue;
                    for (int ci = 0; ci < 8; ci++)
                    {
                        Vector3 pa = q - segA[ci], ba = segB[ci] - segA[ci];
                        float h = Mathf.Clamp01(Vector3.Dot(pa, ba) / Mathf.Max(Vector3.Dot(ba, ba), 1e-6f));
                        float di = (pa - ba * h).magnitude - capR[ci];
                        if (di < bestDi) { bestDi = di; bestIdx = ci; }
                    }
                    if (ex > maxEx[bestIdx]) maxEx[bestIdx] = ex;
                }
                for (int ci = 0; ci < 8; ci++)
                {
                    if (maxEx[ci] > 0f)
                        capR[ci] = Mathf.Clamp(capR[ci] + maxEx[ci] * 0.65f, 0.036f, 0.128f);
                }
                float rHip = Mathf.Max(capR[1], capR[2]); capR[1] = capR[2] = rHip;
                float rWaist = Mathf.Max(capR[4], capR[5]); capR[4] = capR[5] = rWaist;
                float rThigh = Mathf.Max(capR[6], capR[7]); capR[6] = capR[7] = rThigh;
                for (int ci = 0; ci < 8; ci++) capB[ci].w = capR[ci];
            }

            capCount = 8;
            return true;
        }

        private static PartnerBonePose[] CaptureBonePoses(Animator anim, HumanBodyBones[] bones)
        {
            var list = new List<PartnerBonePose>(bones.Length);
            if (anim == null) return list.ToArray();
            for (int i = 0; i < bones.Length; i++)
            {
                Transform t = anim.GetBoneTransform(bones[i]);
                if (t != null) list.Add(new PartnerBonePose { bone = bones[i], localRotation = t.localRotation });
            }
            return list.ToArray();
        }

        /// <summary>
        /// Production calibration &amp; wiring batch for normal 01-series (PostureMode=0, MotionIndex=0..5):
        ///   - Calibrates all 3 body variants (Cow100 / Cow0 / PlusXL) x 2 standing partner groups
        ///     (Group 0: 01-0..1 Vertical aligned to 01-1; Group 1: 01-2..5 Normal 30deg aligned to 01-3)
        ///   - Fits exact 8-capsule 3D partner body contour SDFs (GPZ_BodyContourSquish, zero-gap -3.0mm on PlusXL)
        ///   - Writes KneelUprightPartnerController onto Milltina_Base.prefab (propagating to all 3 Variants!)
        ///   - Wires enableKneelUprightPartner onto CharacterMotionController.controller PostureMode=0 states.
        /// </summary>
        public static void CalibrateAndWireKneelRuntimeBatch()
        {
            int exitCode = 1;
            UprightStandingPartnerSolver solver = null;
            GameObject partnerGo = null;
            GameObject plugRoot = null;
            Mesh tmpBake = null;

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string scenePath = GetArg(args, "-scenePath", "Assets/Scenes/MilltinaMotionTest.unity");
                string basePrefabPath = GetArg(args, "-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
                string controllerPath = GetArg(args, "-controllerPath", "Assets/GameCharacters/Common/Motions/CharacterMotionController.controller");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var motionClips = new AnimationClip[ApprovedKneelNormalClips.Length];
                for (int i = 0; i < ApprovedKneelNormalClips.Length; i++)
                {
                    motionClips[i] = AssetDatabase.LoadAssetAtPath<AnimationClip>(ApprovedKneelNormalClips[i].clipPath);
                    if (motionClips[i] == null)
                        throw new FileNotFoundException($"Missing 01-series clip: {ApprovedKneelNormalClips[i].clipPath}");
                }
                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null)
                    throw new FileNotFoundException($"Missing partner prefab: {partnerPrefabPath}");

                var calibratedGroups = new KneelVariantGroupCalibration[6];
                var calibratedEntries = new KneelMotionEntry[18];

                const float dt = 1f / 30f;
                const float bodyCapSoftM = 0.006f;
                const float bodyCapSmoothK = 0.026f;
                const float bodyCapMaxSpreadM = 0.012f;
                const float bodyCapSpreadGain = 0.28f;

                string[] variantNames = new[] { "Cow100", "Cow0", "PlusXL" };
                float[] grp0Dz = new[] { -0.020f, -0.020f, -0.029f };
                float[] grp1Dz = new[] { -0.015f, -0.015f, -0.023f };
                float[] bodyMarginsM = new[] { 0.003f, 0.003f, -0.003f };
                float[] grp0HandMarginsM = new[] { 0.0045f, 0.0045f, 0.0020f };
                float[] grp1HandMarginsM = new[] { 0.0045f, 0.0045f, 0.0045f };

                for (int vIdx = 0; vIdx < 3; vIdx++)
                {
                    Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                    if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");
                    tmpBake = new Mesh();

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

                    var animator = charGo.GetComponentInChildren<Animator>(true);
                    var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var rig = charGo.GetComponent<SelfHandBreastRigController>() ?? charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var gpz = charGo.GetComponent<GPZOpenXRContactBridge>() ?? charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    if (animator == null || ctrl == null || rig == null || gpz == null)
                        throw new InvalidOperationException("Missing core Milltina components.");

                    var existingKneel = charGo.GetComponent<KneelUprightPartnerController>();
                    if (existingKneel != null) existingKneel.enabled = false;
                    var existingSeiza = charGo.GetComponent<SeizaSupinePartnerController>();
                    if (existingSeiza != null) existingSeiza.enabled = false;

                    Vector3 baseOrigW = charGo.transform.position;
                    Quaternion baseRotW = charGo.transform.rotation;
                    Quaternion invBaseRotW = Quaternion.Inverse(baseRotW);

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
                    gpz.softBody = ctrl;
                    gpz.handRig = rig;
                    gpz.animator = animator;
                    gpz.CalibrateCleavageSockets();
                    rig.CacheReferences();

                    Transform mHipsT = animator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform mSpineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                    Transform mChestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                    Transform mUChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                    Quaternion restHipsRot = mHipsT.rotation;
                    Quaternion restSpineRot = mSpineT != null ? mSpineT.rotation : Quaternion.identity;
                    Quaternion restChestRot = mChestT != null ? mChestT.rotation : Quaternion.identity;
                    Quaternion restUChestRot = mUChestT != null ? mUChestT.rotation : Quaternion.identity;
                    Transform mLULT = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    Transform mRULT = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    Transform mLLLT = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Transform mRLLT = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                    Transform mLFootT = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform mRFootT = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                    Transform mLToesT = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                    Transform mRToesT = animator.GetBoneTransform(HumanBodyBones.RightToes);

                    SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                    var millLegVertIdxs = new List<int>(2048);
                    var millBreastVertIdxs = new List<int>(2048);
                    if (bodySmr != null && bodySmr.sharedMesh != null)
                    {
                        var bw = bodySmr.sharedMesh.boneWeights;
                        var bones = bodySmr.bones;
                        var legSet = new HashSet<int>();
                        var brSet = new HashSet<int>();
                        for (int bi = 0; bi < bones.Length; bi++)
                        {
                            if (bones[bi] == null) continue;
                            if ((mLULT != null && bones[bi].IsChildOf(mLULT)) || (mRULT != null && bones[bi].IsChildOf(mRULT))) legSet.Add(bi);
                            if ((ctrl.breastLeft != null && bones[bi].IsChildOf(ctrl.breastLeft)) || (ctrl.breastRight != null && bones[bi].IsChildOf(ctrl.breastRight))) brSet.Add(bi);
                        }
                        for (int vi = 0; vi < bw.Length; vi++)
                        {
                            var w = bw[vi];
                            float lw = (legSet.Contains(w.boneIndex0) ? w.weight0 : 0f) + (legSet.Contains(w.boneIndex1) ? w.weight1 : 0f);
                            if (lw >= 0.50f) millLegVertIdxs.Add(vi);
                            float brw = (brSet.Contains(w.boneIndex0) ? w.weight0 : 0f) + (brSet.Contains(w.boneIndex1) ? w.weight1 : 0f);
                            if (brw >= 0.40f) millBreastVertIdxs.Add(vi);
                        }
                    }

                    // Capture rest-pose bone axis inverses
                    Quaternion ComputeInv(Transform b, Vector3 fwd, Vector3 up) =>
                        Quaternion.Inverse(Quaternion.LookRotation(fwd.normalized, up.normalized)) * b.rotation;
                    Vector3 ulDownL = (mLLLT.position - mLULT.position).normalized;
                    Vector3 ulDownR = (mRLLT.position - mRULT.position).normalized;
                    Vector3 llDownL = (mLFootT.position - mLLLT.position).normalized;
                    Vector3 llDownR = (mRFootT.position - mRLLT.position).normalized;
                    Vector3 ftFwdL = mLToesT != null ? (mLToesT.position - mLFootT.position).normalized : Vector3.forward;
                    Vector3 ftFwdR = mRToesT != null ? (mRToesT.position - mRFootT.position).normalized : Vector3.forward;
                    Quaternion invRestUL_L = ComputeInv(mLULT, Vector3.Cross(ulDownL, Vector3.right), -ulDownL);
                    Quaternion invRestUL_R = ComputeInv(mRULT, Vector3.Cross(ulDownR, Vector3.right), -ulDownR);
                    Quaternion invRestLL_L = ComputeInv(mLLLT, Vector3.Cross(llDownL, Vector3.right), -llDownL);
                    Quaternion invRestLL_R = ComputeInv(mRLLT, Vector3.Cross(llDownR, Vector3.right), -llDownR);
                    Quaternion invRestFoot_L = ComputeInv(mLFootT, ftFwdL, Vector3.Cross(ftFwdL, Vector3.right));
                    Quaternion invRestFoot_R = ComputeInv(mRFootT, ftFwdR, Vector3.Cross(ftFwdR, Vector3.right));
                    Quaternion restLocalToes_L = mLToesT != null ? (Quaternion.Inverse(mLFootT.rotation) * mLToesT.rotation) : Quaternion.identity;
                    Quaternion restLocalToes_R = mRToesT != null ? (Quaternion.Inverse(mRFootT.rotation) * mRToesT.rotation) : Quaternion.identity;
                    float mThighLenAvg = 0.5f * (Vector3.Distance(mLULT.position, mLLLT.position) + Vector3.Distance(mRULT.position, mRLLT.position));

                    partnerGo = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                    partnerGo.name = $"KneelCalibPartner_{vIdx}";
                    solver = new UprightStandingPartnerSolver();
                    if (!solver.Initialize(partnerGo))
                        throw new InvalidOperationException("Failed to initialize UprightStandingPartnerSolver.");

                    plugRoot = new GameObject($"KneelCalibPlug_{vIdx}");
                    gpz.worldPlugTransform = plugRoot.transform;
                    gpz.enableCleavageDent = true;
                    gpz.useRealDentMode = true;
                    gpz.plugLengthMeters = 0.135f;
                    gpz.plugRadiusMeters = 0.017f;

                    var baseSolverCfg = UprightStandingPartnerSolver.Config.Default;
                    baseSolverCfg.PartnerScale = 1.0f;
                    baseSolverCfg.AutoScaleToGround = false;
                    baseSolverCfg.AutoLegSpreadToGround = true;
                    baseSolverCfg.MaxAutoLegSpreadDeg = 68.0f;
                    baseSolverCfg.TargetGroundY = 0.0f;
                    baseSolverCfg.CrotchUpOffsetM = 0.030f;

                    // Helper to evaluate a clip with upright kneeling + optional peak lock / Z shift
                    void SolveUprightKneelPose(
                        bool solveGroundY,
                        bool lockPeakY,
                        ref bool hasPlanted,
                        ref float cachedHipsY,
                        ref Vector3 pKL, ref Vector3 pKR,
                        ref Quaternion pLLRL, ref Quaternion pLLRR,
                        ref Quaternion pFRL, ref Quaternion pFRR,
                        ref Quaternion pTRL, ref Quaternion pTRR,
                        ref float hipsToHipMidY)
                    {
                        Quaternion ZeroPitchWorld(Quaternion animW, Quaternion restW, float yawScale, float rollScale)
                        {
                            Quaternion d = animW * Quaternion.Inverse(restW);
                            Vector3 e = d.eulerAngles;
                            float yaw = (e.y > 180f ? e.y - 360f : e.y) * yawScale;
                            float roll = (e.z > 180f ? e.z - 360f : e.z) * rollScale;
                            return Quaternion.Euler(0f, yaw, roll) * restW;
                        }
                        Quaternion animHipsW = mHipsT.rotation;
                        Quaternion animSpineW = mSpineT != null ? mSpineT.rotation : restSpineRot;
                        Quaternion animChestW = mChestT != null ? mChestT.rotation : restChestRot;
                        Quaternion animUChestW = mUChestT != null ? mUChestT.rotation : restUChestRot;
                        mHipsT.rotation = ZeroPitchWorld(animHipsW, restHipsRot, 0.70f, 0.70f);
                        if (mSpineT != null) mSpineT.rotation = ZeroPitchWorld(animSpineW, restSpineRot, 0.80f, 0.80f);
                        if (mChestT != null) mChestT.rotation = ZeroPitchWorld(animChestW, restChestRot, 0.85f, 0.85f);
                        if (mUChestT != null) mUChestT.rotation = ZeroPitchWorld(animUChestW, restUChestRot, 0.85f, 0.85f);
                        if (solveGroundY || !hasPlanted)
                        {
                            mLULT.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up) * invRestUL_L;
                            mRULT.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up) * invRestUL_R;
                            mLLLT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward) * invRestLL_L;
                            mRLLT.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward) * invRestLL_R;
                            Vector3 fFwd = new Vector3(0f, -0.08f, -0.9968f).normalized;
                            Vector3 fUp = Vector3.Cross(fFwd, Vector3.right).normalized;
                            mLFootT.rotation = Quaternion.LookRotation(fFwd, fUp) * invRestFoot_L;
                            mRFootT.rotation = Quaternion.LookRotation(fFwd, fUp) * invRestFoot_R;
                            if (mLToesT != null) mLToesT.rotation = mLFootT.rotation * restLocalToes_L;
                            if (mRToesT != null) mRToesT.rotation = mRFootT.rotation * restLocalToes_R;
                            if (bodySmr != null && millLegVertIdxs.Count > 0)
                            {
                                for (int gi = 0; gi < 2; gi++)
                                {
                                    var mvG = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                    float legMinY = float.MaxValue;
                                    for (int k = 0; k < millLegVertIdxs.Count; k++)
                                        if (mvG[millLegVertIdxs[k]].y < legMinY) legMinY = mvG[millLegVertIdxs[k]].y;
                                    if (legMinY < 1e5f) mHipsT.position += Vector3.up * (0.0f - legMinY);
                                }
                            }
                            cachedHipsY = mHipsT.position.y;
                            pKL = mLLLT.position; pKR = mRLLT.position;
                            pLLRL = mLLLT.rotation; pLLRR = mRLLT.rotation;
                            pFRL = mLFootT.rotation; pFRR = mRFootT.rotation;
                            if (mLToesT != null) pTRL = mLToesT.rotation;
                            if (mRToesT != null) pTRR = mRToesT.rotation;
                            hipsToHipMidY = mHipsT.position.y - 0.5f * (mLULT.position.y + mRULT.position.y);
                            hasPlanted = true;
                        }
                        else
                        {
                            Vector3 hp = mHipsT.position;
                            if (lockPeakY) hp.y = cachedHipsY;
                            else
                            {
                                float kneeMidY = 0.5f * (pKL.y + pKR.y);
                                float kneeMidZ = 0.5f * (pKL.z + pKR.z);
                                float dz = Mathf.Clamp(hp.z - kneeMidZ, -mThighLenAvg * 0.55f, mThighLenAvg * 0.55f);
                                hp.y = kneeMidY + Mathf.Sqrt(Mathf.Max(0.01f, mThighLenAvg * mThighLenAvg - dz * dz)) + hipsToHipMidY;
                            }
                            mHipsT.position = hp;
                            void Aim(Transform ul, Transform ll, Transform ft, Transform ts, Quaternion invUL, Vector3 tK, Quaternion rLL, Quaternion rFt, Quaternion rTs)
                            {
                                Vector3 uD = (tK - ul.position).normalized;
                                Vector3 uF = Vector3.Cross(uD, Vector3.right);
                                if (uF.sqrMagnitude < 1e-5f) uF = Vector3.forward;
                                ul.rotation = Quaternion.LookRotation(uF.normalized, -uD) * invUL;
                                ll.rotation = rLL;
                                ft.rotation = rFt;
                                if (ts != null) ts.rotation = rTs;
                            }
                            Aim(mLULT, mLLLT, mLFootT, mLToesT, invRestUL_L, pKL, pLLRL, pFRL, pTRL);
                            Aim(mRULT, mRLLT, mRFootT, mRToesT, invRestUL_R, pKR, pLLRR, pFRR, pTRR);
                        }
                    }

                    // Helper to build group calibration (partner bone poses + plug + 8-capsule 3D body contour SDF)
                    KneelVariantGroupCalibration BuildGroupCalib(int gIdx, CleavageSocketMode sMode, Vector3 plugBaseW, Vector3 plugTipW, Vector3 plugAxisW, Vector3 partnerTargetW)
                    {
                        var pDiag = solver.SolveAndPlace(partnerTargetW, plugAxisW, baseSolverCfg);
                        var pClosedPos = new List<Vector3>(8192);
                        var pClosedNrm = new List<Vector3>(8192);
                        foreach (var pSmr in partnerGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                        {
                            if (!pSmr.enabled || !pSmr.gameObject.activeInHierarchy || pSmr.sharedMesh == null) continue;
                            pSmr.BakeMesh(tmpBake, true);
                            var lv = tmpBake.vertices;
                            var ln = tmpBake.normals;
                            Matrix4x4 l2w = pSmr.transform.localToWorldMatrix;
                            Matrix4x4 n2w = l2w.inverse.transpose;
                            for (int i = 0; i < lv.Length; i++)
                            {
                                pClosedPos.Add(l2w.MultiplyPoint3x4(lv[i]));
                                Vector3 wn = n2w.MultiplyVector(ln != null && i < ln.Length ? ln[i] : Vector3.back);
                                pClosedNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.back);
                            }
                        }

                        FitPartnerBodyCapsulesHelper(
                            partnerGo, pDiag.CrotchApexWorld, pClosedPos, pClosedNrm,
                            bodyMarginsM[vIdx], bodyCapSmoothK,
                            out Vector4[] capAW, out Vector4[] capBW, out int capCount, out float fitEx);

                        var pAnim = partnerGo.GetComponentInChildren<Animator>(true);
                        Transform pHips = pAnim != null ? pAnim.GetBoneTransform(HumanBodyBones.Hips) : null;

                        var gCal = new KneelVariantGroupCalibration
                        {
                            label = $"{variantNames[vIdx]}_Group{gIdx}_{(gIdx == 0 ? "Vertical" : "Normal30")}",
                            variantIndex = vIdx,
                            groupIndex = gIdx,
                            partnerRootLocalPos = invBaseRotW * (partnerGo.transform.position - baseOrigW),
                            partnerRootLocalRot = invBaseRotW * partnerGo.transform.rotation,
                            partnerHipsLocalPos = pHips != null ? pHips.localPosition : Vector3.zero,
                            bonePoses = CaptureBonePoses(pAnim, s_KneelPartnerPoseBones),
                            unifiedPlugBaseLocal = invBaseRotW * (plugBaseW - baseOrigW),
                            unifiedPlugAxisLocal = (invBaseRotW * plugAxisW).normalized,
                            plugLengthMeters = 0.135f,
                            plugRadiusMeters = 0.017f,
                            legSpreadDeg = pDiag.AppliedLegSpreadDeg,
                            socketMode = sMode,
                            bodyCapCount = capCount,
                            bodyCapALocal = new Vector4[8],
                            bodyCapBLocal = new Vector4[8],
                            bodyCapSoftnessMeters = bodyCapSoftM,
                            bodyCapSmoothK = bodyCapSmoothK,
                            bodyCapMaxSpreadMeters = bodyCapMaxSpreadM,
                            bodyCapSpreadGain = bodyCapSpreadGain,
                            bodyCapNormalBlend = 0.65f,
                            bodyCapShadeDepthMeters = 0.032f
                        };
                        for (int i = 0; i < capCount; i++)
                        {
                            Vector3 aL = invBaseRotW * (new Vector3(capAW[i].x, capAW[i].y, capAW[i].z) - baseOrigW);
                            Vector3 bL = invBaseRotW * (new Vector3(capBW[i].x, capBW[i].y, capBW[i].z) - baseOrigW);
                            gCal.bodyCapALocal[i] = new Vector4(aL.x, aL.y, aL.z, 0f);
                            gCal.bodyCapBLocal[i] = new Vector4(bL.x, bL.y, bL.z, capBW[i].w);
                        }

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "KNEEL_CALIB_GROUP[{0}]: Spread={1:F2}deg PlugBase=({2:F4},{3:F4},{4:F4}) Caps={5} Margin={6:F1}mm FitErr={7:F2}mm",
                            gCal.label, gCal.legSpreadDeg, plugBaseW.x, plugBaseW.y, plugBaseW.z, capCount, bodyMarginsM[vIdx] * 1000f, fitEx * 1000f));
                        return gCal;
                    }

                    // Helper to compute Vertical plug from a settled clip evaluation
                    void ComputeVerticalPlugFromClip(
                        AnimationClip clip,
                        bool detectPeakLock,
                        out Vector3 plugBaseW,
                        out Vector3 plugTipW,
                        out Vector3 plugAxisW,
                        out float meanChestZ,
                        out float solvedUnderLift,
                        out float peakHipsXLocal,
                        out PartnerBonePose[] peakUpperPoses)
                    {
                        float clipLen = Mathf.Max(0.1f, clip.length);
                        float liftGain = MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(0, detectPeakLock ? 1 : 0);
                        float baseUnderLift = MotionAnimatorIntegrationTool.GetRecommendedUnderLiftHeightMeters(0, detectPeakLock ? 1 : 0);
                        float squeeze = MotionAnimatorIntegrationTool.GetRecommendedSqueezeStrength(0, detectPeakLock ? 1 : 0, clip.name);
                        solvedUnderLift = baseUnderLift;
                        peakHipsXLocal = 0f;
                        peakUpperPoses = Array.Empty<PartnerBonePose>();

                        var graph = PlayableGraph.Create($"CalibVert_{vIdx}_{clip.name}");
                        try
                        {
                            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                            var aPlay = AnimationClipPlayable.Create(graph, clip);
                            aPlay.SetApplyFootIK(false);
                            aPlay.SetApplyPlayableIK(false);
                            aOut.SetSourcePlayable(aPlay);
                            graph.Play();

                            bool hasP = false;
                            float cHY = 0f, hMidY = 0f;
                            Vector3 pKL = Vector3.zero, pKR = Vector3.zero;
                            Quaternion pLLRL = Quaternion.identity, pLLRR = Quaternion.identity, pFRL = Quaternion.identity, pFRR = Quaternion.identity, pTRL = Quaternion.identity, pTRR = Quaternion.identity;

                            bool hasPeak = false;
                            double peakT = 0.0;
                            float peakHX = 0f;
                            float curUnder = baseUnderLift;

                            void EvalAt(double tSec, bool solveG)
                            {
                                if (detectPeakLock && hasPeak)
                                {
                                    aPlay.SetTime(tSec);
                                    graph.Evaluate(0f);
                                    float liveZ = mHipsT.position.z;
                                    aPlay.SetTime(peakT);
                                    graph.Evaluate(0f);
                                    Vector3 pH = mHipsT.position;
                                    pH.x = peakHX;
                                    pH.z = liveZ;
                                    mHipsT.position = pH;
                                }
                                else
                                {
                                    aPlay.SetTime(tSec);
                                    graph.Evaluate(0f);
                                }
                                SolveUprightKneelPose(solveG, detectPeakLock, ref hasP, ref cHY, ref pKL, ref pKR, ref pLLRL, ref pLLRR, ref pFRL, ref pFRR, ref pTRL, ref pTRR, ref hMidY);
                            }

                            void ResetZero()
                            {
                                ctrl.ClearExternalBreastHolds();
                                ctrl.ClearExternalPlugCapsule();
                                ctrl.ClearExternalSupportSurface();
                                ctrl.ClearExternalForwardStretch();
                                rig.ClearJointAngleOverrides();
                                rig.ClearContactModeOverride();
                                rig.ClearExternalHandFrontStopZ();
                                rig.ClearLateralArmSqueezePartnerGuard();
                                rig.ResetWeightsImmediate(1f, 1f, squeeze, liftGain, 1f, curUnder);
                                rig.SetInteractionTargets(1f, 1f, squeeze, liftGain, 10f, 1f, curUnder, CleavageSocketMode.Vertical);
                                gpz.activeSocketMode = CleavageSocketMode.Vertical;
                                gpz.ClearExternalDentOverride();
                                gpz.ClearExternalBodyContourCapsules();
                                EvalAt(0.0, !hasP);
                                foreach (var sp in springBones) sp.Setup(force: true);
                                ctrl.ResetSimulationState();
                            }

                            if (detectPeakLock)
                            {
                                ResetZero();
                                for (int w = 0; w < 24; w++)
                                {
                                    EvalAt((clipLen * w) / 24.0, false);
                                    rig.StepHandFit(dt);
                                    foreach (var sp in springBones) sp.ManualUpdate(dt);
                                    ctrl.StepSoftBody(dt);
                                }
                                float bestY = float.NegativeInfinity;
                                Transform bLT = (ctrl.breastLeft != null && ctrl.breastLeft.childCount > 0) ? ctrl.breastLeft.GetChild(0) : ctrl.breastLeft;
                                Transform bRT = (ctrl.breastRight != null && ctrl.breastRight.childCount > 0) ? ctrl.breastRight.GetChild(0) : ctrl.breastRight;
                                for (int k = 0; k < 60; k++)
                                {
                                    double tk = (clipLen * k) / 60.0;
                                    EvalAt(tk, false);
                                    rig.StepHandFit(dt);
                                    foreach (var sp in springBones) sp.ManualUpdate(dt);
                                    ctrl.StepSoftBody(dt);
                                    float bY = 0.5f * (bLT.position.y + bRT.position.y);
                                    if (bY > bestY) { bestY = bY; peakT = tk; peakHX = mHipsT.position.x; }
                                }
                                // Snapshot peak upper-body bone rotations directly from raw clip at peakT
                                aPlay.SetTime(peakT);
                                graph.Evaluate(0f);
                                peakUpperPoses = CaptureBonePoses(animator, s_KneelPeakUpperBones);
                                peakHipsXLocal = (invBaseRotW * (mHipsT.position - baseOrigW)).x;
                                hasPeak = true;

                                for (int li = 0; li < 5; li++)
                                {
                                    ResetZero();
                                    for (int w = 0; w < 24; w++)
                                    {
                                        EvalAt(peakT, false);
                                        rig.StepHandFit(dt);
                                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                                        ctrl.StepSoftBody(dt);
                                    }
                                    float settledY = 0.5f * (bLT.position.y + bRT.position.y);
                                    float err = bestY - settledY;
                                    if (Mathf.Abs(err) <= 0.0005f || li == 4) break;
                                    curUnder = Mathf.Clamp(curUnder + err * 0.90f, 0f, 0.045f);
                                }
                                solvedUnderLift = curUnder;
                            }

                            hasP = false;
                            float sumCz = 0f;
                            for (int si = 0; si < 32; si++) { EvalAt((clipLen * si) / 32.0, si == 0); sumCz += mChestT.position.z; }
                            meanChestZ = sumCz / 32f;

                            hasP = false;
                            ResetZero();
                            for (int w = 0; w < 15; w++)
                            {
                                EvalAt(((w + 1) * dt) % clipLen, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                            }
                            const int cF = 120;
                            Vector3 meanPos = Vector3.zero, sumDir = Vector3.zero;
                            var sPos = new Vector3[cF];
                            float maxFwdZ = float.NegativeInfinity;
                            int maxFwdF = 0;
                            for (int f = 0; f < cF; f++)
                            {
                                EvalAt(((15 + f + 1) * dt) % clipLen, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Vertical, out Vector3 p, out Vector3 d);
                                sPos[f] = p;
                                meanPos += p;
                                sumDir += d;
                                if (p.z > maxFwdZ) { maxFwdZ = p.z; maxFwdF = f; }
                            }
                            meanPos /= cF;
                            plugAxisW = sumDir.sqrMagnitude > 1e-6f ? sumDir.normalized : Vector3.back;
                            plugAxisW.x = 0f;
                            if (plugAxisW.sqrMagnitude < 1e-6f) plugAxisW = Vector3.back;
                            plugAxisW.Normalize();
                            float minProj = 999f;
                            int minProjFrame = 0;
                            for (int f = 0; f < cF; f++)
                            {
                                float tp = Vector3.Dot(sPos[f] - meanPos, plugAxisW);
                                if (tp < minProj) { minProj = tp; minProjFrame = f; }
                            }
                            // Match exact Vertical sternum-clamped depth from KneelPartner.cs (bit-for-bit!)
                            ResetZero();
                            for (int w = 0; w < 15 + minProjFrame + 1; w++)
                            {
                                EvalAt(((w + 1) * dt) % clipLen, false);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                            }
                            float liveSternumZ = 999f;
                            if (bodySmr != null)
                            {
                                var vv0 = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                for (int i = 0; i < vv0.Length; i++)
                                {
                                    Vector3 wp = vv0[i];
                                    if (Mathf.Abs(wp.x - meanPos.x) < 0.015f && Mathf.Abs(wp.y - meanPos.y) < 0.040f)
                                    {
                                        Vector3 cp = ctrl.chestBone.InverseTransformPoint(wp);
                                        if (cp.z > 0.01f && wp.z < liveSternumZ) liveSternumZ = wp.z;
                                    }
                                }
                            }
                            float gpuDentComp = gpz.verticalDentDepthMeters + 0.003f;
                            float targetTipZ = liveSternumZ < 900f ? (liveSternumZ - gpuDentComp) : (meanPos.z + plugAxisW.z * (minProj + gpz.CalibratedCleavageDepthMeters + gpuDentComp));
                            float distAlongAxis = (targetTipZ - meanPos.z) / Mathf.Min(-0.1f, plugAxisW.z);
                            plugTipW = meanPos + plugAxisW * distAlongAxis;
                            plugBaseW = plugTipW - plugAxisW * 0.135f;
                        }
                        finally { graph.Destroy(); }
                    }

                    // Helper to measure raw meanChestZ (and optional maxHipsZ / 25-sample Y pump wave) for any clip
                    float MeasureClipChestZAndPump(AnimationClip clip, float hipsZAmpScale, out float clipMaxHipsZLocal, out float[] pumpWave25)
                    {
                        float clipLen = Mathf.Max(0.1f, clip.length);
                        clipMaxHipsZLocal = 0f;
                        pumpWave25 = Array.Empty<float>();
                        var graph = PlayableGraph.Create($"CalibMeasure_{vIdx}_{clip.name}");
                        try
                        {
                            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                            var aPlay = AnimationClipPlayable.Create(graph, clip);
                            aPlay.SetApplyFootIK(false);
                            aPlay.SetApplyPlayableIK(false);
                            aOut.SetSourcePlayable(aPlay);
                            graph.Play();

                            float mxZ = float.NegativeInfinity, mnY = float.PositiveInfinity, mxY = float.NegativeInfinity;
                            for (int si = 0; si < 32; si++)
                            {
                                aPlay.SetTime((clipLen * si) / 32.0);
                                graph.Evaluate(0f);
                                Vector3 hpL = invBaseRotW * (mHipsT.position - baseOrigW);
                                if (hpL.z > mxZ) mxZ = hpL.z;
                                if (hpL.y < mnY) mnY = hpL.y;
                                if (hpL.y > mxY) mxY = hpL.y;
                            }
                            clipMaxHipsZLocal = mxZ > -1e5f ? mxZ : 0f;

                            // 25-sample C0-periodic pump waveform (index 24 == index 0)
                            pumpWave25 = new float[25];
                            float spanY = mxY - mnY;
                            for (int wi = 0; wi < 24; wi++)
                            {
                                aPlay.SetTime((clipLen * wi) / 24.0);
                                graph.Evaluate(0f);
                                Vector3 hpL = invBaseRotW * (mHipsT.position - baseOrigW);
                                pumpWave25[wi] = spanY > 1e-4f ? Mathf.InverseLerp(mnY, mxY, hpL.y) : (0.5f - 0.5f * Mathf.Cos((wi / 24f) * Mathf.PI * 4f));
                            }
                            pumpWave25[24] = pumpWave25[0];

                            bool hasP = false;
                            float cHY = 0f, hMidY = 0f;
                            Vector3 pKL = Vector3.zero, pKR = Vector3.zero;
                            Quaternion pLLRL = Quaternion.identity, pLLRR = Quaternion.identity, pFRL = Quaternion.identity, pFRR = Quaternion.identity, pTRL = Quaternion.identity, pTRR = Quaternion.identity;
                            float sumCz = 0f;
                            for (int si = 0; si < 32; si++)
                            {
                                aPlay.SetTime((clipLen * si) / 32.0);
                                graph.Evaluate(0f);
                                if (Mathf.Abs(hipsZAmpScale - 1.0f) > 1e-4f)
                                {
                                    Vector3 hpL = invBaseRotW * (mHipsT.position - baseOrigW);
                                    hpL.z = clipMaxHipsZLocal + (hpL.z - clipMaxHipsZLocal) * hipsZAmpScale;
                                    mHipsT.position = baseOrigW + baseRotW * hpL;
                                }
                                SolveUprightKneelPose(si == 0, false, ref hasP, ref cHY, ref pKL, ref pKR, ref pLLRL, ref pLLRR, ref pFRL, ref pFRR, ref pTRL, ref pTRR, ref hMidY);
                                sumCz += mChestT.position.z;
                            }
                            return sumCz / 32f;
                        }
                        finally { graph.Destroy(); }
                    }

                    // --- GROUP 0: 01-0 & 01-1 (Vertical plug, aligned to 01-1!) ---
                    ComputeVerticalPlugFromClip(motionClips[1], true,
                        out Vector3 g0PlugBaseW, out Vector3 g0PlugTipW, out Vector3 g0PlugAxisW,
                        out float ref1MeanChestZ, out float m1UnderLift, out float m1PeakHipsX, out PartnerBonePose[] m1PeakPoses);
                    Vector3 g0PartnerTargetW = g0PlugBaseW + new Vector3(0f, 0f, grp0Dz[vIdx]);
                    calibratedGroups[vIdx * 2 + 0] = BuildGroupCalib(0, CleavageSocketMode.Vertical, g0PlugBaseW, g0PlugTipW, g0PlugAxisW, g0PartnerTargetW);

                    float m0RawChestZ = MeasureClipChestZAndPump(motionClips[0], 1.0f, out _, out _);
                    float m0ShiftZ = ref1MeanChestZ - m0RawChestZ;

                    calibratedEntries[vIdx * 6 + 0] = new KneelMotionEntry
                    {
                        variantIndex = vIdx, motionIndex = 0, groupIndex = 0, motionName = motionClips[0].name,
                        hipsZShiftMeters = m0ShiftZ, hipsZAmpScale = 1.0f,
                        lockPeakBreastForeAftOnly = false,
                        enableBodyContourSquish = (vIdx == 2 || vIdx == 0),
                        handStopMarginMeters = grp0HandMarginsM[vIdx]
                    };
                    calibratedEntries[vIdx * 6 + 1] = new KneelMotionEntry
                    {
                        variantIndex = vIdx, motionIndex = 1, groupIndex = 0, motionName = motionClips[1].name,
                        hipsZShiftMeters = 0f, hipsZAmpScale = 1.0f,
                        lockPeakBreastForeAftOnly = true,
                        peakSolvedUnderLiftMeters = m1UnderLift,
                        peakHipsXLocal = m1PeakHipsX,
                        peakUpperBonePoses = m1PeakPoses,
                        enableBodyContourSquish = (vIdx == 2),
                        handStopMarginMeters = grp0HandMarginsM[vIdx]
                    };

                    // --- GROUP 1: 01-2, 01-3, 01-4, 01-5 (Normal 30deg plug, aligned to 01-3!) ---
                    // Partner Z anchor comes from 01-0 vertical plug + grp1Dz (matches our approved 01-2..5 exact Z!)
                    ComputeVerticalPlugFromClip(motionClips[0], false,
                        out Vector3 m0RefBaseW, out _, out _, out _, out _, out _, out _);
                    float g1ZBase = m0RefBaseW.z + grp1Dz[vIdx];

                    // Compute 01-3 mid-cleavage volume center for Normal 30deg plug
                    float ref3MeanChestZ = MeasureClipChestZAndPump(motionClips[3], 1.0f, out _, out _);
                    Vector3 g1PlugAxisW = new Vector3(0f, Mathf.Cos(30f * Mathf.Deg2Rad), -Mathf.Sin(30f * Mathf.Deg2Rad)).normalized;
                    Vector3 g1PlugBaseW;
                    {
                        var clip3 = motionClips[3];
                        float clipLen = Mathf.Max(0.1f, clip3.length);
                        float liftGain = MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(0, 3);
                        float underLift = MotionAnimatorIntegrationTool.GetRecommendedUnderLiftHeightMeters(0, 3);
                        float squeeze = MotionAnimatorIntegrationTool.GetRecommendedSqueezeStrength(0, 3, clip3.name);
                        var graph = PlayableGraph.Create($"CalibNorm3_{vIdx}");
                        try
                        {
                            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                            var aPlay = AnimationClipPlayable.Create(graph, clip3);
                            aPlay.SetApplyFootIK(false);
                            aPlay.SetApplyPlayableIK(false);
                            aOut.SetSourcePlayable(aPlay);
                            graph.Play();

                            bool hasP = false;
                            float cHY = 0f, hMidY = 0f;
                            Vector3 pKL = Vector3.zero, pKR = Vector3.zero;
                            Quaternion pLLRL = Quaternion.identity, pLLRR = Quaternion.identity, pFRL = Quaternion.identity, pFRR = Quaternion.identity, pTRL = Quaternion.identity, pTRR = Quaternion.identity;

                            ctrl.ClearExternalBreastHolds();
                            rig.ClearJointAngleOverrides();
                            rig.ClearContactModeOverride();
                            rig.ClearExternalHandFrontStopZ();
                            rig.ClearLateralArmSqueezePartnerGuard();
                            rig.ResetWeightsImmediate(1f, 1f, squeeze, liftGain, 1f, underLift);
                            rig.SetInteractionTargets(1f, 1f, squeeze, liftGain, 10f, 1f, underLift, CleavageSocketMode.Normal);
                            gpz.activeSocketMode = CleavageSocketMode.Normal;
                            gpz.ClearExternalDentOverride();
                            gpz.ClearExternalBodyContourCapsules();
                            aPlay.SetTime(0.0);
                            graph.Evaluate(0f);
                            SolveUprightKneelPose(true, false, ref hasP, ref cHY, ref pKL, ref pKR, ref pLLRL, ref pLLRR, ref pFRL, ref pFRR, ref pTRL, ref pTRR, ref hMidY);
                            foreach (var sp in springBones) sp.Setup(force: true);
                            ctrl.ResetSimulationState();

                            Vector3 sumMid = Vector3.zero;
                            for (int f = 0; f < 24; f++)
                            {
                                aPlay.SetTime((clipLen * f) / 24.0);
                                graph.Evaluate(0f);
                                SolveUprightKneelPose(false, false, ref hasP, ref cHY, ref pKL, ref pKR, ref pLLRL, ref pLLRR, ref pFRL, ref pFRR, ref pTRL, ref pTRR, ref hMidY);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 nP, out _);
                                gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Vertical, out Vector3 vP, out _);
                                sumMid += 0.5f * (nP + vP);
                            }
                            Vector3 midCleav = sumMid / 24f + Vector3.up * 0.012f;
                            float tToCleav = Mathf.Clamp((midCleav.z - g1ZBase) / g1PlugAxisW.z, 0.045f, 0.135f - 0.030f);
                            g1PlugBaseW = new Vector3(midCleav.x, midCleav.y - tToCleav * g1PlugAxisW.y, g1ZBase);
                        }
                        finally { graph.Destroy(); }
                    }
                    Vector3 g1PlugTipW = g1PlugBaseW + g1PlugAxisW * 0.135f;
                    calibratedGroups[vIdx * 2 + 1] = BuildGroupCalib(1, CleavageSocketMode.Normal, g1PlugBaseW, g1PlugTipW, g1PlugAxisW, g1PlugBaseW);

                    for (int mIdx = 2; mIdx <= 5; mIdx++)
                    {
                        float ampScale = (mIdx == 5) ? 0.20f : 1.0f;
                        float rawCz = MeasureClipChestZAndPump(motionClips[mIdx], ampScale, out float maxHZLocal, out float[] pumpW25);
                        float shiftZ = (mIdx == 3) ? 0f : (ref3MeanChestZ - rawCz);

                        calibratedEntries[vIdx * 6 + mIdx] = new KneelMotionEntry
                        {
                            variantIndex = vIdx,
                            motionIndex = mIdx,
                            groupIndex = 1,
                            motionName = motionClips[mIdx].name,
                            hipsZShiftMeters = shiftZ,
                            hipsZAmpScale = ampScale,
                            clipMaxHipsZLocal = maxHZLocal,
                            lockPeakBreastForeAftOnly = false,
                            enableLateralPartnerGuard = (mIdx == 5),
                            lateralShoulderRetractMeters = (mIdx == 5) ? 0.008f : 0f,
                            lateralElbowFlexDeg = (mIdx == 5) ? 10.0f : 0f,
                            lateralPumpSpanMeters = (mIdx == 5) ? 0.019f : 0f,
                            lateralPumpWave25 = (mIdx == 5) ? pumpW25 : Array.Empty<float>(),
                            enableBodyContourSquish = (vIdx == 2 || (vIdx == 0 && mIdx == 4)),
                            handStopMarginMeters = grp1HandMarginsM[vIdx]
                        };
                    }

                    if (tmpBake != null) { UnityEngine.Object.DestroyImmediate(tmpBake); tmpBake = null; }
                    if (plugRoot != null) { UnityEngine.Object.DestroyImmediate(plugRoot); plugRoot = null; }
                    if (solver != null) { solver.Dispose(); solver = null; }
                    if (partnerGo != null) { UnityEngine.Object.DestroyImmediate(partnerGo); partnerGo = null; }
                }

                if (!diagnoseOnly)
                {
                    // 1) Save calibrated KneelUprightPartnerController onto Milltina_Base.prefab (propagates to all 3 Variants!)
                    GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                    if (prefabRoot == null) throw new FileNotFoundException($"Missing base prefab: {basePrefabPath}");
                    try
                    {
                        var kneelCtrl = prefabRoot.GetComponent<KneelUprightPartnerController>();
                        if (kneelCtrl == null) kneelCtrl = prefabRoot.AddComponent<KneelUprightPartnerController>();
                        kneelCtrl.animator = prefabRoot.GetComponentInChildren<Animator>(true);
                        kneelCtrl.softBody = prefabRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                        kneelCtrl.handRig = prefabRoot.GetComponent<SelfHandBreastRigController>();
                        kneelCtrl.gpz = prefabRoot.GetComponent<GPZOpenXRContactBridge>();
                        kneelCtrl.partnerPrefab = partnerPrefab;
                        kneelCtrl.autoSpawnPartnerInPlayMode = true;
                        kneelCtrl.showPartnerMeshInPlayMode = true;
                        kneelCtrl.isCalibrated = true;
                        kneelCtrl.groupCalibrations = calibratedGroups;
                        kneelCtrl.motionEntries = calibratedEntries;
                        PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                    }
                    finally { PrefabUtility.UnloadPrefabContents(prefabRoot); }

                    // 2) Wire enableKneelUprightPartner onto CharacterMotionController.controller PostureMode=0 states (0..5)
                    var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                    int wiredStates = 0;
                    if (ac != null && ac.layers.Length > 0)
                    {
                        var sm = ac.layers[0].stateMachine;
                        foreach (var cs in sm.states)
                        {
                            var st = cs.state;
                            if (st == null || st.motion == null) continue;
                            int matchedIdx = -1;
                            for (int m = 0; m < motionClips.Length; m++)
                            {
                                if (st.motion == motionClips[m] || string.Equals(st.name, motionClips[m].name, StringComparison.OrdinalIgnoreCase))
                                {
                                    matchedIdx = m;
                                    break;
                                }
                            }
                            if (matchedIdx < 0) continue;
                            var bhv = Array.Find(st.behaviours, b => b is SelfHandBreastStateBehaviour) as SelfHandBreastStateBehaviour;
                            if (bhv == null) bhv = st.AddStateMachineBehaviour<SelfHandBreastStateBehaviour>();
                            bhv.enableKneelUprightPartner = true;
                            bhv.kneelMotionIndex = matchedIdx;
                            bhv.cleavageSocketMode = matchedIdx < 2 ? CleavageSocketMode.Vertical : CleavageSocketMode.Normal;
                            EditorUtility.SetDirty(bhv);
                            wiredStates++;
                        }
                        EditorUtility.SetDirty(ac);
                    }
                    AssetDatabase.SaveAssets();
                    Debug.Log($"KNEEL_CALIB_WIRED: BasePrefab={basePrefabPath} Controller={controllerPath} WiredStates={wiredStates}/6");
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"status\":\"ok\",\"diagnose_only\":{0},\"groups_calibrated\":6,\"entries_calibrated\":18,\"base_prefab\":\"{1}\"}}",
                    diagnoseOnly ? "true" : "false", basePrefabPath));
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEEL_CALIB_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                if (solver != null) solver.Dispose();
                if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// End-to-end production runtime verification driving the ACTUAL CharacterMotionController.controller +
        /// SelfHandBreastStateBehaviour + KneelUprightPartnerController + GPZ_BodyContourSquish across all 3 variants x 6 motions
        /// plus clean exit verification when transitioning to Seiza / AllFours!
        /// </summary>
        public static void VerifyKneelRuntimeBatch()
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
                    var kneelCtrl = charGo.GetComponent<KneelUprightPartnerController>();
                    if (kneelCtrl == null || !kneelCtrl.isCalibrated)
                        throw new InvalidOperationException($"KneelUprightPartnerController missing or uncalibrated on variant {vIdx}.");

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
                    kneelCtrl.CacheReferences();

                    Transform mHipsT = anim.GetBoneTransform(HumanBodyBones.Hips);
                    Transform mChestT = anim.GetBoneTransform(HumanBodyBones.Chest);
                    Transform mLULT = anim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    Transform mLLLT = anim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Transform mLFootT = anim.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform bLT = (ctrl.breastLeft != null && ctrl.breastLeft.childCount > 0) ? ctrl.breastLeft.GetChild(0) : ctrl.breastLeft;
                    Transform bRT = (ctrl.breastRight != null && ctrl.breastRight.childCount > 0) ? ctrl.breastRight.GetChild(0) : ctrl.breastRight;

                    for (int mIdx = 0; mIdx < 6; mIdx++)
                    {
                        anim.SetInteger("PostureMode", 0);
                        anim.SetInteger("MotionIndex", mIdx);
                        // Transition & settle 30 frames (matches PlayMode LateUpdate order: Animator -> Kneel [11425] -> HandRig [11500] -> Spring -> SoftBody [12000] -> GPZ [12600])
                        for (int w = 0; w < 30; w++)
                        {
                            anim.Update(dt);
                            kneelCtrl.StepPreSoftBody(dt);
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();
                        }

                        int dentOk = 0;
                        float minBY = float.MaxValue, maxBY = float.MinValue;
                        float worstLean = 0f, lastKnee = 0f;
                        int capsSeen = 0;
                        bool activeOk = true;
                        for (int f = 0; f < 40; f++)
                        {
                            anim.Update(dt);
                            kneelCtrl.StepPreSoftBody(dt);
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();

                            if (!kneelCtrl.KneelPartnerActive || kneelCtrl.ActiveMotionIndex != mIdx) activeOk = false;
                            if (gpz.LastDentActive) dentOk++;
                            if (kneelCtrl.ActiveBodyCapCount > capsSeen) capsSeen = kneelCtrl.ActiveBodyCapCount;
                            float bY = 0.5f * (bLT.position.y + bRT.position.y);
                            if (bY < minBY) minBY = bY;
                            if (bY > maxBY) maxBY = bY;
                            float lean = Mathf.Abs(Mathf.Atan2(mChestT.position.z - mHipsT.position.z, Mathf.Max(1e-4f, mChestT.position.y - mHipsT.position.y)) * Mathf.Rad2Deg);
                            if (lean > worstLean) worstLean = lean;
                            lastKnee = Vector3.Angle(mLULT.position - mLLLT.position, mLFootT.position - mLLLT.position);
                        }

                        float bYSpanMm = (maxBY - minBY) * 1000f;
                        bool expectCaps = (vIdx == 2 || (vIdx == 0 && (mIdx == 0 || mIdx == 4)));
                        bool pass = activeOk && dentOk == 40 && worstLean < 2.0f && Mathf.Abs(lastKnee - 90f) < 12f
                            && (!expectCaps || (capsSeen == 8 && gpz.externalBodyContourEnabled))
                            && (mIdx != 1 || bYSpanMm <= 10.0f)
                            && (mIdx != 5 || bYSpanMm >= 30.0f);
                        totalChecked++;
                        if (pass) totalPass++;

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "KNEEL_RUNTIME_DIAG[v{0} 01-{1}]: Pass={2} Active={3} Dent={4}/40 BodyCaps={5} Knee={6:F1}deg Lean={7:F2}deg BreastYSpan={8:F1}mm PlugBase=({9:F4},{10:F4},{11:F4})",
                            vIdx, mIdx, pass, activeOk, dentOk, capsSeen, lastKnee, worstLean, bYSpanMm,
                            kneelCtrl.LastUnifiedPlugBaseWorld.x, kneelCtrl.LastUnifiedPlugBaseWorld.y, kneelCtrl.LastUnifiedPlugBaseWorld.z));
                    }

                    // Clean exit verification: transition to Seiza (PostureMode=1, MotionIndex=0) and confirm zero residual Kneel state!
                    anim.SetInteger("PostureMode", 1);
                    anim.SetInteger("MotionIndex", 0);
                    for (int w = 0; w < 20; w++)
                    {
                        anim.Update(dt);
                        rig.StepHandFit(dt);
                        foreach (var sp in springBones) sp.ManualUpdate(dt);
                        ctrl.StepSoftBody(dt);
                        gpz.ApplyGPZContactsToRenderer();
                    }
                    bool exitClean = !kneelCtrl.KneelPartnerActive && !gpz.externalBodyContourEnabled && kneelCtrl.ActiveBodyCapCount == 0;
                    Debug.Log($"KNEEL_RUNTIME_EXIT[v{vIdx}]: Clean={exitClean} KneelActive={kneelCtrl.KneelPartnerActive} BodyContourOn={gpz.externalBodyContourEnabled}");
                    if (!exitClean) throw new InvalidOperationException($"Residual Kneel state after exit on variant {vIdx}.");
                    kneelCtrl.ForceClearKneelStates(true);
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"status\":\"{0}\",\"checked_pairs\":{1},\"passed_pairs\":{2}}}",
                    totalPass == totalChecked ? "ok" : "fail", totalChecked, totalPass));
                exitCode = (totalPass == totalChecked) ? 0 : 1;
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEEL_RUNTIME_VERIFY_ERROR: " + ex);
                exitCode = 1;
            }
            EditorApplication.Exit(exitCode);
        }
    }
}
