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
    /// <summary>
    /// Reusable, parameterized helper & batch diagnostic tool for placing a supine Humanoid partner
    /// model (e.g., Superhero_Male_HeadlessNoShorts) flat on the floor beneath Milltina:
    ///   - Supine orientation (belly/chest/groin facing +Y, neck/head toward +Z, legs toward -Z)
    ///   - Groin aligned directly beneath Milltina's breast midpoint at motion start (t = 0)
    ///   - Floor-grounded via actual baked mesh minY = 0.000m
    ///   - Legs spread wide outward so Milltina's kneeling knees/shins/feet have clean zero-interference clearance
    ///   - Arms relaxed down along the floor (out of T-pose) and clear of Milltina's hands
    /// </summary>
    public static partial class SupinePartnerPlacementTool
    {
        public const string DefaultPartnerPrefabPath = "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v02.prefab";
        private const string DefaultScenePath = "Assets/Scenes/MilltinaMotionTest.unity";
        private const string DefaultApprovedClipPath = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_AllFours_001_Grind.anim";

        public struct SupinePlacementResult
        {
            public GameObject Instance;
            public SkinnedMeshRenderer[] Renderers;
            public Vector3 TargetBreastMidT0;
            public Vector3 GroinWorld;
            public float GroinTopY;
            public float FloorMinY;
            public float NativeHeightM;
            public float AppliedScale;
            public int MatsWithTex;
            public int MatsTotal;
            public int ErrShaders;
            public float MinLegClearanceMm;
            public float MinHandClearanceMm;
            public float BreastBottomMinY;
            public float BreastBottomMaxY;
            public Vector3 PartnerBoundsMin;
            public Vector3 PartnerBoundsMax;
        }

        public struct SupineVerticalPlugResult
        {
            public Vector3 PlugBaseWorld;
            public Vector3 PlugTipWorld;
            public Vector3 PlugAxisWorld;
            public Quaternion PlugRotationWorld;
            public float PlugLengthM;
            public float PlugRadiusM;
            public float UprightMinSternumClearMm;
            public int UprightSternumPenVerts;
            public float SolvedTiltHeadDeg;
            public float FinalMinSternumClearMm;
            public int FinalSternumPenVerts;
            public float MinTorsoClearAllMm;
            public int DentActiveFrames;
            public int AuditFrames;
            public float DentDepthMinMm;
            public float DentDepthMaxMm;
            public float MaxSocketLatDistMm;
            public float MaxPlugContactPenMm;
            public float MaxBreastSquish;
            public int MinBreastNearPlugVerts;
            public int MaxBreastNearPlugVerts;
            public float MinBreastSkinToPlugMm;
            public float MaxBreastSkinToPlugMm;
            public float PartnerSupportSurfaceY;
        }

        public static void DiagnoseSupinePartnerBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string clipPath = GetArg(args, "-clipPath", DefaultApprovedClipPath);
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                float partnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                float legSpreadDeg = float.Parse(GetArg(args, "-legSpreadDeg", "48.0"), CultureInfo.InvariantCulture);
                float armDownDeg = float.Parse(GetArg(args, "-armDownDeg", "48.0"), CultureInfo.InvariantCulture);
                float groinZOffset = float.Parse(GetArg(args, "-groinZOffset", "0.08"), CultureInfo.InvariantCulture);
                bool enableSupinePlug = string.Equals(GetArg(args, "-enableSupinePlug", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float plugBaseEmbed = float.Parse(GetArg(args, "-supinePlugBaseEmbed", "0.004"), CultureInfo.InvariantCulture);
                float plugZOffset = float.Parse(GetArg(args, "-supinePlugZOffset", "0.0"), CultureInfo.InvariantCulture);
                float plugTiltOverrideDeg = float.Parse(GetArg(args, "-supinePlugTiltDeg", "-1.0"), CultureInfo.InvariantCulture);
                float plugSternumClearMm = float.Parse(GetArg(args, "-supinePlugSternumClearMm", "3.0"), CultureInfo.InvariantCulture);
                float plugBreastPush = float.Parse(GetArg(args, "-supinePlugBreastPush", "0.55"), CultureInfo.InvariantCulture);
                float plugBreastSquish = float.Parse(GetArg(args, "-supinePlugBreastSquish", "0.70"), CultureInfo.InvariantCulture);
                string chestDeltaArg = GetArg(args, "-chestHeightDeltaY", "auto");
                string kneeShiftArg = GetArg(args, "-kneeBackShift", "auto");
                bool verifyGpuSquish = string.Equals(GetArg(args, "-verifyGpuSquish", "false"), "true", StringComparison.OrdinalIgnoreCase);
                bool followCleavage = string.Equals(GetArg(args, "-supinePlugFollowCleavage", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float maxPlugYawDeg = float.Parse(GetArg(args, "-supinePlugMaxYawDeg", "35.0"), CultureInfo.InvariantCulture);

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

                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                var savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                for (int i = 0; i < springBones.Length; i++)
                {
                    savedSbTypes[i] = springBones[i].m_updateType;
                }

                SupinePlacementResult res = default;
                try
                {
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }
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

                    float chestHeightDeltaY = string.Equals(chestDeltaArg, "auto", StringComparison.OrdinalIgnoreCase)
                        ? AllFoursUpperBodyPostureRig.GetRecommendedChestDeltaY(ctrl)
                        : float.Parse(chestDeltaArg, CultureInfo.InvariantCulture);
                    float kneeBackShift = string.Equals(kneeShiftArg, "auto", StringComparison.OrdinalIgnoreCase)
                        ? AllFoursUpperBodyPostureRig.GetRecommendedKneeBackShift(ctrl)
                        : float.Parse(kneeShiftArg, CultureInfo.InvariantCulture);

                    res = SpawnAndPlaceSupinePartner(
                        charGo, animator, ctrl, springBones, clip,
                        partnerPrefabPath, partnerScale, legSpreadDeg, armDownDeg, groinZOffset,
                        runClearanceAudit: true, chestHeightDeltaY: chestHeightDeltaY, kneeBackShift: kneeBackShift);

                    if (enableSupinePlug)
                    {
                        var plugRes = SolveSupineGroinVerticalPlug(
                            charGo, animator, ctrl, gpz, springBones, clip, res,
                            plugBaseEmbed, plugZOffset, plugTiltOverrideDeg, plugSternumClearMm,
                            plugBreastPush, plugBreastSquish, runGpzAudit: true, chestHeightDeltaY: chestHeightDeltaY, kneeBackShift: kneeBackShift,
                            followCleavage: followCleavage, maxYawDeg: maxPlugYawDeg);
                        string plugJson = "{"
                            + "\"status\":\"ok\""
                            + ",\"stage\":\"supine_plug_gpz\""
                            + ",\"solved_tilt_deg\":" + plugRes.SolvedTiltHeadDeg.ToString("F2", CultureInfo.InvariantCulture)
                            + ",\"final_min_sternum_clear_mm\":" + plugRes.FinalMinSternumClearMm.ToString("F2", CultureInfo.InvariantCulture)
                            + ",\"final_sternum_pen_verts\":" + plugRes.FinalSternumPenVerts.ToString(CultureInfo.InvariantCulture)
                            + ",\"dent_active_frames\":" + plugRes.DentActiveFrames.ToString(CultureInfo.InvariantCulture)
                            + ",\"audit_frames\":" + plugRes.AuditFrames.ToString(CultureInfo.InvariantCulture)
                            + ",\"dent_depth_min_mm\":" + plugRes.DentDepthMinMm.ToString("F2", CultureInfo.InvariantCulture)
                            + ",\"dent_depth_max_mm\":" + plugRes.DentDepthMaxMm.ToString("F2", CultureInfo.InvariantCulture)
                            + ",\"support_plane_y\":" + plugRes.PartnerSupportSurfaceY.ToString("F4", CultureInfo.InvariantCulture)
                            + "}";
                        Debug.Log("RESULT_JSON:" + plugJson);
                        if (verifyGpuSquish)
                        {
                            VerifyGpuUndersideSquishOrtho(
                                charGo, animator, ctrl, gpz, springBones, clip, res, plugRes,
                                plugBreastPush, plugBreastSquish, chestHeightDeltaY, kneeBackShift);
                        }
                    }
                }
                finally
                {
                    if (ctrl != null)
                    {
                        ctrl.ClearExternalPlugCapsule();
                        ctrl.ClearExternalSupportSurface();
                    }
                    if (gpz != null)
                    {
                        gpz.activeSocketMode = CleavageSocketMode.None;
                        gpz.worldPlugTransform = null;
                        gpz.SetExternalUndersideSquishPlane(false);
                    }
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        if (springBones[i] != null) springBones[i].m_updateType = savedSbTypes[i];
                    }
                    if (res.Instance != null)
                    {
                        UnityEngine.Object.DestroyImmediate(res.Instance);
                    }
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_PARTNER_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>
        /// Instantiates, poses, grounds, and aligns the supine partner model under Milltina's t=0 chest/breast midpoint.
        /// Optionally runs a full-motion 3D mesh clearance audit (legs, hands, breast-to-groin vertical gap).
        /// Caller is responsible for destroying res.Instance when finished.
        /// </summary>
        public static SupinePlacementResult SpawnAndPlaceSupinePartner(
            GameObject milltinaGo,
            Animator milltinaAnimator,
            SoftBodyBreastController ctrl,
            VRMSpringBone[] springBones,
            AnimationClip referenceClip,
            string partnerPrefabPath,
            float partnerScale = 1.0f,
            float legSpreadDeg = 34.0f,
            float armDownDeg = 62.0f,
            float groinZOffset = 0.0f,
            bool runClearanceAudit = true,
            float chestHeightDeltaY = 0.0f,
            float kneeBackShift = 0.0f)
        {
            var res = new SupinePlacementResult { AppliedScale = partnerScale };

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
            if (prefab == null)
                throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

            // 1) Evaluate Milltina at motion start (t = 0) with settled SoftBody to get exact chest/breast midpoint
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

            var milltinaSmrs = milltinaGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            SkinnedMeshRenderer milltinaBodySmr = null;
            foreach (var s in milltinaSmrs)
            {
                if (s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) { milltinaBodySmr = s; break; }
            }
            if (milltinaBodySmr == null && milltinaSmrs.Length > 0) milltinaBodySmr = milltinaSmrs[0];

            Vector3 breastMidT0;
            Vector3 mLKneeT0 = Vector3.zero, mRKneeT0 = Vector3.zero, mLHandT0 = Vector3.zero, mRHandT0 = Vector3.zero;
            float mHeightRef = 1.25f;

            var t0Graph = PlayableGraph.Create("SupineAlignT0");
            try
            {
                t0Graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var t0Out = AnimationPlayableOutput.Create(t0Graph, "Anim", milltinaAnimator);
                var t0Play = AnimationClipPlayable.Create(t0Graph, referenceClip);
                t0Play.SetApplyFootIK(true);
                t0Play.SetApplyPlayableIK(false);
                t0Out.SetSourcePlayable(t0Play);
                t0Graph.Play();

                float dt = 1f / 30f;
                float clipLen = Mathf.Max(0.1f, referenceClip.length);
                t0Play.SetTime(0.0);
                t0Graph.Evaluate(0f);
                AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(milltinaAnimator, chestHeightDeltaY, out _, out _, kneeBackShiftMeters: kneeBackShift);
                if (ctrl != null) ctrl.ResetSimulationState();
                // Settle SoftBody at t=0 pose for 20 steps so gravity droop matches recording start
                for (int w = 0; w < 20; w++)
                {
                    t0Play.SetTime(0.0);
                    t0Graph.Evaluate(0f);
                    AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(milltinaAnimator, chestHeightDeltaY, out _, out _, kneeBackShiftMeters: kneeBackShift);
                    if (springBones != null)
                        foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                    if (ctrl != null) ctrl.StepSoftBody(dt);
                }

                if (ctrl != null && ctrl.breastLeft != null && ctrl.breastRight != null)
                {
                    // Use live breast dome centers (slightly forward/down from breast roots along breast forward)
                    breastMidT0 = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
                    Transform bLTip = ctrl.breastLeft.childCount > 0 ? ctrl.breastLeft.GetChild(0) : null;
                    Transform bRTip = ctrl.breastRight.childCount > 0 ? ctrl.breastRight.GetChild(0) : null;
                    if (bLTip != null && bRTip != null)
                    {
                        Vector3 tipMid = 0.5f * (bLTip.position + bRTip.position);
                        // On PlusXL (xlT=1), Droop B pitches/offsets breast roots & tips ~3cm backward (-Z);
                        // compensate Z so partner groin aligns identically with Cow0/Cow100 (~0.182m) and clears Milltina's thighs!
                        float xlT = Mathf.Clamp01((ctrl.rigTuning.collisionRadius - 0.072f) / 0.008f);
                        float tipBlendZ = Mathf.Lerp(0.55f, 0.0f, xlT);
                        breastMidT0 = new Vector3(
                            Mathf.Lerp(breastMidT0.x, tipMid.x, 0.55f),
                            Mathf.Lerp(breastMidT0.y, tipMid.y, 0.55f),
                            Mathf.Lerp(breastMidT0.z, tipMid.z, tipBlendZ) + 0.024f * xlT);
                    }
                }
                else
                {
                    Transform chest = milltinaAnimator.GetBoneTransform(HumanBodyBones.Chest);
                    breastMidT0 = chest != null ? chest.position : new Vector3(0f, 0.25f, 0.20f);
                }

                Transform lk = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform rk = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform lh = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform rh = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                if (lk != null) mLKneeT0 = lk.position;
                if (rk != null) mRKneeT0 = rk.position;
                if (lh != null) mLHandT0 = lh.position;
                if (rh != null) mRHandT0 = rh.position;
            }
            finally
            {
                if (t0Graph.IsValid()) t0Graph.Destroy();
            }

            res.TargetBreastMidT0 = breastMidT0;

            // 2) Instantiate partner prefab & verify materials/textures
            partnerGo = UnityEngine.Object.Instantiate(prefab);
            partnerGo.name = "__PreviewSupinePartner";
            partnerGo.transform.position = Vector3.zero;
            partnerGo.transform.rotation = Quaternion.identity;
            partnerGo.transform.localScale = Vector3.one;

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

            var pAnim = partnerGo.GetComponentInChildren<Animator>(true);
            if (pAnim == null || pAnim.avatar == null || !pAnim.avatar.isHuman)
                throw new InvalidOperationException($"Partner prefab does not have a valid Humanoid Animator/Avatar: {partnerPrefabPath}");

            // Measure native upright height before scaling/posing
            tmpBake = new Mesh();
            Vector3 natMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 natMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var s in pSmrs)
            {
                var verts = BakeWorldVerts(s, tmpBake);
                for (int i = 0; i < verts.Length; i++)
                {
                    natMin = Vector3.Min(natMin, verts[i]);
                    natMax = Vector3.Max(natMax, verts[i]);
                }
            }
            res.NativeHeightM = natMax.y - natMin.y;

            // Apply requested uniform scale
            float appliedScale = partnerScale > 0.05f ? partnerScale : 1.0f;
            res.AppliedScale = appliedScale;
            partnerGo.transform.localScale = Vector3.one * appliedScale;

            // 3) Rotate partner to SUPINE on floor:
            //    Standing (+Y=head, +Z=front/belly) -> Supine (+Z=head/neck, +Y=front/belly, -Z=legs)
            Transform pHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
            Transform pChest = pAnim.GetBoneTransform(HumanBodyBones.Chest);
            Transform pNeck = pAnim.GetBoneTransform(HumanBodyBones.Neck);
            Transform pLUpperLeg = pAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            Transform pRUpperLeg = pAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            Transform pLKnee = pAnim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            Transform pRKnee = pAnim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            Transform pLFoot = pAnim.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform pRFoot = pAnim.GetBoneTransform(HumanBodyBones.RightFoot);
            Transform pLUpperArm = pAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform pRUpperArm = pAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform pLLowerArm = pAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform pRLowerArm = pAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform pLHand = pAnim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform pRHand = pAnim.GetBoneTransform(HumanBodyBones.RightHand);
            Transform pLToes = pAnim.GetBoneTransform(HumanBodyBones.LeftToes);

            // Detect native facing direction in upright pose (+Z vs -Z) from foot->toes (strictly Y-axis yaw, never X-flip!)
            Vector3 natFwd = Vector3.forward;
            if (pLFoot != null && pLToes != null)
            {
                Vector3 ft = pLToes.position - pLFoot.position;
                ft.y = 0f;
                if (ft.sqrMagnitude > 1e-5f) natFwd = ft.normalized;
            }
            float natYawDeg = Mathf.Atan2(natFwd.x, natFwd.z) * Mathf.Rad2Deg;
            Quaternion uprightToCanonical = Quaternion.AngleAxis(-natYawDeg, Vector3.up);
            // Standing canonical (+Y=head, +Z=front/belly) -> Supine (+Z=head/neck, +Y=front/belly, -Z=legs)
            Quaternion supineRot = Quaternion.AngleAxis(180f, Vector3.up) * Quaternion.AngleAxis(-90f, Vector3.right) * uprightToCanonical;
            partnerGo.transform.rotation = supineRot;

            // Sanity verify: neck must be at +Z relative to hips, and toes must point up (+Y) relative to heels
            if (pNeck != null && pHips != null && pNeck.position.z < pHips.position.z)
                partnerGo.transform.rotation = Quaternion.AngleAxis(180f, Vector3.up) * partnerGo.transform.rotation;

            // 4) Pose legs wide open in the floor plane (around world +Y) & relax arms down toward sides
            Vector3 pelvisCenter = (pLUpperLeg != null && pRUpperLeg != null)
                ? 0.5f * (pLUpperLeg.position + pRUpperLeg.position)
                : (pHips != null ? pHips.position : Vector3.zero);

            PoseSupineLegOutward(pLUpperLeg, pLKnee, pelvisCenter, legSpreadDeg);
            PoseSupineLegOutward(pRUpperLeg, pRKnee, pelvisCenter, legSpreadDeg);
            PoseSupineArmRelaxed(pLUpperArm, pLLowerArm, pLHand, armDownDeg);
            PoseSupineArmRelaxed(pRUpperArm, pRLowerArm, pRHand, armDownDeg);

            // 5) Bake posed partner mesh to ground exact floor minY = 0.000m AND compute anatomical groin center (CrotchApexMinZ + 1.0cm)
            Vector3 pMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 pMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            Vector3 boneGroin = (pLUpperLeg != null && pRUpperLeg != null)
                ? 0.5f * (pLUpperLeg.position + pRUpperLeg.position)
                : (pHips != null ? pHips.position : Vector3.zero);
            float hipsRefZ = pHips != null ? pHips.position.z : boneGroin.z;
            float preCrotchMinZ = float.PositiveInfinity;
            foreach (var s in pSmrs)
            {
                var verts = BakeWorldVerts(s, tmpBake);
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 wp = verts[i];
                    pMin = Vector3.Min(pMin, wp);
                    pMax = Vector3.Max(pMax, wp);
                    // Measure true midline anatomical crotch apex (lowest Z along |x - pelvisCenter.x| < 1.5cm below Hips)
                    if (Mathf.Abs(wp.x - boneGroin.x) < 0.015f && wp.z < hipsRefZ + 0.05f && wp.z > hipsRefZ - 0.30f)
                    {
                        if (wp.z < preCrotchMinZ) preCrotchMinZ = wp.z;
                    }
                }
            }

            // Groin anchor: exact anatomical crotch apex + 3.0 cm headward (+Z)
            Vector3 curGroin = boneGroin;
            if (preCrotchMinZ < float.PositiveInfinity)
            {
                curGroin.z = preCrotchMinZ + 0.030f;
            }
            else if (pHips != null && pLUpperLeg != null && pRUpperLeg != null)
            {
                curGroin = Vector3.Lerp(pHips.position, boneGroin, 0.75f);
            }

            Vector3 shift = new Vector3(
                breastMidT0.x - curGroin.x,
                -pMin.y,
                (breastMidT0.z + groinZOffset) - curGroin.z);
            partnerGo.transform.position += shift;

            // Recompute final groin, bounds, and exact local skin surface Y right at finalGroin (tight 2.5cm footprint so plug root sits flush!)
            Vector3 finalGroin = curGroin + shift;
            float groinTopY = 0f;
            float groinTopYWide = 0f;
            pMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            pMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            var partnerAllVerts = new List<Vector3>(8192);
            var partnerLegVerts = new List<Vector3>(4096);
            foreach (var s in pSmrs)
            {
                var verts = BakeWorldVerts(s, tmpBake);
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 wp = verts[i];
                    pMin = Vector3.Min(pMin, wp);
                    pMax = Vector3.Max(pMax, wp);
                    float dxG = Mathf.Abs(wp.x - finalGroin.x);
                    float dzG = Mathf.Abs(wp.z - finalGroin.z);
                    if (dxG < 0.025f && dzG < 0.025f)
                        groinTopY = Mathf.Max(groinTopY, wp.y);
                    if (dxG < 0.055f && dzG < 0.055f)
                        groinTopYWide = Mathf.Max(groinTopYWide, wp.y);
                    if (i % 2 == 0)
                    {
                        partnerAllVerts.Add(wp);
                        if (wp.z < finalGroin.z - 0.04f)
                            partnerLegVerts.Add(wp);
                    }
                }
            }
            if (groinTopY <= 0.001f) groinTopY = groinTopYWide;

            res.Instance = partnerGo;
            res.Renderers = pSmrs;
            res.GroinWorld = finalGroin;
            res.GroinTopY = groinTopY;
            res.FloorMinY = pMin.y;
            res.PartnerBoundsMin = pMin;
            res.PartnerBoundsMax = pMax;

            // 6) Optional full-motion 3D clearance audit across the clip (legs, hands, breast height)
            float minLegClear = float.PositiveInfinity;
            float minHandClear = float.PositiveInfinity;
            float breastBotMinY = float.PositiveInfinity;
            float breastBotMaxY = float.NegativeInfinity;
            float minBreastPartnerGapM = float.PositiveInfinity;
            int breastPenSamples = 0;

            if (runClearanceAudit && milltinaBodySmr != null)
            {
                var auditGraph = PlayableGraph.Create("SupineClearanceAudit");
                try
                {
                    auditGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var aOut = AnimationPlayableOutput.Create(auditGraph, "Anim", milltinaAnimator);
                    var aPlay = AnimationClipPlayable.Create(auditGraph, referenceClip);
                    aPlay.SetApplyFootIK(true);
                    aPlay.SetApplyPlayableIK(false);
                    aOut.SetSourcePlayable(aPlay);
                    auditGraph.Play();

                    float clipLen = Mathf.Max(0.1f, referenceClip.length);
                    float dt = 1f / 30f;
                    int sampleN = 16;
                    Transform mLKneeT = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Transform mRKneeT = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                    Transform mLHandT = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                    Transform mRHandT = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightHand);

                    for (int k = 0; k < sampleN; k++)
                    {
                        aPlay.SetTime((double)k / sampleN * clipLen);
                        auditGraph.Evaluate(0f);
                        AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(milltinaAnimator, chestHeightDeltaY, out _, out _, kneeBackShiftMeters: kneeBackShift);
                        if (springBones != null)
                            foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                        if (ctrl != null) ctrl.StepSoftBody(dt);

                        // Sample Milltina Body mesh(es) strictly (excludes Hair/Face/Eye!) for breast-to-partner clearance & leg clearance
                        Vector3 bMidNow = (ctrl != null && ctrl.breastLeft != null && ctrl.breastRight != null)
                            ? 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position)
                            : breastMidT0;
                        float frameBreastMinY = float.PositiveInfinity;

                        foreach (var ms in milltinaSmrs)
                        {
                            if (ms == null || !ms.enabled || ms.sharedMesh == null) continue;
                            string sn = ms.name.ToLowerInvariant();
                            if (sn.Contains("hair") || sn.Contains("face") || sn.Contains("eye") || sn.Contains("lash") || sn.Contains("brow"))
                                continue;
                            var mVerts = BakeMilltinaWorldVerts(ms, tmpBake);
                            int step = Mathf.Max(1, mVerts.Length / 2400);
                            for (int vi = 0; vi < mVerts.Length; vi += step)
                            {
                                Vector3 mw = mVerts[vi];
                                // Breast skin surface strictly around breast midpoint
                                if (Mathf.Abs(mw.x - bMidNow.x) < 0.14f && Mathf.Abs(mw.z - bMidNow.z) < 0.12f && mw.y < bMidNow.y + 0.05f && mw.y > 0.02f)
                                {
                                    frameBreastMinY = Mathf.Min(frameBreastMinY, mw.y);
                                    // Measure local partner top surface Y directly under (mw.x, mw.z) within 3.5cm radius
                                    float localTopY = -1f;
                                    for (int pj = 0; pj < partnerAllVerts.Count; pj += 2)
                                    {
                                        Vector3 pw = partnerAllVerts[pj];
                                        float ddx = pw.x - mw.x;
                                        float ddz = pw.z - mw.z;
                                        if (ddx * ddx + ddz * ddz < 0.035f * 0.035f && pw.y > localTopY)
                                            localTopY = pw.y;
                                    }
                                    if (localTopY > 0f)
                                    {
                                        float gap = mw.y - localTopY;
                                        if (gap < minBreastPartnerGapM) minBreastPartnerGapM = gap;
                                        if (gap < 0f) breastPenSamples++;
                                    }
                                }

                                // Leg region clearance against partner leg vertices (behind Milltina's hips/knees)
                                if (mw.z < finalGroin.z - 0.10f && mw.y < 0.28f)
                                {
                                    for (int pj = 0; pj < partnerLegVerts.Count; pj += 4)
                                    {
                                        float d = Vector3.Distance(mw, partnerLegVerts[pj]);
                                        if (d < minLegClear) minLegClear = d;
                                    }
                                }
                            }
                        }
                        if (frameBreastMinY < float.PositiveInfinity)
                        {
                            breastBotMinY = Mathf.Min(breastBotMinY, frameBreastMinY);
                            breastBotMaxY = Mathf.Max(breastBotMaxY, frameBreastMinY);
                        }

                        // Hand bone centers vs all partner vertices
                        if (mLHandT != null && mRHandT != null)
                        {
                            Vector3 lh = mLHandT.position, rh = mRHandT.position;
                            for (int pj = 0; pj < partnerAllVerts.Count; pj += 4)
                            {
                                float dl = Vector3.Distance(lh, partnerAllVerts[pj]);
                                float dr = Vector3.Distance(rh, partnerAllVerts[pj]);
                                minHandClear = Mathf.Min(minHandClear, Mathf.Min(dl, dr));
                            }
                        }
                    }
                }
                finally
                {
                    if (auditGraph.IsValid()) auditGraph.Destroy();
                }
            }

            res.MinLegClearanceMm = minLegClear < float.PositiveInfinity ? minLegClear * 1000f : -1f;
            res.MinHandClearanceMm = minHandClear < float.PositiveInfinity ? minHandClear * 1000f : -1f;
            res.BreastBottomMinY = breastBotMinY < float.PositiveInfinity ? breastBotMinY : -1f;
            res.BreastBottomMaxY = breastBotMaxY > float.NegativeInfinity ? breastBotMaxY : -1f;

            // Report partner knee/foot positions so we see exact lateral separation
            Vector3 pLKPos = pLKnee != null ? pLKnee.position : Vector3.zero;
            Vector3 pRKPos = pRKnee != null ? pRKnee.position : Vector3.zero;
            Vector3 pLFPos = pLFoot != null ? pLFoot.position : Vector3.zero;
            Vector3 pRFPos = pRFoot != null ? pRFoot.position : Vector3.zero;
            Vector3 pNeckPos = pNeck != null ? pNeck.position : Vector3.zero;
            float alignErrMm = new Vector2(finalGroin.x - breastMidT0.x, finalGroin.z - (breastMidT0.z + groinZOffset)).magnitude * 1000f;

            float minBreastGapMm = minBreastPartnerGapM < float.PositiveInfinity ? minBreastPartnerGapM * 1000f : -999f;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SUPINE_PARTNER_DIAG: Prefab={0} NativeH={1:F3}m Scale={2:F3} Mats={3}/{4} Err={5} | BreastMidT0=({6:F3},{7:F3},{8:F3}) Groin=({9:F3},{10:F3},{11:F3}) AlignErrXZ={12:F2}mm FloorMinY={13:F4}m GroinTopY={14:F3}m BreastBotY=[{15:F3},{16:F3}] BreastToPartnerMinGap={17:+0.0;-0.0}mm PenSamples={18}",
                Path.GetFileName(partnerPrefabPath), res.NativeHeightM, appliedScale, pMatsWithTex, pTotalMats, pErrShaders,
                breastMidT0.x, breastMidT0.y, breastMidT0.z,
                finalGroin.x, finalGroin.y, finalGroin.z, alignErrMm, res.FloorMinY, groinTopY,
                res.BreastBottomMinY, res.BreastBottomMaxY, minBreastGapMm, breastPenSamples));

            float toesUpDeltaY = (pLToes != null && pLFoot != null) ? (pLToes.position.y - pLFoot.position.y) : 0f;
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SUPINE_PARTNER_CLEARANCE: LegSpread={0:F1}deg ArmDown={1:F1}deg ToesUpDeltaY={17:+0.000;-0.000}m | PartnerNeckZ={2:F3} PartnerKneesX=[{3:F3},{4:F3}](Z={5:F3}) PartnerFeetX=[{6:F3},{7:F3}](Z={8:F3}) | MilltinaKneesX=[{9:F3},{10:F3}](Z={11:F3}) MilltinaHandsX=[{12:F3},{13:F3}](Z={14:F3}) | MinLegClear={15:F1}mm MinHandClear={16:F1}mm",
                legSpreadDeg, armDownDeg, pNeckPos.z,
                Mathf.Min(pLKPos.x, pRKPos.x), Mathf.Max(pLKPos.x, pRKPos.x), 0.5f * (pLKPos.z + pRKPos.z),
                Mathf.Min(pLFPos.x, pRFPos.x), Mathf.Max(pLFPos.x, pRFPos.x), 0.5f * (pLFPos.z + pRFPos.z),
                Mathf.Min(mLKneeT0.x, mRKneeT0.x), Mathf.Max(mLKneeT0.x, mRKneeT0.x), 0.5f * (mLKneeT0.z + mRKneeT0.z),
                Mathf.Min(mLHandT0.x, mRHandT0.x), Mathf.Max(mLHandT0.x, mRHandT0.x), 0.5f * (mLHandT0.z + mRHandT0.z),
                res.MinLegClearanceMm, res.MinHandClearanceMm, toesUpDeltaY));

            string minHandStr = res.MinHandClearanceMm.ToString("F1", CultureInfo.InvariantCulture);
            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "RESULT_JSON:{{\"status\":\"ok\",\"native_height_m\":{0:F3},\"scale\":{1:F3},\"mats_with_tex\":{2},\"mats_total\":{3},\"err_shaders\":{4},\"align_err_xz_mm\":{5:F2},\"floor_min_y\":{6:F4},\"groin_top_y\":{7:F4},\"breast_bot_min_y\":{8:F4},\"breast_bot_max_y\":{9:F4},\"min_leg_clear_mm\":{10:F1},\"min_hand_clear_mm\":{11}}}",
                res.NativeHeightM, appliedScale, pMatsWithTex, pTotalMats, pErrShaders,
                alignErrMm, res.FloorMinY, groinTopY, res.BreastBottomMinY, res.BreastBottomMaxY,
                res.MinLegClearanceMm, minHandStr));

            succeeded = true;
            return res;
            }
            finally
            {
                if (!succeeded && partnerGo != null)
                {
                    UnityEngine.Object.DestroyImmediate(partnerGo);
                    res.Instance = null;
                }
                if (tmpBake != null)
                {
                    UnityEngine.Object.DestroyImmediate(tmpBake);
                }
                if (milltinaAnimator != null)
                {
                    milltinaAnimator.enabled = prevEnabled;
                    milltinaAnimator.applyRootMotion = prevRootMotion;
                    milltinaAnimator.cullingMode = prevCulling;
                }
            }
        }

        /// <summary>
        /// Anchors a world-fixed GPZ Vertical Plug (unified 13.5cm length, R=1.7cm) at the supine partner's groin,
        /// and solves the minimum headward (+Z) tilt angle around the groin base so the plug NEVER penetrates
        /// Milltina's sternum / non-breast chest wall across the entire motion cycle.
        /// Optionally runs a full closed-loop audit with SoftBodyBreastController plug contact & GPZOpenXRContactBridge.
        /// </summary>
        public static SupineVerticalPlugResult SolveSupineGroinVerticalPlug(
            GameObject milltinaGo,
            Animator milltinaAnimator,
            SoftBodyBreastController ctrl,
            GPZOpenXRContactBridge gpz,
            VRMSpringBone[] springBones,
            AnimationClip referenceClip,
            SupinePlacementResult supineRes,
            float baseEmbedMeters = 0.004f,
            float plugZOffsetMeters = 0.0f,
            float tiltOverrideDeg = -1.0f,
            float targetSternumClearMm = 3.0f,
            float breastPushGain = 0.55f,
            float breastSquishGain = 0.70f,
            bool runGpzAudit = true,
            float chestHeightDeltaY = 0.0f,
            float kneeBackShift = 0.0f,
            bool followCleavage = false,
            float maxYawDeg = 35.0f)
        {
            float plugLen = gpz != null ? Mathf.Max(0.06f, gpz.plugLengthMeters) : 0.135f;
            float plugRad = gpz != null ? Mathf.Max(0.008f, gpz.plugRadiusMeters) : 0.017f;

            Vector3 plugBaseW = new Vector3(
                supineRes.GroinWorld.x,
                supineRes.GroinTopY - baseEmbedMeters,
                supineRes.GroinWorld.z + plugZOffsetMeters);

            SkinnedMeshRenderer bodySmr = gpz != null ? gpz.bodySkinnedMesh : null;
            if (bodySmr == null)
            {
                foreach (var s in milltinaGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (s != null && s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        bodySmr = s;
                        break;
                    }
                }
            }

            bool prevEnabled = milltinaAnimator.enabled;
            bool prevRootMotion = milltinaAnimator.applyRootMotion;
            AnimatorCullingMode prevCulling = milltinaAnimator.cullingMode;
            Texture2D readableMaskTex = null;
            Mesh tmpBake = null;

            try
            {
            // Bake supine partner mesh vertices & world normals once (static supine pose) for exact breast AND leg penetration audits
            var partnerVertsForAudit = new List<Vector3>(8192);
            var partnerAllVertsFull = new List<Vector3>(16384);
            var partnerAllNormalsFull = new List<Vector3>(16384);
            float measuredPartnerSupportY = supineRes.GroinTopY;
            if (supineRes.Renderers != null)
            {
                var pBake = new Mesh();
                try
                {
                foreach (var ps in supineRes.Renderers)
                {
                    if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                    ps.BakeMesh(pBake, true);
                    pBake.RecalculateNormals();
                    var pvv = pBake.vertices;
                    var pnn = pBake.normals;
                    var pMat = ps.transform.localToWorldMatrix;
                    for (int pi = 0; pi < pvv.Length; pi++)
                    {
                        Vector3 pw = pMat.MultiplyPoint3x4(pvv[pi]);
                        Vector3 pn = pMat.MultiplyVector(pnn[pi]).normalized;
                        if (pi % 2 == 0)
                        {
                            partnerAllVertsFull.Add(pw);
                            partnerAllNormalsFull.Add(pn);
                        }
                        // Keep partner torso/groin/pelvis vertices in the breast interaction zone (|x| <= 0.18m covers PlusXL!)
                        if (Mathf.Abs(pw.x - plugBaseW.x) <= 0.24f && pw.z >= plugBaseW.z - 0.14f && pw.z <= plugBaseW.z + 0.28f)
                        {
                            partnerVertsForAudit.Add(pw);
                            if (Mathf.Abs(pw.x - plugBaseW.x) <= 0.18f && pw.z >= plugBaseW.z - 0.05f && pw.z <= plugBaseW.z + 0.16f && pw.y > measuredPartnerSupportY)
                                measuredPartnerSupportY = pw.y;
                        }
                    }
                }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(pBake);
                }
            }
            float partnerSupportPlaneY = measuredPartnerSupportY + 0.0005f;

            // Classify Milltina_body vertices into breast (wB >= 0.25), transition (0.05 <= wB < 0.25), strictly Left/Right breast, legs (wLeg >= 0.35), vs non-breast torso/sternum (wB < 0.20)
            var sternumCandidateIndices = new List<int>(4096);
            var breastVertIndices = new List<int>(2048);
            var breastAllMaskAuditIndices = new List<int>(3072);
            var breastAllMaskValues = new List<float>(3072);
            var breastAllWeights = new List<float>(3072);
            var breastLeftIndices = new List<int>(1024);
            var breastRightIndices = new List<int>(1024);
            var legVertIndices = new List<int>(2048);
            var breastEdgesA = new List<int>(4096);
            var breastEdgesB = new List<int>(4096);
            var breastEdgesRestLen = new List<float>(4096);

            // Inspect real GPZ shader & sample actual _GPZ_Mask texture (R channel at uv0) for honest GPU penetration verification
            string bodyMatShaderName = "None";
            string gpzMaskName = "None";
            bool bodyMatHasNoSquishKw = false;
            float bodyMatSquishEnable = -1f;
            if (bodySmr != null && bodySmr.sharedMaterials != null && bodySmr.sharedMaterials.Length > 0)
            {
                Material bMat = bodySmr.sharedMaterials[0];
                if (bMat != null)
                {
                    bodyMatShaderName = bMat.shader != null ? bMat.shader.name : "NullShader";
                    bodyMatHasNoSquishKw = bMat.IsKeywordEnabled("GPZ_NO_SQUISH");
                    if (bMat.HasProperty("_GPZ_SquishEnable")) bodyMatSquishEnable = bMat.GetFloat("_GPZ_SquishEnable");
                    if (bMat.HasProperty("_GPZ_Mask"))
                    {
                        Texture rawMask = bMat.GetTexture("_GPZ_Mask");
                        if (rawMask != null)
                        {
                            gpzMaskName = rawMask.name;
                            string maskAssetPath = AssetDatabase.GetAssetPath(rawMask);
                            if (!string.IsNullOrEmpty(maskAssetPath))
                            {
                                string maskFullPath = Path.GetFullPath(Path.Combine(Application.dataPath, "..", maskAssetPath));
                                if (File.Exists(maskFullPath))
                                {
                                    var cpuTex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                                    if (cpuTex.LoadImage(File.ReadAllBytes(maskFullPath)))
                                    {
                                        readableMaskTex = cpuTex;
                                    }
                                    else
                                    {
                                        UnityEngine.Object.DestroyImmediate(cpuTex);
                                    }
                                }
                            }
                            if (readableMaskTex == null && SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                            {
                                int mw = Mathf.Clamp(rawMask.width, 64, 1024);
                                int mh = Mathf.Clamp(rawMask.height, 64, 1024);
                                var tmpRt = RenderTexture.GetTemporary(mw, mh, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                                var prevActive = RenderTexture.active;
                                try
                                {
                                    Graphics.Blit(rawMask, tmpRt);
                                    RenderTexture.active = tmpRt;
                                    readableMaskTex = new Texture2D(mw, mh, TextureFormat.RGBA32, false, true);
                                    readableMaskTex.ReadPixels(new Rect(0, 0, mw, mh), 0, 0);
                                    readableMaskTex.Apply(false, false);
                                }
                                finally
                                {
                                    RenderTexture.active = prevActive;
                                    RenderTexture.ReleaseTemporary(tmpRt);
                                }
                            }
                        }
                    }
                }
            }
            if (bodySmr != null && bodySmr.sharedMesh != null && ctrl != null && ctrl.breastLeft != null && ctrl.breastRight != null)
            {
                var mesh = bodySmr.sharedMesh;
                var bones = bodySmr.bones;
                var bws = mesh.boneWeights;
                var uv0s = mesh.uv;
                var bBoneSetL = new HashSet<int>();
                var bBoneSetR = new HashSet<int>();
                var legBoneSet = new HashSet<int>();
                var tL = new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true));
                var tR = new HashSet<Transform>(ctrl.breastRight.GetComponentsInChildren<Transform>(true));
                Transform lUL = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform rUL = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                var tLegL = lUL != null ? new HashSet<Transform>(lUL.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                var tLegR = rUL != null ? new HashSet<Transform>(rUL.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    if (tL.Contains(bones[bi])) bBoneSetL.Add(bi);
                    if (tR.Contains(bones[bi])) bBoneSetR.Add(bi);
                    if (tLegL.Contains(bones[bi]) || tLegR.Contains(bones[bi])) legBoneSet.Add(bi);
                }
                var isBreastVert = new bool[bws.Length];
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wL = (bBoneSetL.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                             + (bBoneSetL.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                             + (bBoneSetL.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                             + (bBoneSetL.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wR = (bBoneSetR.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                             + (bBoneSetR.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                             + (bBoneSetR.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                             + (bBoneSetR.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wLeg = (legBoneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                               + (legBoneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                               + (legBoneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                               + (legBoneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wLeg >= 0.35f) legVertIndices.Add(vi);
                    float wB = wL + wR;
                    if (wB >= 0.05f)
                    {
                        float mVal = 1.0f;
                        if (readableMaskTex != null && uv0s != null && vi < uv0s.Length)
                        {
                            Vector2 uv = uv0s[vi];
                            float u = uv.x - Mathf.Floor(uv.x);
                            float v = uv.y - Mathf.Floor(uv.y);
                            mVal = readableMaskTex.GetPixelBilinear(u, v).r;
                        }
                        breastAllMaskAuditIndices.Add(vi);
                        breastAllMaskValues.Add(mVal);
                        breastAllWeights.Add(wB);
                    }
                    if (wB >= 0.25f)
                    {
                        breastVertIndices.Add(vi);
                        isBreastVert[vi] = true;
                        if (wL >= 0.25f && wR < 0.05f) breastLeftIndices.Add(vi);
                        else if (wR >= 0.25f && wL < 0.05f) breastRightIndices.Add(vi);
                    }
                    else if (wB < 0.20f)
                    {
                        sternumCandidateIndices.Add(vi);
                    }
                }
                // Build rest-pose breast skin edge list for skin strain audit (max curLen / restLen <= 1.35x)
                var restBake = new Mesh();
                var restVerts = BakeMilltinaWorldVerts(bodySmr, restBake);
                UnityEngine.Object.DestroyImmediate(restBake);
                var tris = mesh.triangles;
                var seenEdge = new HashSet<long>();
                for (int ti = 0; ti + 2 < tris.Length; ti += 3)
                {
                    int i0 = tris[ti], i1 = tris[ti + 1], i2 = tris[ti + 2];
                    if (!isBreastVert[i0] && !isBreastVert[i1] && !isBreastVert[i2]) continue;
                    int[] pa = { i0, i1, i2 };
                    int[] pb = { i1, i2, i0 };
                    for (int e = 0; e < 3; e++)
                    {
                        int a = Mathf.Min(pa[e], pb[e]), b = Mathf.Max(pa[e], pb[e]);
                        long key = ((long)a << 24) | (long)b;
                        if (!seenEdge.Add(key)) continue;
                        if (a >= restVerts.Length || b >= restVerts.Length) continue;
                        float rl = Vector3.Distance(restVerts[a], restVerts[b]);
                        if (rl > 0.002f)
                        {
                            breastEdgesA.Add(a);
                            breastEdgesB.Add(b);
                            breastEdgesRestLen.Add(rl);
                        }
                    }
                }
            }

            milltinaAnimator.enabled = true;
            milltinaAnimator.applyRootMotion = false;
            milltinaAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            tmpBake = new Mesh();
            int sampleN = 24;
            float dt = 1f / 30f;
            float clipLen = Mathf.Max(0.1f, referenceClip.length);
            var frameTorsoVerts = new List<Vector3>[sampleN];
            var frameSternumVerts = new List<Vector3>[sampleN];
            var frameBreastVerts = new List<Vector3>[sampleN];
            var frameCleavageMidW = new Vector3[sampleN];
            var hasFrameCleavageMid = new bool[sampleN];

            // Pass 1: Bake non-breast torso/sternum & breast vertices across the entire clip
            var scanGraph = PlayableGraph.Create("SupinePlugSternumScan");
            try
            {
                scanGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var sOut = AnimationPlayableOutput.Create(scanGraph, "Anim", milltinaAnimator);
                var sPlay = AnimationClipPlayable.Create(scanGraph, referenceClip);
                sPlay.SetApplyFootIK(true);
                sPlay.SetApplyPlayableIK(false);
                sOut.SetSourcePlayable(sPlay);
                scanGraph.Play();

                if (ctrl != null)
                {
                    ctrl.ClearExternalPlugCapsule();
                    ctrl.ResetSimulationState();
                }
                for (int w = 0; w < 20; w++)
                {
                    sPlay.SetTime((w * dt) % clipLen);
                    scanGraph.Evaluate(0f);
                    AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(milltinaAnimator, chestHeightDeltaY, out _, out _, kneeBackShiftMeters: kneeBackShift);
                    if (springBones != null)
                        foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                    if (ctrl != null) ctrl.StepSoftBody(dt);
                }

                Transform chest = ctrl != null ? ctrl.chestBone : milltinaAnimator.GetBoneTransform(HumanBodyBones.Chest);

                for (int k = 0; k < sampleN; k++)
                {
                    sPlay.SetTime((double)k / sampleN * clipLen);
                    scanGraph.Evaluate(0f);
                    AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(milltinaAnimator, chestHeightDeltaY, out _, out _, kneeBackShiftMeters: kneeBackShift);
                    if (springBones != null)
                        foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                    if (ctrl != null) ctrl.StepSoftBody(dt);

                    var tList = new List<Vector3>(512);
                    var stList = new List<Vector3>(512);
                    var bList = new List<Vector3>(512);
                    if (bodySmr != null)
                    {
                        var verts = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                        for (int idx = 0; idx < sternumCandidateIndices.Count; idx++)
                        {
                            int vi = sternumCandidateIndices[idx];
                            if (vi >= verts.Length) continue;
                            Vector3 wp = verts[vi];
                            // Corridor around the groin plug sweep (widened when plug follows cleavage laterally)
                            if (Mathf.Abs(wp.x - plugBaseW.x) > (followCleavage ? 0.14f : 0.065f)) continue;
                            if (wp.z < plugBaseW.z - 0.08f || wp.z > plugBaseW.z + plugLen + 0.14f) continue;
                            if (wp.y < plugBaseW.y - 0.02f || wp.y > plugBaseW.y + plugLen + 0.15f) continue;
                            tList.Add(wp);
                            if (chest != null)
                            {
                                Vector3 cp = chest.InverseTransformPoint(wp);
                                if (cp.z > 0.005f) stList.Add(wp);
                            }
                            else
                            {
                                stList.Add(wp);
                            }
                        }
                        for (int idx = 0; idx < breastVertIndices.Count; idx += 2)
                        {
                            int vi = breastVertIndices[idx];
                            if (vi >= verts.Length) continue;
                            Vector3 wp = verts[vi];
                            if (Mathf.Abs(wp.x - plugBaseW.x) <= 0.12f)
                                bList.Add(wp);
                        }
                    }
                    frameTorsoVerts[k] = tList;
                    frameSternumVerts[k] = stList;
                    frameBreastVerts[k] = bList;
                    hasFrameCleavageMid[k] = SupinePlugCleavageTracker.TryComputeCleavageMidWorld(ctrl, 1.0f, out frameCleavageMidW[k]);
                }
            }
            finally
            {
                if (scanGraph.IsValid()) scanGraph.Destroy();
            }

            void EvalTiltAngle(float tiltDeg, out float minSternumClearM, out int sternumPenCount, out float minAllTorsoClearM)
            {
                float rad = tiltDeg * Mathf.Deg2Rad;
                Vector3 baseAxis = new Vector3(0f, Mathf.Cos(rad), Mathf.Sin(rad));
                Vector3 tip = plugBaseW + baseAxis * plugLen;
                minSternumClearM = float.PositiveInfinity;
                minAllTorsoClearM = float.PositiveInfinity;
                sternumPenCount = 0;
                for (int k = 0; k < sampleN; k++)
                {
                    var stList = frameSternumVerts[k];
                    if (stList != null)
                    {
                        for (int i = 0; i < stList.Count; i++)
                        {
                            float c = DistPointToSegment(stList[i], plugBaseW, tip) - plugRad;
                            if (c < minSternumClearM) minSternumClearM = c;
                            if (c < 0f) sternumPenCount++;
                        }
                    }
                    var tList = frameTorsoVerts[k];
                    if (tList != null)
                    {
                        for (int i = 0; i < tList.Count; i++)
                        {
                            float c = DistPointToSegment(tList[i], plugBaseW, tip) - plugRad;
                            if (c < minAllTorsoClearM) minAllTorsoClearM = c;
                        }
                    }
                }
            }

            // Evaluate straight vertical (0 deg) first to measure whether sternum penetration occurs
            EvalTiltAngle(0.0f, out float uprightClearM, out int uprightPenCount, out _);

            float solvedTiltDeg;
            if (tiltOverrideDeg >= 0f)
            {
                solvedTiltDeg = Mathf.Clamp(tiltOverrideDeg, 0f, 82f);
            }
            else
            {
                solvedTiltDeg = 78f;
                float bestClearM = float.NegativeInfinity;
                float bestFallbackTilt = 0f;
                for (float deg = 0f; deg <= 78.01f; deg += 0.5f)
                {
                    EvalTiltAngle(deg, out float stClearM, out _, out float allClearM);
                    float governingClearM = Mathf.Min(stClearM, allClearM);
                    if (governingClearM > bestClearM)
                    {
                        bestClearM = governingClearM;
                        bestFallbackTilt = deg;
                    }
                    if (governingClearM * 1000f >= targetSternumClearMm)
                    {
                        solvedTiltDeg = deg;
                        break;
                    }
                }
                if (solvedTiltDeg >= 77.9f && bestClearM * 1000f < targetSternumClearMm)
                    solvedTiltDeg = bestFallbackTilt;
            }

            float solvedRad = solvedTiltDeg * Mathf.Deg2Rad;
            Vector3 solvedAxisW = new Vector3(0f, Mathf.Cos(solvedRad), Mathf.Sin(solvedRad)).normalized;
            Vector3 solvedTipW = plugBaseW + solvedAxisW * plugLen;
            // Gimbal-free LookRotation: up vector strictly orthogonal to solvedAxisW in sagittal plane -> right = +X
            Vector3 plugUpW = new Vector3(0f, Mathf.Sin(solvedRad), -Mathf.Cos(solvedRad));
            Quaternion solvedRotW = Quaternion.LookRotation(solvedAxisW, plugUpW);

            EvalTiltAngle(solvedTiltDeg, out float finalSternumClearM, out int finalSternumPenCount, out float finalAllTorsoClearM);

            var plugRes = new SupineVerticalPlugResult
            {
                PlugBaseWorld = plugBaseW,
                PlugTipWorld = solvedTipW,
                PlugAxisWorld = solvedAxisW,
                PlugRotationWorld = solvedRotW,
                PlugLengthM = plugLen,
                PlugRadiusM = plugRad,
                UprightMinSternumClearMm = uprightClearM < float.PositiveInfinity ? uprightClearM * 1000f : 999f,
                UprightSternumPenVerts = uprightPenCount,
                SolvedTiltHeadDeg = solvedTiltDeg,
                FinalMinSternumClearMm = finalSternumClearM < float.PositiveInfinity ? finalSternumClearM * 1000f : 999f,
                FinalSternumPenVerts = finalSternumPenCount,
                MinTorsoClearAllMm = finalAllTorsoClearM < float.PositiveInfinity ? finalAllTorsoClearM * 1000f : 999f,
                AuditFrames = sampleN,
                DentDepthMinMm = 999f,
                DentDepthMaxMm = -999f,
                MinBreastNearPlugVerts = int.MaxValue,
                MaxBreastNearPlugVerts = 0,
                MinBreastSkinToPlugMm = float.PositiveInfinity,
                MaxBreastSkinToPlugMm = float.NegativeInfinity,
                PartnerSupportSurfaceY = partnerSupportPlaneY
            };

            // Pass 2: Full closed-loop audit with SoftBodyBreastController plug capsule + GPZOpenXRContactBridge Vertical socket
            if (runGpzAudit)
            {
                var tmpPlugGo = new GameObject("__DiagSupineVerticalPlug");
                tmpPlugGo.transform.position = plugBaseW;
                tmpPlugGo.transform.rotation = solvedRotW;
                var auditGraph = PlayableGraph.Create("SupinePlugGpzAudit");
                try
                {
                    auditGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                    var aOut = AnimationPlayableOutput.Create(auditGraph, "Anim", milltinaAnimator);
                    var aPlay = AnimationClipPlayable.Create(auditGraph, referenceClip);
                    aPlay.SetApplyFootIK(true);
                    aPlay.SetApplyPlayableIK(false);
                    aOut.SetSourcePlayable(aPlay);
                    auditGraph.Play();

                    if (ctrl != null)
                    {
                        ctrl.SetExternalPlugCapsule(plugBaseW, solvedTipW, plugRad, breastPushGain, breastSquishGain);
                        ctrl.SetExternalSupportSurface(partnerSupportPlaneY, 0.14f, 0.35f);
                        ctrl.ResetSimulationState();
                    }
                    if (gpz != null)
                    {
                        gpz.activeSocketMode = CleavageSocketMode.Vertical;
                        gpz.worldPlugTransform = tmpPlugGo.transform;
                        gpz.enableSoftPlugTilt = false;
                        gpz.enableCleavageDent = true;
                        gpz.enableRodShadow = true;
                        gpz.SetExternalUndersideSquishPlane(true, partnerSupportPlaneY, 1.0f, 0.062f, 0.008f, 0.65f, 0.26f);
                    }

                    float maxArmReachObs = 0f;
                    float achievedDeltaYLast = 0f;
                    float auditHandYMin = float.PositiveInfinity;
                    float auditHandYMax = float.NegativeInfinity;
                    float plugYawMaxAbsDeg = 0f;
                    Vector3 liveTipW = solvedTipW;
                    Vector3 liveAxisW = solvedAxisW;
                    Quaternion liveRotW = solvedRotW;
                    float cpuBreastPlugPenMaxMm = 0f;
                    int cpuBreastPlugPenVertsMax = 0;
                    float gpuDentPlugPenMaxMm = 0f;
                    int gpuDentPlugPenVertsMax = 0;
                    int gpuDentPierceVertsMax = 0;
                    int crossPlugVertsMax = 0;
                    float crossPlugMaxMm = 0f;
                    int pastPlugEdgeVertsMax = 0;
                    float cleavMidXShiftMaxMm = 0f;
                    float peakChestXMm = 0f, peakSockXMm = 0f, peakCleavMidXMm = 0f, peakLXMm = 0f, peakRXMm = 0f;
                    Transform chestTForAudit = milltinaAnimator.GetBoneTransform(HumanBodyBones.Chest);
                    var auditMpb = new MaterialPropertyBlock();
                    Material bodyMatForDent = bodySmr != null ? bodySmr.sharedMaterial : null;
                    int idOrigin = Shader.PropertyToID("_GPZ_Origin");
                    int idAxis = Shader.PropertyToID("_GPZ_Axis");
                    int idReach = Shader.PropertyToID("_GPZ_Reach");
                    int idTipN = Shader.PropertyToID("_GPZ_TipN");
                    int idSeg = Shader.PropertyToID("_GPZ_Segment");
                    int idDRad = Shader.PropertyToID("_GPZ_DentRadius");
                    int idDDep = Shader.PropertyToID("_GPZ_DentDepth");
                    int idDShape = Shader.PropertyToID("_GPZ_DentShape");
                    int idDInside = Shader.PropertyToID("_GPZ_DentInside");
                    int idDSink = Shader.PropertyToID("_GPZ_DentSink");
                    int idDFade = Shader.PropertyToID("_GPZ_DentFadeIn");
                    int idDOn = Shader.PropertyToID("_GPZ_DentOn");
                    int idSizeS = Shader.PropertyToID("_GPZ_SizeScale");
                    int idAvS = Shader.PropertyToID("_GPZ_AvatarScale");
                    int idBaseS = Shader.PropertyToID("_GPZ_BaseScale");
                    Transform lhT = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
                    Transform rhT = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightHand);
                    float sampleStepSec = clipLen / sampleN;
                    int subStepsPerSample = Mathf.Max(1, Mathf.RoundToInt(sampleStepSec / dt));
                    float subDt = sampleStepSec / subStepsPerSample;
                    // Warm up seamlessly into t=0 at true 30fps so SoftBody has zero teleport spike
                    for (int w = 0; w < 30; w++)
                    {
                        float tW = ((clipLen - (30 - w) * subDt) % clipLen + clipLen) % clipLen;
                        aPlay.SetTime(tW);
                        auditGraph.Evaluate(0f);
                        AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(milltinaAnimator, chestHeightDeltaY, out achievedDeltaYLast, out float rrW, kneeBackShiftMeters: kneeBackShift);
                        if (rrW > maxArmReachObs) maxArmReachObs = rrW;
                        if (springBones != null)
                            foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(subDt);
                        if (ctrl != null) ctrl.StepSoftBody(subDt);
                        if (followCleavage && ctrl != null)
                        {
                            SupinePlugCleavageTracker.SolveRootFixedFollowPose(
                                plugBaseW, solvedAxisW, solvedRotW, plugLen, ctrl, maxYawDeg,
                                out liveAxisW, out liveTipW, out liveRotW, out _);
                            tmpPlugGo.transform.rotation = liveRotW;
                            ctrl.SetExternalPlugCapsule(plugBaseW, liveTipW, plugRad, breastPushGain, breastSquishGain);
                        }
                        if (gpz != null) gpz.ApplyGPZContactsToRenderer();
                    }

                    float dentRadM = gpz != null ? gpz.verticalDentRadiusMeters : 0.048f;
                    int dentActiveFrames = 0;
                    float dentMinMm = 999f, dentMaxMm = -999f;
                    float maxLatDistMm = 0f;
                    float maxPlugPenMm = 0f;
                    float maxSq = 0f;
                    int minNearVerts = int.MaxValue, maxNearVerts = 0;
                    float minSkinClearMm = float.PositiveInfinity, maxSkinClearMm = float.NegativeInfinity;
                    float breastMidZMin = float.PositiveInfinity, breastMidZMax = float.NegativeInfinity;
                    float trueBreastBotYMin = float.PositiveInfinity, trueBreastBotYMax = float.NegativeInfinity;
                    float postSoftSternumClearM = float.PositiveInfinity;
                    int postSoftSternumPen = 0;
                    float sumDomeGapMm = 0f, minDomeGapMm = float.PositiveInfinity, maxDomeGapMm = float.NegativeInfinity;
                    float sumCenterSepMm = 0f;
                    int maxCrossVerts = 0;
                    float maxBreastStrain = 1.0f;
                    int cleavSamples = 0;
                    float minBreastPartnerGapMm = float.PositiveInfinity;
                    int maxPartnerPenVerts = 0;
                    float gpuMinBreastPartnerGapMm = float.PositiveInfinity;
                    int gpuMaxPartnerPenVerts = 0;
                    float gpuMaxSquishMm = 0f;
                    float realMaskedGpuMinGapMm = float.PositiveInfinity;
                    int realMaskedGpuMaxPenVerts = 0;
                    int realMaskedTransPenVerts = 0;
                    float maskMinOnCpuPen = 1.0f;
                    float maskMinOnGpuPen = 1.0f;
                    float worstRealGpuPartnerY = 0f;
                    float worstRealGpuMask = 1f;
                    float worstRealGpuWB = 0f;
                    Vector2 worstRealGpuUV = Vector2.zero;
                    Vector3 worstRealGpuPos = Vector3.zero;
                    var uv0sForLog = bodySmr != null && bodySmr.sharedMesh != null ? bodySmr.sharedMesh.uv : null;
                    float fullPartnerMaxYUnderBreasts = 0f;
                    float breastMaxZObserved = float.NegativeInfinity;
                    float breastMinZObserved = float.PositiveInfinity;
                    float partnerSurfYMin = float.PositiveInfinity, partnerSurfYMax = float.NegativeInfinity;
                    float partnerSurfYLeftMax = float.NegativeInfinity, partnerSurfYRightMax = float.NegativeInfinity;
                    Vector3 worstPenBreastPos = Vector3.zero;
                    float worstPenPartnerY = 0f;
                    float minLegPartnerSignedMm = float.PositiveInfinity;
                    int maxLegPartnerPenVerts = 0;
                    Vector3 worstLegPenPos = Vector3.zero;
                    Vector3 worstLegPartnerPos = Vector3.zero;
                    float auditKneeZAvg = 0f;
                    Transform lkT = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Transform rkT = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);

                    for (int k = 0; k < sampleN; k++)
                    {
                        // Advance physics continuously at true ~30fps between audit samples (eliminates 10x teleport acceleration artifacts!)
                        int subN = (k == 0) ? 1 : subStepsPerSample;
                        for (int sIdx = 1; sIdx <= subN; sIdx++)
                        {
                            double tSub = (k == 0) ? 0.0 : (((k - 1) + (double)sIdx / subN) / sampleN * clipLen);
                            aPlay.SetTime(tSub % clipLen);
                            auditGraph.Evaluate(0f);
                            AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(milltinaAnimator, chestHeightDeltaY, out achievedDeltaYLast, out float rrK, kneeBackShiftMeters: kneeBackShift);
                            if (rrK > maxArmReachObs) maxArmReachObs = rrK;
                            if (lhT != null)
                            {
                                if (lhT.position.y < auditHandYMin) auditHandYMin = lhT.position.y;
                                if (lhT.position.y > auditHandYMax) auditHandYMax = lhT.position.y;
                            }
                            if (rhT != null)
                            {
                                if (rhT.position.y < auditHandYMin) auditHandYMin = rhT.position.y;
                                if (rhT.position.y > auditHandYMax) auditHandYMax = rhT.position.y;
                            }
                            if (springBones != null)
                                foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(subDt);
                            if (ctrl != null)
                            {
                                ctrl.StepSoftBody(subDt);
                                maxPlugPenMm = Mathf.Max(maxPlugPenMm, Mathf.Max(ctrl.LastPlugContactPenL, ctrl.LastPlugContactPenR) * 1000f);
                                maxSq = Mathf.Max(maxSq, Mathf.Max(ctrl.LastLeftSquish, ctrl.LastRightSquish));
                                if (followCleavage)
                                {
                                    SupinePlugCleavageTracker.SolveRootFixedFollowPose(
                                        plugBaseW, solvedAxisW, solvedRotW, plugLen, ctrl, maxYawDeg,
                                        out liveAxisW, out liveTipW, out liveRotW, out float yawNowDeg);
                                    if (Mathf.Abs(yawNowDeg) > plugYawMaxAbsDeg) plugYawMaxAbsDeg = Mathf.Abs(yawNowDeg);
                                    tmpPlugGo.transform.rotation = liveRotW;
                                    ctrl.SetExternalPlugCapsule(plugBaseW, liveTipW, plugRad, breastPushGain, breastSquishGain);
                                }
                            }
                        }
                        if (gpz != null)
                        {
                            gpz.ApplyGPZContactsToRenderer();
                            if (gpz.LastDentActive)
                            {
                                dentActiveFrames++;
                                float dm = gpz.LastDentDepthMeters * 1000f;
                                if (dm < dentMinMm) dentMinMm = dm;
                                if (dm > dentMaxMm) dentMaxMm = dm;
                            }
                            if (gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Vertical, out Vector3 sockW, out _))
                            {
                                float ldMm = DistPointToSegment(sockW, plugBaseW, liveTipW) * 1000f;
                                if (ldMm > maxLatDistMm) maxLatDistMm = ldMm;
                            }
                        }

                        if (bodySmr != null)
                        {
                            var verts = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                            var bakedLocalVerts = tmpBake.vertices;
                            var bakedLocalNorms = tmpBake.normals;
                            bodySmr.GetPropertyBlock(auditMpb);
                            Matrix4x4 smrL2W = bodySmr.transform.localToWorldMatrix;
                            float dOn = auditMpb.GetFloat(idDOn);
                            Vector3 dOrig = auditMpb.GetVector(idOrigin);
                            Vector3 dAxis = auditMpb.GetVector(idAxis);
                            float dReach = auditMpb.GetFloat(idReach);
                            float dTipN = auditMpb.GetFloat(idTipN);
                            float dSeg = auditMpb.GetFloat(idSeg);
                            float dRad = auditMpb.GetFloat(idDRad);
                            float dDep = auditMpb.GetFloat(idDDep);
                            if (dRad <= 1e-5f && bodyMatForDent != null && bodyMatForDent.HasProperty(idDRad)) dRad = bodyMatForDent.GetFloat(idDRad);
                            if (dDep <= 1e-5f && bodyMatForDent != null && bodyMatForDent.HasProperty(idDDep)) dDep = bodyMatForDent.GetFloat(idDDep);
                            float dShape = bodyMatForDent != null && bodyMatForDent.HasProperty(idDShape) ? bodyMatForDent.GetFloat(idDShape) : 2.0f;
                            float dInside = bodyMatForDent != null && bodyMatForDent.HasProperty(idDInside) ? bodyMatForDent.GetFloat(idDInside) : 0.25f;
                            float dSink = bodyMatForDent != null && bodyMatForDent.HasProperty(idDSink) ? bodyMatForDent.GetFloat(idDSink) : 0.0f;
                            float dFade = bodyMatForDent != null && bodyMatForDent.HasProperty(idDFade) ? bodyMatForDent.GetFloat(idDFade) : 0.0f;
                            float dSizeS = auditMpb.GetFloat(idSizeS);
                            if (dSizeS <= 1e-4f) dSizeS = (bodyMatForDent != null && bodyMatForDent.HasProperty(idSizeS)) ? Mathf.Max(1e-3f, bodyMatForDent.GetFloat(idSizeS)) : 1.0f;
                            float dAvS = (bodyMatForDent != null && bodyMatForDent.HasProperty(idAvS)) ? Mathf.Max(1e-3f, bodyMatForDent.GetFloat(idAvS)) : 1.0f;
                            float dBaseS = (bodyMatForDent != null && bodyMatForDent.HasProperty(idBaseS)) ? Mathf.Max(1e-3f, bodyMatForDent.GetFloat(idBaseS)) : 1.0f;
                            float gpzScale = Mathf.Max(1e-3f, dAvS * dBaseS);
                            float fadeIn = dFade > 1e-5f ? Mathf.Clamp01((dReach * dTipN) / dFade) : 1.0f;
                            Vector3 dentA = dOrig + dAxis * (dReach * dTipN);
                            Vector3 dentAB = -dAxis * dSeg;
                            float dentInvAB2 = 1.0f / Mathf.Max(Vector3.Dot(dentAB, dentAB), 1e-8f);
                            float dentR = Mathf.Max(1e-4f, dRad * dSizeS);
                            float dentInvR = 1.0f / dentR;
                            float dentSinkM = dSink * dSizeS;
                            float dentDepthM = dDep * dSizeS;

                            int frameCpuPlugPen = 0;
                            int frameGpuPlugPen = 0;
                            int frameGpuPierce = 0;
                            int frameCrossPlug = 0;
                            int nearCount = 0;
                            float frameMinBreastClearMm = float.PositiveInfinity;
                            float frameBotY = float.PositiveInfinity;
                            float sumBZ = 0f;
                            int cntBZ = 0;
                            for (int idx = 0; idx < breastVertIndices.Count; idx++)
                            {
                                int vi = breastVertIndices[idx];
                                if (vi >= verts.Length) continue;
                                Vector3 bv = verts[vi];
                                if (bv.y < frameBotY) frameBotY = bv.y;
                                sumBZ += bv.z;
                                cntBZ++;
                                float dM = DistPointToSegment(bv, plugBaseW, liveTipW);
                                float clearMm = (dM - plugRad) * 1000f;
                                if (clearMm < frameMinBreastClearMm) frameMinBreastClearMm = clearMm;
                                if (dM < dentRadM) nearCount++;
                                if (clearMm < 0f)
                                {
                                    frameCpuPlugPen++;
                                    if (-clearMm > cpuBreastPlugPenMaxMm) cpuBreastPlugPenMaxMm = -clearMm;
                                }

                                // Exact GPU GPZ_Dent displacement audit against visual plug capsule
                                Vector3 vGpuW = bv;
                                Vector3 nW = (bakedLocalNorms != null && vi < bakedLocalNorms.Length)
                                    ? smrL2W.MultiplyVector(bakedLocalNorms[vi]).normalized
                                    : Vector3.up;
                                if (dOn > 0.5f && fadeIn > 0f && bakedLocalVerts != null && vi < bakedLocalVerts.Length && bakedLocalNorms != null && vi < bakedLocalNorms.Length)
                                {
                                    Vector3 pOS = bakedLocalVerts[vi];
                                    Vector3 nOS = bakedLocalNorms[vi].normalized;
                                    Vector3 pM = pOS / gpzScale;
                                    float tSeg = Mathf.Clamp01(Vector3.Dot(pM - dentA, dentAB) * dentInvAB2);
                                    Vector3 dVec = pM - (dentA + dentAB * tSeg + nOS * dentSinkM);
                                    float dist = dVec.magnitude;
                                    if (dist < dentR)
                                    {
                                        float u = Mathf.Clamp01(1.0f - dist * dentInvR);
                                        float sm = u * u * (3.0f - 2.0f * u);
                                        float fall = Mathf.Pow(sm, Mathf.Max(0.1f, dShape));
                                        float inside = Mathf.Lerp(dInside, 1.0f, Mathf.Clamp01(Vector3.Dot(nOS, dVec) / Mathf.Max(dist, 1e-6f)));
                                        float maskV = 1.0f;
                                        if (readableMaskTex != null && uv0sForLog != null && vi < uv0sForLog.Length)
                                            maskV = readableMaskTex.GetPixelBilinear(uv0sForLog[vi].x, uv0sForLog[vi].y).r;
                                        float cStr = fall * inside * maskV * fadeIn;
                                        Vector3 offOS = -nOS * (cStr * dentDepthM) * gpzScale;
                                        vGpuW = smrL2W.MultiplyPoint3x4(pOS + offOS);
                                    }
                                }
                                // Closest point on live plug segment to GPU-dented breast vertex
                                Vector3 segAB = liveTipW - plugBaseW;
                                float segT = Mathf.Clamp01(Vector3.Dot(vGpuW - plugBaseW, segAB) / Mathf.Max(segAB.sqrMagnitude, 1e-8f));
                                Vector3 closestPlug = plugBaseW + segAB * segT;
                                Vector3 fromPlug = vGpuW - closestPlug;
                                float dGpuM = fromPlug.magnitude;
                                float gpuPenMm = (plugRad - dGpuM) * 1000f;
                                if (gpuPenMm > 0f)
                                {
                                    frameGpuPlugPen++;
                                    if (gpuPenMm > gpuDentPlugPenMaxMm) gpuDentPlugPenMaxMm = gpuPenMm;
                                    // If breast surface normal points AWAY from plug axis (same direction as fromPlug),
                                    // the plug is piercing THROUGH the breast interior and poking out its outer skin!
                                    if (dGpuM > 1e-5f && Vector3.Dot(nW, fromPlug / dGpuM) > 0.1f)
                                        frameGpuPierce++;
                                }
                            }
                            // Check if left/right breast vertices cross the live plug centerline or pierce past the far edge of the live plug
                            int framePastEdge = 0;
                            float sumLXp = 0f, sumRXp = 0f;
                            Vector3 liveSegAB = liveTipW - plugBaseW;
                            float liveSegInvSq = 1.0f / Mathf.Max(liveSegAB.sqrMagnitude, 1e-8f);
                            for (int i = 0; i < breastLeftIndices.Count; i++)
                            {
                                Vector3 lv = verts[breastLeftIndices[i]];
                                sumLXp += lv.x;
                                float tL = Mathf.Clamp01(Vector3.Dot(lv - plugBaseW, liveSegAB) * liveSegInvSq);
                                Vector3 cL = plugBaseW + liveSegAB * tL;
                                float dL = Vector3.Distance(lv, cL);
                                if (dL < plugRad + 0.012f && lv.x > cL.x)
                                {
                                    frameCrossPlug++;
                                    float cm = (lv.x - cL.x) * 1000f;
                                    if (cm > crossPlugMaxMm) crossPlugMaxMm = cm;
                                    if (lv.x > cL.x + plugRad) framePastEdge++;
                                }
                            }
                            for (int i = 0; i < breastRightIndices.Count; i++)
                            {
                                Vector3 rv = verts[breastRightIndices[i]];
                                sumRXp += rv.x;
                                float tR = Mathf.Clamp01(Vector3.Dot(rv - plugBaseW, liveSegAB) * liveSegInvSq);
                                Vector3 cR = plugBaseW + liveSegAB * tR;
                                float dR = Vector3.Distance(rv, cR);
                                if (dR < plugRad + 0.012f && rv.x < cR.x)
                                {
                                    frameCrossPlug++;
                                    float cm = (cR.x - rv.x) * 1000f;
                                    if (cm > crossPlugMaxMm) crossPlugMaxMm = cm;
                                    if (rv.x < cR.x - plugRad) framePastEdge++;
                                }
                            }
                            if (breastLeftIndices.Count > 0 && breastRightIndices.Count > 0)
                            {
                                float avgLX = sumLXp / breastLeftIndices.Count;
                                float avgRX = sumRXp / breastRightIndices.Count;
                                float cMidX = 0.5f * (avgLX + avgRX);
                                float cShiftMm = Mathf.Abs(cMidX - plugBaseW.x) * 1000f;
                                if (cShiftMm > cleavMidXShiftMaxMm)
                                {
                                    cleavMidXShiftMaxMm = cShiftMm;
                                    peakCleavMidXMm = (cMidX - plugBaseW.x) * 1000f;
                                    peakLXMm = (avgLX - plugBaseW.x) * 1000f;
                                    peakRXMm = (avgRX - plugBaseW.x) * 1000f;
                                    if (chestTForAudit != null) peakChestXMm = (chestTForAudit.position.x - plugBaseW.x) * 1000f;
                                    if (gpz != null && gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Vertical, out Vector3 sW, out _))
                                        peakSockXMm = (sW.x - plugBaseW.x) * 1000f;
                                }
                            }
                            if (frameCpuPlugPen > cpuBreastPlugPenVertsMax) cpuBreastPlugPenVertsMax = frameCpuPlugPen;
                            if (frameGpuPlugPen > gpuDentPlugPenVertsMax) gpuDentPlugPenVertsMax = frameGpuPlugPen;
                            if (frameGpuPierce > gpuDentPierceVertsMax) gpuDentPierceVertsMax = frameGpuPierce;
                            if (frameCrossPlug > crossPlugVertsMax) crossPlugVertsMax = frameCrossPlug;
                            if (framePastEdge > pastPlugEdgeVertsMax) pastPlugEdgeVertsMax = framePastEdge;
                            if (cntBZ > 0)
                            {
                                float avgBZ = sumBZ / cntBZ;
                                if (avgBZ < breastMidZMin) breastMidZMin = avgBZ;
                                if (avgBZ > breastMidZMax) breastMidZMax = avgBZ;
                            }
                            if (frameBotY < float.PositiveInfinity)
                            {
                                if (frameBotY < trueBreastBotYMin) trueBreastBotYMin = frameBotY;
                                if (frameBotY > trueBreastBotYMax) trueBreastBotYMax = frameBotY;
                            }
                            if (nearCount < minNearVerts) minNearVerts = nearCount;
                            if (nearCount > maxNearVerts) maxNearVerts = nearCount;
                            if (frameMinBreastClearMm < float.PositiveInfinity)
                            {
                                if (frameMinBreastClearMm < minSkinClearMm) minSkinClearMm = frameMinBreastClearMm;
                                if (frameMinBreastClearMm > maxSkinClearMm) maxSkinClearMm = frameMinBreastClearMm;
                            }

                            for (int idx = 0; idx < sternumCandidateIndices.Count; idx++)
                            {
                                int vi = sternumCandidateIndices[idx];
                                if (vi >= verts.Length) continue;
                                Vector3 wp = verts[vi];
                                if (Mathf.Abs(wp.x - plugBaseW.x) > 0.14f) continue;
                                if (wp.z < plugBaseW.z - 0.08f || wp.z > plugBaseW.z + plugLen + 0.14f) continue;
                                if (wp.y < plugBaseW.y - 0.02f || wp.y > plugBaseW.y + plugLen + 0.15f) continue;
                                float c = DistPointToSegment(wp, plugBaseW, liveTipW) - plugRad;
                                if (c < postSoftSternumClearM) postSoftSternumClearM = c;
                                if (c < 0f) postSoftSternumPen++;
                            }

                            // Cleavage gather & non-penetration / skin strain audit (hanging dome region: bottom 7cm of breasts)
                            if (breastLeftIndices.Count > 0 && breastRightIndices.Count > 0 && frameBotY < float.PositiveInfinity)
                            {
                                float domeMaxY = frameBotY + 0.075f;
                                float maxLX = float.NegativeInfinity, minRX = float.PositiveInfinity;
                                float sumLX = 0f, sumRX = 0f;
                                int cntL = 0, cntR = 0, frameCross = 0;
                                float midX = plugBaseW.x;
                                for (int i = 0; i < breastLeftIndices.Count; i++)
                                {
                                    Vector3 lv = verts[breastLeftIndices[i]];
                                    sumLX += lv.x; cntL++;
                                    if (lv.x > midX + 0.002f) frameCross++;
                                    if (lv.y <= domeMaxY && lv.x > maxLX) maxLX = lv.x;
                                }
                                for (int i = 0; i < breastRightIndices.Count; i++)
                                {
                                    Vector3 rv = verts[breastRightIndices[i]];
                                    sumRX += rv.x; cntR++;
                                    if (rv.x < midX - 0.002f) frameCross++;
                                    if (rv.y <= domeMaxY && rv.x < minRX) minRX = rv.x;
                                }
                                if (frameCross > maxCrossVerts) maxCrossVerts = frameCross;
                                if (maxLX > float.NegativeInfinity && minRX < float.PositiveInfinity)
                                {
                                    float gapMm = (minRX - maxLX) * 1000f;
                                    sumDomeGapMm += gapMm;
                                    if (gapMm < minDomeGapMm) minDomeGapMm = gapMm;
                                    if (gapMm > maxDomeGapMm) maxDomeGapMm = gapMm;
                                    sumCenterSepMm += ((sumRX / cntR) - (sumLX / cntL)) * 1000f;
                                    cleavSamples++;
                                }
                            }
                            for (int ei = 0; ei < breastEdgesA.Count; ei++)
                            {
                                float curL = Vector3.Distance(verts[breastEdgesA[ei]], verts[breastEdgesB[ei]]);
                                float ratio = curL / breastEdgesRestLen[ei];
                                if (ratio > maxBreastStrain) maxBreastStrain = ratio;
                            }

                            // Exact breast-to-supine-partner surface penetration audit (BOTH CPU raw AND exact GPU GPZ_Squish simulation)
                            if (partnerVertsForAudit.Count > 0)
                            {
                                Vector3 sqOriginW = (ctrl != null && ctrl.breastLeft != null && ctrl.breastRight != null)
                                    ? 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position)
                                    : plugBaseW + Vector3.up * 0.130f;
                                float sqFall = gpz != null ? gpz.externalUndersideFalloffMeters : 0.014f;
                                float sqLim  = gpz != null ? gpz.externalUndersideSquishMaxMeters : 0.062f;
                                float sqStr  = gpz != null ? gpz.externalUndersideSquishStrength : 1.0f;
                                float sqRad  = gpz != null ? gpz.externalUndersidePlateRadiusMeters : 0.26f;
                                float sqSpr  = gpz != null ? gpz.externalUndersideSpreadBulge : 0.62f;
                                float sqStop = Mathf.Clamp(sqOriginW.y - partnerSupportPlaneY, 0.012f, 0.26f);
                                float sqDepth = 0.28f;

                                int framePenVerts = 0;
                                int frameGpuPenVerts = 0;
                                for (int idx = 0; idx < breastVertIndices.Count; idx++)
                                {
                                    Vector3 bv = verts[breastVertIndices[idx]];

                                    // Exact replica of custom_insert.hlsl GPZ_SquishRay + GPZ_SquishPush (SqC Ray A, D = (0,-1,0), facing = 0)
                                    Vector3 bvGpu = bv;
                                    {
                                        Vector3 v = bv - sqOriginW;
                                        float d = -v.y; // dot(v, (0,-1,0))
                                        float over = d - sqStop;
                                        if (over > -sqFall)
                                        {
                                            Vector3 lat = new Vector3(v.x, 0f, v.z);
                                            float r = lat.magnitude;
                                            float wPlate = 1.0f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((r - sqRad * 0.7f) / Mathf.Max(1e-4f, sqRad * 0.3f)));
                                            float kDepth = 1.0f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d - sqDepth) / Mathf.Max(1e-4f, sqDepth * 0.25f)));
                                            float kLim   = 1.0f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((over - sqLim) / Mathf.Max(1e-4f, sqLim * 0.5f)));
                                            float sqK = Mathf.Clamp01(sqStr) * wPlate * kDepth * kLim;
                                            if (sqK > 0f)
                                            {
                                                float h = Mathf.Clamp01(0.5f + 0.5f * over / Mathf.Max(1e-5f, sqFall));
                                                float s = over * h + sqFall * h * (1.0f - h);
                                                float push = Mathf.Min(s * sqK, sqLim);
                                                if (push > 1e-6f)
                                                {
                                                    if (push * 1000f > gpuMaxSquishMm) gpuMaxSquishMm = push * 1000f;
                                                    bvGpu.y += push;
                                                    if (r > 1e-5f)
                                                    {
                                                        float sprW = Mathf.Clamp01(r / Mathf.Max(1e-4f, sqRad * 0.3f));
                                                        bvGpu += (lat / r) * (push * sqSpr * sprW);
                                                    }
                                                }
                                            }
                                        }
                                    }

                                    float localTopY = -1f;
                                    for (int pi = 0; pi < partnerVertsForAudit.Count; pi++)
                                    {
                                        Vector3 pw = partnerVertsForAudit[pi];
                                        float ddx = pw.x - bvGpu.x;
                                        float ddz = pw.z - bvGpu.z;
                                        if (ddx * ddx + ddz * ddz < 0.022f * 0.022f && pw.y > localTopY)
                                            localTopY = pw.y;
                                    }
                                    if (localTopY > 0f)
                                    {
                                        if (localTopY < partnerSurfYMin) partnerSurfYMin = localTopY;
                                        if (localTopY > partnerSurfYMax) partnerSurfYMax = localTopY;
                                        if (bv.x < plugBaseW.x && localTopY > partnerSurfYLeftMax) partnerSurfYLeftMax = localTopY;
                                        if (bv.x >= plugBaseW.x && localTopY > partnerSurfYRightMax) partnerSurfYRightMax = localTopY;
                                        float gapMm = (bv.y - localTopY) * 1000f;
                                        if (gapMm < minBreastPartnerGapMm)
                                        {
                                            minBreastPartnerGapMm = gapMm;
                                            worstPenBreastPos = bv;
                                            worstPenPartnerY = localTopY;
                                        }
                                        if (gapMm < 0f) framePenVerts++;

                                        float gpuGapMm = (bvGpu.y - localTopY) * 1000f;
                                        if (gpuGapMm < gpuMinBreastPartnerGapMm) gpuMinBreastPartnerGapMm = gpuGapMm;
                                        if (gpuGapMm < 0f) frameGpuPenVerts++;
                                    }
                                }
                                if (framePenVerts > maxPartnerPenVerts) maxPartnerPenVerts = framePenVerts;
                                if (frameGpuPenVerts > gpuMaxPartnerPenVerts) gpuMaxPartnerPenVerts = frameGpuPenVerts;

                                // Honest FULL-BODY + REAL _GPZ_Mask UV audit across ALL wB >= 0.05 vertices vs ALL partnerAllVertsFull (no Z truncation!)
                                int frameRealGpuPen = 0;
                                int frameTransPen = 0;
                                for (int idx = 0; idx < breastAllMaskAuditIndices.Count; idx++)
                                {
                                    Vector3 bv = verts[breastAllMaskAuditIndices[idx]];
                                    float maskVal = breastAllMaskValues[idx];
                                    float wBVal = breastAllWeights[idx];
                                    if (bv.z > breastMaxZObserved) breastMaxZObserved = bv.z;
                                    if (bv.z < breastMinZObserved) breastMinZObserved = bv.z;

                                    Vector3 bvGpu = bv;
                                    if (maskVal > 0.001f)
                                    {
                                        Vector3 v = bv - sqOriginW;
                                        float d = -v.y;
                                        float over = d - sqStop;
                                        if (over > -sqFall)
                                        {
                                            Vector3 lat = new Vector3(v.x, 0f, v.z);
                                            float r = lat.magnitude;
                                            float wPlate = 1.0f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((r - sqRad * 0.7f) / Mathf.Max(1e-4f, sqRad * 0.3f)));
                                            float kDepth = 1.0f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d - sqDepth) / Mathf.Max(1e-4f, sqDepth * 0.25f)));
                                            float kLim   = 1.0f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((over - sqLim) / Mathf.Max(1e-4f, sqLim * 0.5f)));
                                            float sqK = Mathf.Clamp01(sqStr) * wPlate * maskVal * kDepth * kLim;
                                            if (sqK > 0f)
                                            {
                                                float h = Mathf.Clamp01(0.5f + 0.5f * over / Mathf.Max(1e-5f, sqFall));
                                                float s = over * h + sqFall * h * (1.0f - h);
                                                float push = Mathf.Min(s * sqK, sqLim);
                                                if (push > 1e-6f)
                                                {
                                                    bvGpu.y += push;
                                                    if (r > 1e-5f)
                                                    {
                                                        float sprW = Mathf.Clamp01(r / Mathf.Max(1e-4f, sqRad * 0.3f));
                                                        bvGpu += (lat / r) * (push * sqSpr * sprW);
                                                    }
                                                }
                                            }
                                        }
                                    }

                                    // Check against ENTIRE partner mesh (groin, belly, ribcage, pecs, thighs, arms!)
                                    float fullTopY = -1f, fullBotY = 999f;
                                    for (int pi = 0; pi < partnerAllVertsFull.Count; pi++)
                                    {
                                        Vector3 pw = partnerAllVertsFull[pi];
                                        float ddx = pw.x - bvGpu.x;
                                        float ddz = pw.z - bvGpu.z;
                                        if (ddx * ddx + ddz * ddz < 0.022f * 0.022f)
                                        {
                                            if (pw.y > fullTopY) fullTopY = pw.y;
                                            if (pw.y < fullBotY) fullBotY = pw.y;
                                        }
                                    }
                                    if (fullTopY > 0f)
                                    {
                                        if (fullTopY > fullPartnerMaxYUnderBreasts) fullPartnerMaxYUnderBreasts = fullTopY;
                                        if (bv.y < fullTopY && maskVal < maskMinOnCpuPen) maskMinOnCpuPen = maskVal;
                                        if (bvGpu.y < fullTopY && bvGpu.y >= fullBotY - 0.015f)
                                        {
                                            frameRealGpuPen++;
                                            if (wBVal < 0.25f) frameTransPen++;
                                            if (maskVal < maskMinOnGpuPen) maskMinOnGpuPen = maskVal;
                                        }
                                        float realGapMm = (bvGpu.y - fullTopY) * 1000f;
                                        if (realGapMm < realMaskedGpuMinGapMm)
                                        {
                                            realMaskedGpuMinGapMm = realGapMm;
                                            worstRealGpuPos = bvGpu;
                                            worstRealGpuPartnerY = fullTopY;
                                            worstRealGpuMask = maskVal;
                                            worstRealGpuWB = wBVal;
                                            int origVi = breastAllMaskAuditIndices[idx];
                                            if (uv0sForLog != null && origVi < uv0sForLog.Length) worstRealGpuUV = uv0sForLog[origVi];
                                        }
                                    }
                                }
                                if (frameRealGpuPen > realMaskedGpuMaxPenVerts) realMaskedGpuMaxPenVerts = frameRealGpuPen;
                                if (frameTransPen > realMaskedTransPenVerts) realMaskedTransPenVerts = frameTransPen;
                            }

                            // Exact Milltina leg (thigh/knee/shin/foot) vs ALL supine partner body/pelvis/leg 3D intersection audit
                            // (Immune to normal flips: checks whether any Milltina leg vertex sits strictly inside the supine
                            //  partner's [localBotY .. localTopY] solid column at (lv.x, lv.z), else tracks true 3D Euclidean clearance!)
                            if (lkT != null && rkT != null) auditKneeZAvg += 0.5f * (lkT.position.z + rkT.position.z);
                            if (legVertIndices.Count > 0 && partnerAllVertsFull.Count > 0 && (k % 2 == 0))
                            {
                                int frameLegPen = 0;
                                int legStep = Mathf.Max(1, legVertIndices.Count / 700);
                                for (int li = 0; li < legVertIndices.Count; li += legStep)
                                {
                                    Vector3 lv = verts[legVertIndices[li]];
                                    float localTopY = -1f, localBotY = 999f;
                                    Vector3 topP = Vector3.zero;
                                    float best3DSq = float.PositiveInfinity;
                                    Vector3 nearestP = Vector3.zero;
                                    for (int pi = 0; pi < partnerAllVertsFull.Count; pi++)
                                    {
                                        Vector3 pw = partnerAllVertsFull[pi];
                                        float dx = lv.x - pw.x;
                                        float dz = lv.z - pw.z;
                                        float xzSq = dx * dx + dz * dz;
                                        if (xzSq < 0.018f * 0.018f)
                                        {
                                            if (pw.y > localTopY) { localTopY = pw.y; topP = pw; }
                                            if (pw.y < localBotY) localBotY = pw.y;
                                        }
                                        float dy = lv.y - pw.y;
                                        float dSq = xzSq + dy * dy;
                                        if (dSq < best3DSq) { best3DSq = dSq; nearestP = pw; }
                                    }
                                    float signedMm;
                                    Vector3 refP;
                                    if (localTopY > 0f && lv.y < localTopY && lv.y >= localBotY - 0.010f)
                                    {
                                        // Strictly INSIDE partner's solid body column!
                                        signedMm = (lv.y - localTopY) * 1000f;
                                        refP = topP;
                                        frameLegPen++;
                                    }
                                    else
                                    {
                                        signedMm = Mathf.Sqrt(best3DSq) * 1000f;
                                        refP = nearestP;
                                    }
                                    if (signedMm < minLegPartnerSignedMm)
                                    {
                                        minLegPartnerSignedMm = signedMm;
                                        worstLegPenPos = lv;
                                        worstLegPartnerPos = refP;
                                    }
                                }
                                if (frameLegPen > maxLegPartnerPenVerts) maxLegPartnerPenVerts = frameLegPen;
                            }
                        }
                    }

                    plugRes.DentActiveFrames = dentActiveFrames;
                    plugRes.DentDepthMinMm = dentActiveFrames > 0 ? dentMinMm : 0f;
                    plugRes.DentDepthMaxMm = dentActiveFrames > 0 ? dentMaxMm : 0f;
                    plugRes.MaxSocketLatDistMm = maxLatDistMm;
                    plugRes.MaxPlugContactPenMm = maxPlugPenMm;
                    plugRes.MaxBreastSquish = maxSq;
                    plugRes.MinBreastNearPlugVerts = minNearVerts < int.MaxValue ? minNearVerts : 0;
                    plugRes.MaxBreastNearPlugVerts = maxNearVerts;
                    plugRes.MinBreastSkinToPlugMm = minSkinClearMm < float.PositiveInfinity ? minSkinClearMm : 999f;
                    plugRes.MaxBreastSkinToPlugMm = maxSkinClearMm > float.NegativeInfinity ? maxSkinClearMm : 999f;
                    if (postSoftSternumClearM < float.PositiveInfinity)
                    {
                        plugRes.MinTorsoClearAllMm = postSoftSternumClearM * 1000f;
                        plugRes.FinalSternumPenVerts = postSoftSternumPen;
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_PLUG_BREAST_SPAN: Variant={8} ChestDeltaY={9:+0.0;-0.0}mm(Achieved={10:+0.0;-0.0}mm ArmReachMax={11:F3} HandYMax={12:F3}m) | TrueBreastBotY=[{0:F3}..{1:F3}]m BreastAvgZ=[{2:F3}..{3:F3}]m PlugZ=[{4:F3}..{5:F3}]m PlugY=[{6:F3}..{7:F3}]m",
                        trueBreastBotYMin, trueBreastBotYMax, breastMidZMin, breastMidZMax,
                        plugBaseW.z, solvedTipW.z, plugBaseW.y, solvedTipW.y,
                        ctrl != null ? ctrl.bodyShape.ToString() : "Unknown",
                        chestHeightDeltaY * 1000f, achievedDeltaYLast * 1000f, maxArmReachObs, auditHandYMax));
                    float handLiftMm = (auditHandYMin < float.PositiveInfinity && auditHandYMax > float.NegativeInfinity)
                        ? (auditHandYMax - auditHandYMin) * 1000f : 0f;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_PLUG_BREAST_PEN_AUDIT: CpuPenMax={0:F1}mm(Verts={1}) | PastPlugEdge={11} CrossPlugMax={5}(MaxCross={6:F1}mm) CleavMidXShift={12:F1}mm PlugYawMax={18:F1}deg [Peak ChestX={13:+0.0;-0.0} SockX={14:+0.0;-0.0} CleavMidX={15:+0.0;-0.0} L={16:+0.0;-0.0} R={17:+0.0;-0.0}mm] | HandY=[{7:F4}..{8:F4}]m Lift={9:F1}mm ArmReachMax={10:F3}",
                        cpuBreastPlugPenMaxMm, cpuBreastPlugPenVertsMax,
                        gpuDentPlugPenMaxMm, gpuDentPlugPenVertsMax, gpuDentPierceVertsMax,
                        crossPlugVertsMax, crossPlugMaxMm,
                        auditHandYMin < float.PositiveInfinity ? auditHandYMin : 0f,
                        auditHandYMax > float.NegativeInfinity ? auditHandYMax : 0f,
                        handLiftMm, maxArmReachObs, pastPlugEdgeVertsMax, cleavMidXShiftMaxMm,
                        peakChestXMm, peakSockXMm, peakCleavMidXMm, peakLXMm, peakRXMm, plugYawMaxAbsDeg));
                    if (cleavSamples > 0)
                    {
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_CLEAV_GATHER_DIAG: DomeCleavGapAvg={0:+0.0;-0.0}mm Range=[{1:+0.0;-0.0}..{2:+0.0;-0.0}]mm CenterSepAvg={3:F1}mm CrossVertsMax={4} MaxBreastStrain={5:F2}x",
                            sumDomeGapMm / cleavSamples, minDomeGapMm, maxDomeGapMm,
                            sumCenterSepMm / cleavSamples, maxCrossVerts, maxBreastStrain));
                    }
                    if (minBreastPartnerGapMm < float.PositiveInfinity)
                    {
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_BREAST_PARTNER_AUDIT: SupportPlaneY={10:F3}m | CpuMinGap={0:+0.0;-0.0}mm CpuPenVertsMax={1} | GpuMinGap={11:+0.0;-0.0}mm GpuPenVertsMax={12} GpuMaxSquish={13:F1}mm | PartnerTopY=[{2:F3}..{3:F3}]m (LMax={4:F3} RMax={5:F3}) WorstCpuAt=({6:F3},{7:F3},{8:F3}) vs PartnerY={9:F3}",
                            minBreastPartnerGapMm, maxPartnerPenVerts,
                            partnerSurfYMin, partnerSurfYMax, partnerSurfYLeftMax, partnerSurfYRightMax,
                            worstPenBreastPos.x, worstPenBreastPos.y, worstPenBreastPos.z, worstPenPartnerY,
                            partnerSupportPlaneY, gpuMinBreastPartnerGapMm, gpuMaxPartnerPenVerts, gpuMaxSquishMm));
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_BREAST_REAL_MASK_AUDIT: Shader={0} NoSquishKw={1} MatSqEn={2:F0} MaskTex={3} | AllBreastZ=[{4:F3}..{5:F3}]m (PlugZ={6:F3}m) FullPartnerMaxYUnderBreasts={7:F3}m | MaskMinOnCpuPen={8:F3} MaskMinOnGpuPen={9:F3} | RealMaskedGpuMinGap={10:+0.0;-0.0}mm RealGpuPenVertsMax={11} (TransZone={12}) WorstRealGpuAt=({13:F3},{14:F3},{15:F3}) vs PartnerY={16:F3} (Mask={17:F3} wB={18:F2} UV=({19:F4},{20:F4}))",
                            bodyMatShaderName, bodyMatHasNoSquishKw, bodyMatSquishEnable, gpzMaskName,
                            breastMinZObserved, breastMaxZObserved, plugBaseW.z, fullPartnerMaxYUnderBreasts,
                            maskMinOnCpuPen, maskMinOnGpuPen,
                            realMaskedGpuMinGapMm, realMaskedGpuMaxPenVerts, realMaskedTransPenVerts,
                            worstRealGpuPos.x, worstRealGpuPos.y, worstRealGpuPos.z, worstRealGpuPartnerY,
                            worstRealGpuMask, worstRealGpuWB, worstRealGpuUV.x, worstRealGpuUV.y));
                    }
                    if (minLegPartnerSignedMm < float.PositiveInfinity)
                    {
                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SUPINE_LEG_PARTNER_AUDIT: MilltinaKneeZ={0:F3}m PartnerGroinZ={1:F3}m | LegToPartnerMinSigned={2:+0.0;-0.0}mm LegPenVertsMax={3} WorstLegAt=({4:F3},{5:F3},{6:F3}) PartnerAt=({7:F3},{8:F3},{9:F3})",
                            auditKneeZAvg / sampleN, plugBaseW.z, minLegPartnerSignedMm, maxLegPartnerPenVerts,
                            worstLegPenPos.x, worstLegPenPos.y, worstLegPenPos.z,
                            worstLegPartnerPos.x, worstLegPartnerPos.y, worstLegPartnerPos.z));
                    }
                }
                finally
                {
                    if (auditGraph.IsValid()) auditGraph.Destroy();
                    UnityEngine.Object.DestroyImmediate(tmpPlugGo);
                    if (ctrl != null)
                    {
                        ctrl.ClearExternalPlugCapsule();
                        ctrl.ClearExternalSupportSurface();
                    }
                    if (gpz != null)
                    {
                        gpz.activeSocketMode = CleavageSocketMode.None;
                        gpz.worldPlugTransform = null;
                        gpz.SetExternalUndersideSquishPlane(false);
                    }
                }
            }

            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                "SUPINE_PLUG_DIAG: Mode=Vertical Len={0:F1}mm Rad={1:F1}mm Base=({2:F3},{3:F3},{4:F3}) Tip=({5:F3},{6:F3},{7:F3}) Axis=({8:F3},{9:F3},{10:F3}) | Upright0degSternumClear={11:+0.0;-0.0}mm(PenVerts={12}) -> SolvedHeadTilt={13:F1}deg FinalSternumClear={14:+0.0;-0.0}mm AllTorsoMinClear={15:+0.0;-0.0}mm PenVerts={16}",
                plugLen * 1000f, plugRad * 1000f,
                plugBaseW.x, plugBaseW.y, plugBaseW.z,
                solvedTipW.x, solvedTipW.y, solvedTipW.z,
                solvedAxisW.x, solvedAxisW.y, solvedAxisW.z,
                plugRes.UprightMinSternumClearMm, plugRes.UprightSternumPenVerts,
                plugRes.SolvedTiltHeadDeg, plugRes.FinalMinSternumClearMm, plugRes.MinTorsoClearAllMm, plugRes.FinalSternumPenVerts));

            if (runGpzAudit)
            {
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SUPINE_PLUG_GPZ_DIAG: DentFrames={0}/{1} DentDepth=[{2:F1}..{3:F1}]mm MaxSockLat={4:F1}mm | SoftBodyMaxPen={5:F1}mm MaxSquish={6:F3} | BreastDentZoneVerts=[{7}..{8}] BreastSkinToPlug=[{9:+0.0;-0.0}..{10:+0.0;-0.0}]mm",
                    plugRes.DentActiveFrames, plugRes.AuditFrames,
                    plugRes.DentDepthMinMm, plugRes.DentDepthMaxMm, plugRes.MaxSocketLatDistMm,
                    plugRes.MaxPlugContactPenMm, plugRes.MaxBreastSquish,
                    plugRes.MinBreastNearPlugVerts, plugRes.MaxBreastNearPlugVerts,
                    plugRes.MinBreastSkinToPlugMm, plugRes.MaxBreastSkinToPlugMm));
            }

            return plugRes;
            }
            finally
            {
                if (readableMaskTex != null) UnityEngine.Object.DestroyImmediate(readableMaskTex);
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                milltinaAnimator.enabled = prevEnabled;
                milltinaAnimator.applyRootMotion = prevRootMotion;
                milltinaAnimator.cullingMode = prevCulling;
            }
        }

        /// <summary>
        /// Creates a visual GPZ Vertical capsule plug GameObject matching the exact solved pose &amp; dimensions.
        /// Caller owns destroying the returned GameObject &amp; Material.
        /// </summary>
        public static GameObject CreateSupineVerticalPlugVisual(SupineVerticalPlugResult plugRes, out Material plugMat)
        {
            var root = new GameObject("__PreviewSupineVerticalPlug");
            root.transform.position = plugRes.PlugBaseWorld;
            root.transform.rotation = plugRes.PlugRotationWorld;

            var capGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            capGo.name = "SupineVerticalPlugCapsule";
            var col = capGo.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);
            capGo.transform.SetParent(root.transform, false);
            capGo.transform.localPosition = new Vector3(0f, 0f, plugRes.PlugLengthM * 0.5f);
            capGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            capGo.transform.localScale = new Vector3(plugRes.PlugRadiusM * 2f, plugRes.PlugLengthM * 0.5f, plugRes.PlugRadiusM * 2f);

            Shader litSh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            plugMat = new Material(litSh);
            if (plugMat.HasProperty("_BaseColor")) plugMat.SetColor("_BaseColor", new Color(0.84f, 0.78f, 0.76f, 1.0f));
            if (plugMat.HasProperty("_Color")) plugMat.SetColor("_Color", new Color(0.84f, 0.78f, 0.76f, 1.0f));
            if (plugMat.HasProperty("_Smoothness")) plugMat.SetFloat("_Smoothness", 0.25f);
            capGo.GetComponent<MeshRenderer>().sharedMaterial = plugMat;
            return root;
        }

        private static float DistPointToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-10f) return Vector3.Distance(p, a);
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq);
            return Vector3.Distance(p, a + ab * t);
        }

        private static Vector3[] BakeWorldVerts(SkinnedMeshRenderer smr, Mesh tmpBake)
        {
            smr.BakeMesh(tmpBake, true);
            var verts = tmpBake.vertices;
            var mat = smr.transform.localToWorldMatrix;
            for (int i = 0; i < verts.Length; i++)
                verts[i] = mat.MultiplyPoint3x4(verts[i]);
            return verts;
        }

        private static Vector3[] BakeMilltinaWorldVerts(SkinnedMeshRenderer smr, Mesh tmpBake)
        {
            smr.BakeMesh(tmpBake, false);
            var verts = tmpBake.vertices;
            var mat = smr.transform.localToWorldMatrix;
            for (int i = 0; i < verts.Length; i++)
                verts[i] = mat.MultiplyPoint3x4(verts[i]);
            return verts;
        }

        private static void PoseSupineLegOutward(Transform upperLeg, Transform knee, Vector3 pelvisCenter, float spreadDeg)
        {
            if (upperLeg == null || knee == null || Mathf.Abs(spreadDeg) < 0.01f) return;
            Quaternion origRot = upperLeg.rotation;
            float sideSign = upperLeg.position.x >= pelvisCenter.x ? 1f : -1f;

            // Test +spreadDeg vs -spreadDeg around world +Y and pick the one that pushes knee OUTWARD away from pelvisCenter.x
            upperLeg.rotation = Quaternion.AngleAxis(spreadDeg, Vector3.up) * origRot;
            float outPlus = (knee.position.x - pelvisCenter.x) * sideSign;
            upperLeg.rotation = Quaternion.AngleAxis(-spreadDeg, Vector3.up) * origRot;
            float outMinus = (knee.position.x - pelvisCenter.x) * sideSign;

            float bestAngle = outPlus >= outMinus ? spreadDeg : -spreadDeg;
            upperLeg.rotation = Quaternion.AngleAxis(bestAngle, Vector3.up) * origRot;

            // Gentle natural outward roll of thigh (~10 deg) so feet relax slightly outward
            Vector3 thighAxis = (knee.position - upperLeg.position).normalized;
            if (thighAxis.sqrMagnitude > 1e-5f)
            {
                Quaternion baseR = upperLeg.rotation;
                upperLeg.rotation = Quaternion.AngleAxis(sideSign * 10f, thighAxis) * baseR;
            }
        }

        private static void PoseSupineArmRelaxed(Transform upperArm, Transform lowerArm, Transform hand, float armDownDeg)
        {
            if (upperArm == null || lowerArm == null || Mathf.Abs(armDownDeg) < 0.01f) return;
            Quaternion origRot = upperArm.rotation;
            Transform tip = hand != null ? hand : lowerArm;

            // Test +armDownDeg vs -armDownDeg around world +Y and pick the one that swings hand toward -Z (down alongside torso)
            upperArm.rotation = Quaternion.AngleAxis(armDownDeg, Vector3.up) * origRot;
            float zPlus = tip.position.z;
            upperArm.rotation = Quaternion.AngleAxis(-armDownDeg, Vector3.up) * origRot;
            float zMinus = tip.position.z;

            float bestAngle = zPlus <= zMinus ? armDownDeg : -armDownDeg;
            upperArm.rotation = Quaternion.AngleAxis(bestAngle, Vector3.up) * origRot;
        }

        /// <summary>
        /// Real RTX GPU orthographic side-view verification of GPZ_Squish underside flattening:
        /// renders Milltina_body alone with Squish OFF vs Squish ON, and SupinePartner alone from the exact same
        /// orthographic side camera to prove directly from rendered GPU pixels whether GPZ_Squish executes and
        /// keeps Milltina's breasts strictly above the supine partner's body silhouette.
        /// </summary>
        private static void VerifyGpuUndersideSquishOrtho(
            GameObject milltinaGo,
            Animator milltinaAnimator,
            SoftBodyBreastController ctrl,
            GPZOpenXRContactBridge gpz,
            VRMSpringBone[] springBones,
            AnimationClip referenceClip,
            SupinePlacementResult supineRes,
            SupineVerticalPlugResult plugRes,
            float breastPushGain,
            float breastSquishGain,
            float chestHeightDeltaY,
            float kneeBackShift)
        {
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                throw new InvalidOperationException("GPU rendering is required (-Graphics). Run scripts/unity_batch.ps1 with -Graphics.");
            if (milltinaGo == null || milltinaAnimator == null || gpz == null || referenceClip == null) return;
            SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
            if (bodySmr == null) return;

            bool prevForceRecalc = bodySmr.forceMatrixRecalculationPerRender;
            bool prevUpdateOffscreen = bodySmr.updateWhenOffscreen;
            SkinQuality prevQuality = bodySmr.quality;
            bodySmr.forceMatrixRecalculationPerRender = true;
            bodySmr.updateWhenOffscreen = true;
            bodySmr.quality = SkinQuality.Bone4;

            var guardSmrList = new List<SkinnedMeshRenderer> { bodySmr };
            if (supineRes.Renderers != null)
            {
                foreach (var pr in supineRes.Renderers)
                    if (pr != null) guardSmrList.Add(pr);
            }
            var swappedMats = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(guardSmrList.ToArray());

            Transform lLowArm = milltinaAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rLowArm = milltinaAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Vector3 savedLLAScale = lLowArm != null ? lLowArm.localScale : Vector3.one;
            Vector3 savedRLAScale = rLowArm != null ? rLowArm.localScale : Vector3.one;

            CleavageSocketMode prevSocketMode = gpz.activeSocketMode;
            Transform prevWorldPlug = gpz.worldPlugTransform;
            bool prevSoftTilt = gpz.enableSoftPlugTilt;
            bool prevCleavDent = gpz.enableCleavageDent;
            bool prevRodShadow = gpz.enableRodShadow;

            var tmpPlugGo = new GameObject("__GpuVerifyPlug");
            tmpPlugGo.transform.position = plugRes.PlugBaseWorld;
            tmpPlugGo.transform.rotation = plugRes.PlugRotationWorld;

            var camGo = new GameObject("__GpuVerifyOrthoCam");
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            float orthoHalfH = 0.22f; // Y span = 0.44m centered at y = 0.22m -> [0.00m .. 0.44m]
            cam.orthographicSize = orthoHalfH;
            cam.aspect = 1.0f;        // Z span = 0.44m centered at plugBase.z + 0.08m -> [-0.14m .. +0.30m]
            // Full breast-width slab (forearms temporarily collapsed during ortho capture so 100% of PlusXL breast width is visible!)
            cam.nearClipPlane = 1.50f - 0.18f;
            cam.farClipPlane  = 1.50f + 0.18f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            float centerY = 0.22f;
            float centerZ = plugRes.PlugBaseWorld.z + 0.08f;
            camGo.transform.position = new Vector3(plugRes.PlugBaseWorld.x + 1.5f, centerY, centerZ);
            camGo.transform.LookAt(new Vector3(plugRes.PlugBaseWorld.x, centerY, centerZ), Vector3.up);

            int resPx = 256;
            var rt = new RenderTexture(resPx, resPx, 24, RenderTextureFormat.ARGB32);
            var tex = new Texture2D(resPx, resPx, TextureFormat.RGBA32, false);
            cam.targetTexture = rt;

            var allSceneRenderers = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None);
            var savedEnabled = new bool[allSceneRenderers.Length];
            for (int i = 0; i < allSceneRenderers.Length; i++)
            {
                savedEnabled[i] = allSceneRenderers[i].enabled;
                allSceneRenderers[i].enabled = false;
            }

            var graph = PlayableGraph.Create("GpuVerifyOrthoGraph");
            try
            {
                graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                var aOut = AnimationPlayableOutput.Create(graph, "Anim", milltinaAnimator);
                var aPlay = AnimationClipPlayable.Create(graph, referenceClip);
                aPlay.SetApplyFootIK(true);
                aPlay.SetApplyPlayableIK(false);
                aOut.SetSourcePlayable(aPlay);
                graph.Play();

                float dt = 1f / 30f;
                float clipLen = Mathf.Max(0.1f, referenceClip.length);
                if (ctrl != null)
                {
                    ctrl.SetExternalPlugCapsule(plugRes.PlugBaseWorld, plugRes.PlugTipWorld, plugRes.PlugRadiusM, breastPushGain, breastSquishGain);
                    ctrl.SetExternalSupportSurface(plugRes.PartnerSupportSurfaceY, 0.14f, 0.35f);
                    ctrl.ResetSimulationState();
                }
                gpz.activeSocketMode = CleavageSocketMode.Vertical;
                gpz.worldPlugTransform = tmpPlugGo.transform;
                gpz.enableSoftPlugTilt = false;
                gpz.enableCleavageDent = true;
                gpz.enableRodShadow = true;

                // Settle to deepest breast-hang frame (~t = 0.5 * clipLen or scan 24 frames for lowest CPU breast Y)
                for (int w = 0; w < 24; w++)
                {
                    aPlay.SetTime((w * dt) % clipLen);
                    graph.Evaluate(0f);
                    AllFoursUpperBodyPostureRig.ApplyUpperBodyHeightDelta(milltinaAnimator, chestHeightDeltaY, out _, out _, kneeBackShiftMeters: kneeBackShift);
                    if (springBones != null)
                        foreach (var sb in springBones) if (sb != null && sb.isActiveAndEnabled) sb.ManualUpdate(dt);
                    if (ctrl != null) ctrl.StepSoftBody(dt);
                    gpz.ApplyGPZContactsToRenderer();
                }

                // Progressive GPU warm-up (empty render first)
                cam.Render();
                GL.Flush();

                Color32[] RenderAndRead()
                {
                    cam.Render();
                    RenderTexture.active = rt;
                    tex.ReadPixels(new Rect(0, 0, resPx, resPx), 0, 0, false);
                    tex.Apply(false, false);
                    RenderTexture.active = null;
                    GL.Flush();
                    return tex.GetPixels32();
                }

                // 1) Render SupinePartner silhouette alone
                if (supineRes.Renderers != null)
                    foreach (var pr in supineRes.Renderers) if (pr != null) pr.enabled = true;
                var pxPartner = RenderAndRead();
                if (supineRes.Renderers != null)
                    foreach (var pr in supineRes.Renderers) if (pr != null) pr.enabled = false;

                // Temporarily collapse Milltina's forearms/legs out of the side-ortho silhouette so ONLY her chest/breasts are measured
                if (lLowArm != null) lLowArm.localScale = Vector3.zero;
                if (rLowArm != null) rLowArm.localScale = Vector3.zero;

                // Log all bodySmr materials & submesh count
                var matInfos = new List<string>();
                for (int mi = 0; mi < bodySmr.sharedMaterials.Length; mi++)
                {
                    var sm = bodySmr.sharedMaterials[mi];
                    if (sm == null) { matInfos.Add($"[{mi}]=NULL"); continue; }
                    string mName = sm.HasProperty("_GPZ_Mask") && sm.GetTexture("_GPZ_Mask") != null ? sm.GetTexture("_GPZ_Mask").name : "None";
                    matInfos.Add($"[{mi}]={sm.name}({(sm.shader != null ? sm.shader.name : "null")},NoSq={sm.IsKeywordEnabled("GPZ_NO_SQUISH")},Mask={mName})");
                }
                Debug.Log($"SUPINE_GPU_MATS: Submeshes={bodySmr.sharedMesh.subMeshCount} Mats={string.Join("; ", matInfos)} | SquishDistL={gpz.LastSquishDistL:F4}");

                // 2) Render Milltina_body alone with Squish OFF
                bodySmr.enabled = true;
                gpz.SetExternalUndersideSquishPlane(false);
                gpz.ApplyGPZContactsToRenderer();
                var pxOff = RenderAndRead();

                // 3) Render Milltina_body alone with Squish ON (exact production parameters)
                gpz.SetExternalUndersideSquishPlane(true, plugRes.PartnerSupportSurfaceY, 1.0f, 0.062f, 0.008f, 0.65f, 0.26f);
                gpz.ApplyGPZContactsToRenderer();
                var pxOn = RenderAndRead();

                // 4) Diagnostic test: override _VRChatContact_Data_GPZ_SqC[8].y = 1.0f (non-denormal float!) to test GPU FTZ hypothesis
                var testMpb = new MaterialPropertyBlock();
                bodySmr.GetPropertyBlock(testMpb);
                var testDat = new Vector4[9];
                testDat[8] = new Vector4(0f, 1.0f, 0f, 0f);
                testMpb.SetVectorArray("_VRChatContact_Data_GPZ_SqC", testDat);
                bodySmr.SetPropertyBlock(testMpb);
                var pxOnNonDenorm = RenderAndRead();

                // 5) Diagnostic test: also override _GPZ_Mask = whiteTexture to isolate mask holes vs shader math
                testMpb.SetTexture("_GPZ_Mask", Texture2D.whiteTexture);
                bodySmr.SetPropertyBlock(testMpb);
                var pxOnWhiteMask = RenderAndRead();

                // Restore production MPB
                gpz.ApplyGPZContactsToRenderer();

                void EvalSilhouette(string tag, Color32[] pxBody, Color32[] pxRefOff)
                {
                    float zMin = plugRes.PlugBaseWorld.z - 0.10f;
                    float zMax = plugRes.PlugBaseWorld.z + 0.22f;
                    float bMinY = 999f, pMaxY = 0f, minGap = 999f;
                    int ovCols = 0, dPx = 0;
                    float wZ = 0f, wBY = 0f, wPY = 0f;
                    for (int x = 0; x < resPx; x++)
                    {
                        float u = (x + 0.5f) / resPx;
                        float worldZ = centerZ + (u - 0.5f) * (2f * orthoHalfH);
                        if (worldZ < zMin || worldZ > zMax) continue;
                        float cP = -1f, cB = 999f;
                        for (int y = 0; y < resPx; y++)
                        {
                            int idx = y * resPx + x;
                            float v = (y + 0.5f) / resPx;
                            float worldY = centerY + (v - 0.5f) * (2f * orthoHalfH);
                            bool isP = (pxPartner[idx].r + pxPartner[idx].g + pxPartner[idx].b) > 15;
                            bool isB = (pxBody[idx].r + pxBody[idx].g + pxBody[idx].b) > 15;
                            bool isR = (pxRefOff[idx].r + pxRefOff[idx].g + pxRefOff[idx].b) > 15;
                            if (isB != isR) dPx++;
                            if (isP && worldY > cP) cP = worldY;
                            if (worldY >= 0.11f && worldY <= 0.34f && isB && worldY < cB) cB = worldY;
                        }
                        if (cP > pMaxY) pMaxY = cP;
                        if (cB < bMinY) bMinY = cB;
                        if (cP > 0f && cB < 900f)
                        {
                            float g = (cB - cP) * 1000f;
                            if (g < minGap) { minGap = g; wZ = worldZ; wBY = cB; wPY = cP; }
                            if (g < -1.0f) ovCols++;
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_GPU_ORTHO_{0}: MinY={1:F3}m MinGap={2:+0.0;-0.0}mm OverlapCols={3} DiffVsOffPx={4} WorstAtZ={5:F3}m(BodyY={6:F3} vs PartnerY={7:F3})",
                        tag, bMinY, minGap, ovCols, dPx, wZ, wBY, wPY));
                }

                EvalSilhouette("OFF", pxOff, pxOff);
                EvalSilhouette("PROD", pxOn, pxOff);
                EvalSilhouette("NONDENORM", pxOnNonDenorm, pxOff);
                EvalSilhouette("WHITEMASK", pxOnWhiteMask, pxOff);

                // Inspect EVERY Milltina_body vertex in the ortho corridor (|x|<=0.135, z in [zMin..zMax], y in [0.11..0.203])
                // regardless of wB, to find the EXACT vertices missed by Milltina_GPZ_BreastMask!
                {
                    var bMesh = new Mesh();
                    Texture2D rawPng = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                    try
                    {
                        bodySmr.BakeMesh(bMesh, false);
                        var bVerts = bMesh.vertices;
                        var bL2W = bodySmr.transform.localToWorldMatrix;
                        var sMesh = bodySmr.sharedMesh;
                        var uvs = sMesh.uv;
                        var bws = sMesh.boneWeights;
                        var bones = bodySmr.bones;
                        var bSet = new HashSet<int>();
                        if (ctrl != null && ctrl.breastLeft != null)
                        {
                            var tSet = new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true));
                            for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && tSet.Contains(bones[bi])) bSet.Add(bi);
                        }
                        if (ctrl != null && ctrl.breastRight != null)
                        {
                            var tSet = new HashSet<Transform>(ctrl.breastRight.GetComponentsInChildren<Transform>(true));
                            for (int bi = 0; bi < bones.Length; bi++) if (bones[bi] != null && tSet.Contains(bones[bi])) bSet.Add(bi);
                        }
                        // Load raw PNG bytes directly so there is ZERO Graphics.Blit Y-flip ambiguity!
                        string maskFullPath = Path.Combine(Application.dataPath, "GameCharacters/Milltina/Materials/Milltina_GPZ_BreastMask.png");
                        if (File.Exists(maskFullPath)) rawPng.LoadImage(File.ReadAllBytes(maskFullPath));

                        int totalLowVerts = 0, lowMaskVerts = 0, zeroMaskVerts = 0;
                        float minLowMask = 1f, minLowY = 999f;
                        var sampleLogs = new List<string>();
                        var zeroLogs = new List<string>();
                        for (int vi = 0; vi < bVerts.Length; vi++)
                        {
                            Vector3 wp = bL2W.MultiplyPoint3x4(bVerts[vi]);
                            if (Mathf.Abs(wp.x - plugRes.PlugBaseWorld.x) > 0.135f) continue;
                            if (wp.z < plugRes.PlugBaseWorld.z - 0.10f || wp.z > plugRes.PlugBaseWorld.z + 0.22f) continue;
                            if (wp.y < 0.11f || wp.y >= plugRes.PartnerSupportSurfaceY) continue;
                            totalLowVerts++;
                            Vector2 uv = vi < uvs.Length ? uvs[vi] : Vector2.zero;
                            float mDirect = rawPng.GetPixelBilinear(uv.x, uv.y).r;
                            float mFlipped = rawPng.GetPixelBilinear(uv.x, 1f - uv.y).r;
                            var bw = vi < bws.Length ? bws[vi] : default;
                            float wB = (bSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                     + (bSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                     + (bSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                     + (bSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (mDirect < 0.95f)
                            {
                                lowMaskVerts++;
                                string topBone = (bw.boneIndex0 >= 0 && bw.boneIndex0 < bones.Length && bones[bw.boneIndex0] != null) ? bones[bw.boneIndex0].name : "?";
                                if (mDirect < 0.05f)
                                {
                                    zeroMaskVerts++;
                                    if (zeroLogs.Count < 8)
                                    {
                                        zeroLogs.Add(string.Format(CultureInfo.InvariantCulture,
                                            "vi={0} pos=({1:F3},{2:F3},{3:F3}) uv=({4:F3},{5:F3}) mDir={6:F2} wB={7:F2} b0={8}({9:F2})",
                                            vi, wp.x, wp.y, wp.z, uv.x, uv.y, mDirect, wB, topBone, bw.weight0));
                                    }
                                }
                                if (mDirect < minLowMask) minLowMask = mDirect;
                                if (wp.y < minLowY) minLowY = wp.y;
                                if (sampleLogs.Count < 4)
                                {
                                    sampleLogs.Add(string.Format(CultureInfo.InvariantCulture,
                                        "vi={0} pos=({1:F3},{2:F3},{3:F3}) uv=({4:F3},{5:F3}) mDir={6:F2} wB={7:F2} b0={8}({9:F2})",
                                        vi, wp.x, wp.y, wp.z, uv.x, uv.y, mDirect, wB, topBone, bw.weight0));
                                }
                            }
                        }
                        Debug.Log($"SUPINE_GPU_MISSED_VERTS: TotalBelowPlane={totalLowVerts} LowMask(<0.95)={lowMaskVerts} ZeroMask(<0.05)={zeroMaskVerts} MinMask={minLowMask:F3} MinMissedY={minLowY:F3}m | ZeroSamples: {string.Join(" || ", zeroLogs)} | LowSamples: {string.Join(" || ", sampleLogs)}");
                    }
                    finally
                    {
                        UnityEngine.Object.DestroyImmediate(rawPng);
                        UnityEngine.Object.DestroyImmediate(bMesh);
                    }
                }

                if (lLowArm != null) lLowArm.localScale = savedLLAScale;
                if (rLowArm != null) rLowArm.localScale = savedRLAScale;

                // Measure breast Z corridor (exclude hands/knees: look only at Z within [plugBase.z - 0.12 .. plugBase.z + 0.24] and Y within [0.10 .. 0.34])
                float zColMin = plugRes.PlugBaseWorld.z - 0.10f;
                float zColMax = plugRes.PlugBaseWorld.z + 0.22f;
                float offMinY = 999f, onMinY = 999f, partnerMaxYInCorridor = 0f;
                float minColGapOffMm = 999f, minColGapOnMm = 999f;
                int overlapColsOff = 0, overlapColsOn = 0;
                int diffPixels = 0;
                float worstOnZ = 0f, worstOnBodyY = 0f, worstOnPartnerY = 0f;

                // Camera at +X looking toward -X: screen X=0 is right (+Z), screen X=resPx-1 is left (-Z)
                // Wait: cross(up=(0,1,0), forward=(-1,0,0)) = (0,0,+1) -> camera.right = +Z! So X=0 is -Z, X=resPx-1 is +Z!
                for (int x = 0; x < resPx; x++)
                {
                    float u = (x + 0.5f) / resPx;
                    float worldZ = centerZ + (u - 0.5f) * (2f * orthoHalfH);
                    if (worldZ < zColMin || worldZ > zColMax) continue;

                    float colPartnerTopY = -1f;
                    float colOffBotY = 999f;
                    float colOnBotY = 999f;

                    for (int y = 0; y < resPx; y++)
                    {
                        int idx = y * resPx + x;
                        float v = (y + 0.5f) / resPx;
                        float worldY = centerY + (v - 0.5f) * (2f * orthoHalfH);
                        bool isP = (pxPartner[idx].r + pxPartner[idx].g + pxPartner[idx].b) > 15;
                        bool isOff = (pxOff[idx].r + pxOff[idx].g + pxOff[idx].b) > 15;
                        bool isOn = (pxOn[idx].r + pxOn[idx].g + pxOn[idx].b) > 15;
                        if (isOff != isOn) diffPixels++;
                        if (isP && worldY > colPartnerTopY) colPartnerTopY = worldY;
                        // Exclude arms/hands/shins near floor (y < 0.11m): breasts hang in y >= 0.11m
                        if (worldY >= 0.11f && worldY <= 0.34f)
                        {
                            if (isOff && worldY < colOffBotY) colOffBotY = worldY;
                            if (isOn && worldY < colOnBotY) colOnBotY = worldY;
                        }
                    }

                    if (colPartnerTopY > partnerMaxYInCorridor) partnerMaxYInCorridor = colPartnerTopY;
                    if (colOffBotY < offMinY) offMinY = colOffBotY;
                    if (colOnBotY < onMinY) onMinY = colOnBotY;

                    if (colPartnerTopY > 0f && colOffBotY < 900f)
                    {
                        float gOff = (colOffBotY - colPartnerTopY) * 1000f;
                        if (gOff < minColGapOffMm) minColGapOffMm = gOff;
                        if (gOff < -1.0f) overlapColsOff++;
                    }
                    if (colPartnerTopY > 0f && colOnBotY < 900f)
                    {
                        float gOn = (colOnBotY - colPartnerTopY) * 1000f;
                        if (gOn < minColGapOnMm)
                        {
                            minColGapOnMm = gOn;
                            worstOnZ = worldZ;
                            worstOnBodyY = colOnBotY;
                            worstOnPartnerY = colPartnerTopY;
                        }
                        if (gOn < -1.0f) overlapColsOn++;
                    }
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SUPINE_GPU_ORTHO_VERIFY: SupportPlaneY={0:F3}m PartnerMaxY={1:F3}m | SquishOFF_MinY={2:F3}m (MinGap={3:+0.0;-0.0}mm OverlapCols={4}) | SquishON_MinY={5:F3}m (MinGap={6:+0.0;-0.0}mm OverlapCols={7}) DiffPx={8} | WorstOnAtZ={9:F3}m (BodyY={10:F3} vs PartnerY={11:F3})",
                    plugRes.PartnerSupportSurfaceY, partnerMaxYInCorridor,
                    offMinY, minColGapOffMm, overlapColsOff,
                    onMinY, minColGapOnMm, overlapColsOn, diffPixels,
                    worstOnZ, worstOnBodyY, worstOnPartnerY));
                string orthoJson = "{"
                    + "\"status\":\"ok\""
                    + ",\"stage\":\"supine_gpu_ortho\""
                    + ",\"squish_off_min_gap_mm\":" + minColGapOffMm.ToString("F2", CultureInfo.InvariantCulture)
                    + ",\"squish_on_min_gap_mm\":" + minColGapOnMm.ToString("F2", CultureInfo.InvariantCulture)
                    + ",\"overlap_cols_off\":" + overlapColsOff.ToString(CultureInfo.InvariantCulture)
                    + ",\"overlap_cols_on\":" + overlapColsOn.ToString(CultureInfo.InvariantCulture)
                    + ",\"diff_pixels\":" + diffPixels.ToString(CultureInfo.InvariantCulture)
                    + "}";
                Debug.Log("RESULT_JSON:" + orthoJson);
            }
            finally
            {
                if (graph.IsValid()) graph.Destroy();
                if (lLowArm != null) lLowArm.localScale = savedLLAScale;
                if (rLowArm != null) rLowArm.localScale = savedRLAScale;
                if (ctrl != null)
                {
                    ctrl.ClearExternalPlugCapsule();
                    ctrl.ClearExternalSupportSurface();
                }
                if (gpz != null)
                {
                    gpz.activeSocketMode = prevSocketMode;
                    gpz.worldPlugTransform = prevWorldPlug;
                    gpz.enableSoftPlugTilt = prevSoftTilt;
                    gpz.enableCleavageDent = prevCleavDent;
                    gpz.enableRodShadow = prevRodShadow;
                    gpz.SetExternalUndersideSquishPlane(false);
                    gpz.ApplyGPZContactsToRenderer();
                }
                if (bodySmr != null)
                {
                    bodySmr.forceMatrixRecalculationPerRender = prevForceRecalc;
                    bodySmr.updateWhenOffscreen = prevUpdateOffscreen;
                    bodySmr.quality = prevQuality;
                }
                UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                for (int i = 0; i < allSceneRenderers.Length; i++)
                    if (allSceneRenderers[i] != null) allSceneRenderers[i].enabled = savedEnabled[i];
                if (cam != null) cam.targetTexture = null;
                if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (tmpPlugGo != null) UnityEngine.Object.DestroyImmediate(tmpPlugGo);
            }
        }

        private static string GetArg(string[] args, string key, string fallback)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return fallback;
        }

        /// <summary>
        /// Reusable batch tool: spawns the supine partner &amp; solved GPZ Vertical Plug, hides Milltina completely,
        /// and captures a crisp 3-angle side-by-side PNG (Side 90° | Top-Oblique | Front-3/4) to inspect exact
        /// plug root placement relative to the supine partner's pelvis/groin anatomy.
        /// </summary>
        public static void CaptureSupinePlugPreviewImageBatch()
        {
            try
            {
                if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering is required (-Graphics). Run scripts/unity_batch.ps1 with -Graphics.");

                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string clipPath = GetArg(args, "-clipPath", DefaultApprovedClipPath);
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                string outputPng = GetArg(args, "-outputPng", "work_unity/previews/supine_plug_placement_nomilltina.png");
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "2"), CultureInfo.InvariantCulture);
                float partnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                float legSpreadDeg = float.Parse(GetArg(args, "-legSpreadDeg", "54.0"), CultureInfo.InvariantCulture);
                float armDownDeg = float.Parse(GetArg(args, "-armDownDeg", "48.0"), CultureInfo.InvariantCulture);
                float groinZOffset = float.Parse(GetArg(args, "-groinZOffset", "0.0"), CultureInfo.InvariantCulture);
                float plugBaseEmbed = float.Parse(GetArg(args, "-supinePlugBaseEmbed", "0.004"), CultureInfo.InvariantCulture);
                float plugZOffset = float.Parse(GetArg(args, "-supinePlugZOffset", "0.0"), CultureInfo.InvariantCulture);
                float plugTiltOverrideDeg = float.Parse(GetArg(args, "-supinePlugTiltDeg", "-1.0"), CultureInfo.InvariantCulture);
                float plugSternumClearMm = float.Parse(GetArg(args, "-supinePlugSternumClearMm", "3.0"), CultureInfo.InvariantCulture);
                float plugBreastPush = float.Parse(GetArg(args, "-supinePlugBreastPush", "0.28"), CultureInfo.InvariantCulture);
                float plugBreastSquish = float.Parse(GetArg(args, "-supinePlugBreastSquish", "0.70"), CultureInfo.InvariantCulture);
                string chestDeltaArg = GetArg(args, "-chestHeightDeltaY", "auto");
                string kneeShiftArg = GetArg(args, "-kneeBackShift", "auto");
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);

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

                var ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                var savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                for (int i = 0; i < springBones.Length; i++)
                {
                    savedSbTypes[i] = springBones[i].m_updateType;
                }

                bool savedCharActive = charGo.activeSelf;
                bool[] savedVariantActive = (harness != null && harness.variantInstances != null)
                    ? new bool[harness.variantInstances.Length]
                    : null;
                if (savedVariantActive != null)
                {
                    for (int i = 0; i < harness.variantInstances.Length; i++)
                    {
                        savedVariantActive[i] = harness.variantInstances[i] != null && harness.variantInstances[i].activeSelf;
                    }
                }

                SupinePlacementResult res = default;
                GameObject plugRoot = null;
                Material plugMat = null;
                GameObject camGo = null;
                Camera cam = null;
                RenderTexture rt = null;
                Texture2D combined = null;
                Texture2D panelTex = null;
                List<(Material mat, Shader origSh, int origQ)> swappedMats = null;

                try
                {
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                        springBones[i].Setup(force: true);
                    }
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

                    float chestHeightDeltaY = string.Equals(chestDeltaArg, "auto", StringComparison.OrdinalIgnoreCase)
                        ? AllFoursUpperBodyPostureRig.GetRecommendedChestDeltaY(ctrl)
                        : float.Parse(chestDeltaArg, CultureInfo.InvariantCulture);
                    float kneeBackShift = string.Equals(kneeShiftArg, "auto", StringComparison.OrdinalIgnoreCase)
                        ? AllFoursUpperBodyPostureRig.GetRecommendedKneeBackShift(ctrl)
                        : float.Parse(kneeShiftArg, CultureInfo.InvariantCulture);

                    res = SpawnAndPlaceSupinePartner(
                        charGo, animator, ctrl, springBones, clip,
                        partnerPrefabPath, partnerScale, legSpreadDeg, armDownDeg, groinZOffset,
                        runClearanceAudit: false, chestHeightDeltaY: chestHeightDeltaY, kneeBackShift: kneeBackShift);

                    swappedMats = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(res.Renderers);

                    var plugRes = SolveSupineGroinVerticalPlug(
                        charGo, animator, ctrl, gpz, springBones, clip, res,
                        plugBaseEmbed, plugZOffset, plugTiltOverrideDeg, plugSternumClearMm,
                        plugBreastPush, plugBreastSquish, runGpzAudit: false, chestHeightDeltaY: chestHeightDeltaY, kneeBackShift: kneeBackShift);

                    plugRoot = CreateSupineVerticalPlugVisual(plugRes, out plugMat);

                    // Measure anatomical Z landmarks on the supine partner (Hips, HipSocketMid, and actual midline crotch apex!)
                    var pAnim = res.Instance.GetComponentInChildren<Animator>(true);
                    float pHipsZ = (pAnim != null && pAnim.GetBoneTransform(HumanBodyBones.Hips) != null) ? pAnim.GetBoneTransform(HumanBodyBones.Hips).position.z : plugRes.PlugBaseWorld.z;
                    float pHipMidZ = pHipsZ;
                    if (pAnim != null && pAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg) != null && pAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg) != null)
                        pHipMidZ = 0.5f * (pAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg).position.z + pAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg).position.z);

                    float crotchMinZ = 999f;
                    float crotchMidTopY = 0f;
                    if (res.Renderers != null)
                    {
                        var pBake = new Mesh();
                        try
                        {
                            foreach (var ps in res.Renderers)
                            {
                                if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                                var pvv = BakeWorldVerts(ps, pBake);
                                for (int i = 0; i < pvv.Length; i++)
                                {
                                    Vector3 wp = pvv[i];
                                    if (Mathf.Abs(wp.x - plugRes.PlugBaseWorld.x) < 0.015f && wp.z < pHipsZ + 0.05f && wp.z > pHipsZ - 0.30f)
                                    {
                                        if (wp.z < crotchMinZ) crotchMinZ = wp.z;
                                        if (wp.y > crotchMidTopY) crotchMidTopY = wp.y;
                                    }
                                }
                            }
                        }
                        finally
                        {
                            UnityEngine.Object.DestroyImmediate(pBake);
                        }
                    }

                    // Hide Milltina completely (all variants & active character!)
                    if (harness != null && harness.variantInstances != null)
                    {
                        foreach (var vi in harness.variantInstances)
                            if (vi != null) vi.SetActive(false);
                    }
                    charGo.SetActive(false);

                    // Render 3 crisp views of supine partner + plug:
                    //   Panel 0: Side 90 deg (feet=-Z on left, head=+Z on right)
                    //   Panel 1: Top-Oblique (az=25 deg, el=58 deg) showing pelvic/groin attachment clearly
                    //   Panel 2: Front-3/4 (az=52 deg, el=22 deg) natural 3D view
                    camGo = new GameObject("__SupinePlugPreviewCam");
                    cam = camGo.AddComponent<Camera>();
                    cam.fieldOfView = 34f;
                    cam.nearClipPlane = 0.04f;
                    cam.farClipPlane = 20f;
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.18f, 0.20f, 0.24f, 1.0f);

                    rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                    cam.targetTexture = rt;

                    // Progressive GPU warm-up (RTX 50-series TDR guard)
                    if (res.Renderers != null) foreach (var pr in res.Renderers) if (pr != null) pr.enabled = false;
                    plugRoot.SetActive(false);
                    cam.Render();
                    GL.Flush();
                    if (res.Renderers != null)
                    {
                        foreach (var pr in res.Renderers)
                        {
                            if (pr == null) continue;
                            pr.enabled = true;
                            cam.Render();
                            GL.Flush();
                        }
                    }
                    plugRoot.SetActive(true);
                    cam.Render();
                    GL.Flush();

                    Vector3 target = new Vector3(
                        plugRes.PlugBaseWorld.x,
                        Mathf.Lerp(plugRes.PlugBaseWorld.y, plugRes.PlugTipWorld.y, 0.25f) - 0.02f,
                        plugRes.PlugBaseWorld.z);

                    var views = new (float az, float el, float dist)[]
                    {
                        ( 90f,  8f, 0.72f), // Panel 0: Pure Side (Left = Feet -Z, Right = Head +Z)
                        (150f, 52f, 0.80f), // Panel 1: Feet-Side Top-Oblique (clear crotch/groin view between spread legs)
                        ( 45f, 24f, 0.80f), // Panel 2: Head-Side 3/4 Perspective
                    };

                    combined = new Texture2D(panelW * views.Length, panelH, TextureFormat.RGB24, false);
                    panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);

                    for (int vi = 0; vi < views.Length; vi++)
                    {
                        float az = views[vi].az * Mathf.Deg2Rad;
                        float el = views[vi].el * Mathf.Deg2Rad;
                        float d  = views[vi].dist;
                        Vector3 offset = new Vector3(
                            Mathf.Sin(az) * Mathf.Cos(el),
                            Mathf.Sin(el),
                            Mathf.Cos(az) * Mathf.Cos(el)) * d;
                        camGo.transform.position = target + offset;
                        camGo.transform.LookAt(target, Vector3.up);
                        cam.Render();
                        RenderTexture.active = rt;
                        panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false);
                        panelTex.Apply(false, false);
                        RenderTexture.active = null;
                        GL.Flush();

                        combined.SetPixels(vi * panelW, 0, panelW, panelH, panelTex.GetPixels());
                    }
                    combined.Apply(false, false);

                    string absOut = Path.IsPathRooted(outputPng)
                        ? outputPng
                        : Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", outputPng));
                    Directory.CreateDirectory(Path.GetDirectoryName(absOut));
                    File.WriteAllBytes(absOut, combined.EncodeToPNG());

                    float plugAheadMm = (plugRes.PlugBaseWorld.z - crotchMinZ) * 1000f;
                    string normOutPng = outputPng.Replace("\\", "/");
                    string tiltStr = plugRes.SolvedTiltHeadDeg.ToString("F1", CultureInfo.InvariantCulture);
                    string aheadStr = plugAheadMm.ToString("F1", CultureInfo.InvariantCulture);
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SUPINE_PLUG_IMAGE_DIAG: Output={0} Size={1}x{2} | PlugBase=({3:F3},{4:F3},{5:F3}) Tilt={6:F1}deg | PartnerHipsZ={7:F3}m HipMidZ={8:F3}m CrotchApexMinZ={9:F3}m | PlugAheadOfCrotchApex={10:+0.0;-0.0}mm",
                        normOutPng, combined.width, combined.height,
                        plugRes.PlugBaseWorld.x, plugRes.PlugBaseWorld.y, plugRes.PlugBaseWorld.z, plugRes.SolvedTiltHeadDeg,
                        pHipsZ, pHipMidZ, crotchMinZ, plugAheadMm));
                    Debug.Log(
                        "RESULT_JSON:{\"status\":\"ok\",\"output_png\":\"" + normOutPng +
                        "\",\"width\":" + combined.width.ToString(CultureInfo.InvariantCulture) +
                        ",\"height\":" + combined.height.ToString(CultureInfo.InvariantCulture) +
                        ",\"plug_tilt_deg\":" + tiltStr +
                        ",\"plug_ahead_of_crotch_apex_mm\":" + aheadStr + "}");
                }
                finally
                {
                    RenderTexture.active = null;
                    if (cam != null) cam.targetTexture = null;
                    UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                    if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
                    if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                    if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                    if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                    if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                    if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                    if (res.Instance != null) UnityEngine.Object.DestroyImmediate(res.Instance);
                    if (ctrl != null)
                    {
                        ctrl.ClearExternalPlugCapsule();
                        ctrl.ClearExternalSupportSurface();
                    }
                    if (gpz != null)
                    {
                        gpz.activeSocketMode = CleavageSocketMode.None;
                        gpz.worldPlugTransform = null;
                        gpz.SetExternalUndersideSquishPlane(false);
                    }
                    for (int i = 0; i < springBones.Length; i++)
                    {
                        if (springBones[i] != null) springBones[i].m_updateType = savedSbTypes[i];
                    }
                    if (savedVariantActive != null && harness != null && harness.variantInstances != null)
                    {
                        for (int i = 0; i < harness.variantInstances.Length && i < savedVariantActive.Length; i++)
                        {
                            if (harness.variantInstances[i] != null)
                                harness.variantInstances[i].SetActive(savedVariantActive[i]);
                        }
                    }
                    if (charGo != null)
                    {
                        charGo.SetActive(savedCharActive);
                    }
                }

                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("SUPINE_PLUG_IMAGE_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private static void EnsureAssetFolder(string assetFolderPath)
        {
            string norm = assetFolderPath.Replace("\\", "/").TrimEnd('/');
            if (AssetDatabase.IsValidFolder(norm)) return;
            string[] parts = norm.Split('/');
            string cur = parts[0];
            for (int i = 1; i < parts.Length; i++)
            {
                string next = cur + "/" + parts[i];
                if (!AssetDatabase.IsValidFolder(next))
                    AssetDatabase.CreateFolder(cur, parts[i]);
                cur = next;
            }
        }
    }
}
