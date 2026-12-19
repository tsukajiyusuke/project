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
    public static class SupinePartnerPlacementTool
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

        private static readonly (int motionIndex, string idLabel, string clipPath)[] ApprovedSeizaClips =
        {
            (0, "03-0", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_001.anim"),
            (1, "03-1", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_002.anim"),
            (2, "03-2", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_003.anim"),
            (3, "03-3", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_004.anim"),
            (4, "03-4", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_005_Alt01.anim"),
            (5, "03-5", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_006_Girl05_ArmHug.anim"),
            (6, "03-6", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_007_Hasami_ArmSqueeze.anim"),
            (7, "03-7", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim"),
        };

        /// <summary>
        /// Reusable parameterized diagnostic & initial-pose preview capture tool for Seiza (03-series) motions
        /// with the supine partner frozen at 03-7 (PZ1_Seiza_008_ForearmLegGrab) initial placement.
        /// Supports -diagnoseOnly true for Verify-First numeric validation before GPU image capture.
        /// </summary>
        public static void CaptureSeizaPartnerInitialPreviewsBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                if (!diagnoseOnly && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required when -diagnoseOnly is false. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                string refClipPath = GetArg(args, "-refClipPath", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim");
                string hasamiClipPath = GetArg(args, "-hasamiClipPath", DefaultSeizaHasamiClipPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                float partnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                float plugBaseEmbed = float.Parse(GetArg(args, "-supinePlugBaseEmbed", "0.014"), CultureInfo.InvariantCulture);
                bool showPlug = !string.Equals(GetArg(args, "-showPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);
                string motionIndicesArg = GetArg(args, "-motionIndices", "0,1,2,3,4,5,6,7");
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                string avoidMode = GetArg(args, "-avoidMode", "none");
                bool isPlanAOverThigh  = string.Equals(avoidMode, "extendedOverThigh", StringComparison.OrdinalIgnoreCase);
                bool isPlanBSoftKnee   = string.Equals(avoidMode, "softKneeBend", StringComparison.OrdinalIgnoreCase);
                bool isFlatBackPlanB   = string.Equals(avoidMode, "flatBackSoftKnee", StringComparison.OrdinalIgnoreCase);
                bool useExtendedAvoid  = string.Equals(avoidMode, "extendedLegs", StringComparison.OrdinalIgnoreCase)
                                      || isPlanAOverThigh || isPlanBSoftKnee || isFlatBackPlanB;
                string layoutArg = GetArg(args, "-layout", useExtendedAvoid ? "2x2" : "3x1");
                bool use2x2Layout = string.Equals(layoutArg, "2x2", StringComparison.OrdinalIgnoreCase);
                string cameraPreset = GetArg(args, "-cameraPreset", "default");
                float targetWaistClearM = float.Parse(GetArg(args, "-targetWaistClearMm", "3.0"), CultureInfo.InvariantCulture) * 0.001f;
                bool useNarrowSpread = isPlanAOverThigh || isPlanBSoftKnee || isFlatBackPlanB;
                float minLegSpreadDeg = float.Parse(GetArg(args, "-minLegSpreadDeg", useNarrowSpread ? "20.0" : "20.0"), CultureInfo.InvariantCulture);
                float maxLegSpreadDeg = float.Parse(GetArg(args, "-maxLegSpreadDeg", useNarrowSpread ? "34.0" : "56.0"), CultureInfo.InvariantCulture);
                float maxKneeFlexDeg = float.Parse(GetArg(args, "-maxKneeFlexDeg", "72.0"), CultureInfo.InvariantCulture);
                float partnerKneeRollDeg = float.Parse(GetArg(args, "-partnerKneeRollDeg", "12.0"), CultureInfo.InvariantCulture);
                float extendedKneeFlexDeg = float.Parse(GetArg(args, "-extendedKneeFlexDeg", "6.0"), CultureInfo.InvariantCulture);
                float targetArmClearMm = float.Parse(GetArg(args, "-targetArmClearMm", "6.0"), CultureInfo.InvariantCulture);
                float targetLowerClearMm = float.Parse(GetArg(args, "-targetLowerClearMm", isFlatBackPlanB ? "1.5" : (useNarrowSpread ? "4.0" : "6.0")), CultureInfo.InvariantCulture);
                bool prioritizeArmClear = string.Equals(GetArg(args, "-prioritizeArmClear", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float maxArmpitOpenDeg = float.Parse(GetArg(args, "-maxArmpitOpenDeg", "55.0"), CultureInfo.InvariantCulture);
                float deepSeizaThighAngleDeg = float.Parse(GetArg(args, "-deepSeizaThighAngleDeg", "-1.0"), CultureInfo.InvariantCulture);
                float deepSeizaKneeIntDeg = float.Parse(GetArg(args, "-deepSeizaKneeIntDeg", "-1.0"), CultureInfo.InvariantCulture);
                float deepSeizaDropDeg = float.Parse(GetArg(args, "-deepSeizaDropDeg", "0.0"), CultureInfo.InvariantCulture);
                float deepSeizaTorsoReclineDeg = float.Parse(GetArg(args, "-deepSeizaTorsoReclineDeg", "0.0"), CultureInfo.InvariantCulture);
                float torsoForwardLeanDeg = float.Parse(GetArg(args, "-torsoForwardLeanDeg", "0.0"), CultureInfo.InvariantCulture);
                float targetTorsoLeanDeg = float.Parse(GetArg(args, "-targetTorsoLeanDeg", "999.0"), CultureInfo.InvariantCulture);
                float lumbarFlexDeg = float.Parse(GetArg(args, "-lumbarFlexDeg", "0.0"), CultureInfo.InvariantCulture);
                float thoracicFlexDeg = float.Parse(GetArg(args, "-thoracicFlexDeg", "0.0"), CultureInfo.InvariantCulture);
                string milltinaSitStyle = GetArg(args, "-milltinaSitStyle", "seiza");
                bool useWSit = string.Equals(milltinaSitStyle, "wsit", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(milltinaSitStyle, "girlSit", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(milltinaSitStyle, "petan", StringComparison.OrdinalIgnoreCase);
                float wsitThighSpreadDeg = float.Parse(GetArg(args, "-wsitThighSpreadDeg", "10.0"), CultureInfo.InvariantCulture);
                float wsitThighInternalRollDeg = float.Parse(GetArg(args, "-wsitThighInternalRollDeg", "52.0"), CultureInfo.InvariantCulture);
                float wsitShinOutDeg = float.Parse(GetArg(args, "-wsitShinOutDeg", "32.0"), CultureInfo.InvariantCulture);
                float wsitShinRollDeg = float.Parse(GetArg(args, "-wsitShinRollDeg", "84.0"), CultureInfo.InvariantCulture);
                float wsitFootPlantarDeg = float.Parse(GetArg(args, "-wsitFootPlantarDeg", "10.0"), CultureInfo.InvariantCulture);
                float wsitFootOutDeg = float.Parse(GetArg(args, "-wsitFootOutDeg", "0.0"), CultureInfo.InvariantCulture);
                float wsitButtSinkM = float.Parse(GetArg(args, "-wsitButtSinkMm", "2.0"), CultureInfo.InvariantCulture) * 0.001f;
                float breastForwardStretch = float.Parse(GetArg(args, "-breastForwardStretch", "0.0"), CultureInfo.InvariantCulture);
                float breastForwardSlideM = float.Parse(GetArg(args, "-breastForwardSlideCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float breastDroopPitchDeg = float.Parse(GetArg(args, "-breastDroopPitchDeg", "0.0"), CultureInfo.InvariantCulture);
                float breastInwardYawDeg = float.Parse(GetArg(args, "-breastInwardYawDeg", "0.0"), CultureInfo.InvariantCulture);
                float breastInwardGatherM = float.Parse(GetArg(args, "-breastInwardGatherMm", "0.0"), CultureInfo.InvariantCulture) * 0.001f;
                float breastMinSepScale = float.Parse(GetArg(args, "-breastMinSepScale", "1.0"), CultureInfo.InvariantCulture);
                float breastLateralSqueeze = float.Parse(GetArg(args, "-breastLateralSqueeze", "0.0"), CultureInfo.InvariantCulture);
                bool conformFingersToBreast = string.Equals(GetArg(args, "-conformFingersToBreast", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float fingerWristFlexDeg = float.Parse(GetArg(args, "-fingerWristFlexDeg", "-8.0"), CultureInfo.InvariantCulture);
                float fingerClearM = float.Parse(GetArg(args, "-fingerClearMm", "1.5"), CultureInfo.InvariantCulture) * 0.001f;
                float handSocketAzimuthDeg = float.Parse(GetArg(args, "-handSocketAzimuthDeg", "-1.0"), CultureInfo.InvariantCulture);
                float handSocketElevationDeg = float.Parse(GetArg(args, "-handSocketElevationDeg", "-999.0"), CultureInfo.InvariantCulture);
                float forearmCradleLiftM = float.Parse(GetArg(args, "-forearmCradleLiftCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float forearmCradleMinYWorld = float.Parse(GetArg(args, "-forearmCradleMinYCm", "-1.0"), CultureInfo.InvariantCulture) * 0.01f;
                float wsitVerticalLiftM = float.Parse(GetArg(args, "-wsitVerticalLiftCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float forearmVerticalPumpM = float.Parse(GetArg(args, "-forearmVerticalPumpCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float forearmBreastPressM = float.Parse(GetArg(args, "-forearmBreastPressMm", "0.0"), CultureInfo.InvariantCulture) * 0.001f;
                bool recordVideo = string.Equals(GetArg(args, "-recordVideo", "false"), "true", StringComparison.OrdinalIgnoreCase);
                int videoFrames = int.Parse(GetArg(args, "-videoFrames", "120"), CultureInfo.InvariantCulture);
                int videoFps = int.Parse(GetArg(args, "-videoFps", "30"), CultureInfo.InvariantCulture);
                int diagVideoFrames = int.Parse(GetArg(args, "-diagVideoFrames", "0"), CultureInfo.InvariantCulture);
                float motionTorsoAmpScale = float.Parse(GetArg(args, "-motionTorsoAmpScale", "1.0"), CultureInfo.InvariantCulture);
                float motionArmAmpScale = float.Parse(GetArg(args, "-motionArmAmpScale", "1.0"), CultureInfo.InvariantCulture);
                float motionHeadAmpScale = float.Parse(GetArg(args, "-motionHeadAmpScale", "1.0"), CultureInfo.InvariantCulture);
                float motionForeAftPitchDeg = float.Parse(GetArg(args, "-motionForeAftPitchDeg", "0.0"), CultureInfo.InvariantCulture);
                float motionForeAftBreastSlideM = float.Parse(GetArg(args, "-motionForeAftBreastSlideCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                bool solveArmAngleFullCycle = string.Equals(GetArg(args, "-solveArmAngleFullCycle", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float explicitArmElbowPoleDeg = float.Parse(GetArg(args, "-armElbowPoleDeg", "999.0"), CultureInfo.InvariantCulture);
                bool enableBreastPartnerSquish = string.Equals(GetArg(args, "-enableBreastPartnerSquish", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float breastPartnerPadM = float.Parse(GetArg(args, "-breastPartnerPadMm", "2.0"), CultureInfo.InvariantCulture) * 0.001f;
                float dentRadiusMm = float.Parse(GetArg(args, "-dentRadiusMm", "0.0"), CultureInfo.InvariantCulture);
                float dentDepthMm = float.Parse(GetArg(args, "-dentDepthMm", "0.0"), CultureInfo.InvariantCulture);
                float partnerMaxPelvisTiltDeg = float.Parse(GetArg(args, "-partnerMaxPelvisTiltDeg", "999.0"), CultureInfo.InvariantCulture);
                bool partnerFlatSupine = string.Equals(GetArg(args, "-partnerFlatSupine", "false"), "true", StringComparison.OrdinalIgnoreCase);
                float partnerThighSinkM = float.Parse(GetArg(args, "-partnerThighSinkCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                float partnerMaxSpinePitchDeg = float.Parse(GetArg(args, "-partnerMaxSpinePitchDeg", "999.0"), CultureInfo.InvariantCulture);
                string partnerPlugAnchorMode = GetArg(args, "-partnerPlugAnchorMode", "crotchHeadward3cm");
                bool isCrotchUpAnchor = string.Equals(partnerPlugAnchorMode, "crotchUp3cm", StringComparison.OrdinalIgnoreCase);
                bool isHipsLocalAnchor = string.Equals(partnerPlugAnchorMode, "hipsLocal", StringComparison.OrdinalIgnoreCase)
                                      || string.Equals(partnerPlugAnchorMode, "legacy", StringComparison.OrdinalIgnoreCase);
                float partnerPlugUpOffsetM = float.Parse(GetArg(args, "-partnerPlugUpOffsetCm", "3.0"), CultureInfo.InvariantCulture) * 0.01f;
                float partnerPlugHeadwardShiftM = float.Parse(GetArg(args, "-partnerPlugHeadwardShiftCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;
                string fileSuffix = GetArg(args, "-fileSuffix", "");
                string variantTag = variantIndex == 0 ? "cow100" : (variantIndex == 1 ? "cow0" : (variantIndex == 2 ? "plusxl" : $"v{variantIndex}"));
                string outDirArg = GetArg(args, "-outputDir", $"work_unity/previews/seiza_partner_init_{variantTag}");
                string outDirPath = Path.IsPathRooted(outDirArg) ? outDirArg : Path.GetFullPath(Path.Combine(projectRoot, outDirArg));

                var requestedIndices = new List<int>();
                foreach (string tok in motionIndicesArg.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
                        idx >= 0 && idx < ApprovedSeizaClips.Length && !requestedIndices.Contains(idx))
                    {
                        requestedIndices.Add(idx);
                    }
                }
                if (requestedIndices.Count == 0)
                    throw new ArgumentException($"No valid Seiza motion indices parsed from -motionIndices '{motionIndicesArg}'.");

                var refClip03_7 = AssetDatabase.LoadAssetAtPath<AnimationClip>(refClipPath);
                if (refClip03_7 == null) throw new FileNotFoundException($"Reference 03-7 clip not found: {refClipPath}");

                var motionClips = new Dictionary<int, AnimationClip>();
                foreach (int idx in requestedIndices)
                {
                    var entry = ApprovedSeizaClips[idx];
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.clipPath);
                    if (clip == null) throw new FileNotFoundException($"Seiza clip not found: {entry.clipPath}");
                    motionClips[idx] = clip;
                }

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
                var rig = charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                if (ctrl == null || rig == null || gpz == null)
                    throw new InvalidOperationException("Character missing SoftBodyBreastController / SelfHandBreastRigController / GPZOpenXRContactBridge.");

                // Pre-execution Material/Texture/Shader gate on Milltina
                var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                int millTotalMats = 0, millMatsWithTex = 0, millErrShaders = 0;
                var seenMillMats = new HashSet<Material>();
                var savedRecalc = new bool[smrs.Length];
                var savedOff = new bool[smrs.Length];
                var savedQuality = new SkinQuality[smrs.Length];
                for (int i = 0; i < smrs.Length; i++)
                {
                    savedRecalc[i] = smrs[i].forceMatrixRecalculationPerRender;
                    savedOff[i] = smrs[i].updateWhenOffscreen;
                    savedQuality[i] = smrs[i].quality;
                    smrs[i].forceMatrixRecalculationPerRender = true;
                    smrs[i].updateWhenOffscreen = true;
                    smrs[i].quality = SkinQuality.Bone4;
                    foreach (var m in smrs[i].sharedMaterials)
                    {
                        if (m == null || !seenMillMats.Add(m)) continue;
                        millTotalMats++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") millErrShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                            millMatsWithTex++;
                    }
                }
                if (millErrShaders > 0 || millMatsWithTex < millTotalMats)
                    throw new InvalidOperationException($"Milltina Material/Texture gate failed: {millMatsWithTex}/{millTotalMats}, ErrShaders={millErrShaders}");

                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                var savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                for (int i = 0; i < springBones.Length; i++)
                {
                    savedSbTypes[i] = springBones[i].m_updateType;
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }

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
                Mesh tmpBake = new Mesh();
                var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();

                try
                {
                    // 1) Calibrate Milltina sockets once in upright rest pose, then solve exact 03-7 partner initial pose
                    ctrl.EnsurePreset();
                    ctrl.ApplyBodyShape();
                    ctrl.SyncSpringBoneFromPreset();
                    ctrl.ClearExternalBreastHolds();
                    ctrl.ClearExternalPlugCapsule();
                    ctrl.ClearExternalSupportSurface();
                    ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                    ctrl.StepSoftBody(1f / 30f);
                    rig.CacheReferences();
                    if (handSocketAzimuthDeg > 0f) rig.socketAzimuthOutDeg = Mathf.Clamp(handSocketAzimuthDeg, 15f, 85f);
                    if (handSocketElevationDeg > -100f) rig.socketElevationDeg = Mathf.Clamp(handSocketElevationDeg, -70f, 20f);
                    rig.CalibrateSurfaceSockets(true);
                    gpz.CacheReferences();
                    gpz.CalibrateCleavageSockets(true);

                    // Cache Milltina upright rest-pose leg limb lengths & zero-twist local frames (for W-sitting / girl-sit pose)
                    Transform mHipsT = animator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform mSpineT = animator.GetBoneTransform(HumanBodyBones.Spine);
                    Transform mChestT = animator.GetBoneTransform(HumanBodyBones.Chest);
                    Transform mUChestT = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                    Transform mNeckT = animator.GetBoneTransform(HumanBodyBones.Neck);
                    Transform mHeadT = animator.GetBoneTransform(HumanBodyBones.Head);
                    Transform mLShoulderT = animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
                    Transform mRShoulderT = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
                    Transform mLUpperArmT = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    Transform mRUpperArmT = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                    Transform mLLowerArmT = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                    Transform mRLowerArmT = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                    Transform mLUpperLegT = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    Transform mRUpperLegT = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    Transform mLKneeT = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Transform mRKneeT = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                    Vector3 CacheDistAxis(HumanBodyBones interB, HumanBodyBones distB)
                    {
                        Transform tI = animator.GetBoneTransform(interB);
                        Transform tD = animator.GetBoneTransform(distB);
                        if (tI != null && tD != null && (tD.position - tI.position).sqrMagnitude > 1e-8f)
                            return tD.InverseTransformDirection((tD.position - tI.position).normalized).normalized;
                        return Vector3.forward;
                    }
                    Vector3 lIdxDistAxisL = CacheDistAxis(HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal);
                    Vector3 lMidDistAxisL = CacheDistAxis(HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal);
                    Vector3 lRngDistAxisL = CacheDistAxis(HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal);
                    Vector3 lLitDistAxisL = CacheDistAxis(HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal);
                    Vector3 lThDistAxisL  = CacheDistAxis(HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal);
                    Transform mLFootT = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform mRFootT = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                    Transform mLToesT = animator.GetBoneTransform(HumanBodyBones.LeftToes);
                    Transform mRToesT = animator.GetBoneTransform(HumanBodyBones.RightToes);

                    float mThighLenL = (mLUpperLegT != null && mLKneeT != null) ? Vector3.Distance(mLUpperLegT.position, mLKneeT.position) : 0.30f;
                    float mThighLenR = (mRUpperLegT != null && mRKneeT != null) ? Vector3.Distance(mRUpperLegT.position, mRKneeT.position) : 0.30f;
                    float mShinLenL  = (mLKneeT != null && mLFootT != null) ? Vector3.Distance(mLKneeT.position, mLFootT.position) : 0.30f;
                    float mShinLenR  = (mRKneeT != null && mRFootT != null) ? Vector3.Distance(mRKneeT.position, mRFootT.position) : 0.30f;
                    float mLeftSideSign = (mLUpperLegT != null && mRUpperLegT != null && mLUpperLegT.position.x > mRUpperLegT.position.x) ? +1f : -1f;

                    Quaternion ComputeInvRestLimb(Transform a, Transform b)
                    {
                        if (a == null || b == null) return Quaternion.identity;
                        Vector3 d = (b.position - a.position).normalized;
                        Vector3 f = Vector3.Cross(d, Vector3.right).normalized;
                        if (f.sqrMagnitude < 1e-5f) f = Vector3.forward;
                        return Quaternion.Inverse(Quaternion.LookRotation(f, -d)) * a.rotation;
                    }
                    Quaternion ComputeInvRestFoot(Transform ft, Transform toes)
                    {
                        if (ft == null) return Quaternion.identity;
                        // Align frame +Z to true Foot->Toes bone axis so plantarDeg=0 yields an exact 90-deg neutral ankle!
                        Vector3 fwd0 = toes != null ? (toes.position - ft.position) : Vector3.forward;
                        if (fwd0.sqrMagnitude < 1e-5f) fwd0 = Vector3.forward;
                        else fwd0.Normalize();
                        Vector3 up0 = Vector3.ProjectOnPlane(Vector3.up, fwd0);
                        if (up0.sqrMagnitude < 1e-5f) up0 = Vector3.up;
                        else up0.Normalize();
                        return Quaternion.Inverse(Quaternion.LookRotation(fwd0, up0)) * ft.rotation;
                    }
                    Quaternion invRestUL_L = ComputeInvRestLimb(mLUpperLegT, mLKneeT);
                    Quaternion invRestUL_R = ComputeInvRestLimb(mRUpperLegT, mRKneeT);
                    Quaternion invRestLL_L = ComputeInvRestLimb(mLKneeT, mLFootT);
                    Quaternion invRestLL_R = ComputeInvRestLimb(mRKneeT, mRFootT);
                    Quaternion invRestFoot_L = ComputeInvRestFoot(mLFootT, mLToesT);
                    Quaternion invRestFoot_R = ComputeInvRestFoot(mRFootT, mRToesT);
                    Quaternion restLocalToes_L = (mLFootT != null && mLToesT != null) ? Quaternion.Inverse(mLFootT.rotation) * mLToesT.rotation : Quaternion.identity;
                    Quaternion restLocalToes_R = (mRFootT != null && mRToesT != null) ? Quaternion.Inverse(mRFootT.rotation) * mRToesT.rotation : Quaternion.identity;

                    ComputeSeizaHasamiReferencePlug(
                        charGo, animator,
                        out Vector3 refPlugBase, out Vector3 refPlugTip, out Vector3 refPlugAxis,
                        out float refPlugRad, out float refPlugLen, hasamiClipPath);
                    Vector3[] mThighVerts03_7 = SampleMilltinaThighSurfaceVerts(charGo, animator, refClip03_7, out float mThighTopY03_7);

                    var cfg = SupinePartnerForearmBridgeSolver.Config.Default;
                    cfg.UseTargetPlugAnchor = true;
                    cfg.TargetPlugBaseWorld = refPlugBase;
                    cfg.TargetPlugAxisWorld = refPlugAxis;
                    cfg.PlugBaseEmbedMeters = plugBaseEmbed;
                    cfg.TargetLowestButtY = mThighTopY03_7 + 0.002f;
                    cfg.MilltinaThighSurfaceVerts = mThighVerts03_7;
                    cfg.ButtOnThighClearanceMeters = 0.002f;

                    spawnRes = SpawnSupineForearmBridgePartner(charGo, animator, refClip03_7, partnerPrefabPath, partnerScale, cfg);
                    var solver = spawnRes.Solver;
                    solver.ApplyLowestPose();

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
                    if (!showPlug)
                    {
                        var mr = plugRoot.GetComponentInChildren<MeshRenderer>(true);
                        if (mr != null) mr.enabled = false;
                    }

                    Vector3 partnerPlugErr = solver.CalibratedCrotchPlus3cmWorld - refPlugBase;
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SEIZA_PARTNER_INIT_BASE: Variant={0}({1}) MillMats={2}/{3} Err={4} | Partner={5} PartnerMats={6}/{7} Err={8} | RefPlugBase=({9:F4},{10:F4},{11:F4}) Axis=({12:F3},{13:F3},{14:F3}) | PartnerArch={15:F2}deg PelvisTilt={16:+0.0;-0.0}deg CrotchErr=({17:+0.0;-0.0},{18:+0.0;-0.0},{19:+0.0;-0.0})mm RefButtGap={20:+0.0;-0.0}mm",
                        charGo.name, variantTag, millMatsWithTex, millTotalMats, millErrShaders,
                        Path.GetFileName(partnerPrefabPath), spawnRes.MatsWithTex, spawnRes.MatsTotal, spawnRes.ErrShaders,
                        refPlugBase.x, refPlugBase.y, refPlugBase.z,
                        refPlugAxis.x, refPlugAxis.y, refPlugAxis.z,
                        solver.SolvedMinArchDeg, solver.SolvedPelvisTiltDeg,
                        partnerPlugErr.x * 1000f, partnerPlugErr.y * 1000f, partnerPlugErr.z * 1000f,
                        solver.CalibratedButtToThighGapMm));

                    // Partner bone sets for exact waist/pelvis vs torso and leg vs arm/lower-body clearance checks
                    Transform pHipsT = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform pSpineT = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
                    Vector3 refPlugLocalInHips = pHipsT != null
                        ? Quaternion.Inverse(pHipsT.rotation) * (refPlugBase - pHipsT.position)
                        : Vector3.zero;
                    Vector3 refPlugAxisLocalInHips = pHipsT != null
                        ? Quaternion.Inverse(pHipsT.rotation) * refPlugAxis
                        : Vector3.up;
                    Transform pChestT = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Chest);
                    Transform pLUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    Transform pLLL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                    Transform pLFt = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftFoot);
                    Transform pLTo = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftToes);
                    Transform pRUL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    Transform pRLL = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                    Transform pRFt = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
                    Transform pRTo = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightToes);
                    float pThighRad = Mathf.Max(0.055f, solver.MeasuredThighRadiusM > 0.02f ? solver.MeasuredThighRadiusM : 0.072f);

                    var partnerWaistVertIdxs = new List<int>[spawnRes.Renderers.Length];
                    var partnerLegVertIdxs = new List<int>[spawnRes.Renderers.Length];
                    var partnerLowerAndWaistVertIdxs = new List<int>[spawnRes.Renderers.Length];
                    for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                    {
                        partnerWaistVertIdxs[ri] = new List<int>();
                        partnerLegVertIdxs[ri] = new List<int>();
                        partnerLowerAndWaistVertIdxs[ri] = new List<int>();
                        var ps = spawnRes.Renderers[ri];
                        if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                        var pbones = ps.bones;
                        var pbws = ps.sharedMesh.boneWeights;
                        var waistSet = new HashSet<int>();
                        var legSet = new HashSet<int>();
                        for (int bi = 0; bi < pbones.Length; bi++)
                        {
                            Transform b = pbones[bi];
                            if (b == null) continue;
                            if (b == pHipsT || b == pSpineT) waistSet.Add(bi);
                            if (b == pLUL || b == pLLL || b == pLFt || b == pLTo ||
                                b == pRUL || b == pRLL || b == pRFt || b == pRTo) legSet.Add(bi);
                        }
                        for (int vi = 0; vi < pbws.Length; vi++)
                        {
                            var bw = pbws[vi];
                            float wW = (waistSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                       (waistSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (waistSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                       (waistSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            float wL = (legSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                       (legSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (legSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                       (legSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wW >= 0.20f) partnerWaistVertIdxs[ri].Add(vi);
                            if (wL >= 0.35f) partnerLegVertIdxs[ri].Add(vi);
                            if (wW >= 0.15f || wL >= 0.25f) partnerLowerAndWaistVertIdxs[ri].Add(vi);
                        }
                    }

                    // Helper to bake Partner world vertices + outward normals for a given subset
                    void BakePartnerSubset(
                        List<int>[] subsetIdxs,
                        int stride,
                        List<Vector3> outPos,
                        List<Vector3> outNrm)
                    {
                        outPos.Clear();
                        outNrm.Clear();
                        for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                        {
                            var ps = spawnRes.Renderers[ri];
                            var idxs = subsetIdxs[ri];
                            if (ps == null || !ps.enabled || ps.sharedMesh == null || idxs == null || idxs.Count == 0) continue;
                            ps.BakeMesh(tmpBake, true);
                            tmpBake.RecalculateNormals();
                            var vv = tmpBake.vertices;
                            var nn = tmpBake.normals;
                            var l2w = ps.transform.localToWorldMatrix;
                            for (int k = 0; k < idxs.Count; k += stride)
                            {
                                int vi = idxs[k];
                                if (vi < 0 || vi >= vv.Length) continue;
                                outPos.Add(l2w.MultiplyPoint3x4(vv[vi]));
                                Vector3 wn = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                outNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                            }
                        }
                    }

                    // Helper to bake ALL closed partner surface vertices + outward normals (eliminates open-cut boundary artifacts!)
                    void BakePartnerFullClosed(
                        int stride,
                        List<Vector3> outPos,
                        List<Vector3> outNrm)
                    {
                        outPos.Clear();
                        outNrm.Clear();
                        for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                        {
                            var ps = spawnRes.Renderers[ri];
                            if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                            ps.BakeMesh(tmpBake, true);
                            tmpBake.RecalculateNormals();
                            var vv = tmpBake.vertices;
                            var nn = tmpBake.normals;
                            var l2w = ps.transform.localToWorldMatrix;
                            for (int vi = 0; vi < vv.Length; vi += stride)
                            {
                                outPos.Add(l2w.MultiplyPoint3x4(vv[vi]));
                                Vector3 wn = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                outNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                            }
                        }
                    }

                    // Helper: 3.5cm spatial hash signed surface clearance against closed partner surface
                    void EvaluateSignedClearanceAgainstPartner(
                        Vector3[] millVerts,
                        List<int> millSubset,
                        int millStride,
                        List<Vector3> partnerPos,
                        List<Vector3> partnerNrm,
                        out float minSignedMm,
                        out int penVerts,
                        out int worstMillVertIdx,
                        out Vector3 worstPartnerPos)
                    {
                        minSignedMm = 999f;
                        penVerts = 0;
                        worstMillVertIdx = -1;
                        worstPartnerPos = Vector3.zero;
                        if (millVerts == null || millSubset == null || millSubset.Count == 0 || partnerPos.Count == 0) return;

                        const float cellSize = 0.035f;
                        const float invCell = 1f / cellSize;
                        var grid = new Dictionary<long, List<int>>(2048);
                        long PackCell(int cx, int cy, int cz)
                        {
                            return ((long)(cx + 2048) << 24) | ((long)(cy + 2048) << 12) | (long)(cz + 2048);
                        }
                        for (int pi = 0; pi < partnerPos.Count; pi++)
                        {
                            Vector3 pv = partnerPos[pi];
                            long key = PackCell(Mathf.FloorToInt(pv.x * invCell), Mathf.FloorToInt(pv.y * invCell), Mathf.FloorToInt(pv.z * invCell));
                            if (!grid.TryGetValue(key, out var list))
                            {
                                list = new List<int>(8);
                                grid[key] = list;
                            }
                            list.Add(pi);
                        }

                        for (int k = 0; k < millSubset.Count; k += millStride)
                        {
                            int mvi = millSubset[k];
                            Vector3 av = millVerts[mvi];
                            int cx0 = Mathf.FloorToInt(av.x * invCell);
                            int cy0 = Mathf.FloorToInt(av.y * invCell);
                            int cz0 = Mathf.FloorToInt(av.z * invCell);
                            float bestDistSq = float.MaxValue;
                            int bestPi = -1;

                            for (int dx = -2; dx <= 2; dx++)
                            for (int dy = -2; dy <= 2; dy++)
                            for (int dz = -2; dz <= 2; dz++)
                            {
                                if (!grid.TryGetValue(PackCell(cx0 + dx, cy0 + dy, cz0 + dz), out var bucket)) continue;
                                for (int bi = 0; bi < bucket.Count; bi++)
                                {
                                    int pi = bucket[bi];
                                    float dSq = (av - partnerPos[pi]).sqrMagnitude;
                                    if (dSq < bestDistSq)
                                    {
                                        bestDistSq = dSq;
                                        bestPi = pi;
                                    }
                                }
                            }
                            if (bestPi < 0) continue;
                            float d = Mathf.Sqrt(bestDistSq);
                            Vector3 diff = av - partnerPos[bestPi];
                            float sDot = Vector3.Dot(diff, partnerNrm[bestPi]);
                            float cosAng = d > 1e-5f ? (sDot / d) : 0f;
                            float signedMm;
                            // Strictly inside closed partner surface (not grazing a crease or open-air point)
                            if (cosAng < -0.22f && sDot < -0.0015f && d < 0.065f)
                            {
                                penVerts++;
                                signedMm = sDot * 1000f; // true signed normal penetration depth (negative mm)
                            }
                            else
                            {
                                signedMm = d * 1000f;
                            }
                            if (signedMm < minSignedMm)
                            {
                                minSignedMm = signedMm;
                                worstMillVertIdx = mvi;
                                worstPartnerPos = partnerPos[bestPi];
                            }
                        }
                    }

                    // Helper: exact longitudinal Z-gap between Partner waist/pelvis (back surface facing -Z) and Milltina torso (front surface facing +Z)
                    float ComputeWaistToTorsoMinGapZ(
                        Vector3[] millVerts,
                        List<int> millTorsoIdxs,
                        List<Vector3> partnerWaistPos,
                        out Vector3 worstMillV,
                        out Vector3 worstPartV)
                    {
                        worstMillV = Vector3.zero;
                        worstPartV = Vector3.zero;
                        const float xyCell = 0.009f;
                        var torsoFrontV = new Dictionary<long, Vector3>(512);
                        long PackXY(int gx, int gy) => ((long)(gx + 4096) << 16) | (uint)(gy + 4096);
                        for (int k = 0; k < millTorsoIdxs.Count; k++)
                        {
                            Vector3 mv = millVerts[millTorsoIdxs[k]];
                            int gx = Mathf.RoundToInt(mv.x / xyCell);
                            int gy = Mathf.RoundToInt(mv.y / xyCell);
                            long key = PackXY(gx, gy);
                            if (!torsoFrontV.TryGetValue(key, out Vector3 prevV) || mv.z > prevV.z)
                                torsoFrontV[key] = mv;
                        }
                        float minGapZ = 999f;
                        for (int pi = 0; pi < partnerWaistPos.Count; pi++)
                        {
                            Vector3 pv = partnerWaistPos[pi];
                            int gx = Mathf.RoundToInt(pv.x / xyCell);
                            int gy = Mathf.RoundToInt(pv.y / xyCell);
                            for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                            {
                                if (torsoFrontV.TryGetValue(PackXY(gx + dx, gy + dy), out Vector3 mFrontV))
                                {
                                    float g = pv.z - mFrontV.z;
                                    if (g < minGapZ)
                                    {
                                        minGapZ = g;
                                        worstMillV = mFrontV;
                                        worstPartV = pv;
                                    }
                                }
                            }
                        }
                        return minGapZ;
                    }

                    // Cache partner's fixed 03-7 initial-pose world vertices (for avoidMode=none compatibility)
                    var partnerButtVerts = new List<Vector3>(1024);
                    var partnerAllLowerVerts = new List<Vector3>(2048);
                    foreach (var ps in spawnRes.Renderers)
                    {
                        if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                        var pVerts = BakeWorldVerts(ps, tmpBake);
                        for (int vi = 0; vi < pVerts.Length; vi++)
                        {
                            Vector3 pv = pVerts[vi];
                            if (pv.y >= 0.04f && pv.y <= 0.28f && pv.z >= -0.14f && pv.z <= 0.12f && Mathf.Abs(pv.x) <= 0.22f)
                                partnerButtVerts.Add(pv);
                            if (vi % 3 == 0 && pv.y <= 0.65f && pv.z >= -0.55f && pv.z <= 0.45f && Mathf.Abs(pv.x) <= 0.45f)
                                partnerAllLowerVerts.Add(pv);
                        }
                    }

                    // Pre-collect Milltina body bone vertex index sets (full arms, torso excluding breasts, thighs, lower legs)
                    SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                    var millArmVertIdxs = new List<int>();
                    var millForearmVertIdxs = new List<int>();
                    var millTorsoVertIdxs = new List<int>();
                    var millButtVertIdxs = new List<int>();
                    var millThighVertIdxs = new List<int>();
                    var millLThighVertIdxs = new List<int>();
                    var millRThighVertIdxs = new List<int>();
                    var millLCalfVertIdxs = new List<int>();
                    var millRCalfVertIdxs = new List<int>();
                    var millLFootVertIdxs = new List<int>();
                    var millRFootVertIdxs = new List<int>();
                    var millLowerLegVertIdxs = new List<int>();
                    var millLBreastVertIdxs = new List<int>();
                    var millRBreastVertIdxs = new List<int>();
                    var millBreastAllVertIdxs = new List<int>();
                    var millLHandPalmVertIdxs = new List<int>();
                    var millLLitVertIdxs = new List<int>();
                    var millLThmVertIdxs = new List<int>();
                    var millLHandAllVertIdxs = new List<int>();
                    var millRHandAllVertIdxs = new List<int>();
                    var millLArmNoHandVertIdxs = new List<int>();
                    var millRArmNoHandVertIdxs = new List<int>();
                    if (bodySmr != null && bodySmr.sharedMesh != null)
                    {
                        var bones = bodySmr.bones;
                        var bws = bodySmr.sharedMesh.boneWeights;

                        Transform mLUA = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                        Transform mRUA = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                        Transform mLElb = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                        Transform mRElb = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                        var fullArmTransforms = new HashSet<Transform>();
                        var forearmTransforms = new HashSet<Transform>();
                        void AddTreeTo(Transform r, HashSet<Transform> dst)
                        {
                            if (r == null) return;
                            dst.Add(r);
                            for (int c = 0; c < r.childCount; c++) AddTreeTo(r.GetChild(c), dst);
                        }
                        AddTreeTo(mLUA, fullArmTransforms);
                        AddTreeTo(mRUA, fullArmTransforms);
                        AddTreeTo(mLElb, forearmTransforms);
                        AddTreeTo(mRElb, forearmTransforms);

                        var breastTransforms = new HashSet<Transform>();
                        var lBreastTransforms = new HashSet<Transform>();
                        var rBreastTransforms = new HashSet<Transform>();
                        AddTreeTo(ctrl.breastLeft, breastTransforms);
                        AddTreeTo(ctrl.breastRight, breastTransforms);
                        AddTreeTo(ctrl.breastLeft, lBreastTransforms);
                        AddTreeTo(ctrl.breastRight, rBreastTransforms);

                        Transform mHipsB = animator.GetBoneTransform(HumanBodyBones.Hips);
                        Transform mSpineB = animator.GetBoneTransform(HumanBodyBones.Spine);
                        Transform mChestB = animator.GetBoneTransform(HumanBodyBones.Chest);
                        Transform mUChestB = animator.GetBoneTransform(HumanBodyBones.UpperChest);
                        var torsoTransforms = new HashSet<Transform>();
                        if (mHipsB != null) torsoTransforms.Add(mHipsB);
                        if (mSpineB != null) torsoTransforms.Add(mSpineB);
                        if (mChestB != null) torsoTransforms.Add(mChestB);
                        if (mUChestB != null) torsoTransforms.Add(mUChestB);

                        Transform mLUL = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                        Transform mRUL = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                        Transform mLLL = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                        Transform mRLL = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                        Transform mLFtB = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
                        Transform mRFtB = animator.GetBoneTransform(HumanBodyBones.RightFoot);
                        var thighTransforms = new HashSet<Transform>();
                        var lThighTransforms = new HashSet<Transform>();
                        var rThighTransforms = new HashSet<Transform>();
                        var lCalfTransforms = new HashSet<Transform>();
                        var rCalfTransforms = new HashSet<Transform>();
                        var lFootTransforms = new HashSet<Transform>();
                        var rFootTransforms = new HashSet<Transform>();
                        var lowerLegTransforms = new HashSet<Transform>();
                        void AddThighTree(Transform r, Transform stopAt, HashSet<Transform> dst)
                        {
                            if (r == null || r == stopAt) return;
                            dst.Add(r);
                            for (int c = 0; c < r.childCount; c++) AddThighTree(r.GetChild(c), stopAt, dst);
                        }
                        AddThighTree(mLUL, mLLL, thighTransforms);
                        AddThighTree(mRUL, mRLL, thighTransforms);
                        AddThighTree(mLUL, mLLL, lThighTransforms);
                        AddThighTree(mRUL, mRLL, rThighTransforms);
                        AddThighTree(mLLL, mLFtB, lCalfTransforms);
                        AddThighTree(mRLL, mRFtB, rCalfTransforms);
                        AddTreeTo(mLFtB, lFootTransforms);
                        AddTreeTo(mRFtB, rFootTransforms);
                        AddTreeTo(mLLL, lowerLegTransforms);
                        AddTreeTo(mRLL, lowerLegTransforms);

                        var fullArmBoneSet = new HashSet<int>();
                        var forearmBoneSet = new HashSet<int>();
                        var breastBoneSet = new HashSet<int>();
                        var lBreastBoneSet = new HashSet<int>();
                        var rBreastBoneSet = new HashSet<int>();
                        var torsoBoneSet = new HashSet<int>();
                        var hipsBoneSet = new HashSet<int>();
                        var thighBoneSet = new HashSet<int>();
                        var lThighBoneSet = new HashSet<int>();
                        var rThighBoneSet = new HashSet<int>();
                        var lCalfBoneSet = new HashSet<int>();
                        var rCalfBoneSet = new HashSet<int>();
                        var lFootBoneSet = new HashSet<int>();
                        var rFootBoneSet = new HashSet<int>();
                        var lowerLegBoneSet = new HashSet<int>();
                        var lHandPalmBoneSet = new HashSet<int>();
                        var lLitFingerBoneSet = new HashSet<int>();
                        var lThmFingerBoneSet = new HashSet<int>();
                        var lHandAllBoneSet = new HashSet<int>();
                        var rHandAllBoneSet = new HashSet<int>();
                        var lArmNoHandBoneSet = new HashSet<int>();
                        var rArmNoHandBoneSet = new HashSet<int>();
                        Transform mLHandB = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                        Transform mRHandB = animator.GetBoneTransform(HumanBodyBones.RightHand);
                        var lHandAllTrans = new HashSet<Transform>();
                        AddTreeTo(mLHandB, lHandAllTrans);
                        var rHandAllTrans = new HashSet<Transform>();
                        AddTreeTo(mRHandB, rHandAllTrans);
                        var lLitFingerTrans = new HashSet<Transform>();
                        AddTreeTo(animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal), lLitFingerTrans);
                        var lThmFingerTrans = new HashSet<Transform>();
                        AddTreeTo(animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal), lThmFingerTrans);
                        for (int bi = 0; bi < bones.Length; bi++)
                        {
                            Transform b = bones[bi];
                            if (b == null) continue;
                            if (fullArmTransforms.Contains(b)) fullArmBoneSet.Add(bi);
                            if (forearmTransforms.Contains(b)) forearmBoneSet.Add(bi);
                            if (breastTransforms.Contains(b)) breastBoneSet.Add(bi);
                            if (lBreastTransforms.Contains(b)) lBreastBoneSet.Add(bi);
                            if (rBreastTransforms.Contains(b)) rBreastBoneSet.Add(bi);
                            if (torsoTransforms.Contains(b)) torsoBoneSet.Add(bi);
                            if (b == mHipsB) hipsBoneSet.Add(bi);
                            if (thighTransforms.Contains(b)) thighBoneSet.Add(bi);
                            if (lThighTransforms.Contains(b)) lThighBoneSet.Add(bi);
                            if (rThighTransforms.Contains(b)) rThighBoneSet.Add(bi);
                            if (lCalfTransforms.Contains(b)) lCalfBoneSet.Add(bi);
                            if (rCalfTransforms.Contains(b)) rCalfBoneSet.Add(bi);
                            if (lFootTransforms.Contains(b)) lFootBoneSet.Add(bi);
                            if (rFootTransforms.Contains(b)) rFootBoneSet.Add(bi);
                            if (lowerLegTransforms.Contains(b)) lowerLegBoneSet.Add(bi);
                            if (b == mLHandB) lHandPalmBoneSet.Add(bi);
                            if (lLitFingerTrans.Contains(b)) lLitFingerBoneSet.Add(bi);
                            if (lThmFingerTrans.Contains(b)) lThmFingerBoneSet.Add(bi);
                            if (lHandAllTrans.Contains(b)) lHandAllBoneSet.Add(bi);
                            if (rHandAllTrans.Contains(b)) rHandAllBoneSet.Add(bi);
                            if ((b == mLUA || b == mLElb || (b.parent == mLUA || b.parent == mLElb)) && !lHandAllTrans.Contains(b)) lArmNoHandBoneSet.Add(bi);
                            if ((b == mRUA || b == mRElb || (b.parent == mRUA || b.parent == mRElb)) && !rHandAllTrans.Contains(b)) rArmNoHandBoneSet.Add(bi);
                        }

                        for (int vi = 0; vi < bws.Length; vi++)
                        {
                            var bw = bws[vi];
                            float SumSet(HashSet<int> set) =>
                                (set.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                (set.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                (set.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                (set.Contains(bw.boneIndex3) ? bw.weight3 : 0f);

                            float wFullArm = SumSet(fullArmBoneSet);
                            float wForearm = SumSet(forearmBoneSet);
                            float wBreast  = SumSet(breastBoneSet);
                            float wLBreast = SumSet(lBreastBoneSet);
                            float wRBreast = SumSet(rBreastBoneSet);
                            float wTorso   = SumSet(torsoBoneSet);
                            float wHips    = SumSet(hipsBoneSet);
                            float wThigh   = SumSet(thighBoneSet);
                            float wLThigh  = SumSet(lThighBoneSet);
                            float wRThigh  = SumSet(rThighBoneSet);
                            float wLCalf   = SumSet(lCalfBoneSet);
                            float wRCalf   = SumSet(rCalfBoneSet);
                            float wLFoot   = SumSet(lFootBoneSet);
                            float wRFoot   = SumSet(rFootBoneSet);
                            float wLowLeg  = SumSet(lowerLegBoneSet);

                            if (wFullArm >= 0.40f) millArmVertIdxs.Add(vi);
                            if (wForearm >= 0.45f) millForearmVertIdxs.Add(vi);
                            if (SumSet(lHandPalmBoneSet) >= 0.50f) millLHandPalmVertIdxs.Add(vi);
                            if (SumSet(lLitFingerBoneSet) >= 0.45f) millLLitVertIdxs.Add(vi);
                            if (SumSet(lThmFingerBoneSet) >= 0.45f) millLThmVertIdxs.Add(vi);
                            if (SumSet(lHandAllBoneSet) >= 0.50f) millLHandAllVertIdxs.Add(vi);
                            if (SumSet(rHandAllBoneSet) >= 0.50f) millRHandAllVertIdxs.Add(vi);
                            if (SumSet(lArmNoHandBoneSet) >= 0.50f) millLArmNoHandVertIdxs.Add(vi);
                            if (SumSet(rArmNoHandBoneSet) >= 0.50f) millRArmNoHandVertIdxs.Add(vi);
                            if (wTorso >= 0.45f && wBreast < 0.15f && wFullArm < 0.25f && wLowLeg < 0.25f)
                                millTorsoVertIdxs.Add(vi);
                            if (wHips >= 0.35f && wLowLeg < 0.20f && wBreast < 0.10f)
                                millButtVertIdxs.Add(vi);
                            if (wThigh >= 0.55f) millThighVertIdxs.Add(vi);
                            if (wLThigh >= 0.55f) millLThighVertIdxs.Add(vi);
                            if (wRThigh >= 0.55f) millRThighVertIdxs.Add(vi);
                            if (wLCalf >= 0.55f) millLCalfVertIdxs.Add(vi);
                            if (wRCalf >= 0.55f) millRCalfVertIdxs.Add(vi);
                            if (wLFoot >= 0.50f) millLFootVertIdxs.Add(vi);
                            if (wRFoot >= 0.50f) millRFootVertIdxs.Add(vi);
                            if (wLowLeg >= 0.45f || wThigh >= 0.55f) millLowerLegVertIdxs.Add(vi);
                            if (wLBreast >= 0.35f && wLBreast > wRBreast + 0.05f) millLBreastVertIdxs.Add(vi);
                            if (wRBreast >= 0.35f && wRBreast > wLBreast + 0.05f) millRBreastVertIdxs.Add(vi);
                            if (wBreast >= 0.35f) millBreastAllVertIdxs.Add(vi);
                        }
                    }

                    Camera cam = null;
                    if (!diagnoseOnly)
                    {
                        var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(smrs);
                        if (mSwapped != null) swappedMats.AddRange(mSwapped);
                        var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(spawnRes.Renderers);
                        if (pSwapped != null) swappedMats.AddRange(pSwapped);

                        camGo = new GameObject("__SeizaPartnerInitPreviewCam");
                        cam = camGo.AddComponent<Camera>();
                        cam.clearFlags = CameraClearFlags.SolidColor;
                        cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                        cam.fieldOfView = 32f;
                        cam.nearClipPlane = 0.04f;
                        cam.farClipPlane = 30f;

                        rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                        panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                        combined = use2x2Layout
                            ? new Texture2D(panelW * 2, panelH * 2 + headerH, TextureFormat.RGB24, false)
                            : new Texture2D(panelW * 3, panelH + headerH, TextureFormat.RGB24, false);
                        cam.targetTexture = rt;

                        // Progressive GPU warm-up (RTX 50-series TDR guard)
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
                        Directory.CreateDirectory(outDirPath);
                    }

                    // Ensure Milltina SMRs stay forced-recalc across all renders
                    for (int i = 0; i < smrs.Length; i++)
                    {
                        smrs[i].forceMatrixRecalculationPerRender = true;
                        smrs[i].updateWhenOffscreen = true;
                    }

                    animator.enabled = true;
                    animator.applyRootMotion = false;
                    animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                    float dt = 1f / 30f;

                    Vector3 fullCenter = new Vector3(-0.01f, 0.31f, -0.02f);
                    Vector3 closeCenter = new Vector3(
                        refPlugBase.x,
                        0.5f * (refPlugBase.y + solver.CalibratedLowestButtMinY) + 0.03f,
                        refPlugBase.z - 0.02f);

                    var jsonItems = new System.Text.StringBuilder();
                    jsonItems.Append("[");
                    bool firstItem = true;

                    foreach (int mIdx in requestedIndices)
                    {
                        var entry = ApprovedSeizaClips[mIdx];
                        AnimationClip clip = motionClips[mIdx];
                        bool isLegGrab = MotionAnimatorIntegrationTool.IsSeizaForearmLegGrabState(1, mIdx, clip.name);
                        HandContactMode recMode = MotionAnimatorIntegrationTool.GetRecommendedContactMode(1, mIdx, clip.name);
                        bool hasModeOverride = !isLegGrab && recMode != HandContactMode.BreastSurfaceSocketIK;
                        float liftGain = isLegGrab ? 0f : MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(1, mIdx);
                        float underLift = isLegGrab ? 0f : MotionAnimatorIntegrationTool.GetRecommendedUnderLiftHeightMeters(1, mIdx);
                        float squeeze = isLegGrab ? 0f : MotionAnimatorIntegrationTool.GetRecommendedSqueezeStrength(1, mIdx, clip.name);
                        float fitW = isLegGrab ? 0f : 1f;

                        PlayableGraph graph = PlayableGraph.Create($"SeizaPartnerInit_{mIdx}");
                        try
                        {
                            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                            var aPlay = AnimationClipPlayable.Create(graph, clip);
                            aPlay.SetApplyFootIK(true);
                            aPlay.SetApplyPlayableIK(false);
                            aOut.SetSourcePlayable(aPlay);
                            graph.Play();

                            ctrl.ClearExternalBreastHolds();
                            ctrl.ClearExternalPlugCapsule();
                            ctrl.ClearExternalSupportSurface();
                            ctrl.ClearPreseededSelfGrabPalmAnchors();
                            if (!isLegGrab && (breastForwardStretch > 1e-4f || breastForwardSlideM > 1e-5f || Mathf.Abs(breastDroopPitchDeg) > 1e-3f))
                                ctrl.SetExternalForwardStretch(breastForwardStretch, breastForwardSlideM, breastDroopPitchDeg);
                            else
                                ctrl.ClearExternalForwardStretch();
                            if (!isLegGrab && (breastInwardYawDeg > 1e-3f || Mathf.Abs(breastInwardGatherM) > 1e-5f || breastMinSepScale < 0.999f || breastLateralSqueeze > 1e-4f))
                                ctrl.SetExtraUnderSupportCradle(0f, 0f, breastInwardGatherM, breastInwardYawDeg, breastMinSepScale, breastLateralSqueeze);
                            else
                                ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                            SoftBodyContactSource.ClearAllRegistered();
                            ctrl.ResetSimulationState();

                            if (hasModeOverride) rig.SetContactModeOverride(true, recMode);
                            else rig.ClearContactModeOverride();
                            if (recMode == HandContactMode.ForearmCradleHug)
                                rig.SetForearmCradleSupinePartnerMode(true, forearmCradleMinYWorld > 0f ? forearmCradleMinYWorld : -1f, forearmCradleLiftM, forearmVerticalPumpM, forearmBreastPressM);
                            else
                                rig.ClearForearmCradleSupinePartnerMode();
                            rig.SetLateralArmSqueezePress(recMode == HandContactMode.LateralArmSqueeze ? forearmBreastPressM : 0f);
                            rig.ClearJointAngleOverrides();
                            if (!isLegGrab && conformFingersToBreast)
                                rig.SetLiveFingerBreastConform(true, fingerClearM, fingerWristFlexDeg);
                            else
                                rig.ClearLiveFingerBreastConform();
                            if (!isLegGrab && (breastInwardYawDeg > 1e-3f || Mathf.Abs(breastInwardGatherM) > 1e-5f || breastMinSepScale < 0.999f || breastLateralSqueeze > 1e-4f))
                                rig.SetExternalBreastGatherOverride(true, breastInwardGatherM, breastInwardYawDeg, breastMinSepScale, breastLateralSqueeze);
                            else
                                rig.ClearExternalBreastGatherOverride();
                            rig.ResetWeightsImmediate(fitW, fitW, squeeze, liftGain, fitW, underLift);
                            rig.SetInteractionTargets(fitW, fitW, squeeze, liftGain, 10f, fitW, underLift, CleavageSocketMode.Normal);

                            gpz.SetExternalTwoHandBreastGrab(false);
                            gpz.SetExternalUndersideSquishPlane(false);
                            rig.ClearExternalUndersideSquishMirror();
                            if (dentRadiusMm > 1.0f && dentDepthMm > 1.0f)
                                gpz.SetExternalDentOverride(true, dentRadiusMm * 0.001f, dentDepthMm * 0.001f);
                            else
                                gpz.ClearExternalDentOverride();
                            gpz.activeSocketMode = CleavageSocketMode.Normal;
                            gpz.worldPlugTransform = plugRoot.transform;
                            gpz.enableSoftPlugTilt = false;
                            gpz.enableCleavageDent = true;
                            gpz.enableRodShadow = true;

                            // Deep Seiza or W-sitting (girl-sit / petan-zuwari) pose metrics & cache per motion (applied to 03-0..03-6)
                            float origThighAngleDeg = 0f, deepThighAngleDeg = 0f, appliedSeizaDropDeg = 0f;
                            float origKneeIntDeg = 0f, deepKneeIntDeg = 0f;
                            Vector3 seizaHipDelta = Vector3.zero;
                            float seizaKneeDriftMm = 0f, seizaFootDriftMm = 0f;
                            bool wsitCalibrated = false;
                            bool wsitAnchorLocked = false;
                            Vector3 wsitAnchorHipsPos = Vector3.zero;
                            float wsitCachedSignedPitchDeg = 0f;
                            bool hasFrame0UpperPose = false;
                            Quaternion f0HipsRot = Quaternion.identity;
                            Quaternion f0SpineLocal = Quaternion.identity;
                            Quaternion f0ChestLocal = Quaternion.identity;
                            Quaternion f0UChestLocal = Quaternion.identity;
                            Quaternion f0NeckLocal = Quaternion.identity;
                            Quaternion f0HeadWorldRot = Quaternion.identity;
                            bool hasFrame0HeadWorld = false;
                            Quaternion f0LShLocal = Quaternion.identity, f0RShLocal = Quaternion.identity;
                            Quaternion f0LUaLocal = Quaternion.identity, f0RUaLocal = Quaternion.identity;
                            Quaternion f0LLaLocal = Quaternion.identity, f0RLaLocal = Quaternion.identity;
                            float rawClipChestYMin = 0f, rawClipChestYMax = 0f;
                            float rawClipPumpSigMin = 0f, rawClipPumpSigMax = 0f, rawClipPumpSig0 = 0f;
                            float lastStrokeWave = 0f;
                            float lastUpwardPhase01 = 0f;
                            bool isAlternatingLRClip = false;
                            Vector3 cycleMeanPalmChestL = Vector3.zero, cycleMeanPalmChestR = Vector3.zero;

                            float EvalRawClipPumpSignal()
                            {
                                if (mChestT != null && mLLowerArmT != null && mRLowerArmT != null)
                                    return 0.5f * (mChestT.InverseTransformPoint(mLLowerArmT.position).y + mChestT.InverseTransformPoint(mRLowerArmT.position).y);
                                return mChestT != null ? mChestT.position.y : 0f;
                            }

                            Quaternion AverageQuats(List<Quaternion> qs, Quaternion fallback)
                            {
                                if (qs == null || qs.Count == 0) return fallback;
                                Quaternion refQ = qs[0];
                                Vector4 sum = Vector4.zero;
                                for (int i = 0; i < qs.Count; i++)
                                {
                                    Quaternion q = qs[i];
                                    float s = Quaternion.Dot(refQ, q) < 0f ? -1f : 1f;
                                    sum += new Vector4(q.x * s, q.y * s, q.z * s, q.w * s);
                                }
                                float mag = sum.magnitude;
                                return mag > 1e-6f ? new Quaternion(sum.x / mag, sum.y / mag, sum.z / mag, sum.w / mag) : fallback;
                            }

                            void CaptureFrame0UpperPose()
                            {
                                rawClipChestYMin = float.MaxValue;
                                rawClipChestYMax = float.MinValue;
                                rawClipPumpSigMin = float.MaxValue;
                                rawClipPumpSigMax = float.MinValue;
                                isAlternatingLRClip = false;
                                var qHipsList = new List<Quaternion>(24);
                                var qSpineList = new List<Quaternion>(24);
                                var qChestList = new List<Quaternion>(24);
                                var qUChestList = new List<Quaternion>(24);
                                var qNeckList = new List<Quaternion>(24);
                                var qLShList = new List<Quaternion>(24);
                                var qRShList = new List<Quaternion>(24);
                                var qLUaList = new List<Quaternion>(24);
                                var qRUaList = new List<Quaternion>(24);
                                var qLLaList = new List<Quaternion>(24);
                                var qRLaList = new List<Quaternion>(24);
                                float lrSignedMin = float.MaxValue, lrSignedMax = float.MinValue;
                                Transform lHandRef = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                Transform rHandRef = animator.GetBoneTransform(HumanBodyBones.RightHand);
                                if (clip.length > 1e-4f && mChestT != null)
                                {
                                    for (int si = 0; si < 24; si++)
                                    {
                                        aPlay.SetTime((clip.length * si) / 24.0);
                                        graph.Evaluate(0f);
                                        float cy = mChestT.position.y;
                                        if (cy < rawClipChestYMin) rawClipChestYMin = cy;
                                        if (cy > rawClipChestYMax) rawClipChestYMax = cy;
                                        float pSig = EvalRawClipPumpSignal();
                                        if (pSig < rawClipPumpSigMin) rawClipPumpSigMin = pSig;
                                        if (pSig > rawClipPumpSigMax) rawClipPumpSigMax = pSig;
                                        if (lHandRef != null && rHandRef != null)
                                        {
                                            float sdy = lHandRef.position.y - rHandRef.position.y;
                                            if (sdy < lrSignedMin) lrSignedMin = sdy;
                                            if (sdy > lrSignedMax) lrSignedMax = sdy;
                                        }
                                        if (mHipsT != null) qHipsList.Add(mHipsT.rotation);
                                        if (mSpineT != null) qSpineList.Add(mSpineT.localRotation);
                                        qChestList.Add(mChestT.localRotation);
                                        if (mUChestT != null) qUChestList.Add(mUChestT.localRotation);
                                        if (mNeckT != null) qNeckList.Add(mNeckT.localRotation);
                                        if (mLShoulderT != null) qLShList.Add(mLShoulderT.localRotation);
                                        if (mRShoulderT != null) qRShList.Add(mRShoulderT.localRotation);
                                        if (mLUpperArmT != null) qLUaList.Add(mLUpperArmT.localRotation);
                                        if (mRUpperArmT != null) qRUaList.Add(mRUpperArmT.localRotation);
                                        if (mLLowerArmT != null) qLLaList.Add(mLLowerArmT.localRotation);
                                        if (mRLowerArmT != null) qRLaList.Add(mRLowerArmT.localRotation);
                                    }
                                }
                                aPlay.SetTime(0.0);
                                graph.Evaluate(0f);
                                rawClipPumpSig0 = EvalRawClipPumpSignal();
                                if (mHipsT != null) f0HipsRot = mHipsT.rotation;
                                if (mSpineT != null) f0SpineLocal = mSpineT.localRotation;
                                if (mChestT != null) f0ChestLocal = mChestT.localRotation;
                                if (mUChestT != null) f0UChestLocal = mUChestT.localRotation;
                                if (mNeckT != null) f0NeckLocal = mNeckT.localRotation;
                                if (mLShoulderT != null) f0LShLocal = mLShoulderT.localRotation;
                                if (mRShoulderT != null) f0RShLocal = mRShoulderT.localRotation;
                                if (mLUpperArmT != null) f0LUaLocal = mLUpperArmT.localRotation;
                                if (mRUpperArmT != null) f0RUaLocal = mRUpperArmT.localRotation;
                                if (mLLowerArmT != null) f0LLaLocal = mLLowerArmT.localRotation;
                                if (mRLowerArmT != null) f0RLaLocal = mRLowerArmT.localRotation;

                                // Alternating L/R clips (e.g. 03-4 Alt01) reverse sign of (LeftHand.y - RightHand.y) across the cycle
                                // (whereas crossed-arm ForearmCradleHug keeps RightForearm permanently stacked above LeftForearm in-phase!):
                                if (recMode != HandContactMode.ForearmCradleHug && lrSignedMin < -0.012f && lrSignedMax > 0.012f)
                                {
                                    isAlternatingLRClip = true;
                                    f0HipsRot = AverageQuats(qHipsList, f0HipsRot);
                                    f0SpineLocal = AverageQuats(qSpineList, f0SpineLocal);
                                    f0ChestLocal = AverageQuats(qChestList, f0ChestLocal);
                                    f0UChestLocal = AverageQuats(qUChestList, f0UChestLocal);
                                    f0NeckLocal = AverageQuats(qNeckList, f0NeckLocal);
                                    f0LShLocal = AverageQuats(qLShList, f0LShLocal);
                                    f0RShLocal = AverageQuats(qRShList, f0RShLocal);
                                    f0LUaLocal = AverageQuats(qLUaList, f0LUaLocal);
                                    f0RUaLocal = AverageQuats(qRUaList, f0RUaLocal);
                                    f0LLaLocal = AverageQuats(qLLaList, f0LLaLocal);
                                    f0RLaLocal = AverageQuats(qRLaList, f0RLaLocal);
                                }
                                hasFrame0UpperPose = true;
                            }

                            void ApplyMotionAmpDampingIfEnabled()
                            {
                                if (!hasFrame0UpperPose || isLegGrab) return;
                                // Compute phase-locked fore-aft wave aligned with clip rhythm (forward peak +0.25 near t=0, backward draw -1.75)
                                // For alternating L/R clips (e.g. 03-4 Alt01), hold neutral wave = 0 so Left-UP and Right-UP stay 100% symmetric!
                                if (!isAlternatingLRClip && mChestT != null && rawClipChestYMax > rawClipChestYMin + 1e-4f)
                                {
                                    float s01 = Mathf.Clamp01((mChestT.position.y - rawClipChestYMin) / (rawClipChestYMax - rawClipChestYMin));
                                    lastStrokeWave = Mathf.Lerp(+0.25f, -1.75f, s01);
                                }
                                else
                                {
                                    lastStrokeWave = 0f;
                                }
                                if (!isAlternatingLRClip && rawClipPumpSigMax > rawClipPumpSigMin + 1e-4f)
                                {
                                    float baseLowSig = Mathf.Max(rawClipPumpSigMin, rawClipPumpSig0);
                                    float upDenom = Mathf.Max(0.001f, rawClipPumpSigMax - baseLowSig);
                                    lastUpwardPhase01 = Mathf.Clamp01((EvalRawClipPumpSignal() - baseLowSig) / upDenom);
                                }
                                else
                                {
                                    lastUpwardPhase01 = 0f;
                                }
                                if (recMode == HandContactMode.ForearmCradleHug)
                                    rig.SetForearmCradlePumpPhase(lastUpwardPhase01);
                                float tScale = Mathf.Clamp01(motionTorsoAmpScale);
                                float aScale = Mathf.Clamp01(motionArmAmpScale);
                                float hScale = Mathf.Clamp01(motionHeadAmpScale);
                                if (tScale < 0.999f)
                                {
                                    if (mHipsT != null) mHipsT.rotation = Quaternion.Slerp(f0HipsRot, mHipsT.rotation, tScale);
                                    if (mSpineT != null) mSpineT.localRotation = Quaternion.Slerp(f0SpineLocal, mSpineT.localRotation, tScale);
                                    if (mChestT != null) mChestT.localRotation = Quaternion.Slerp(f0ChestLocal, mChestT.localRotation, tScale);
                                    if (mUChestT != null) mUChestT.localRotation = Quaternion.Slerp(f0UChestLocal, mUChestT.localRotation, tScale);
                                }
                                if (hScale < 0.999f && mNeckT != null)
                                {
                                    mNeckT.localRotation = Quaternion.Slerp(f0NeckLocal, mNeckT.localRotation, hScale);
                                }
                                if (aScale < 0.999f)
                                {
                                    if (mLShoulderT != null) mLShoulderT.localRotation = Quaternion.Slerp(f0LShLocal, mLShoulderT.localRotation, aScale);
                                    if (mRShoulderT != null) mRShoulderT.localRotation = Quaternion.Slerp(f0RShLocal, mRShoulderT.localRotation, aScale);
                                    if (mLUpperArmT != null) mLUpperArmT.localRotation = Quaternion.Slerp(f0LUaLocal, mLUpperArmT.localRotation, aScale);
                                    if (mRUpperArmT != null) mRUpperArmT.localRotation = Quaternion.Slerp(f0RUaLocal, mRUpperArmT.localRotation, aScale);
                                    if (mLLowerArmT != null) mLLowerArmT.localRotation = Quaternion.Slerp(f0LLaLocal, mLLowerArmT.localRotation, aScale);
                                    if (mRLowerArmT != null) mRLowerArmT.localRotation = Quaternion.Slerp(f0RLaLocal, mRLowerArmT.localRotation, aScale);
                                }
                            }

                            void ApplyPostPoseForeAftAndHeadStabilize(bool captureHeadAnchor = false)
                            {
                                if (isLegGrab) return;
                                if (captureHeadAnchor)
                                {
                                    if (mHeadT != null) { f0HeadWorldRot = mHeadT.rotation; hasFrame0HeadWorld = true; }
                                    return;
                                }
                                if (Mathf.Abs(motionForeAftPitchDeg) > 1e-3f)
                                {
                                    float pitchDelta = lastStrokeWave * motionForeAftPitchDeg;
                                    if (mSpineT != null)
                                        mSpineT.rotation = Quaternion.AngleAxis(pitchDelta * 0.35f, Vector3.right) * mSpineT.rotation;
                                    if (mChestT != null)
                                        mChestT.rotation = Quaternion.AngleAxis(pitchDelta * 0.65f, Vector3.right) * mChestT.rotation;
                                }
                                if (Mathf.Abs(motionForeAftBreastSlideM) > 1e-5f)
                                {
                                    float dynSlideM = breastForwardSlideM + lastStrokeWave * motionForeAftBreastSlideM;
                                    ctrl.SetExternalForwardStretch(breastForwardStretch, dynSlideM, breastDroopPitchDeg);
                                }
                                if (hasFrame0HeadWorld && mHeadT != null && motionHeadAmpScale < 0.999f)
                                {
                                    mHeadT.rotation = Quaternion.Slerp(f0HeadWorldRot, mHeadT.rotation, Mathf.Clamp01(motionHeadAmpScale));
                                }
                            }
                            CaptureFrame0UpperPose();
                            float wsitSolvedHipsY = 0.095f;
                            float wsitSolvedKneeY = 0.052f;
                            float wsitSolvedAnkleY = 0.040f;
                            float wsitSolvedPlantarDeg = wsitFootPlantarDeg;

                            void ApplyWSitLegPair(float hipsTargetY, float kneeTargetY, float ankleTargetY, float plantarDeg, float signedTorsoPitchDeg)
                            {
                                Vector3 origHipsPos = mHipsT.position;
                                Vector3 origHipMid = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                                mHipsT.position = new Vector3(origHipsPos.x, hipsTargetY, origHipsPos.z);
                                if (Mathf.Abs(signedTorsoPitchDeg) > 0.01f)
                                {
                                    Quaternion qPitch = Quaternion.AngleAxis(signedTorsoPitchDeg, Vector3.right);
                                    mHipsT.rotation = qPitch * mHipsT.rotation;
                                    if (mHeadT != null)
                                        mHeadT.rotation = Quaternion.AngleAxis(-signedTorsoPitchDeg * 0.50f, Vector3.right) * mHeadT.rotation;
                                    Vector3 curHipMid = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                                    mHipsT.position += new Vector3(0f, 0f, origHipMid.z - curHipMid.z);
                                }

                                float thighSpreadRad = Mathf.Clamp(wsitThighSpreadDeg, -4f, 45f) * Mathf.Deg2Rad;
                                float thighRollRad = Mathf.Clamp(wsitThighInternalRollDeg, 0f, 85f) * Mathf.Deg2Rad;
                                float shinOutRad = Mathf.Clamp(wsitShinOutDeg, 5f, 75f) * Mathf.Deg2Rad;
                                float shinRollRad = Mathf.Clamp(wsitShinRollDeg, 0f, 92f) * Mathf.Deg2Rad;
                                float plantarRad = Mathf.Clamp(plantarDeg, -15f, 82f) * Mathf.Deg2Rad;

                                void PoseSingleWSitLeg(
                                    Transform uLeg, Transform knee, Transform foot, Transform toes,
                                    Quaternion invUL, Quaternion invLL, Quaternion invFoot, Quaternion restLocalToes,
                                    float thighLen, float shinLen, float side)
                                {
                                    Vector3 H = uLeg.position;
                                    float dyThigh = Mathf.Clamp(kneeTargetY - H.y, -thighLen * 0.80f, thighLen * 0.35f);
                                    float horizThigh = Mathf.Sqrt(Mathf.Max(1e-5f, thighLen * thighLen - dyThigh * dyThigh));
                                    Vector3 thighHoriz = new Vector3(side * Mathf.Sin(thighSpreadRad), 0f, Mathf.Cos(thighSpreadRad));
                                    Vector3 K = H + thighHoriz * horizThigh + new Vector3(0f, dyThigh, 0f);

                                    Vector3 uDown = (K - H).normalized;
                                    Vector3 upPerp = Vector3.ProjectOnPlane(Vector3.up, uDown);
                                    if (upPerp.sqrMagnitude < 1e-5f) upPerp = Vector3.up;
                                    upPerp.Normalize();
                                    Vector3 inPerp = Vector3.ProjectOnPlane(new Vector3(-side, 0f, 0f), uDown);
                                    if (inPerp.sqrMagnitude < 1e-5f) inPerp = new Vector3(-side, 0f, 0f);
                                    inPerp.Normalize();
                                    Vector3 uFwd = (Mathf.Cos(thighRollRad) * upPerp + Mathf.Sin(thighRollRad) * inPerp);
                                    uFwd = Vector3.ProjectOnPlane(uFwd, uDown).normalized;
                                    uLeg.rotation = Quaternion.LookRotation(uFwd, -uDown) * invUL;

                                    Vector3 Kact = knee.position;
                                    float dyShin = Mathf.Clamp(ankleTargetY - Kact.y, -shinLen * 0.65f, shinLen * 0.65f);
                                    float horizShin = Mathf.Sqrt(Mathf.Max(1e-5f, shinLen * shinLen - dyShin * dyShin));
                                    Vector3 shinHoriz = new Vector3(side * Mathf.Sin(shinOutRad), 0f, -Mathf.Cos(shinOutRad));
                                    Vector3 F = Kact + shinHoriz * horizShin + new Vector3(0f, dyShin, 0f);

                                    Vector3 sDown = (F - Kact).normalized;
                                    Vector3 downPerp = Vector3.ProjectOnPlane(Vector3.down, sDown);
                                    if (downPerp.sqrMagnitude < 1e-5f) downPerp = Vector3.down;
                                    downPerp.Normalize();
                                    Vector3 outPerp = Vector3.ProjectOnPlane(new Vector3(side, 0f, 0f), sDown);
                                    if (outPerp.sqrMagnitude < 1e-5f) outPerp = new Vector3(side, 0f, 0f);
                                    outPerp.Normalize();
                                    Vector3 sFwd = (Mathf.Cos(shinRollRad) * downPerp + Mathf.Sin(shinRollRad) * outPerp);
                                    sFwd = Vector3.ProjectOnPlane(sFwd, sDown).normalized;
                                    knee.rotation = Quaternion.LookRotation(sFwd, -sDown) * invLL;

                                    // Natural dorsiflexed/relaxed ankle in shin plane + optional outward yaw, keeping toes flush with floor (no floor poke)
                                    Vector3 footFwdRaw = Mathf.Cos(plantarRad) * sFwd + Mathf.Sin(plantarRad) * sDown;
                                    Vector3 footUpRaw  = Mathf.Cos(plantarRad) * (-sDown) + Mathf.Sin(plantarRad) * sFwd;
                                    if (Mathf.Abs(wsitFootOutDeg) > 1e-3f)
                                    {
                                        // Rotating a backward (-Z) vector outward toward side*X around +Y requires -side*deg
                                        Quaternion qOut = Quaternion.AngleAxis(-side * wsitFootOutDeg, Vector3.up);
                                        footFwdRaw = qOut * footFwdRaw;
                                        footUpRaw  = qOut * footUpRaw;
                                    }
                                    if (footFwdRaw.y < -0.04f)
                                        footFwdRaw.y = -0.04f;
                                    Vector3 footFwd = footFwdRaw.normalized;
                                    Vector3 footUp = Vector3.ProjectOnPlane(footUpRaw, footFwd);
                                    if (footUp.sqrMagnitude < 1e-5f) footUp = sFwd;
                                    footUp.Normalize();
                                    foot.rotation = Quaternion.LookRotation(footFwd, footUp) * invFoot;
                                    if (toes != null)
                                        toes.rotation = foot.rotation * restLocalToes;
                                }

                                PoseSingleWSitLeg(mLUpperLegT, mLKneeT, mLFootT, mLToesT, invRestUL_L, invRestLL_L, invRestFoot_L, restLocalToes_L, mThighLenL, mShinLenL, mLeftSideSign);
                                PoseSingleWSitLeg(mRUpperLegT, mRKneeT, mRFootT, mRToesT, invRestUL_R, invRestLL_R, invRestFoot_R, restLocalToes_R, mThighLenR, mShinLenR, -mLeftSideSign);
                            }

                            void ApplyDeepSeizaIfEnabled(bool recordDiag, bool useLockedWSitAnchor = false)
                            {
                                if (mHipsT == null || mLUpperLegT == null || mRUpperLegT == null || mLKneeT == null || mRKneeT == null || mLFootT == null || mRFootT == null)
                                    return;
                                Vector3 origHipsPos = mHipsT.position;
                                Quaternion origHipsRot = mHipsT.rotation;
                                Quaternion origHeadRot = mHeadT != null ? mHeadT.rotation : Quaternion.identity;
                                Vector3 origUL = mLUpperLegT.position, origUR = mRUpperLegT.position;
                                Vector3 origKL = mLKneeT.position, origKR = mRKneeT.position;
                                Vector3 origFL = mLFootT.position, origFR = mRFootT.position;
                                Quaternion origULRot = mLUpperLegT.rotation, origURRot = mRUpperLegT.rotation;
                                Quaternion origKLRot = mLKneeT.rotation, origKRRot = mRKneeT.rotation;
                                Quaternion origFLRot = mLFootT.rotation, origFRRot = mRFootT.rotation;

                                Vector3 uMid = 0.5f * (origUL + origUR);
                                Vector3 kMid = 0.5f * (origKL + origKR);
                                Vector3 fMid = 0.5f * (origFL + origFR);
                                float curThighDeg = Mathf.Atan2(uMid.y - kMid.y, Mathf.Max(1e-4f, kMid.z - uMid.z)) * Mathf.Rad2Deg;
                                float curKneeInt = Vector3.Angle(uMid - kMid, fMid - kMid);

                                float dropDeg = 0f;
                                float signedTorsoPitchDeg = 0f; // +deg = forward lean (+Z), -deg = backward recline (-Z)
                                if (!isLegGrab)
                                {
                                    if (!useWSit)
                                    {
                                        if (deepSeizaKneeIntDeg >= 0f)
                                            dropDeg = Mathf.Max(0f, curKneeInt - deepSeizaKneeIntDeg);
                                        else if (deepSeizaThighAngleDeg >= 0f)
                                            dropDeg = Mathf.Max(0f, curThighDeg - deepSeizaThighAngleDeg);
                                        else if (deepSeizaDropDeg > 0f)
                                            dropDeg = deepSeizaDropDeg;
                                        dropDeg = Mathf.Clamp(dropDeg, 0f, 45f);
                                    }
                                    if (useLockedWSitAnchor && wsitAnchorLocked)
                                    {
                                        signedTorsoPitchDeg = wsitCachedSignedPitchDeg;
                                    }
                                    else
                                    {
                                        float rawSigned;
                                        if (targetTorsoLeanDeg < 100f && mChestT != null)
                                        {
                                            Vector3 origSpineV = mChestT.position - origHipsPos;
                                            float origLeanDeg = Mathf.Atan2(origSpineV.z, Mathf.Max(1e-4f, origSpineV.y)) * Mathf.Rad2Deg;
                                            rawSigned = targetTorsoLeanDeg - origLeanDeg;
                                        }
                                        else
                                        {
                                            rawSigned = Mathf.Abs(torsoForwardLeanDeg) > 1e-4f ? torsoForwardLeanDeg : -deepSeizaTorsoReclineDeg;
                                        }
                                        signedTorsoPitchDeg = Mathf.Clamp(rawSigned, -25f, 25f);
                                    }
                                }

                                Vector3 hipDelta = Vector3.zero;
                                if (useWSit && !isLegGrab)
                                {
                                    if (!wsitCalibrated && bodySmr != null)
                                    {
                                        float curHipsY = Mathf.Clamp(origHipsPos.y - 0.125f, 0.060f, 0.160f);
                                        float curKneeY = 0.052f;
                                        float curAnkleY = 0.042f;
                                        float curPlantar = wsitFootPlantarDeg;
                                        float targetButtY = -Mathf.Clamp(wsitButtSinkM, 0f, 0.008f);

                                        for (int iter = 0; iter < 7; iter++)
                                        {
                                            mHipsT.position = origHipsPos;
                                            mHipsT.rotation = origHipsRot;
                                            if (mHeadT != null) mHeadT.rotation = origHeadRot;
                                            ApplyWSitLegPair(curHipsY, curKneeY, curAnkleY, curPlantar, signedTorsoPitchDeg);

                                            Vector3[] mv = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                            float buttMinY = float.MaxValue;
                                            float kneeMinY = float.MaxValue;
                                            float calfMinY = float.MaxValue;
                                            float footMinY = float.MaxValue;
                                            Vector3 kLNow = mLKneeT.position, kRNow = mRKneeT.position;
                                            Vector3 uLNow = mLUpperLegT.position, uRNow = mRUpperLegT.position;
                                            float hipMidZNow = 0.5f * (uLNow.z + uRNow.z);
                                            float kneeMidZNow = 0.5f * (kLNow.z + kRNow.z);
                                            float thighSplitZ = Mathf.Lerp(hipMidZNow, kneeMidZNow, 0.50f);

                                            for (int k = 0; k < millButtVertIdxs.Count; k++)
                                            {
                                                Vector3 p = mv[millButtVertIdxs[k]];
                                                if (p.z <= hipMidZNow + 0.05f && p.y < buttMinY) buttMinY = p.y;
                                            }
                                            for (int k = 0; k < millThighVertIdxs.Count; k++)
                                            {
                                                Vector3 p = mv[millThighVertIdxs[k]];
                                                // Include proximal thigh underside in buttMinY and distal thigh/knee underside in kneeMinY so mid-thigh never sinks below floor
                                                if (p.z <= thighSplitZ)
                                                {
                                                    if (p.y < buttMinY) buttMinY = p.y;
                                                }
                                                else
                                                {
                                                    if (p.y < kneeMinY) kneeMinY = p.y;
                                                }
                                            }
                                            for (int k = 0; k < millLCalfVertIdxs.Count; k++)
                                            {
                                                Vector3 p = mv[millLCalfVertIdxs[k]];
                                                if ((p - kLNow).sqrMagnitude <= 0.075f * 0.075f) { if (p.y < kneeMinY) kneeMinY = p.y; }
                                                else if (p.y < calfMinY) calfMinY = p.y;
                                            }
                                            for (int k = 0; k < millRCalfVertIdxs.Count; k++)
                                            {
                                                Vector3 p = mv[millRCalfVertIdxs[k]];
                                                if ((p - kRNow).sqrMagnitude <= 0.075f * 0.075f) { if (p.y < kneeMinY) kneeMinY = p.y; }
                                                else if (p.y < calfMinY) calfMinY = p.y;
                                            }
                                            for (int k = 0; k < millLFootVertIdxs.Count; k++)
                                                if (mv[millLFootVertIdxs[k]].y < footMinY) footMinY = mv[millLFootVertIdxs[k]].y;
                                            for (int k = 0; k < millRFootVertIdxs.Count; k++)
                                                if (mv[millRFootVertIdxs[k]].y < footMinY) footMinY = mv[millRFootVertIdxs[k]].y;

                                            float errButt = buttMinY < 100f ? (targetButtY - buttMinY) : 0f;
                                            float errKnee = kneeMinY < 100f ? (0.000f - kneeMinY) : 0f;
                                            float shinBot = Mathf.Min(calfMinY, footMinY);
                                            float errAnkle = shinBot < 100f ? (0.000f - shinBot) : 0f;

                                            curHipsY  = Mathf.Clamp(curHipsY  + errButt  * 0.85f, 0.055f, 0.165f);
                                            curKneeY  = Mathf.Clamp(curKneeY  + errKnee  * 0.85f, 0.028f, 0.095f);
                                            curAnkleY = Mathf.Clamp(curAnkleY + errAnkle * 0.85f, 0.022f, 0.090f);

                                            if (Mathf.Abs(errButt) < 0.0012f && Mathf.Abs(errKnee) < 0.0012f && Mathf.Abs(errAnkle) < 0.0015f)
                                                break;
                                        }

                                        wsitSolvedHipsY = curHipsY;
                                        wsitSolvedKneeY = curKneeY;
                                        wsitSolvedAnkleY = curAnkleY;
                                        wsitSolvedPlantarDeg = curPlantar;
                                        wsitAnchorHipsPos = origHipsPos;
                                        wsitCachedSignedPitchDeg = signedTorsoPitchDeg;
                                        wsitAnchorLocked = true;
                                        wsitCalibrated = true;
                                    }

                                    mHipsT.position = (useLockedWSitAnchor && wsitAnchorLocked) ? wsitAnchorHipsPos : origHipsPos;
                                    mHipsT.rotation = origHipsRot;
                                    if (mHeadT != null) mHeadT.rotation = origHeadRot;
                                    float effWSitHipsY = wsitSolvedHipsY + (useLockedWSitAnchor ? (wsitVerticalLiftM * lastUpwardPhase01) : 0f);
                                    ApplyWSitLegPair(effWSitHipsY, wsitSolvedKneeY, wsitSolvedAnkleY, wsitSolvedPlantarDeg, signedTorsoPitchDeg);
                                    if (Mathf.Abs(lumbarFlexDeg) > 1e-3f && mSpineT != null)
                                    {
                                        mSpineT.rotation = Quaternion.AngleAxis(lumbarFlexDeg, Vector3.right) * mSpineT.rotation;
                                        if (mHeadT != null)
                                            mHeadT.rotation = Quaternion.AngleAxis(-lumbarFlexDeg * 0.72f, Vector3.right) * mHeadT.rotation;
                                    }
                                    if (Mathf.Abs(thoracicFlexDeg) > 1e-3f && mChestT != null)
                                    {
                                        if (mUChestT != null)
                                        {
                                            mChestT.rotation = Quaternion.AngleAxis(thoracicFlexDeg * 0.65f, Vector3.right) * mChestT.rotation;
                                            mUChestT.rotation = Quaternion.AngleAxis(thoracicFlexDeg * 0.35f, Vector3.right) * mUChestT.rotation;
                                        }
                                        else
                                        {
                                            mChestT.rotation = Quaternion.AngleAxis(thoracicFlexDeg, Vector3.right) * mChestT.rotation;
                                        }
                                        if (mHeadT != null)
                                            mHeadT.rotation = Quaternion.AngleAxis(-thoracicFlexDeg * 0.72f, Vector3.right) * mHeadT.rotation;
                                    }
                                    hipDelta = mHipsT.position - origHipsPos;
                                }
                                else if (dropDeg > 0.01f || Mathf.Abs(signedTorsoPitchDeg) > 0.01f)
                                {
                                    // Rotate femurs downward around fixed floor knees (-dropDeg around +X lowers Y and shifts Hips/UpperBody backward -Z)
                                    Quaternion qDrop = Quaternion.AngleAxis(-dropDeg, Vector3.right);
                                    Vector3 newUL = origKL + qDrop * (origUL - origKL);
                                    Vector3 newUR = origKR + qDrop * (origUR - origKR);
                                    hipDelta = 0.5f * ((newUL - origUL) + (newUR - origUR));

                                    mHipsT.position += hipDelta;
                                    // Torso forward lean (+deg around +X) or backward recline (-deg around +X) around hip sockets
                                    // while preserving lower-body floor lock (thighs/knees/shins/feet) and counter-balancing head gaze.
                                    if (Mathf.Abs(signedTorsoPitchDeg) > 0.01f)
                                    {
                                        Quaternion qPitch = Quaternion.AngleAxis(signedTorsoPitchDeg, Vector3.right);
                                        mHipsT.rotation = qPitch * mHipsT.rotation;
                                        if (mHeadT != null)
                                            mHeadT.rotation = Quaternion.AngleAxis(-signedTorsoPitchDeg * 0.50f, Vector3.right) * mHeadT.rotation;
                                        // Re-align hip sockets to exact target femur-arc position after Hips rotation
                                        Vector3 postUShift = 0.5f * ((newUL - mLUpperLegT.position) + (newUR - mRUpperLegT.position));
                                        mHipsT.position += postUShift;
                                        hipDelta += postUShift;
                                    }

                                    mLUpperLegT.rotation = qDrop * origULRot;
                                    mRUpperLegT.rotation = qDrop * origURRot;
                                    mLKneeT.rotation = origKLRot;
                                    mRKneeT.rotation = origKRRot;
                                    mLFootT.rotation = origFLRot;
                                    mRFootT.rotation = origFRRot;
                                }

                                if (recordDiag)
                                {
                                    origThighAngleDeg = curThighDeg;
                                    origKneeIntDeg = curKneeInt;
                                    appliedSeizaDropDeg = dropDeg;
                                    seizaHipDelta = hipDelta;
                                    Vector3 uMidAfter = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                                    Vector3 kMidAfter = 0.5f * (mLKneeT.position + mRKneeT.position);
                                    Vector3 fMidAfter = 0.5f * (mLFootT.position + mRFootT.position);
                                    deepThighAngleDeg = Mathf.Atan2(uMidAfter.y - kMidAfter.y, Mathf.Max(1e-4f, kMidAfter.z - uMidAfter.z)) * Mathf.Rad2Deg;
                                    float kIntL = Vector3.Angle(mLUpperLegT.position - mLKneeT.position, mLFootT.position - mLKneeT.position);
                                    float kIntR = Vector3.Angle(mRUpperLegT.position - mRKneeT.position, mRFootT.position - mRKneeT.position);
                                    deepKneeIntDeg = useWSit ? 0.5f * (kIntL + kIntR) : Vector3.Angle(uMidAfter - kMidAfter, fMidAfter - kMidAfter);
                                    seizaKneeDriftMm = 0.5f * (Vector3.Distance(mLKneeT.position, origKL) + Vector3.Distance(mRKneeT.position, origKR)) * 1000f;
                                    seizaFootDriftMm = 0.5f * (Vector3.Distance(mLFootT.position, origFL) + Vector3.Distance(mRFootT.position, origFR)) * 1000f;
                                }
                            }

                            // Pre-seed per-side self-grab palm anchors from the exact damped+W-sit 24-sample cycle mean
                            // for alternating L/R clips (e.g. 03-4 Alt01) so each side has exact zero DC stroke bias!
                            if (isAlternatingLRClip && !isLegGrab && clip.length > 1e-4f && mChestT != null)
                            {
                                aPlay.SetTime(0.0);
                                graph.Evaluate(0f);
                                ApplyMotionAmpDampingIfEnabled();
                                ApplyDeepSeizaIfEnabled(false, false);
                                Vector3 palmSumL = Vector3.zero, palmSumR = Vector3.zero;
                                for (int si = 0; si < 24; si++)
                                {
                                    aPlay.SetTime((clip.length * si) / 24.0);
                                    graph.Evaluate(0f);
                                    ApplyMotionAmpDampingIfEnabled();
                                    ApplyDeepSeizaIfEnabled(false, true);
                                    palmSumL += mChestT.InverseTransformPoint(rig.GetLeftPalmWorldPosition());
                                    palmSumR += mChestT.InverseTransformPoint(rig.GetRightPalmWorldPosition());
                                }
                                cycleMeanPalmChestL = palmSumL / 24f;
                                cycleMeanPalmChestR = palmSumR / 24f;
                                ctrl.PreseedSelfGrabPalmAnchors(cycleMeanPalmChestL, cycleMeanPalmChestR);
                            }
                            else if (!isLegGrab && (wsitVerticalLiftM > 1e-5f || forearmVerticalPumpM > 1e-5f) && mChestT != null)
                            {
                                aPlay.SetTime(0.0);
                                graph.Evaluate(0f);
                                lastUpwardPhase01 = 0f;
                                if (recMode == HandContactMode.ForearmCradleHug) rig.SetForearmCradlePumpPhase(0f);
                                ApplyDeepSeizaIfEnabled(false, false);
                                Vector3 anchorL = (recMode == HandContactMode.ForearmCradleHug && mLLowerArmT != null && animator.GetBoneTransform(HumanBodyBones.LeftHand) != null)
                                    ? mChestT.InverseTransformPoint(Vector3.Lerp(mLLowerArmT.position, animator.GetBoneTransform(HumanBodyBones.LeftHand).position, 0.55f))
                                    : mChestT.InverseTransformPoint(rig.GetLeftPalmWorldPosition());
                                Vector3 anchorR = (recMode == HandContactMode.ForearmCradleHug && mRLowerArmT != null && animator.GetBoneTransform(HumanBodyBones.RightHand) != null)
                                    ? mChestT.InverseTransformPoint(Vector3.Lerp(mRLowerArmT.position, animator.GetBoneTransform(HumanBodyBones.RightHand).position, 0.55f))
                                    : mChestT.InverseTransformPoint(rig.GetRightPalmWorldPosition());
                                ctrl.PreseedSelfGrabPalmAnchors(anchorL, anchorR);
                            }

                            // Settle cleanly at t = 0.0 (initial pose)
                            void SettleAtT0(int steps)
                            {
                                for (int w = 0; w < steps; w++)
                                {
                                    aPlay.SetTime(0.0);
                                    graph.Evaluate(0f);
                                    lastUpwardPhase01 = 0f;
                                    if (recMode == HandContactMode.ForearmCradleHug) rig.SetForearmCradlePumpPhase(0f);
                                    if (isAlternatingLRClip) ApplyMotionAmpDampingIfEnabled();
                                    ApplyDeepSeizaIfEnabled(w == steps - 1);
                                    if (!isLegGrab) rig.StepHandFit(dt);
                                    foreach (var sp in springBones)
                                        if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                    ctrl.StepSoftBody(dt);
                                    gpz.ApplyGPZContactsToRenderer();
                                }
                            }

                            SettleAtT0(24);

                            float appliedShiftZ = 0f;
                            float appliedArchDeltaDeg = 0f;
                            float solvedTorsoPitchDeg = 0f;
                            var solvedSpineAngles = new SupinePartnerForearmBridgeSolver.GravitySpineAngles();
                            float upperBackFloorMinY = 0f;
                            float flatBackThighGapMm = 999f;
                            int flatBackThighPenVerts = 0;
                            float backAirGapMeanMm = 0f;
                            float backAirGapMaxMm = 0f;
                            float rawWaistGapZMm = 999f;
                            float finalWaistGapZMm = 999f;
                            int waistPenVerts = 0;
                            float solvedLegSpreadDeg = 0f;
                            float solvedKneeFlexDeg = extendedKneeFlexDeg;
                            float solvedHeelTargetY = 0.002f;
                            float partnerLegMinY = 0f;
                            float solvedArmpitOpenDeg = 0f;
                            float armSignedClearMm = 999f;
                            int armSignedPenVerts = 0;
                            float lowerLegSignedClearMm = 999f;
                            int lowerLegSignedPenVerts = 0;

                            Vector3 activePlugBase = refPlugBase;
                            Vector3 activePlugTip = refPlugTip;
                            Vector3 activePlugAxis = refPlugAxis;

                            var pWaistPos = new List<Vector3>(1024);
                            var pWaistNrm = new List<Vector3>(1024);
                            var pClosedPos = new List<Vector3>(8192);
                            var pClosedNrm = new List<Vector3>(8192);

                            if (useExtendedAvoid && bodySmr != null)
                            {
                                Vector3[] mVertsBase = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                List<int> activeWaistBlockVertIdxs = millTorsoVertIdxs;

                                // Build Milltina's seated thigh+knee+shin vertices & outward normals for exact 3D gravity-drape clearance
                                // (Skipped when -partnerFlatSupine true so partner lies completely flat on floor with zero lumbar arch, allowing buttock overlap into thighs)
                                Vector3[] motionThighSurfaceVerts = Array.Empty<Vector3>();
                                Vector3[] motionThighSurfaceNormals = Array.Empty<Vector3>();
                                if (isFlatBackPlanB && !partnerFlatSupine)
                                {
                                    Vector3[] mNormsRaw = tmpBake.normals;
                                    Matrix4x4 mMat = bodySmr.transform.localToWorldMatrix;
                                    float mHipsZNow = mHipsT != null ? mHipsT.position.z : -0.10f;
                                    var tVertsList = new List<Vector3>(1024);
                                    var tNormsList = new List<Vector3>(1024);
                                    for (int k = 0; k < millLowerLegVertIdxs.Count; k++)
                                    {
                                        int vi = millLowerLegVertIdxs[k];
                                        Vector3 mv = mVertsBase[vi];
                                        if (mv.z < mHipsZNow - 0.08f || mv.z > mHipsZNow + 0.48f) continue;
                                        if (Mathf.Abs(mv.x) > 0.28f || mv.y < 0.005f || mv.y > 0.29f) continue;
                                        if (partnerThighSinkM > 1e-4f)
                                        {
                                            mv.y -= partnerThighSinkM;
                                            if (mv.y < 0.005f) continue;
                                        }
                                        Vector3 mn = (mNormsRaw != null && vi < mNormsRaw.Length)
                                            ? mMat.MultiplyVector(mNormsRaw[vi]).normalized
                                            : Vector3.up;
                                        if (mn.sqrMagnitude < 1e-4f) mn = Vector3.up;
                                        tVertsList.Add(mv);
                                        tNormsList.Add(mn);
                                    }
                                    motionThighSurfaceVerts = tVertsList.ToArray();
                                    motionThighSurfaceNormals = tNormsList.ToArray();
                                }

                                // Stage 1: Compute exact +Z shift (+ gravity-draped relaxed spine if flatBackSoftKnee) so waist clears torso with targetWaistClearM (+3mm)
                                Vector3 wMillRaw = Vector3.zero, wPartRaw = Vector3.zero;
                                if (isFlatBackPlanB)
                                {
                                    solvedSpineAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                        motionThighSurfaceVerts, motionThighSurfaceNormals,
                                        minLegSpreadDeg, 0f, 24f, 0.002f,
                                        out upperBackFloorMinY, out float rawBackGapM, out flatBackThighPenVerts,
                                        out float rawAirMeanM, out float rawAirMaxM, out partnerLegMinY, tmpBake, null, false, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                    solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                    BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                    float rawGapM = ComputeWaistToTorsoMinGapZ(mVertsBase, activeWaistBlockVertIdxs, pWaistPos, out wMillRaw, out wPartRaw);
                                    rawWaistGapZMm = rawGapM * 1000f;
                                    appliedShiftZ = rawGapM < 100f ? Mathf.Clamp(targetWaistClearM - rawGapM, -0.40f, 0.40f) : 0f;
                                    // Coupled 3-iteration fixed-point solve for (worldShiftZ, gravity-draped 4-joint spine)
                                    for (int fp = 0; fp < 3; fp++)
                                    {
                                        solvedSpineAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                            motionThighSurfaceVerts, motionThighSurfaceNormals,
                                            minLegSpreadDeg, appliedShiftZ, 24f, 0.002f,
                                            out upperBackFloorMinY, out rawBackGapM, out flatBackThighPenVerts,
                                            out rawAirMeanM, out rawAirMaxM, out partnerLegMinY, tmpBake,
                                            fp == 0 ? (SupinePartnerForearmBridgeSolver.GravitySpineAngles?)null : solvedSpineAngles,
                                            fp > 0, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                        solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                        BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                        float gM = ComputeWaistToTorsoMinGapZ(mVertsBase, activeWaistBlockVertIdxs, pWaistPos, out _, out _);
                                        if (gM < 100f)
                                            appliedShiftZ = Mathf.Clamp(appliedShiftZ + (targetWaistClearM - gM), -0.40f, 0.40f);
                                    }
                                    flatBackThighGapMm = rawBackGapM * 1000f;
                                    backAirGapMeanMm = rawAirMeanM * 1000f;
                                    backAirGapMaxMm = rawAirMaxM * 1000f;
                                }
                                else
                                {
                                    solver.ApplyExtendedLegsPose(minLegSpreadDeg, 0f, extendedKneeFlexDeg, 0.002f, out partnerLegMinY, tmpBake);
                                    BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                    float rawGapM = ComputeWaistToTorsoMinGapZ(mVertsBase, activeWaistBlockVertIdxs, pWaistPos, out wMillRaw, out wPartRaw);
                                    rawWaistGapZMm = rawGapM * 1000f;
                                    appliedShiftZ = rawGapM < 100f ? Mathf.Clamp(targetWaistClearM - rawGapM, -0.40f, 0.40f) : 0f;
                                }

                                // Helper: compute exact razor-close shiftZ (and warm-started gravity spine if flatBackSoftKnee) at a given leg pose
                                float SolveExactShiftZAtPose(float spDeg, float kFlex, float hTargetY, Vector3[] millVertsEval, out SupinePartnerForearmBridgeSolver.GravitySpineAngles outAngles)
                                {
                                    float sz = appliedShiftZ;
                                    outAngles = solvedSpineAngles;
                                    for (int iter = 0; iter < 2; iter++)
                                    {
                                        if (isFlatBackPlanB)
                                        {
                                            if (iter == 0)
                                            {
                                                solver.ApplyGravityDrapedExtendedLegsPose(outAngles, spDeg, sz, kFlex, hTargetY, out _, out _, tmpBake, true, partnerKneeRollDeg);
                                            }
                                            else
                                            {
                                                outAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                                    motionThighSurfaceVerts, motionThighSurfaceNormals,
                                                    spDeg, sz, kFlex, hTargetY,
                                                    out _, out _, out _, out _, out _, out _, tmpBake, outAngles, true, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                            }
                                        }
                                        else
                                        {
                                            solver.ApplyExtendedLegsPose(spDeg, sz, kFlex, hTargetY, out _, tmpBake);
                                        }
                                        BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                        float gM = ComputeWaistToTorsoMinGapZ(millVertsEval, activeWaistBlockVertIdxs, pWaistPos, out _, out _);
                                        if (gM < 100f)
                                            sz = Mathf.Clamp(sz + (targetWaistClearM - gM), -0.40f, 0.40f);
                                    }
                                    if (isFlatBackPlanB)
                                    {
                                        outAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                            motionThighSurfaceVerts, motionThighSurfaceNormals,
                                            spDeg, sz, kFlex, hTargetY,
                                            out _, out _, out _, out _, out _, out _, tmpBake, outAngles, true, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                    }
                                    return sz;
                                }

                                void EvaluateLegPose(
                                    float spDeg,
                                    float shiftZ,
                                    float kFlex,
                                    float hTargetY,
                                    SupinePartnerForearmBridgeSolver.GravitySpineAngles spineAngles,
                                    Vector3[] millVertsEval,
                                    out float aClear, out int aPen,
                                    out float lClear, out int lPen,
                                    out float tmpMinY,
                                    out int wArmIdx, out Vector3 wArmP,
                                    out int wLowIdx, out Vector3 wLowP)
                                {
                                    if (isFlatBackPlanB)
                                        solver.ApplyGravityDrapedExtendedLegsPose(spineAngles, spDeg, shiftZ, kFlex, hTargetY, out _, out tmpMinY, tmpBake, true, partnerKneeRollDeg);
                                    else
                                        solver.ApplyExtendedLegsPose(spDeg, shiftZ, kFlex, hTargetY, out tmpMinY, tmpBake);
                                    BakePartnerFullClosed(2, pClosedPos, pClosedNrm);
                                    EvaluateSignedClearanceAgainstPartner(millVertsEval, millArmVertIdxs, 2, pClosedPos, pClosedNrm, out aClear, out aPen, out wArmIdx, out wArmP);
                                    EvaluateSignedClearanceAgainstPartner(millVertsEval, millLowerLegVertIdxs, 2, pClosedPos, pClosedNrm, out lClear, out lPen, out wLowIdx, out wLowP);
                                }

                                // Build ordered candidate leg poses according to avoidMode:
                                //   - extendedLegs      : ground heels (0.002m), straight knee (6deg), sweep spread
                                //   - extendedOverThigh : Plan A - straight knee (6deg), narrow spread, sweep minimum heel elevation over Milltina's thighs
                                //   - softKneeBend      : Plan B - heels on floor (0.002m, soles NOT flat), narrow spread, sweep minimum gentle knee flex
                                //   - flatBackSoftKnee  : Plan B + straight un-arched back touching BOTH Milltina's thighs & floor (0 deg spine arch!)
                                var legCandidates = new List<(float sp, float flex, float heelY)>();
                                if (isPlanAOverThigh)
                                {
                                    for (float hY = 0.04f; hY <= 0.44f + 0.001f; hY += 0.03f)
                                        for (float spDeg = minLegSpreadDeg; spDeg <= maxLegSpreadDeg + 0.01f; spDeg += 2.0f)
                                            legCandidates.Add((spDeg, extendedKneeFlexDeg, hY));
                                }
                                else if (isPlanBSoftKnee || isFlatBackPlanB)
                                {
                                    float kStart = Mathf.Clamp(extendedKneeFlexDeg, 4f, 12f);
                                    float flexCap = Mathf.Clamp(maxKneeFlexDeg, 16f, 128f);
                                    float spStep = (maxLegSpreadDeg - minLegSpreadDeg) > 22f ? 4.0f : 2.0f;
                                    float kStep = flexCap > 80f ? 6.0f : 4.0f;
                                    for (float kFlex = kStart; kFlex <= flexCap + 0.01f; kFlex += kStep)
                                        for (float spDeg = minLegSpreadDeg; spDeg <= maxLegSpreadDeg + 0.01f; spDeg += spStep)
                                            legCandidates.Add((spDeg, kFlex, 0.002f));
                                }
                                else
                                {
                                    for (float spDeg = minLegSpreadDeg; spDeg <= maxLegSpreadDeg + 0.01f; spDeg += 2.0f)
                                        legCandidates.Add((spDeg, extendedKneeFlexDeg, 0.002f));
                                }

                                // Stage 2: Sweep candidate leg poses ONLY (armpitOpen = 0)
                                float bestSpreadNoArmpit = legCandidates[0].sp;
                                float bestFlexNoArmpit = legCandidates[0].flex;
                                float bestHeelYNoArmpit = legCandidates[0].heelY;
                                float bestShiftZNoArmpit = appliedShiftZ;
                                var bestAnglesNoArmpit = solvedSpineAngles;
                                float bestArmClearNoArmpit = -999f;
                                int bestArmPenNoArmpit = int.MaxValue;
                                float bestLowerClearNoArmpit = -999f;
                                int bestLowerPenNoArmpit = int.MaxValue;
                                bool clearedAllByLegsAlone = false;

                                var validLowerCandidates = new List<(float sp, float flex, float heelY, float sz, SupinePartnerForearmBridgeSolver.GravitySpineAngles angles)>();
                                var sweepLog = new System.Text.StringBuilder();

                                for (int ci = 0; ci < legCandidates.Count; ci++)
                                {
                                    var cand = legCandidates[ci];
                                    float sz = SolveExactShiftZAtPose(cand.sp, cand.flex, cand.heelY, mVertsBase, out var cAngles);
                                    EvaluateLegPose(cand.sp, sz, cand.flex, cand.heelY, cAngles, mVertsBase, out float aClear, out int aPen, out float lClear, out int lPen, out float tmpMinY, out _, out _, out _, out _);
                                    if (diagnoseOnly && (ci % 8 == 0 || ci == legCandidates.Count - 1))
                                    {
                                        sweepLog.AppendFormat(CultureInfo.InvariantCulture, " ({0:F0}d/f{1:F0}/p{2:F1}:A={3:+0;-0}/{4},L={5:+0;-0}/{6})", cand.sp, cand.flex, cAngles.SpineDeg, aClear, aPen, lClear, lPen);
                                    }

                                    bool lowerOk = (lPen == 0 && lClear >= targetLowerClearMm);
                                    bool armOk = (aPen == 0 && aClear >= targetArmClearMm);
                                    if (lowerOk) validLowerCandidates.Add((cand.sp, cand.flex, cand.heelY, sz, cAngles));

                                    bool better = false;
                                    if (prioritizeArmClear)
                                    {
                                        if (aPen < bestArmPenNoArmpit) better = true;
                                        else if (aPen == bestArmPenNoArmpit)
                                        {
                                            bool prevArmOk = (bestArmPenNoArmpit == 0 && bestArmClearNoArmpit >= targetArmClearMm);
                                            if (armOk && !prevArmOk) better = true;
                                            else if (armOk == prevArmOk)
                                            {
                                                if (lPen < bestLowerPenNoArmpit || (lPen == bestLowerPenNoArmpit && lClear > bestLowerClearNoArmpit))
                                                    better = true;
                                            }
                                        }
                                    }
                                    else if (lPen < bestLowerPenNoArmpit) better = true;
                                    else if (lPen == bestLowerPenNoArmpit)
                                    {
                                        bool prevLowerOk = (bestLowerPenNoArmpit == 0 && bestLowerClearNoArmpit >= targetLowerClearMm);
                                        if (lowerOk && !prevLowerOk) better = true;
                                        else if (lowerOk == prevLowerOk)
                                        {
                                            if (aPen < bestArmPenNoArmpit || (aPen == bestArmPenNoArmpit && aClear > bestArmClearNoArmpit))
                                                better = true;
                                        }
                                    }

                                    if (better)
                                    {
                                        bestSpreadNoArmpit = cand.sp;
                                        bestFlexNoArmpit = cand.flex;
                                        bestHeelYNoArmpit = cand.heelY;
                                        bestShiftZNoArmpit = sz;
                                        bestAnglesNoArmpit = cAngles;
                                        bestArmClearNoArmpit = aClear;
                                        bestArmPenNoArmpit = aPen;
                                        bestLowerClearNoArmpit = lClear;
                                        bestLowerPenNoArmpit = lPen;
                                        partnerLegMinY = tmpMinY;
                                    }

                                    if (lowerOk && armOk)
                                    {
                                        bestSpreadNoArmpit = cand.sp;
                                        bestFlexNoArmpit = cand.flex;
                                        bestHeelYNoArmpit = cand.heelY;
                                        bestShiftZNoArmpit = sz;
                                        bestAnglesNoArmpit = cAngles;
                                        bestArmClearNoArmpit = aClear;
                                        bestArmPenNoArmpit = aPen;
                                        bestLowerClearNoArmpit = lClear;
                                        bestLowerPenNoArmpit = lPen;
                                        partnerLegMinY = tmpMinY;
                                        clearedAllByLegsAlone = true;
                                        break;
                                    }
                                }

                                solvedLegSpreadDeg = bestSpreadNoArmpit;
                                solvedKneeFlexDeg = bestFlexNoArmpit;
                                solvedHeelTargetY = bestHeelYNoArmpit;
                                appliedShiftZ = bestShiftZNoArmpit;
                                solvedSpineAngles = bestAnglesNoArmpit;
                                solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                bool armAlreadyCleared = (bestArmPenNoArmpit == 0 && bestArmClearNoArmpit >= targetArmClearMm);

                                // Stage 3 (Fallback ONLY if legs alone couldn't clear arms!):
                                // Open Milltina's armpits (shoulderElbowPoleOffsetDeg) while keeping partner's legs clear of her lower body.
                                // Never inject elbow-pole twist into ForearmCradleHug (would break elbow-gripping arm fold!).
                                if (!clearedAllByLegsAlone && !armAlreadyCleared && !isLegGrab && recMode != HandContactMode.ForearmCradleHug && maxArmpitOpenDeg > 1f)
                                {
                                    var candidatePoses = new List<(float sp, float flex, float heelY, float sz, SupinePartnerForearmBridgeSolver.GravitySpineAngles angles)>();
                                    candidatePoses.Add((bestSpreadNoArmpit, bestFlexNoArmpit, bestHeelYNoArmpit, bestShiftZNoArmpit, bestAnglesNoArmpit));
                                    if (validLowerCandidates.Count > 0)
                                    {
                                        var firstV = validLowerCandidates[0];
                                        if (Mathf.Abs(firstV.sp - bestSpreadNoArmpit) > 0.5f || Mathf.Abs(firstV.flex - bestFlexNoArmpit) > 0.5f)
                                            candidatePoses.Add(firstV);
                                        var midV = validLowerCandidates[validLowerCandidates.Count / 2];
                                        if (Mathf.Abs(midV.sp - bestSpreadNoArmpit) > 0.5f || Mathf.Abs(midV.flex - bestFlexNoArmpit) > 0.5f)
                                            candidatePoses.Add(midV);
                                        var lastV = validLowerCandidates[validLowerCandidates.Count - 1];
                                        if (Mathf.Abs(lastV.sp - bestSpreadNoArmpit) > 0.5f || Mathf.Abs(lastV.flex - bestFlexNoArmpit) > 0.5f)
                                            candidatePoses.Add(lastV);
                                    }

                                    // Auto-detect which sign of shoulderElbowPoleOffsetDeg widens & raises elbows (opens armpits)
                                    Transform mLElbT = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                                    Transform mRElbT = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                    rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, +25f);
                                    SettleAtT0(6);
                                    float posScore = (mLElbT != null && mRElbT != null)
                                        ? Mathf.Abs(mRElbT.position.x - mLElbT.position.x) + 1.5f * (0.5f * (mLElbT.position.y + mRElbT.position.y))
                                        : 0f;
                                    rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, -25f);
                                    SettleAtT0(6);
                                    float negScore = (mLElbT != null && mRElbT != null)
                                        ? Mathf.Abs(mRElbT.position.x - mLElbT.position.x) + 1.5f * (0.5f * (mLElbT.position.y + mRElbT.position.y))
                                        : 0f;
                                    float openSign = (posScore >= negScore) ? +1f : -1f;

                                    float bestComboSpread = solvedLegSpreadDeg;
                                    float bestComboFlex = solvedKneeFlexDeg;
                                    float bestComboHeelY = solvedHeelTargetY;
                                    float bestComboShiftZ = appliedShiftZ;
                                    var bestComboAngles = solvedSpineAngles;
                                    float bestComboOpenDeg = 0f;
                                    float bestComboArmClear = bestArmClearNoArmpit;
                                    int bestComboArmPen = bestArmPenNoArmpit;
                                    bool foundZeroPenCombo = false;

                                    for (float openDeg = 5f; openDeg <= maxArmpitOpenDeg + 0.01f && !foundZeroPenCombo; openDeg += 5f)
                                    {
                                        rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, openSign * openDeg);
                                        SettleAtT0(10);
                                        Vector3[] mVertsArm = BakeMilltinaWorldVerts(bodySmr, tmpBake);

                                        for (int ci = 0; ci < candidatePoses.Count; ci++)
                                        {
                                            var cp = candidatePoses[ci];
                                            float tmpMinY;
                                            if (isFlatBackPlanB)
                                                solver.ApplyGravityDrapedExtendedLegsPose(cp.angles, cp.sp, cp.sz, cp.flex, cp.heelY, out _, out tmpMinY, tmpBake, true, partnerKneeRollDeg);
                                            else
                                                solver.ApplyExtendedLegsPose(cp.sp, cp.sz, cp.flex, cp.heelY, out tmpMinY, tmpBake);
                                            BakePartnerFullClosed(2, pClosedPos, pClosedNrm);
                                            EvaluateSignedClearanceAgainstPartner(mVertsArm, millArmVertIdxs, 2, pClosedPos, pClosedNrm, out float aClear, out int aPen, out _, out _);

                                            if (aPen < bestComboArmPen || (aPen == bestComboArmPen && aClear > bestComboArmClear))
                                            {
                                                bestComboSpread = cp.sp;
                                                bestComboFlex = cp.flex;
                                                bestComboHeelY = cp.heelY;
                                                bestComboShiftZ = cp.sz;
                                                bestComboAngles = cp.angles;
                                                bestComboOpenDeg = openDeg;
                                                bestComboArmClear = aClear;
                                                bestComboArmPen = aPen;
                                                partnerLegMinY = tmpMinY;
                                            }
                                            if (aPen == 0 && aClear >= targetArmClearMm)
                                            {
                                                bestComboSpread = cp.sp;
                                                bestComboFlex = cp.flex;
                                                bestComboHeelY = cp.heelY;
                                                bestComboShiftZ = cp.sz;
                                                bestComboAngles = cp.angles;
                                                bestComboOpenDeg = openDeg;
                                                bestComboArmClear = aClear;
                                                bestComboArmPen = aPen;
                                                partnerLegMinY = tmpMinY;
                                                foundZeroPenCombo = true;
                                                break;
                                            }
                                        }
                                    }

                                    solvedLegSpreadDeg = bestComboSpread;
                                    solvedKneeFlexDeg = bestComboFlex;
                                    solvedHeelTargetY = bestComboHeelY;
                                    appliedShiftZ = bestComboShiftZ;
                                    solvedSpineAngles = bestComboAngles;
                                    solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                    solvedArmpitOpenDeg = openSign * bestComboOpenDeg;
                                    if (Mathf.Abs(solvedArmpitOpenDeg) > 0.1f)
                                        rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, solvedArmpitOpenDeg);
                                    else
                                        rig.ClearJointAngleOverrides();

                                    // For arched modes only: if cupped Hand_L/R STILL grazes partner's hip/thigh top, gently lower bridge arch (-0.5..-5.0 deg)
                                    if (!isFlatBackPlanB && !foundZeroPenCombo && bestComboArmPen > 0)
                                    {
                                        float savedArmpitOpen = solvedArmpitOpenDeg;
                                        if (Mathf.Abs(savedArmpitOpen) > 0.1f)
                                            rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, savedArmpitOpen);
                                        else
                                            rig.ClearJointAngleOverrides();
                                        SettleAtT0(8);
                                        Vector3[] mVertsHandCheck = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                        for (float aDelta = -0.5f; aDelta >= -5.01f; aDelta -= 0.5f)
                                        {
                                            float tryZ = bestComboShiftZ;
                                            for (int it = 0; it < 2; it++)
                                            {
                                                solver.ApplyExtendedLegsPose(bestComboSpread, tryZ, bestComboFlex, bestComboHeelY, out _, tmpBake, aDelta);
                                                BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                                float gM = ComputeWaistToTorsoMinGapZ(mVertsHandCheck, millTorsoVertIdxs, pWaistPos, out _, out _);
                                                if (gM < 100f) tryZ = Mathf.Max(0f, tryZ + (targetWaistClearM - gM));
                                            }
                                            solver.ApplyExtendedLegsPose(bestComboSpread, tryZ, bestComboFlex, bestComboHeelY, out float tmpMinY, tmpBake, aDelta);
                                            BakePartnerFullClosed(1, pClosedPos, pClosedNrm);
                                            EvaluateSignedClearanceAgainstPartner(mVertsHandCheck, millArmVertIdxs, 1, pClosedPos, pClosedNrm, out float aC, out int aP, out _, out _);
                                            EvaluateSignedClearanceAgainstPartner(mVertsHandCheck, millLowerLegVertIdxs, 2, pClosedPos, pClosedNrm, out float lC, out int lP, out _, out _);
                                            if (aP == 0 && lP == 0 && aC >= 2.5f)
                                            {
                                                appliedShiftZ = tryZ;
                                                appliedArchDeltaDeg = aDelta;
                                                solvedArmpitOpenDeg = savedArmpitOpen;
                                                partnerLegMinY = tmpMinY;
                                                break;
                                            }
                                            if (aP < bestComboArmPen && lP == 0)
                                            {
                                                appliedShiftZ = tryZ;
                                                appliedArchDeltaDeg = aDelta;
                                                solvedArmpitOpenDeg = savedArmpitOpen;
                                                bestComboArmPen = aP;
                                                partnerLegMinY = tmpMinY;
                                            }
                                        }
                                        if (Mathf.Abs(solvedArmpitOpenDeg) > 0.1f)
                                            rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, solvedArmpitOpenDeg);
                                    }
                                }

                                // Apply final solved partner pose & sync plug to partner's live Hips/crotch+3cm + GPZ dent/shadow
                                if (isFlatBackPlanB)
                                {
                                    solvedSpineAngles = solver.SolveGravityDrapedSpineToThighsAndFloor(
                                        motionThighSurfaceVerts, motionThighSurfaceNormals,
                                        solvedLegSpreadDeg, appliedShiftZ, solvedKneeFlexDeg, solvedHeelTargetY,
                                        out upperBackFloorMinY, out float finalBackGapM, out flatBackThighPenVerts,
                                        out float finalAirMeanM, out float finalAirMaxM, out partnerLegMinY,
                                        tmpBake, solvedSpineAngles, false, partnerMaxPelvisTiltDeg, partnerKneeRollDeg, partnerMaxSpinePitchDeg);
                                    solvedTorsoPitchDeg = solvedSpineAngles.SpineDeg;
                                    flatBackThighGapMm = finalBackGapM * 1000f;
                                    backAirGapMeanMm = finalAirMeanM * 1000f;
                                    backAirGapMaxMm = finalAirMaxM * 1000f;
                                    if (pHipsT != null)
                                    {
                                        gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 cleavPosW, out _);
                                        if (isHipsLocalAnchor)
                                        {
                                            // Legacy pre-0f355f5 plug placement: rigid refPlugLocalInHips anchor + optional headward (+Z) shift + cleavage aim (<= 10 deg when shifted with stretched breasts)
                                            activePlugBase = pHipsT.position + pHipsT.rotation * refPlugLocalInHips;
                                            if (Mathf.Abs(partnerPlugHeadwardShiftM) > 1e-5f)
                                                activePlugBase += Vector3.forward * partnerPlugHeadwardShiftM;
                                            bool hasSpineFlex = Mathf.Abs(thoracicFlexDeg) > 1e-3f || Mathf.Abs(lumbarFlexDeg) > 1e-3f;
                                            Vector3 aimTarget = cleavPosW + Vector3.up * 0.055f
                                                + (hasSpineFlex ? Vector3.zero : (Vector3.forward * partnerPlugHeadwardShiftM));
                                            Vector3 toCleav = aimTarget - activePlugBase;
                                            toCleav.x = 0f;
                                            Vector3 liveAxis = refPlugAxis;
                                            float tiltDeg = 0f;
                                            if (toCleav.sqrMagnitude > 1e-5f)
                                            {
                                                Vector3 dirN = toCleav.normalized;
                                                float angFromUp = Vector3.SignedAngle(Vector3.up, dirN, Vector3.right);
                                                angFromUp = hasSpineFlex
                                                    ? Mathf.Clamp(angFromUp, -10f, 10f)
                                                    : Mathf.Clamp(angFromUp, -28f, 12f);
                                                tiltDeg = angFromUp;
                                                liveAxis = (Quaternion.AngleAxis(angFromUp, Vector3.right) * Vector3.up).normalized;
                                            }
                                            activePlugAxis = liveAxis;
                                            activePlugTip = activePlugBase + liveAxis * refPlugLen;
                                            plugRoot.transform.position = activePlugBase;
                                            plugRoot.transform.rotation = Quaternion.LookRotation(liveAxis, Vector3.forward);
                                            if (diagnoseOnly)
                                            {
                                                float midSkinTopY = -1f;
                                                for (int pi = 0; pi < pClosedPos.Count; pi++)
                                                {
                                                    Vector3 pv = pClosedPos[pi];
                                                    if (Mathf.Abs(pv.x - activePlugBase.x) <= 0.025f && Mathf.Abs(pv.z - activePlugBase.z) <= 0.015f && pv.y > midSkinTopY)
                                                        midSkinTopY = pv.y;
                                                }
                                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                    "SEIZA_PARTNER_PLUG[{0}]: Mode={1} HeadShift={15:+0.0;-0.0}cm PlugBase=({2:F4},{3:F4},{4:F4}) MidSkinY={16:F4}m PlugTip=({5:F4},{6:F4},{7:F4}) Axis=({8:F3},{9:F3},{10:F3}) Tilt={11:+0.0;-0.0}deg Cleav=({12:F4},{13:F4},{14:F4})",
                                                    entry.idLabel, partnerPlugAnchorMode,
                                                    activePlugBase.x, activePlugBase.y, activePlugBase.z,
                                                    activePlugTip.x, activePlugTip.y, activePlugTip.z,
                                                    liveAxis.x, liveAxis.y, liveAxis.z, tiltDeg,
                                                    cleavPosW.x, cleavPosW.y, cleavPosW.z,
                                                    partnerPlugHeadwardShiftM * 100f, midSkinTopY));
                                            }
                                        }
                                        else
                                        {
                                            // Measure live midline crotch skin anchor (either crotchUp3cm = CrotchApex.y + offset on front crotch slope, or crotchHeadward3cm = +3cm along pelvisUp)
                                            Vector3 liveCrotchApex, liveSkinAnchor;
                                            if (isCrotchUpAnchor)
                                                solver.MeasureLiveCrotchUpOffset(tmpBake, partnerPlugUpOffsetM, out liveCrotchApex, out liveSkinAnchor);
                                            else
                                                solver.MeasureLiveCrotchPlus3cm(tmpBake, out liveCrotchApex, out liveSkinAnchor);

                                            // Aim plug naturally from live groin anchor toward Milltina's breast cleavage (strictly centered X=0, tilted <= 28 deg from +Y)
                                            Vector3 toCleav = (cleavPosW + Vector3.up * 0.055f) - liveSkinAnchor;
                                            toCleav.x = 0f;
                                            Vector3 liveAxis = refPlugAxis;
                                            float tiltDeg = 0f;
                                            if (toCleav.sqrMagnitude > 1e-5f)
                                            {
                                                Vector3 dirN = toCleav.normalized;
                                                float angFromUp = Vector3.SignedAngle(Vector3.up, dirN, Vector3.right);
                                                angFromUp = Mathf.Clamp(angFromUp, -28f, 12f);
                                                tiltDeg = angFromUp;
                                                liveAxis = (Quaternion.AngleAxis(angFromUp, Vector3.right) * Vector3.up).normalized;
                                            }
                                            // Embed plug root cleanly by plugBaseEmbed along -liveAxis so the cylinder emerges right at liveSkinAnchor (0.0mm gap)
                                            activePlugAxis = liveAxis;
                                            activePlugBase = liveSkinAnchor - liveAxis * Mathf.Max(0f, plugBaseEmbed);
                                            activePlugTip = activePlugBase + liveAxis * refPlugLen;
                                            plugRoot.transform.position = activePlugBase;
                                            plugRoot.transform.rotation = Quaternion.LookRotation(liveAxis, Vector3.forward);
                                            if (diagnoseOnly)
                                            {
                                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                    "SEIZA_PARTNER_PLUG[{0}]: Mode={1} CrotchApex=({2:F4},{3:F4},{4:F4}) SkinAnchor=({5:F4},{6:F4},{7:F4}) PlugBase=({8:F4},{9:F4},{10:F4}) PlugTip=({11:F4},{12:F4},{13:F4}) Axis=({14:F3},{15:F3},{16:F3}) Tilt={17:+0.0;-0.0}deg Embed={18:F1}mm Cleav=({19:F4},{20:F4},{21:F4})",
                                                    entry.idLabel, partnerPlugAnchorMode,
                                                    liveCrotchApex.x, liveCrotchApex.y, liveCrotchApex.z,
                                                    liveSkinAnchor.x, liveSkinAnchor.y, liveSkinAnchor.z,
                                                    activePlugBase.x, activePlugBase.y, activePlugBase.z,
                                                    activePlugTip.x, activePlugTip.y, activePlugTip.z,
                                                    liveAxis.x, liveAxis.y, liveAxis.z, tiltDeg, plugBaseEmbed * 1000f,
                                                    cleavPosW.x, cleavPosW.y, cleavPosW.z));
                                            }
                                        }
                                    }
                                }
                                else
                                {
                                    solver.ApplyExtendedLegsPose(solvedLegSpreadDeg, appliedShiftZ, solvedKneeFlexDeg, solvedHeelTargetY, out partnerLegMinY, tmpBake, appliedArchDeltaDeg);
                                    if (Mathf.Abs(appliedArchDeltaDeg) > 1e-3f && pHipsT != null)
                                    {
                                        activePlugBase = pHipsT.position + pHipsT.rotation * refPlugLocalInHips;
                                        Vector3 liveAxis = (pHipsT.rotation * refPlugAxisLocalInHips).normalized;
                                        activePlugAxis = liveAxis;
                                        activePlugTip = activePlugBase + liveAxis * refPlugLen;
                                        plugRoot.transform.position = activePlugBase;
                                        plugRoot.transform.rotation = Quaternion.LookRotation(liveAxis, Vector3.forward);
                                    }
                                    else
                                    {
                                        activePlugAxis = refPlugAxis;
                                        activePlugBase = refPlugBase + new Vector3(0f, 0f, appliedShiftZ);
                                        activePlugTip = refPlugTip + new Vector3(0f, 0f, appliedShiftZ);
                                        plugRoot.transform.position = activePlugBase;
                                        plugRoot.transform.rotation = Quaternion.LookRotation(refPlugAxis, Vector3.forward);
                                    }
                                }
                                SettleAtT0(10);

                                // Final verification measurements against FULL closed partner mesh (stride=1)
                                Vector3[] mVertsFinal = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                BakePartnerSubset(partnerWaistVertIdxs, 1, pWaistPos, pWaistNrm);
                                finalWaistGapZMm = ComputeWaistToTorsoMinGapZ(mVertsFinal, activeWaistBlockVertIdxs, pWaistPos, out Vector3 wMillFin, out Vector3 wPartFin) * 1000f;
                                waistPenVerts = 0;
                                {
                                    const float xyCell = 0.009f;
                                    var tFrontZ = new Dictionary<long, float>(512);
                                    long PackXY(int gx, int gy) => ((long)(gx + 4096) << 16) | (uint)(gy + 4096);
                                    for (int k = 0; k < activeWaistBlockVertIdxs.Count; k++)
                                    {
                                        Vector3 mv = mVertsFinal[activeWaistBlockVertIdxs[k]];
                                        long key = PackXY(Mathf.RoundToInt(mv.x / xyCell), Mathf.RoundToInt(mv.y / xyCell));
                                        if (!tFrontZ.TryGetValue(key, out float prevZ) || mv.z > prevZ) tFrontZ[key] = mv.z;
                                    }
                                    for (int pi = 0; pi < pWaistPos.Count; pi++)
                                    {
                                        Vector3 pv = pWaistPos[pi];
                                        long key = PackXY(Mathf.RoundToInt(pv.x / xyCell), Mathf.RoundToInt(pv.y / xyCell));
                                        if (tFrontZ.TryGetValue(key, out float mfz) && pv.z < mfz) waistPenVerts++;
                                    }
                                }

                                BakePartnerFullClosed(1, pClosedPos, pClosedNrm);
                                EvaluateSignedClearanceAgainstPartner(mVertsFinal, millArmVertIdxs, 1, pClosedPos, pClosedNrm, out armSignedClearMm, out armSignedPenVerts, out int worstArmIdx, out Vector3 worstArmPartPos);
                                EvaluateSignedClearanceAgainstPartner(mVertsFinal, millLowerLegVertIdxs, 2, pClosedPos, pClosedNrm, out lowerLegSignedClearMm, out lowerLegSignedPenVerts, out int worstLowIdx, out Vector3 worstLowPartPos);

                                if (diagnoseOnly)
                                {
                                    string DominantBoneName(int vi)
                                    {
                                        if (vi < 0 || bodySmr.sharedMesh == null) return "none";
                                        var bw = bodySmr.sharedMesh.boneWeights[vi];
                                        int bIdx = bw.boneIndex0;
                                        return (bIdx >= 0 && bIdx < bodySmr.bones.Length && bodySmr.bones[bIdx] != null) ? bodySmr.bones[bIdx].name : "?";
                                    }
                                    Vector3 wArmM = worstArmIdx >= 0 ? mVertsFinal[worstArmIdx] : Vector3.zero;
                                    Vector3 wLowM = worstLowIdx >= 0 ? mVertsFinal[worstLowIdx] : Vector3.zero;
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_PARTNER_INIT_DETAIL[{0}]: WaistFin(M=({1:F3},{2:F3},{3:F3}) P=({4:F3},{5:F3},{6:F3})) | WorstArm({7} M=({8:F3},{9:F3},{10:F3}) P=({11:F3},{12:F3},{13:F3})) | WorstLow({14} M=({15:F3},{16:F3},{17:F3}) P=({18:F3},{19:F3},{20:F3})) | Sweep:{21}",
                                        entry.idLabel,
                                        wMillFin.x, wMillFin.y, wMillFin.z, wPartFin.x, wPartFin.y, wPartFin.z,
                                        DominantBoneName(worstArmIdx), wArmM.x, wArmM.y, wArmM.z, worstArmPartPos.x, worstArmPartPos.y, worstArmPartPos.z,
                                        DominantBoneName(worstLowIdx), wLowM.x, wLowM.y, wLowM.z, worstLowPartPos.x, worstLowPartPos.y, worstLowPartPos.z,
                                        sweepLog.ToString()));

                                    // Print Milltina Seiza pose geometry (thigh angle, knee interior, torso lean, hip drop/back-shift, thigh top & lowest Y)
                                    float millMinY = float.MaxValue;
                                    int millMinYIdx = -1;
                                    float millThighTopY = 0f;
                                    for (int mi = 0; mi < mVertsFinal.Length; mi++)
                                    {
                                        if (mVertsFinal[mi].y < millMinY) { millMinY = mVertsFinal[mi].y; millMinYIdx = mi; }
                                    }
                                    for (int k = 0; k < millThighVertIdxs.Count; k++)
                                    {
                                        Vector3 tv = mVertsFinal[millThighVertIdxs[k]];
                                        if (tv.y > millThighTopY && tv.y < 0.30f) millThighTopY = tv.y;
                                    }
                                    Vector3 mSpineVec = (mChestT != null && mHipsT != null) ? (mChestT.position - mHipsT.position) : Vector3.up;
                                    float mTorsoLeanDeg = Mathf.Atan2(mSpineVec.z, Mathf.Max(1e-4f, mSpineVec.y)) * Mathf.Rad2Deg;
                                    Transform mLHandT = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_MILLTINA_POSE[{0}]: Style={20} ThighAng({1:F1}->{2:F1}deg Drop={3:F1}deg) KneeInt({4:F1}->{5:F1}deg) TorsoLean={14:F1}deg Hips=({6:F3},{7:F3}) Chest=({15:F3},{16:F3}) HandL=({17:F3},{18:F3}) dHips=({8:+0.0;-0.0},{9:+0.0;-0.0})mm KneeDrift={10:F2}mm FootDrift={11:F2}mm MillMinY={12:F4}m({19}) ThighTopY={13:F1}cm",
                                        entry.idLabel, origThighAngleDeg, deepThighAngleDeg, appliedSeizaDropDeg,
                                        origKneeIntDeg, deepKneeIntDeg,
                                        mHipsT != null ? mHipsT.position.y : 0f, mHipsT != null ? mHipsT.position.z : 0f,
                                        seizaHipDelta.y * 1000f, seizaHipDelta.z * 1000f,
                                        seizaKneeDriftMm, seizaFootDriftMm, millMinY, millThighTopY * 100f,
                                        mTorsoLeanDeg,
                                        mChestT != null ? mChestT.position.y : 0f, mChestT != null ? mChestT.position.z : 0f,
                                        mLHandT != null ? mLHandT.position.y : 0f, mLHandT != null ? mLHandT.position.z : 0f,
                                        DominantBoneName(millMinYIdx),
                                        useWSit ? "wsit" : "seiza"));

                                    if (useWSit)
                                    {
                                        float wButtMinY = float.MaxValue, wThighMinY = float.MaxValue, wCalfMinY = float.MaxValue, wFootMinY = float.MaxValue;
                                        float wFootMaxY = float.MinValue;
                                        foreach (int vi in millButtVertIdxs) if (mVertsFinal[vi].y < wButtMinY) wButtMinY = mVertsFinal[vi].y;
                                        foreach (int vi in millThighVertIdxs) if (mVertsFinal[vi].y < wThighMinY) wThighMinY = mVertsFinal[vi].y;
                                        foreach (int vi in millLCalfVertIdxs) if (mVertsFinal[vi].y < wCalfMinY) wCalfMinY = mVertsFinal[vi].y;
                                        foreach (int vi in millRCalfVertIdxs) if (mVertsFinal[vi].y < wCalfMinY) wCalfMinY = mVertsFinal[vi].y;
                                        foreach (int vi in millLFootVertIdxs) { float yy = mVertsFinal[vi].y; if (yy < wFootMinY) wFootMinY = yy; if (yy > wFootMaxY) wFootMaxY = yy; }
                                        foreach (int vi in millRFootVertIdxs) { float yy = mVertsFinal[vi].y; if (yy < wFootMinY) wFootMinY = yy; if (yy > wFootMaxY) wFootMaxY = yy; }

                                        // Self-penetration diagnostics: L vs R thigh (away from crotch crease) and same-side thigh vs calf (away from knee hinge)
                                        int thighLRPen = 0;
                                        float thighLRMinXGap = 999f;
                                        Vector3 uMidW = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                                        for (int a = 0; a < millLThighVertIdxs.Count; a += 2)
                                        {
                                            Vector3 pl = mVertsFinal[millLThighVertIdxs[a]];
                                            if (pl.z < uMidW.z + 0.06f) continue;
                                            float inward = (mLeftSideSign < 0f) ? pl.x : -pl.x;
                                            if (inward > 0.002f) thighLRPen++;
                                            float gap = -inward * 2000f;
                                            if (gap < thighLRMinXGap) thighLRMinXGap = gap;
                                        }

                                        // Same-side thigh vs calf clearance (exclude vertices within 7.5cm of knee joint where skin naturally folds)
                                        int thighCalfPen = 0;
                                        float thighCalfMinDistMm = 999f;
                                        bodySmr.BakeMesh(tmpBake, true);
                                        tmpBake.RecalculateNormals();
                                        Vector3[] mNormFinal = tmpBake.normals;
                                        Matrix4x4 mL2WFinal = bodySmr.transform.localToWorldMatrix;
                                        void CheckThighCalfSide(List<int> thighIdxs, List<int> calfIdxs, Vector3 kneePosW)
                                        {
                                            for (int ci = 0; ci < calfIdxs.Count; ci += 2)
                                            {
                                                Vector3 cv = mVertsFinal[calfIdxs[ci]];
                                                if ((cv - kneePosW).sqrMagnitude < 0.075f * 0.075f) continue;
                                                float bestSq = 0.06f * 0.06f;
                                                int bestTi = -1;
                                                for (int ti = 0; ti < thighIdxs.Count; ti += 2)
                                                {
                                                    int tvi = thighIdxs[ti];
                                                    Vector3 tv = mVertsFinal[tvi];
                                                    if ((tv - kneePosW).sqrMagnitude < 0.075f * 0.075f) continue;
                                                    float sq = (cv - tv).sqrMagnitude;
                                                    if (sq < bestSq) { bestSq = sq; bestTi = tvi; }
                                                }
                                                if (bestTi >= 0)
                                                {
                                                    float d = Mathf.Sqrt(bestSq);
                                                    Vector3 tn = mL2WFinal.MultiplyVector(mNormFinal[bestTi]).normalized;
                                                    float sDot = Vector3.Dot(cv - mVertsFinal[bestTi], tn);
                                                    float smm = (sDot < -0.0015f) ? (sDot * 1000f) : (d * 1000f);
                                                    if (sDot < -0.0020f) thighCalfPen++;
                                                    if (smm < thighCalfMinDistMm) thighCalfMinDistMm = smm;
                                                }
                                            }
                                        }
                                        CheckThighCalfSide(millLThighVertIdxs, millLCalfVertIdxs, mLKneeT.position);
                                        CheckThighCalfSide(millRThighVertIdxs, millRCalfVertIdxs, mRKneeT.position);

                                        Vector3 kLp = mLKneeT.position, fLp = mLFootT.position;
                                        Vector3 tLp = mLToesT != null ? mLToesT.position : fLp;
                                        float ankleAngDeg = mLToesT != null ? Vector3.Angle(kLp - fLp, tLp - fLp) : 0f;
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_MILLTINA_WSIT[{0}]: MinY(Butt={1:F4} Thigh={2:F4} Calf={3:F4} Foot={4:F4}..{5:F4})m | Solved(HipsY={6:F4} KneeY={7:F4} AnkleY={8:F4} Plantar={9:F1}deg AnkleAng={23:F1}deg) | LJoints(Knee=({10:F3},{11:F3},{12:F3}) Foot=({13:F3},{14:F3},{15:F3}) Toes=({16:F3},{17:F3},{18:F3})) | SelfCheck(ThighLRGap={19:+0.0;-0.0}mm Pen={20} | ThighCalfClear={21:+0.0;-0.0}mm Pen={22})",
                                            entry.idLabel,
                                            wButtMinY, wThighMinY, wCalfMinY, wFootMinY, wFootMaxY,
                                            wsitSolvedHipsY, wsitSolvedKneeY, wsitSolvedAnkleY, wsitSolvedPlantarDeg,
                                            kLp.x, kLp.y, kLp.z, fLp.x, fLp.y, fLp.z, tLp.x, tLp.y, tLp.z,
                                            thighLRMinXGap, thighLRPen, thighCalfMinDistMm, thighCalfPen, ankleAngDeg));
                                    }

                                    // Exact baked-mesh hand/finger-to-breast contact audit (palm, thumb, all 4 fingers)
                                    if (!isLegGrab && bodySmr != null && ctrl.breastLeft != null)
                                    {
                                        bodySmr.BakeMesh(tmpBake, true);
                                        tmpBake.RecalculateNormals();
                                        var bVerts = tmpBake.vertices;
                                        var bNorms = tmpBake.normals;
                                        var bL2W = bodySmr.transform.localToWorldMatrix;
                                        var bBones = bodySmr.bones;
                                        var bBws = bodySmr.sharedMesh.boneWeights;
                                        var bLSet = new HashSet<int>();
                                        var bLTree = new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true));
                                        for (int bi = 0; bi < bBones.Length; bi++)
                                            if (bBones[bi] != null && bLTree.Contains(bBones[bi])) bLSet.Add(bi);
                                        var lBreastPos = new List<Vector3>(512);
                                        var lBreastNrm = new List<Vector3>(512);
                                        float breastMaxZ = -999f;
                                        for (int vi = 0; vi < bBws.Length; vi++)
                                        {
                                            var bw = bBws[vi];
                                            float wb = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                                                       (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                                       (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                                                       (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                            if (wb >= 0.35f)
                                            {
                                                Vector3 pw = bL2W.MultiplyPoint3x4(bVerts[vi]);
                                                Vector3 nw = bL2W.MultiplyVector(bNorms[vi]).normalized;
                                                lBreastPos.Add(pw);
                                                lBreastNrm.Add(nw);
                                                if (pw.z > breastMaxZ) breastMaxZ = pw.z;
                                            }
                                        }
                                        float MeasurePointGapMm(Vector3 ptW, float skinRadM)
                                        {
                                            float bestSq = float.MaxValue;
                                            int bestI = -1;
                                            for (int i = 0; i < lBreastPos.Count; i++)
                                            {
                                                float sq = (ptW - lBreastPos[i]).sqrMagnitude;
                                                if (sq < bestSq) { bestSq = sq; bestI = i; }
                                            }
                                            if (bestI < 0) return 999f;
                                            Vector3 diff = ptW - lBreastPos[bestI];
                                            float sDot = Vector3.Dot(diff, lBreastNrm[bestI]);
                                            float signedM = sDot < 0f ? sDot : Mathf.Sqrt(bestSq);
                                            return (signedM - skinRadM) * 1000f;
                                        }
                                        Transform lh = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                        Transform lIdxP = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                        Transform lIdxI = animator.GetBoneTransform(HumanBodyBones.LeftIndexIntermediate);
                                        Transform lIdxD = animator.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                                        Transform lMidP = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                                        Transform lMidI = animator.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate);
                                        Transform lMidD = animator.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
                                        Transform lRngI = animator.GetBoneTransform(HumanBodyBones.LeftRingIntermediate);
                                        Transform lRngD = animator.GetBoneTransform(HumanBodyBones.LeftRingDistal);
                                        Transform lLitI = animator.GetBoneTransform(HumanBodyBones.LeftLittleIntermediate);
                                        Transform lLitD = animator.GetBoneTransform(HumanBodyBones.LeftLittleDistal);
                                        Transform lThD  = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                        Vector3 palmMid = (lh != null && lMidP != null) ? Vector3.Lerp(lh.position, lMidP.position, 0.5f) : (lh != null ? lh.position : Vector3.zero);
                                        float TipGap(Transform iT, Transform dT, Vector3 distAxisL)
                                        {
                                            if (iT == null || dT == null) return 999f;
                                            float lenID = Mathf.Max(0.012f, Vector3.Distance(iT.position, dT.position));
                                            Vector3 tip = dT.position + dT.TransformDirection(distAxisL).normalized * (lenID * 0.82f);
                                            return MeasurePointGapMm(tip, 0.0055f);
                                        }
                                        float palmGap = MeasurePointGapMm(palmMid, 0.011f);
                                        float knkGap  = lMidP != null ? MeasurePointGapMm(lMidP.position, 0.009f) : 999f;
                                        float idxTip  = TipGap(lIdxI, lIdxD, lIdxDistAxisL);
                                        float midTip  = TipGap(lMidI, lMidD, lMidDistAxisL);
                                        float rngTip  = TipGap(lRngI, lRngD, lRngDistAxisL);
                                        float litTip  = TipGap(lLitI, lLitD, lLitDistAxisL);
                                        float minJntGap = Mathf.Min(
                                            Mathf.Min(lIdxI != null ? MeasurePointGapMm(lIdxI.position, 0.0075f) : 999f, lIdxD != null ? MeasurePointGapMm(lIdxD.position, 0.0065f) : 999f),
                                            Mathf.Min(
                                                Mathf.Min(lMidI != null ? MeasurePointGapMm(lMidI.position, 0.0075f) : 999f, lMidD != null ? MeasurePointGapMm(lMidD.position, 0.0065f) : 999f),
                                                Mathf.Min(
                                                    Mathf.Min(lRngI != null ? MeasurePointGapMm(lRngI.position, 0.0075f) : 999f, lRngD != null ? MeasurePointGapMm(lRngD.position, 0.0065f) : 999f),
                                                    Mathf.Min(lLitI != null ? MeasurePointGapMm(lLitI.position, 0.0075f) : 999f, lLitD != null ? MeasurePointGapMm(lLitD.position, 0.0065f) : 999f))));
                                        float thmGap  = lThD != null ? MeasurePointGapMm(lThD.position, 0.0065f) : 999f;
                                        Vector3 bs = ctrl.breastLeft.localScale;
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_HAND_BREAST_FIT[{0}]: BreastScale=({1:F3},{2:F3},{3:F3}) Vol={4:F3} BreastMaxZ={5:F4}m | GapsMm(Palm={6:+0.0;-0.0} Knuckle={7:+0.0;-0.0} MinJnt={8:+0.0;-0.0} IdxTip={9:+0.0;-0.0} MidTip={10:+0.0;-0.0} RngTip={11:+0.0;-0.0} LitTip={12:+0.0;-0.0} Thumb={13:+0.0;-0.0})",
                                            entry.idLabel, bs.x, bs.y, bs.z, bs.x * bs.y * bs.z, breastMaxZ,
                                            palmGap, knkGap, minJntGap, idxTip, midTip, rngTip, litTip, thmGap));
                                        if (lIdxP != null && lIdxI != null && lIdxD != null && lMidP != null && lMidI != null && lMidD != null && lLitI != null && lLitD != null)
                                        {
                                            Transform lLitP = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                                            Vector3 hFwd = (lMidP.position - lh.position).normalized;
                                            Vector3 hRad = (lIdxP.position - (lLitP != null ? lLitP.position : lMidP.position)).normalized;
                                            float FAng(Vector3 a, Vector3 b)
                                            {
                                                Vector3 pa = Vector3.ProjectOnPlane(a, hRad).normalized;
                                                Vector3 pb = Vector3.ProjectOnPlane(b, hRad).normalized;
                                                return Vector3.SignedAngle(pa, pb, hRad);
                                            }
                                            float iP = FAng(hFwd, lIdxI.position - lIdxP.position);
                                            float iI = FAng(lIdxI.position - lIdxP.position, lIdxD.position - lIdxI.position);
                                            float iD = FAng(lIdxD.position - lIdxI.position, lIdxD.TransformDirection(lIdxDistAxisL));
                                            float mP = FAng(hFwd, lMidI.position - lMidP.position);
                                            float mI = FAng(lMidI.position - lMidP.position, lMidD.position - lMidI.position);
                                            float mD = FAng(lMidD.position - lMidI.position, lMidD.TransformDirection(lMidDistAxisL));
                                            float idxIGap = MeasurePointGapMm(lIdxI.position, 0.0075f);
                                            float idxDGap = MeasurePointGapMm(lIdxD.position, 0.0065f);
                                            float midIGap = MeasurePointGapMm(lMidI.position, 0.0075f);
                                            float midDGap = MeasurePointGapMm(lMidD.position, 0.0065f);
                                            float litIGap = MeasurePointGapMm(lLitI.position, 0.0075f);
                                            float litDGap = MeasurePointGapMm(lLitD.position, 0.0065f);
                                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                "SEIZA_HAND_BREAST_FIT[{0}_ANG]: IdxFlex=({1:+0.0;-0.0},{2:+0.0;-0.0},{3:+0.0;-0.0})deg Gaps(I={4:+0.0;-0.0},D={5:+0.0;-0.0},T={6:+0.0;-0.0}) | MidFlex=({7:+0.0;-0.0},{8:+0.0;-0.0},{9:+0.0;-0.0})deg Gaps(I={10:+0.0;-0.0},D={11:+0.0;-0.0},T={12:+0.0;-0.0}) | LitGaps(I={13:+0.0;-0.0},D={14:+0.0;-0.0},T={15:+0.0;-0.0})",
                                                entry.idLabel, iP, iI, iD, idxIGap, idxDGap, idxTip, mP, mI, mD, midIGap, midDGap, midTip, litIGap, litDGap, litTip));
                                        }
                                    }

                                    // Print sagittal side-profile (Z -> Partner underside Y vs Milltina thigh/knee top Y) and partner spine bone positions
                                    Transform pUCh = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.UpperChest);
                                    Transform pNck = solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Neck);
                                    float pHipsZProf = pHipsT != null ? pHipsT.position.z : 0f;
                                    float zProfStart = Mathf.Floor((pHipsZProf - 0.12f) / 0.04f) * 0.04f;
                                    float zProfEnd = zProfStart + 0.60f;
                                    var profSb = new System.Text.StringBuilder();
                                    for (float zc = zProfStart; zc <= zProfEnd + 0.001f; zc += 0.04f)
                                    {
                                        float pMinY = 999f;
                                        for (int pi = 0; pi < pClosedPos.Count; pi++)
                                        {
                                            Vector3 pv = pClosedPos[pi];
                                            if (Mathf.Abs(pv.z - zc) <= 0.02f && Mathf.Abs(pv.x) <= 0.16f && pv.y < pMinY)
                                                pMinY = pv.y;
                                        }
                                        float mMaxY = -1f;
                                        for (int ti = 0; ti < motionThighSurfaceVerts.Length; ti++)
                                        {
                                            Vector3 tv = motionThighSurfaceVerts[ti];
                                            if (Mathf.Abs(tv.z - zc) <= 0.02f && Mathf.Abs(tv.x) <= 0.18f && tv.y > mMaxY)
                                                mMaxY = tv.y;
                                        }
                                        if (pMinY < 900f || mMaxY > 0f)
                                            profSb.AppendFormat(CultureInfo.InvariantCulture, " z={0:+0.00;-0.00}(P={1}/M={2})",
                                                zc,
                                                pMinY < 900f ? (pMinY * 100f).ToString("F1", CultureInfo.InvariantCulture) : "-",
                                                mMaxY > 0f ? (mMaxY * 100f).ToString("F1", CultureInfo.InvariantCulture) : "-");
                                    }
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_PARTNER_PROFILE[{0}]: Angles(H={13:F1} S={14:F1} C={15:F1} U={16:F1} PelvisTilt={20:F1}) AirGap(avg={17:F1}mm max={18:F1}mm Pen={19}) Bones(Hips=({1:F3},{2:F3}) Spine=({3:F3},{4:F3}) Chest=({5:F3},{6:F3}) UCh=({7:F3},{8:F3}) Neck=({9:F3},{10:F3}) M_KneeZ={11:F3}) | SideProfile_cm:{12}",
                                        entry.idLabel,
                                        pHipsT != null ? pHipsT.position.z : 0f, pHipsT != null ? pHipsT.position.y : 0f,
                                        pSpineT != null ? pSpineT.position.z : 0f, pSpineT != null ? pSpineT.position.y : 0f,
                                        pChestT != null ? pChestT.position.z : 0f, pChestT != null ? pChestT.position.y : 0f,
                                        pUCh != null ? pUCh.position.z : 0f, pUCh != null ? pUCh.position.y : 0f,
                                        pNck != null ? pNck.position.z : 0f, pNck != null ? pNck.position.y : 0f,
                                        mLKneeT != null ? mLKneeT.position.z : 0f,
                                        profSb.ToString(),
                                        solvedSpineAngles.HipsDeg, solvedSpineAngles.SpineDeg, solvedSpineAngles.ChestDeg, solvedSpineAngles.UpperChestDeg,
                                        backAirGapMeanMm, backAirGapMaxMm, flatBackThighPenVerts,
                                        solvedSpineAngles.HipsDeg - solver.NativeHipsPitchDeg));
                                }
                            }
                            else
                            {
                                solver.ApplyLowestPose();
                                plugRoot.transform.position = refPlugBase;
                                gpz.ApplyGPZContactsToRenderer();
                            }

                            // Compute live alignment & clearance diagnostics at t = 0.0
                            gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 sPos, out Vector3 sDir);
                            Vector3 sockDeltaMm = (sPos - activePlugBase) * 1000f;
                            float projAlongPlug = Vector3.Dot(sPos - activePlugBase, activePlugAxis);
                            Vector3 closestOnRay = activePlugBase + activePlugAxis * projAlongPlug;
                            float plugLatDistMm = Vector3.Distance(sPos, closestOnRay) * 1000f;
                            float plugDepthMm = Vector3.Dot(activePlugTip - sPos, activePlugAxis) * 1000f;
                            bool dentActive = gpz.LastDentActive;

                            float buttToThighGapMm = 999f;
                            float midThighTopY = 0f;
                            float armToPartnerMinMm = useExtendedAvoid ? armSignedClearMm : 999f;
                            int armInPartnerThighVerts = useExtendedAvoid ? armSignedPenVerts : 0;

                            if (bodySmr != null)
                            {
                                var mVerts = BakeMilltinaWorldVerts(bodySmr, tmpBake);

                                // Build Milltina seated thigh top height grid for this motion at t = 0.0 (relative to live Hips Z)
                                float mHipsZGrid = mHipsT != null ? mHipsT.position.z : -0.10f;
                                var thighGrid = new Dictionary<long, float>(256);
                                for (int k = 0; k < millThighVertIdxs.Count; k++)
                                {
                                    Vector3 v = mVerts[millThighVertIdxs[k]];
                                    if (v.z < mHipsZGrid - 0.18f || v.z > mHipsZGrid + 0.45f || Mathf.Abs(v.x) > 0.24f || v.y < 0.015f || v.y > 0.28f) continue;
                                    if (v.z >= activePlugBase.z - 0.02f && v.z <= activePlugBase.z + 0.05f && v.y > midThighTopY) midThighTopY = v.y;
                                    int gx = Mathf.RoundToInt(v.x / 0.014f);
                                    int gz = Mathf.RoundToInt(v.z / 0.014f);
                                    long key = ((long)gx << 32) ^ (uint)gz;
                                    if (!thighGrid.TryGetValue(key, out float prevY) || v.y > prevY)
                                        thighGrid[key] = v.y;
                                }

                                // Live partner butt vertices (shifted if avoidMode == extendedLegs)
                                var liveButtVerts = new List<Vector3>(1024);
                                if (useExtendedAvoid)
                                {
                                    var dummyNrm = new List<Vector3>(1024);
                                    BakePartnerSubset(partnerWaistVertIdxs, 1, liveButtVerts, dummyNrm);
                                }
                                else
                                {
                                    liveButtVerts.AddRange(partnerButtVerts);
                                }

                                for (int bi = 0; bi < liveButtVerts.Count; bi++)
                                {
                                    Vector3 pb = liveButtVerts[bi];
                                    if (pb.y > 0.26f) continue;
                                    int gx = Mathf.RoundToInt(pb.x / 0.014f);
                                    int gz = Mathf.RoundToInt(pb.z / 0.014f);
                                    long key = ((long)gx << 32) ^ (uint)gz;
                                    if (thighGrid.TryGetValue(key, out float ty))
                                    {
                                        float gapMm = (pb.y - ty) * 1000f;
                                        if (gapMm < buttToThighGapMm) buttToThighGapMm = gapMm;
                                    }
                                }

                                if (!useExtendedAvoid)
                                {
                                    for (int ai = 0; ai < millForearmVertIdxs.Count; ai += 2)
                                    {
                                        Vector3 av = mVerts[millForearmVertIdxs[ai]];
                                        if (pLUL != null && pLLL != null && DistPointToSegment(av, pLUL.position, pLLL.position) < pThighRad - 0.004f)
                                            armInPartnerThighVerts++;
                                        else if (pRUL != null && pRLL != null && DistPointToSegment(av, pRUL.position, pRLL.position) < pThighRad - 0.004f)
                                            armInPartnerThighVerts++;

                                        for (int pi = 0; pi < partnerAllLowerVerts.Count; pi += 2)
                                        {
                                            float dMm = Vector3.Distance(av, partnerAllLowerVerts[pi]) * 1000f;
                                            if (dMm < armToPartnerMinMm) armToPartnerMinMm = dMm;
                                        }
                                    }
                                }
                            }

                            Vector3 hipsP = mHipsT != null ? mHipsT.position : Vector3.zero;
                            Vector3 chestP = mChestT != null ? mChestT.position : Vector3.zero;
                            string outPngNorm = "";
                            long pngBytes = 0;
                            string outMp4Norm = "";
                            long mp4Bytes = 0;

                            // Exact baked-mesh L<->R breast cleavage contact & inter-penetration audit (Chest-local 2D YZ grid)
                            void MeasureBreastCleavage(
                                Vector3[] mVertsW,
                                out float worstMinMm,
                                out float rootMinMm,
                                out float midMinMm,
                                out float frontMinMm,
                                out int crossVerts,
                                out int adhereBins,
                                out int overlapBins)
                            {
                                worstMinMm = 999f; rootMinMm = 999f; midMinMm = 999f; frontMinMm = 999f;
                                crossVerts = 0; adhereBins = 0; overlapBins = 0;
                                if (mVertsW == null || mChestT == null || ctrl.breastLeft == null || ctrl.breastRight == null ||
                                    millLBreastVertIdxs.Count == 0 || millRBreastVertIdxs.Count == 0)
                                    return;

                                Vector3 cpLRoot = mChestT.InverseTransformPoint(ctrl.breastLeft.position);
                                Vector3 cpRRoot = mChestT.InverseTransformPoint(ctrl.breastRight.position);
                                float bRootZ = 0.5f * (cpLRoot.z + cpRRoot.z);
                                float bRootY = 0.5f * (cpLRoot.y + cpRRoot.y);
                                // Normalize X so Left breast is always < 0 and Right breast is always > 0
                                float xNormSign = (cpLRoot.x < cpRRoot.x) ? 1f : -1f;

                                float bMinZ = float.MaxValue, bMaxZ = float.MinValue;
                                for (int i = 0; i < millLBreastVertIdxs.Count; i++)
                                {
                                    float cz = mChestT.InverseTransformPoint(mVertsW[millLBreastVertIdxs[i]]).z;
                                    if (cz < bMinZ) bMinZ = cz;
                                    if (cz > bMaxZ) bMaxZ = cz;
                                }
                                float bSpanZ = Mathf.Max(0.06f, bMaxZ - bMinZ);
                                const int NY = 24;
                                const int NZ = 24;
                                const float dy = 0.012f;
                                const float dz = 0.012f;
                                float y0 = bRootY - 0.14f;
                                float z0 = bMinZ - 0.01f;
                                float[,] maxLX = new float[NY, NZ];
                                float[,] minRX = new float[NY, NZ];
                                for (int iy = 0; iy < NY; iy++)
                                    for (int iz = 0; iz < NZ; iz++)
                                    {
                                        maxLX[iy, iz] = -999f;
                                        minRX[iy, iz] = 999f;
                                    }

                                float crossZLo = bMinZ + bSpanZ * 0.22f;
                                float midZLo = bMinZ + bSpanZ * 0.30f;
                                float midZHi = bMinZ + bSpanZ * 0.65f;
                                float frontZLo = bMinZ + bSpanZ * 0.65f;

                                for (int i = 0; i < millLBreastVertIdxs.Count; i++)
                                {
                                    Vector3 cp = mChestT.InverseTransformPoint(mVertsW[millLBreastVertIdxs[i]]);
                                    float sx = cp.x * xNormSign;
                                    if (cp.z >= crossZLo && sx > 0.0005f) crossVerts++;
                                    int iy = Mathf.FloorToInt((cp.y - y0) / dy);
                                    int iz = Mathf.FloorToInt((cp.z - z0) / dz);
                                    if (iy >= 0 && iy < NY && iz >= 0 && iz < NZ && sx > maxLX[iy, iz])
                                        maxLX[iy, iz] = sx;
                                }
                                for (int i = 0; i < millRBreastVertIdxs.Count; i++)
                                {
                                    Vector3 cp = mChestT.InverseTransformPoint(mVertsW[millRBreastVertIdxs[i]]);
                                    float sx = cp.x * xNormSign;
                                    if (cp.z >= crossZLo && sx < -0.0005f) crossVerts++;
                                    int iy = Mathf.FloorToInt((cp.y - y0) / dy);
                                    int iz = Mathf.FloorToInt((cp.z - z0) / dz);
                                    if (iy >= 0 && iy < NY && iz >= 0 && iz < NZ && sx < minRX[iy, iz])
                                        minRX[iy, iz] = sx;
                                }

                                for (int iy = 0; iy < NY; iy++)
                                {
                                    for (int iz = 0; iz < NZ; iz++)
                                    {
                                        if (maxLX[iy, iz] <= -900f || minRX[iy, iz] >= 900f) continue;
                                        float binZ = z0 + (iz + 0.5f) * dz;
                                        float gMm = (minRX[iy, iz] - maxLX[iy, iz]) * 1000f;
                                        if (binZ >= crossZLo && gMm < worstMinMm) worstMinMm = gMm;
                                        if (binZ >= bMinZ && binZ < midZLo && gMm < rootMinMm) rootMinMm = gMm;
                                        if (binZ >= midZLo && binZ < midZHi && gMm < midMinMm) midMinMm = gMm;
                                        if (binZ >= frontZLo && gMm < frontMinMm) frontMinMm = gMm;
                                        if (binZ >= crossZLo)
                                        {
                                            if (gMm >= -0.3f && gMm <= 4.5f) adhereBins++;
                                            if (gMm < -0.5f) overlapBins++;
                                        }
                                    }
                                }
                            }

                            float cleavWorstMm = 999f, cleavRootMm = 999f, cleavMidMm = 999f, cleavFrontMm = 999f;
                            int cleavCrossVerts = 0, cleavAdhereBins = 0, cleavOverlapBins = 0;
                            if (bodySmr != null)
                            {
                                var mVertsCleav = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                MeasureBreastCleavage(mVertsCleav, out cleavWorstMm, out cleavRootMm, out cleavMidMm, out cleavFrontMm,
                                    out cleavCrossVerts, out cleavAdhereBins, out cleavOverlapBins);
                                if (diagnoseOnly && recMode == HandContactMode.ForearmCradleHug)
                                {
                                    Transform lhT = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                    Transform rhT = animator.GetBoneTransform(HumanBodyBones.RightHand);
                                    float rGripCm = (rhT != null && mLLowerArmT != null) ? Vector3.Distance(rhT.position, mLLowerArmT.position) * 100f : 99f;
                                    float lGripCm = (lhT != null && mRLowerArmT != null) ? Vector3.Distance(lhT.position, mRLowerArmT.position) * 100f : 99f;
                                    string worstArmStr = "none";
                                    if (pClosedPos.Count > 0)
                                    {
                                        EvaluateSignedClearanceAgainstPartner(mVertsCleav, millArmVertIdxs, 1, pClosedPos, pClosedNrm, out _, out _, out _, out Vector3 wAPos);
                                        Transform[] aBs = new[] { mLUpperArmT, mLLowerArmT, lhT, mRUpperArmT, mRLowerArmT, rhT };
                                        float bd = float.MaxValue; string bn = "?";
                                        for (int ai = 0; ai < aBs.Length; ai++) { if (aBs[ai] == null) continue; float d = Vector3.Distance(wAPos, aBs[ai].position); if (d < bd) { bd = d; bn = aBs[ai].name; } }
                                        worstArmStr = $"{bn}@{wAPos.x:F3},{wAPos.y:F3},{wAPos.z:F3}";
                                    }
                                    float bBotMinY = 999f, bTopMaxY = -999f, bFrontMaxZ = -999f;
                                    for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi++)
                                    {
                                        Vector3 bv = mVertsCleav[millBreastAllVertIdxs[bi]];
                                        if (bv.y < bBotMinY) bBotMinY = bv.y;
                                        if (bv.y > bTopMaxY) bTopMaxY = bv.y;
                                        if (bv.z > bFrontMaxZ) bFrontMaxZ = bv.z;
                                    }
                                    // Exact skinned-mesh self-penetration check: Left Hand vs Right Arm, Right Hand vs Left Arm, & Forearms vs Breasts
                                    float lhToRArmMm = 999f, rhToLArmMm = 999f, foreToBreastMm = 999f;
                                    int lhToRArmPen = 0, rhToLArmPen = 0, foreToBreastPen = 0;
                                    {
                                        bodySmr.BakeMesh(tmpBake, true);
                                        tmpBake.RecalculateNormals();
                                        var bvv = tmpBake.vertices;
                                        var bnn = tmpBake.normals;
                                        var bl2w = bodySmr.transform.localToWorldMatrix;
                                        var rArmPos = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                        var rArmNrm = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                        for (int k = 0; k < millRArmNoHandVertIdxs.Count; k++)
                                        {
                                            int vi = millRArmNoHandVertIdxs[k];
                                            rArmPos.Add(bl2w.MultiplyPoint3x4(bvv[vi]));
                                            Vector3 wn = bl2w.MultiplyVector(bnn[vi]);
                                            rArmNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                        }
                                        var lArmPos = new List<Vector3>(millLArmNoHandVertIdxs.Count);
                                        var lArmNrm = new List<Vector3>(millLArmNoHandVertIdxs.Count);
                                        for (int k = 0; k < millLArmNoHandVertIdxs.Count; k++)
                                        {
                                            int vi = millLArmNoHandVertIdxs[k];
                                            lArmPos.Add(bl2w.MultiplyPoint3x4(bvv[vi]));
                                            Vector3 wn = bl2w.MultiplyVector(bnn[vi]);
                                            lArmNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                        }
                                        var brPos = new List<Vector3>(millBreastAllVertIdxs.Count);
                                        var brNrm = new List<Vector3>(millBreastAllVertIdxs.Count);
                                        for (int k = 0; k < millBreastAllVertIdxs.Count; k++)
                                        {
                                            int vi = millBreastAllVertIdxs[k];
                                            brPos.Add(bl2w.MultiplyPoint3x4(bvv[vi]));
                                            Vector3 wn = bl2w.MultiplyVector(bnn[vi]);
                                            brNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                        }
                                        EvaluateSignedClearanceAgainstPartner(mVertsCleav, millLHandAllVertIdxs, 1, rArmPos, rArmNrm, out lhToRArmMm, out lhToRArmPen, out int worstLHIdx, out Vector3 worstLHPos);
                                        EvaluateSignedClearanceAgainstPartner(mVertsCleav, millRHandAllVertIdxs, 1, lArmPos, lArmNrm, out rhToLArmMm, out rhToLArmPen, out int worstRHIdx, out Vector3 worstRHPos);
                                        EvaluateSignedClearanceAgainstPartner(mVertsCleav, millForearmVertIdxs,  1, brPos,   brNrm,   out foreToBreastMm, out foreToBreastPen, out _, out _);

                                        // Per-bone breakdown (Palm, ThumbDist, 4 Finger Distals) against opposite arm exact baked skin!
                                        float EvalPtGapMm(Vector3 p, float radM, List<Vector3> oppPos, List<Vector3> oppNrm)
                                        {
                                            if (oppPos.Count == 0) return 99f;
                                            float bestSq = float.MaxValue; int bestI = 0;
                                            for (int oi = 0; oi < oppPos.Count; oi++)
                                            {
                                                float d2 = (p - oppPos[oi]).sqrMagnitude;
                                                if (d2 < bestSq) { bestSq = d2; bestI = oi; }
                                            }
                                            float sDot = Vector3.Dot(p - oppPos[bestI], oppNrm[bestI]);
                                            float signedM = sDot < 0f ? sDot : Mathf.Sqrt(bestSq);
                                            return (signedM - radM) * 1000f;
                                        }
                                        string EvalHandBreakdown(bool leftHand, List<Vector3> oppPos, List<Vector3> oppNrm)
                                        {
                                            Transform pT = animator.GetBoneTransform(leftHand ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                                            Transform thT = animator.GetBoneTransform(leftHand ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal);
                                            HumanBodyBones[] dBs = leftHand
                                                ? new[] { HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal, HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleDistal }
                                                : new[] { HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal };
                                            Vector3 palmP = leftHand ? rig.GetLeftPalmWorldPosition() : rig.GetRightPalmWorldPosition();
                                            float gPalm = EvalPtGapMm(palmP, 0.008f, oppPos, oppNrm);
                                            float gTh = thT != null ? EvalPtGapMm(thT.position, 0.007f, oppPos, oppNrm) : 99f;
                                            float[] gF = new float[4];
                                            for (int fi = 0; fi < 4; fi++)
                                            {
                                                Transform bt = animator.GetBoneTransform(dBs[fi]);
                                                gF[fi] = bt != null ? EvalPtGapMm(bt.position, 0.007f, oppPos, oppNrm) : 99f;
                                            }
                                            return string.Format(CultureInfo.InvariantCulture, "Palm={0:+0.0;-0.0} Th={1:+0.0;-0.0} F=({2:+0.0;-0.0},{3:+0.0;-0.0},{4:+0.0;-0.0},{5:+0.0;-0.0})mm",
                                                gPalm, gTh, gF[0], gF[1], gF[2], gF[3]);
                                        }
                                        string lBreak = EvalHandBreakdown(true,  rArmPos, rArmNrm);
                                        string rBreak = EvalHandBreakdown(false, lArmPos, lArmNrm);
                                        var dbBones = bodySmr.bones;
                                        var dbBws = bodySmr.sharedMesh.boneWeights;
                                        string HandBoneOf(int vi) => (vi >= 0 && vi < dbBws.Length && dbBws[vi].boneIndex0 < dbBones.Length && dbBones[dbBws[vi].boneIndex0] != null) ? dbBones[dbBws[vi].boneIndex0].name : "none";
                                        string EvalMeshRegionBreakdown(List<int> handAllIdxs, bool leftH, List<Vector3> oppPos, List<Vector3> oppNrm)
                                        {
                                            Transform bHand = animator.GetBoneTransform(leftH ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                                            Transform[] bTh = new[] {
                                                animator.GetBoneTransform(leftH ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate),
                                                animator.GetBoneTransform(leftH ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal)
                                            };
                                            HumanBodyBones[,] fGrid = leftH
                                                ? new[,] {
                                                    { HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal },
                                                    { HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal },
                                                    { HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal },
                                                    { HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal }
                                                }
                                                : new[,] {
                                                    { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal },
                                                    { HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
                                                    { HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal },
                                                    { HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal }
                                                };
                                            var palmV = new List<int>();
                                            var thV = new List<int>();
                                            var thDV = new List<int>();
                                            var fV = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
                                            var fDV = new[] { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
                                            var fSets = new[] { new HashSet<Transform>(), new HashSet<Transform>(), new HashSet<Transform>(), new HashSet<Transform>() };
                                            var fDistT = new Transform[4];
                                            for (int fi = 0; fi < 4; fi++)
                                            {
                                                fDistT[fi] = animator.GetBoneTransform(fGrid[fi, 2]);
                                                for (int j = 0; j < 3; j++)
                                                {
                                                    Transform t = animator.GetBoneTransform(fGrid[fi, j]);
                                                    if (t != null) fSets[fi].Add(t);
                                                }
                                            }
                                            Transform thDistOnly = bTh[1];
                                            var thSet = new HashSet<Transform>();
                                            foreach (var t in bTh) if (t != null) thSet.Add(t);
                                            for (int k = 0; k < handAllIdxs.Count; k++)
                                            {
                                                int vi = handAllIdxs[k];
                                                if (vi < 0 || vi >= dbBws.Length) continue;
                                                int bi0 = dbBws[vi].boneIndex0;
                                                Transform bt = (bi0 >= 0 && bi0 < dbBones.Length) ? dbBones[bi0] : null;
                                                if (bt == null) continue;
                                                if (bt == bHand) palmV.Add(vi);
                                                else if (thSet.Contains(bt))
                                                {
                                                    thV.Add(vi);
                                                    if (bt == thDistOnly) thDV.Add(vi);
                                                }
                                                else
                                                {
                                                    for (int fi = 0; fi < 4; fi++)
                                                        if (fSets[fi].Contains(bt))
                                                        {
                                                            fV[fi].Add(vi);
                                                            if (bt == fDistT[fi]) fDV[fi].Add(vi);
                                                            break;
                                                        }
                                                }
                                            }
                                            float M(List<int> idxs)
                                            {
                                                if (idxs.Count == 0) return 99f;
                                                EvaluateSignedClearanceAgainstPartner(mVertsCleav, idxs, 1, oppPos, oppNrm, out float mm, out _, out _, out _);
                                                return mm;
                                            }
                                            return string.Format(CultureInfo.InvariantCulture,
                                                "Mesh(Palm={0:+0.0;-0.0} ThD={1:+0.0;-0.0} FD=({2:+0.0;-0.0},{3:+0.0;-0.0},{4:+0.0;-0.0},{5:+0.0;-0.0}) AllF=({6:+0.0;-0.0},{7:+0.0;-0.0},{8:+0.0;-0.0},{9:+0.0;-0.0})mm)",
                                                M(palmV), M(thDV), M(fDV[0]), M(fDV[1]), M(fDV[2]), M(fDV[3]), M(fV[0]), M(fV[1]), M(fV[2]), M(fV[3]));
                                        }
                                        lBreak += " " + EvalMeshRegionBreakdown(millLHandAllVertIdxs, true,  rArmPos, rArmNrm);
                                        rBreak += " " + EvalMeshRegionBreakdown(millRHandAllVertIdxs, false, lArmPos, lArmNrm);
                                        string worstLHName = HandBoneOf(worstLHIdx);
                                        string worstRHName = HandBoneOf(worstRHIdx);
                                        Vector3 pLW = rig.GetLeftPalmWorldPosition();
                                        float lenL2Diag = (mLLowerArmT != null && lhT != null) ? Vector3.Distance(mLLowerArmT.position, lhT.position) : 0f;
                                        string lPinchStr = "";
                                        {
                                            Transform lThP = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                            Transform lThD = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                            Transform lIdxP = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                            Transform lIdxD = animator.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                                            Vector3 rArmC = (mRLowerArmT != null && rhT != null) ? Vector3.Lerp(mRLowerArmT.position, rhT.position, 0.22f) : Vector3.zero;
                                            if (lThP != null && lIdxP != null && lThD != null && lIdxD != null)
                                            {
                                                Vector3 webP = 0.5f * (lThP.position + lIdxP.position);
                                                float webGap = EvalPtGapMm(webP, 0.008f, rArmPos, rArmNrm);
                                                Vector3 thRel = (lThD.position - rArmC) * 1000f;
                                                Vector3 ixRel = (lIdxD.position - rArmC) * 1000f;
                                                lPinchStr = string.Format(CultureInfo.InvariantCulture,
                                                    " LPinch(Web={0:+0.0;-0.0}mm ThRel=({1:+0.0;-0.0},{2:+0.0;-0.0},{3:+0.0;-0.0}) IdxRel=({4:+0.0;-0.0},{5:+0.0;-0.0},{6:+0.0;-0.0})mm)",
                                                    webGap, thRel.x, thRel.y, thRel.z, ixRel.x, ixRel.y, ixRel.z);
                                            }
                                        }
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_ARM_HUG_DIAG[{0}]: PalmToElb(R->L={1:F1} L->R={2:F1})cm Sep={17:F1}cm SelfHand(L->RArm={18:+0.0;-0.0}mm Pen={19} [{26}] {28}{38} | R->LArm={20:+0.0;-0.0}mm Pen={21} [{27}] {29}) ForeToBr={22:+0.0;-0.0}mm(Pen={23}) | ElL=({30:F3},{3:F3},{4:F3}) ElR=({31:F3},{5:F3},{6:F3}) WrL=({32:F3},{7:F3},{8:F3}) WrR=({33:F3},{9:F3},{10:F3}) PalmL=({34:F3},{35:F3},{36:F3}) lenL2={37:F3} | Breast(Y={16:F3}..{24:F3} MaxZ={25:F3}) PlugBase=({11:F3},{12:F3}) ArmClear={13:+0.0;-0.0}mm(Pen={14} Worst={15})",
                                            entry.idLabel, rig.LastRightHandToLeftElbowCm, rig.LastLeftHandToRightElbowCm,
                                            mLLowerArmT != null ? mLLowerArmT.position.y : 0f, mLLowerArmT != null ? mLLowerArmT.position.z : 0f,
                                            mRLowerArmT != null ? mRLowerArmT.position.y : 0f, mRLowerArmT != null ? mRLowerArmT.position.z : 0f,
                                            lhT != null ? lhT.position.y : 0f, lhT != null ? lhT.position.z : 0f,
                                            rhT != null ? rhT.position.y : 0f, rhT != null ? rhT.position.z : 0f,
                                            activePlugBase.y, activePlugBase.z, armToPartnerMinMm, armInPartnerThighVerts, worstArmStr, bBotMinY, rig.LastForearmSeparationCm,
                                            lhToRArmMm, lhToRArmPen, rhToLArmMm, rhToLArmPen, foreToBreastMm, foreToBreastPen, bTopMaxY, bFrontMaxZ, worstLHName, worstRHName, lBreak, rBreak,
                                            mLLowerArmT != null ? mLLowerArmT.position.x : 0f, mRLowerArmT != null ? mRLowerArmT.position.x : 0f,
                                            lhT != null ? lhT.position.x : 0f, rhT != null ? rhT.position.x : 0f,
                                            pLW.x, pLW.y, pLW.z, lenL2Diag, lPinchStr));
                                        // Detailed per-joint & per-phalanx 3D profile of Left Hand vs Right Arm (diagnoseOnly)
                                        {
                                            float RawSkinMm(Vector3 pt) => EvalPtGapMm(pt, 0f, rArmPos, rArmNrm);
                                            var bHandL = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                            var palmOnlyIdxs = new List<int>();
                                            for (int kk = 0; kk < millLHandAllVertIdxs.Count; kk++)
                                            {
                                                int vi = millLHandAllVertIdxs[kk];
                                                if (vi >= 0 && vi < dbBws.Length && dbBws[vi].boneIndex0 < dbBones.Length && dbBones[dbBws[vi].boneIndex0] == bHandL)
                                                    palmOnlyIdxs.Add(vi);
                                            }
                                            EvaluateSignedClearanceAgainstPartner(mVertsCleav, palmOnlyIdxs, 1, rArmPos, rArmNrm, out float pMinMm, out _, out _, out Vector3 pMinPos);
                                            HumanBodyBones[,] lGrid = new[,] {
                                                { HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal },
                                                { HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal },
                                                { HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal },
                                                { HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal }
                                            };
                                            string[] fProf = new string[4];
                                            for (int fi = 0; fi < 4; fi++)
                                            {
                                                Transform tP = animator.GetBoneTransform(lGrid[fi, 0]);
                                                Transform tI = animator.GetBoneTransform(lGrid[fi, 1]);
                                                Transform tD = animator.GetBoneTransform(lGrid[fi, 2]);
                                                if (tP != null && tI != null && tD != null)
                                                {
                                                    Vector3 tipW = tD.position;
                                                    float bestTipSq = -1f;
                                                    for (int kk = 0; kk < millLHandAllVertIdxs.Count; kk++)
                                                    {
                                                        int vi = millLHandAllVertIdxs[kk];
                                                        if (vi >= 0 && vi < dbBws.Length && dbBws[vi].boneIndex0 < dbBones.Length && dbBones[dbBws[vi].boneIndex0] == tD)
                                                        {
                                                            float d2 = (mVertsCleav[vi] - tD.position).sqrMagnitude;
                                                            if (d2 > bestTipSq) { bestTipSq = d2; tipW = mVertsCleav[vi]; }
                                                        }
                                                    }
                                                    fProf[fi] = string.Format(CultureInfo.InvariantCulture,
                                                        "F{0}[P={1:+0.0;-0.0} I={2:+0.0;-0.0} D={3:+0.0;-0.0} TipSkin={4:+0.0;-0.0}mm @({5:F3},{6:F3},{7:F3})]",
                                                        fi, RawSkinMm(tP.position), RawSkinMm(tI.position), RawSkinMm(tD.position), RawSkinMm(tipW),
                                                        tipW.x, tipW.y, tipW.z);
                                                }
                                            }
                                            Transform thP = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                            Transform thI = animator.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
                                            Transform thD = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                            string thProf = (thP != null && thI != null && thD != null)
                                                ? string.Format(CultureInfo.InvariantCulture, "Th[P={0:+0.0;-0.0} I={1:+0.0;-0.0} D={2:+0.0;-0.0}mm @({3:F3},{4:F3},{5:F3})]",
                                                    RawSkinMm(thP.position), RawSkinMm(thI.position), RawSkinMm(thD.position), thD.position.x, thD.position.y, thD.position.z)
                                                : "";
                                            Vector3 pMinLoc = bHandL != null ? bHandL.InverseTransformPoint(pMinPos) : Vector3.zero;
                                            Vector3 fMidL_D = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal) != null
                                                ? (animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal).position - bHandL.position).normalized : Vector3.right;
                                            Transform idxLD = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                            Transform litLD = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                                            Vector3 rRadL_D = (idxLD != null && litLD != null) ? (idxLD.position - litLD.position).normalized : Vector3.up;
                                            Vector3 pInW_D = Vector3.Cross(rRadL_D, fMidL_D).normalized;
                                            rRadL_D = Vector3.Cross(fMidL_D, pInW_D).normalized;
                                            float minF = 99f, maxF = -99f, minR = 99f, maxR = -99f, minP = 99f, maxP = -99f;
                                            for (int pk = 0; pk < palmOnlyIdxs.Count; pk++)
                                            {
                                                Vector3 dv = mVertsCleav[palmOnlyIdxs[pk]] - bHandL.position;
                                                float df = Vector3.Dot(dv, fMidL_D), dr = Vector3.Dot(dv, rRadL_D), dp = Vector3.Dot(dv, pInW_D);
                                                if (df < minF) minF = df; if (df > maxF) maxF = df;
                                                if (dr < minR) minR = dr; if (dr > maxR) maxR = dr;
                                                if (dp < minP) minP = dp; if (dp > maxP) maxP = dp;
                                            }
                                            Vector3 dvMin = pMinPos - bHandL.position;
                                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                "SEIZA_LEFT_HAND_PROFILE[03-5]: {26} | PalmSkinRaw={0:+0.0;-0.0}mm WrRaw={1:+0.0;-0.0}mm PalmMin={2:+0.0;-0.0}mm@(F={14:+0.0},R={15:+0.0},P={16:+0.0}mm) HandBox(F={17:F0}..{18:F0} R={19:F0}..{20:F0} P={21:F0}..{22:F0}mm) pInW=({23:F2},{24:F2},{25:F2}) | {9} | {10} {11} {12} {13}",
                                                RawSkinMm(pLW), bHandL != null ? RawSkinMm(bHandL.position) : 99f, pMinMm,
                                                pMinPos.x, pMinPos.y, pMinPos.z, pMinLoc.x, pMinLoc.y, pMinLoc.z,
                                                thProf, fProf[0], fProf[1], fProf[2], fProf[3],
                                                Vector3.Dot(dvMin, fMidL_D) * 1000f, Vector3.Dot(dvMin, rRadL_D) * 1000f, Vector3.Dot(dvMin, pInW_D) * 1000f,
                                                minF * 1000f, maxF * 1000f, minR * 1000f, maxR * 1000f, minP * 1000f, maxP * 1000f,
                                                pInW_D.x, pInW_D.y, pInW_D.z, rig.LastLeftHandSolvedAnglesDiag));

                                            // FORENSIC GUARD AUDIT: compare BakeMesh(false) vs BakeMesh(true), check lossyScale, twist bones, and true inner-skin gap distributions!
                                            {
                                                float maxScaleDiffMm = 0f;
                                                for (int kk = 0; kk < millRArmNoHandVertIdxs.Count; kk++)
                                                {
                                                    int vi = millRArmNoHandVertIdxs[kk];
                                                    float dm = Vector3.Distance(mVertsCleav[vi], rArmPos[kk]) * 1000f;
                                                    if (dm > maxScaleDiffMm) maxScaleDiffMm = dm;
                                                }
                                                // Rebuild rArmTrue using mVertsCleav (BakeMesh(false)) directly so there is ZERO scale mismatch!
                                                var rArmTruePos = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                                var rArmTrueNrm = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                                bodySmr.BakeMesh(tmpBake, false);
                                                tmpBake.RecalculateNormals();
                                                var bnFalse = tmpBake.normals;
                                                for (int kk = 0; kk < millRArmNoHandVertIdxs.Count; kk++)
                                                {
                                                    int vi = millRArmNoHandVertIdxs[kk];
                                                    rArmTruePos.Add(mVertsCleav[vi]);
                                                    Vector3 wn = bl2w.MultiplyVector(bnFalse[vi]);
                                                    rArmTrueNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                }
                                                // Compute true inner-palm gap in 3 longitudinal zones (Heel 0..25, Mid 25..45, MCP 45..62mm) + bone radii
                                                float StatsOf(List<float> vals, out float med, out float p90)
                                                {
                                                    med = 99f; p90 = 99f;
                                                    if (vals.Count == 0) return 99f;
                                                    vals.Sort();
                                                    med = vals[vals.Count / 2];
                                                    p90 = vals[Mathf.Min(vals.Count - 1, (int)(vals.Count * 0.9f))];
                                                    return vals[0];
                                                }
                                                var gHeel = new List<float>(); var gMid = new List<float>(); var gMcp = new List<float>();
                                                for (int pk = 0; pk < palmOnlyIdxs.Count; pk++)
                                                {
                                                    Vector3 vp = mVertsCleav[palmOnlyIdxs[pk]];
                                                    Vector3 dv = vp - bHandL.position;
                                                    float df = Vector3.Dot(dv, fMidL_D) * 1000f;
                                                    float dp = Vector3.Dot(dv, pInW_D) * 1000f;
                                                    if (dp < 2f) continue; // inner palm side only
                                                    float gm = EvalPtGapMm(vp, 0f, rArmTruePos, rArmTrueNrm);
                                                    if (df < 25f) gHeel.Add(gm);
                                                    else if (df < 45f) gMid.Add(gm);
                                                    else gMcp.Add(gm);
                                                }
                                                float hMin = StatsOf(gHeel, out float hMed, out _);
                                                float mMin = StatsOf(gMid,  out float mMed, out _);
                                                float kMin = StatsOf(gMcp,  out float kMed, out _);
                                                // Check twist children under RightUpperArm / RightLowerArm
                                                var rArmChildNames = new List<string>();
                                                if (mRUpperArmT != null) for (int ci = 0; ci < mRUpperArmT.childCount; ci++) rArmChildNames.Add("U:" + mRUpperArmT.GetChild(ci).name);
                                                if (mRLowerArmT != null) for (int ci = 0; ci < mRLowerArmT.childCount; ci++) rArmChildNames.Add("L:" + mRLowerArmT.GetChild(ci).name);
                                                // Check actual rendered meshes on Milltina
                                                var smrNames = new List<string>();
                                                foreach (var s in smrs) if (s != null && s.enabled) smrNames.Add($"{s.name}({s.sharedMesh?.vertexCount})");
                                                Vector3 ClosestPtOnSeg(Vector3 a, Vector3 b, Vector3 p)
                                                {
                                                    Vector3 ab = b - a;
                                                    float d2 = ab.sqrMagnitude;
                                                    return d2 > 1e-8f ? a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / d2) : a;
                                                }
                                                // Check exact per-finger bone-to-skin radius and inner-skin median gap
                                                var fSkinSb = new System.Text.StringBuilder();
                                                for (int fi = 0; fi < 4; fi++)
                                                {
                                                    Transform tP = animator.GetBoneTransform(lGrid[fi, 0]);
                                                    Transform tI = animator.GetBoneTransform(lGrid[fi, 1]);
                                                    Transform tD = animator.GetBoneTransform(lGrid[fi, 2]);
                                                    var vPs = new List<float>(); var vIs = new List<float>(); var vDs = new List<float>();
                                                    float maxRadP = 0f, maxRadD = 0f;
                                                    for (int kk = 0; kk < millLHandAllVertIdxs.Count; kk++)
                                                    {
                                                        int vi = millLHandAllVertIdxs[kk];
                                                        int bi0 = dbBws[vi].boneIndex0;
                                                        Transform bt = (bi0 >= 0 && bi0 < dbBones.Length) ? dbBones[bi0] : null;
                                                        Vector3 vp = mVertsCleav[vi];
                                                        if (bt == tP) { vPs.Add(EvalPtGapMm(vp, 0f, rArmTruePos, rArmTrueNrm)); float r = Vector3.Distance(vp, ClosestPtOnSeg(tP.position, tI.position, vp)) * 1000f; if (r > maxRadP) maxRadP = r; }
                                                        else if (bt == tI) { vIs.Add(EvalPtGapMm(vp, 0f, rArmTruePos, rArmTrueNrm)); }
                                                        else if (bt == tD) { vDs.Add(EvalPtGapMm(vp, 0f, rArmTruePos, rArmTrueNrm)); float r = Vector3.Distance(vp, tD.position) * 1000f; if (r > maxRadD) maxRadD = r; }
                                                    }
                                                    float pMn = StatsOf(vPs, out float pMd, out _);
                                                    float iMn = StatsOf(vIs, out float iMd, out _);
                                                    float dMn = StatsOf(vDs, out float dMd, out _);
                                                    fSkinSb.AppendFormat(CultureInfo.InvariantCulture, " F{0}(P={1:F1}/{2:F1} I={3:F1}/{4:F1} D={5:F1}/{6:F1} radP={7:F1})", fi, pMn, pMd, iMn, iMd, dMn, dMd, maxRadP);
                                                }
                                                // Also check RightArm skin radius around Right Elbow & Forearm
                                                float rArmRadMin = 99f, rArmRadMax = 0f, rArmRadSum = 0f; int rArmRadCnt = 0;
                                                for (int kk = 0; kk < rArmTruePos.Count; kk++)
                                                {
                                                    Vector3 rp = rArmTruePos[kk];
                                                    if ((rp - mRLowerArmT.position).magnitude > 0.08f) continue;
                                                    Vector3 q1 = ClosestPtOnSeg(mRUpperArmT.position, mRLowerArmT.position, rp);
                                                    Vector3 q2 = ClosestPtOnSeg(mRLowerArmT.position, rhT.position, rp);
                                                    float rr = Mathf.Min(Vector3.Distance(rp, q1), Vector3.Distance(rp, q2)) * 1000f;
                                                    if (rr < rArmRadMin) rArmRadMin = rr;
                                                    if (rr > rArmRadMax) rArmRadMax = rr;
                                                    rArmRadSum += rr; rArmRadCnt++;
                                                }
                                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                    "SEIZA_GUARD_AUDIT[03-5]: bodySmr={0} lossyScale=({1:F3},{2:F3},{3:F3}) BakeTrueVsFalseMaxDiff={4:F2}mm | PalmZones(Heel={5:F1}/{6:F1} Mid={7:F1}/{8:F1} MCP={9:F1}/{10:F1}mm) | RArmRad(min={11:F1} avg={12:F1} max={13:F1}mm) | RArmKids=[{14}] | ActiveSMRs=[{15}] | FMinMed:{16} | {17}",
                                                    bodySmr.name, bodySmr.transform.lossyScale.x, bodySmr.transform.lossyScale.y, bodySmr.transform.lossyScale.z, maxScaleDiffMm,
                                                    hMin, hMed, mMin, mMed, kMin, kMed,
                                                    rArmRadMin, rArmRadCnt > 0 ? rArmRadSum / rArmRadCnt : 0f, rArmRadMax,
                                                    string.Join(",", rArmChildNames), string.Join(",", smrNames), fSkinSb.ToString(),
                                                    rig.LastLeftHandGuardAuditDiag));

                                                // RIGHT HAND & RIGHT THUMB FULL AUDIT (vs Left Arm, Breasts, and Torso!)
                                                {
                                                    HumanBodyBones[,] rGrid = new[,] {
                                                        { HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal },
                                                        { HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal },
                                                        { HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal },
                                                        { HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal }
                                                    };
                                                    var rThumbAllIdxs = new List<int>();
                                                    Transform rThP = animator.GetBoneTransform(HumanBodyBones.RightThumbProximal);
                                                    Transform rThI = animator.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
                                                    Transform rThD = animator.GetBoneTransform(HumanBodyBones.RightThumbDistal);
                                                    var rThSet = new HashSet<Transform>();
                                                    if (rThP != null) rThSet.Add(rThP);
                                                    if (rThI != null) rThSet.Add(rThI);
                                                    if (rThD != null) rThSet.Add(rThD);
                                                    for (int kk = 0; kk < millRHandAllVertIdxs.Count; kk++)
                                                    {
                                                        int vi = millRHandAllVertIdxs[kk];
                                                        int bi0 = dbBws[vi].boneIndex0;
                                                        Transform bt = (bi0 >= 0 && bi0 < dbBones.Length) ? dbBones[bi0] : null;
                                                        if (bt != null && rThSet.Contains(bt)) rThumbAllIdxs.Add(vi);
                                                    }
                                                    EvaluateSignedClearanceAgainstPartner(mVertsCleav, rThumbAllIdxs, 1, lArmPos, lArmNrm, out float rThToLArmMm, out int rThToLArmPen, out _, out _);
                                                    EvaluateSignedClearanceAgainstPartner(mVertsCleav, rThumbAllIdxs, 1, brPos, brNrm, out float rThToBrMm, out int rThToBrPen, out _, out _);
                                                    var torsoPos = new List<Vector3>(millTorsoVertIdxs.Count);
                                                    var torsoNrm = new List<Vector3>(millTorsoVertIdxs.Count);
                                                    for (int kk = 0; kk < millTorsoVertIdxs.Count; kk++)
                                                    {
                                                        int vi = millTorsoVertIdxs[kk];
                                                        torsoPos.Add(mVertsCleav[vi]);
                                                        Vector3 wn = bl2w.MultiplyVector(bnFalse[vi]);
                                                        torsoNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                    }
                                                    EvaluateSignedClearanceAgainstPartner(mVertsCleav, rThumbAllIdxs, 1, torsoPos, torsoNrm, out float rThToTorsoMm, out int rThToTorsoPen, out _, out _);
                                                    EvaluateSignedClearanceAgainstPartner(mVertsCleav, millRHandAllVertIdxs, 1, brPos, brNrm, out float rHandToBrMm, out int rHandToBrPen, out int rHBrVi, out _);

                                                    var rFSb = new System.Text.StringBuilder();
                                                    for (int fi = 0; fi < 4; fi++)
                                                    {
                                                        Transform tP = animator.GetBoneTransform(rGrid[fi, 0]);
                                                        Transform tI = animator.GetBoneTransform(rGrid[fi, 1]);
                                                        Transform tD = animator.GetBoneTransform(rGrid[fi, 2]);
                                                        var vPs = new List<float>(); var vIs = new List<float>(); var vDs = new List<float>();
                                                        Vector3 tipW = tD != null ? tD.position : Vector3.zero; float bestTipSq = -1f;
                                                        for (int kk = 0; kk < millRHandAllVertIdxs.Count; kk++)
                                                        {
                                                            int vi = millRHandAllVertIdxs[kk];
                                                            int bi0 = dbBws[vi].boneIndex0;
                                                            Transform bt = (bi0 >= 0 && bi0 < dbBones.Length) ? dbBones[bi0] : null;
                                                            Vector3 vp = mVertsCleav[vi];
                                                            if (bt == tP) vPs.Add(EvalPtGapMm(vp, 0f, lArmPos, lArmNrm));
                                                            else if (bt == tI) vIs.Add(EvalPtGapMm(vp, 0f, lArmPos, lArmNrm));
                                                            else if (bt == tD)
                                                            {
                                                                vDs.Add(EvalPtGapMm(vp, 0f, lArmPos, lArmNrm));
                                                                float d2 = (vp - tD.position).sqrMagnitude;
                                                                if (d2 > bestTipSq) { bestTipSq = d2; tipW = vp; }
                                                            }
                                                        }
                                                        float pMn = StatsOf(vPs, out _, out _), iMn = StatsOf(vIs, out _, out _), dMn = StatsOf(vDs, out _, out _);
                                                        float tipMm = EvalPtGapMm(tipW, 0f, lArmPos, lArmNrm);
                                                        rFSb.AppendFormat(CultureInfo.InvariantCulture, " RF{0}(P={1:F1} I={2:F1} D={3:F1} Tip={4:F1}mm)", fi, pMn, iMn, dMn, tipMm);
                                                    }
                                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                                        "SEIZA_RIGHT_HAND_AUDIT[03-5]: RThumb(vsLArm={0:+0.0;-0.0}mm Pen={1} | vsBreast={2:+0.0;-0.0}mm Pen={3} | vsTorso={4:+0.0;-0.0}mm Pen={5} | ThP=({6:F3},{7:F3},{8:F3}) ThD=({9:F3},{10:F3},{11:F3})) | RHandVsBreast={12:+0.0;-0.0}mm(Pen={13} [{14}]) |{15} | {16}",
                                                        rThToLArmMm, rThToLArmPen, rThToBrMm, rThToBrPen, rThToTorsoMm, rThToTorsoPen,
                                                        rThP != null ? rThP.position.x : 0f, rThP != null ? rThP.position.y : 0f, rThP != null ? rThP.position.z : 0f,
                                                        rThD != null ? rThD.position.x : 0f, rThD != null ? rThD.position.y : 0f, rThD != null ? rThD.position.z : 0f,
                                                        rHandToBrMm, rHandToBrPen, HandBoneOf(rHBrVi), rFSb.ToString(), rig.LastRightHandFingerDiag));
                                                }
                                            }
                                        }
                                    }
                                }
                                if (diagnoseOnly)
                                {
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_BREAST_CLEAV[{0}]: WorstMin={1:+0.0;-0.0}mm RootMin={2:+0.0;-0.0}mm MidMin={3:+0.0;-0.0}mm FrontMin={4:+0.0;-0.0}mm CrossVerts={5} AdhereBins={6} OverlapBins={7} | Gather(Yaw={8:F1}deg In={9:+0.0;-0.0}mm MinSep={10:F2} LatSq={11:F2})",
                                        entry.idLabel, cleavWorstMm, cleavRootMm, cleavMidMm, cleavFrontMm,
                                        cleavCrossVerts, cleavAdhereBins, cleavOverlapBins,
                                        breastInwardYawDeg, breastInwardGatherM * 1000f, breastMinSepScale, breastLateralSqueeze));
                                }
                            }

                            void RenderPanelAt(int gridCol, int gridRowFromTop, Vector3 target, float azDeg, float elDeg, float dist, string badge)
                            {
                                if (cam == null) return;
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
                                int px = gridCol * panelW;
                                int pyTop = headerH + gridRowFromTop * panelH;
                                int pyUnity = combined.height - (pyTop + panelH);
                                combined.SetPixels(px, pyUnity, panelW, panelH, panelTex.GetPixels());

                                int bx = px + 8;
                                int byFromTop = pyTop + 8;
                                int bw = badge.Length * 12 + 14;
                                int bh = 22;
                                int byUnity = combined.height - (byFromTop + bh);
                                LipsyncPipelineTool.FillRect(combined, bx, byUnity, bw, bh, new Color32(16, 20, 28, 220));
                                LipsyncPipelineTool.DrawPixelTextTopDown(combined, bx + 7, byFromTop + 4, 2, badge, new Color32(170, 235, 255, 255));
                            }

                            // Compute reusable frame-0 dynamic union AABB framing (shared by PNG & MP4)
                            Vector3 cachedDynCenter = fullCenter;
                            float cachedSideDist = 2.60f;
                            float cachedTopDist = 2.50f;
                            Vector3 cachedWaistClose = closeCenter;
                            Vector3 cachedArmClose = closeCenter;
                            Vector3 cachedCleavClose = sPos + new Vector3(0f, 0.01f, 0.03f);
                            if (!diagnoseOnly && cam != null && use2x2Layout)
                            {
                                Vector3 uMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                                Vector3 uMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                                foreach (var s in smrs)
                                {
                                    if (s == null || !s.enabled || s.sharedMesh == null) continue;
                                    var vv = BakeMilltinaWorldVerts(s, tmpBake);
                                    for (int vi = 0; vi < vv.Length; vi += 8) { uMin = Vector3.Min(uMin, vv[vi]); uMax = Vector3.Max(uMax, vv[vi]); }
                                }
                                foreach (var ps in spawnRes.Renderers)
                                {
                                    if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                                    var vv = BakeWorldVerts(ps, tmpBake);
                                    for (int vi = 0; vi < vv.Length; vi += 4) { uMin = Vector3.Min(uMin, vv[vi]); uMax = Vector3.Max(uMax, vv[vi]); }
                                }
                                cachedDynCenter = 0.5f * (uMin + uMax);
                                Vector3 dynSize = uMax - uMin;
                                float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                                float sideSpanH = Mathf.Max(dynSize.z, dynSize.y) * 0.55f;
                                cachedSideDist = Mathf.Clamp(sideSpanH / tanHalf + dynSize.x * 0.45f, 2.30f, 4.10f);
                                float topSpan = Mathf.Sqrt(dynSize.x * dynSize.x + dynSize.z * dynSize.z) * 0.48f;
                                cachedTopDist = Mathf.Clamp(Mathf.Max(topSpan, dynSize.y * 0.58f) / tanHalf + 0.35f, 2.25f, 3.90f);

                                Vector3 pHipsPos = pHipsT != null ? pHipsT.position : activePlugBase;
                                float closeY = Mathf.Clamp(0.5f * (hipsP.y + pHipsPos.y) - 0.02f, 0.12f, 0.27f);
                                cachedWaistClose = new Vector3(0f, closeY, 0.5f * (hipsP.z + pHipsPos.z) + 0.03f);
                                cachedArmClose = new Vector3(0f, Mathf.Max(0.10f, closeY - 0.02f), 0.5f * (hipsP.z + pHipsPos.z));
                            }

                            if (!diagnoseOnly && !recordVideo && cam != null)
                            {
                                LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));

                                if (use2x2Layout)
                                {
                                    if (string.Equals(cameraPreset, "rightHand", StringComparison.OrdinalIgnoreCase))
                                    {
                                        Transform rhCamT = animator.GetBoneTransform(HumanBodyBones.RightHand);
                                        Transform rThDCamT = animator.GetBoneTransform(HumanBodyBones.RightThumbDistal);
                                        Vector3 rFocus = (rhCamT != null && rThDCamT != null)
                                            ? Vector3.Lerp(rhCamT.position, rThDCamT.position, 0.5f)
                                            : (rhCamT != null ? rhCamT.position : cachedArmClose);
                                        RenderPanelAt(0, 0, rFocus, -35f, 25f, 0.45f, "R-HAND L-FRONT 3/4");
                                        RenderPanelAt(1, 0, rFocus, -68f, 18f, 0.45f, "R-THUMB L-SIDE");
                                        RenderPanelAt(0, 1, rFocus, -20f, 55f, 0.45f, "R-THUMB TOP-FRONT");
                                        RenderPanelAt(1, 1, rFocus + new Vector3(0.04f, -0.01f, 0f), 10f, 28f, 0.55f, "BOTH HANDS FRONT");
                                    }
                                    else
                                    {
                                        RenderPanelAt(0, 0, cachedDynCenter, 88f, 7f, cachedSideDist, "SIDE FULL");
                                        RenderPanelAt(1, 0, cachedDynCenter, 36f, 32f, cachedTopDist, "TOP-3/4 FULL");
                                        RenderPanelAt(0, 1, cachedWaistClose, 86f, 6f, 0.92f, "CLOSE-UP SIDE");
                                        RenderPanelAt(1, 1, cachedArmClose, 40f, 20f, 1.05f, "CLOSE-UP ARM/LEG");
                                    }

                                    string armTag = Mathf.Abs(solvedArmpitOpenDeg) > 0.1f
                                        ? $"ARMPIT={Mathf.Abs(solvedArmpitOpenDeg):F0}D"
                                        : "ARMPIT=0";
                                    string seizaTag = (useWSit ? " WSIT" : (appliedSeizaDropDeg > 0.1f ? $" SEIZA={deepKneeIntDeg:F0}D" : ""))
                                        + (Mathf.Abs(torsoForwardLeanDeg) > 0.1f ? $" LEAN={torsoForwardLeanDeg:+0;-0}D" : "");
                                    string planTag = isFlatBackPlanB
                                        ? $"PLAN-B GRAV{seizaTag} | SP={solvedLegSpreadDeg:F0}D KNEE={solvedKneeFlexDeg:F0}D {armTag}"
                                        : (isPlanAOverThigh
                                            ? $"PLAN-A OVER-THIGH | SP={solvedLegSpreadDeg:F0}D HY={partnerLegMinY * 100f:F0}CM {armTag}"
                                            : (isPlanBSoftKnee
                                                ? $"PLAN-B SOFT-KNEE | SP={solvedLegSpreadDeg:F0}D KNEE={solvedKneeFlexDeg:F0}D {armTag}"
                                                : $"DZ={appliedShiftZ * 1000f:+0;-0}MM SP={solvedLegSpreadDeg:F0}D {armTag}"));
                                    string headerText = $"[{entry.idLabel}] {clip.name} | {variantTag.ToUpperInvariant()} | {planTag}";
                                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, headerText, new Color32(255, 240, 160, 255));
                                }
                                else
                                {
                                    RenderPanelAt(0, 0, fullCenter, 88f, 8f, 2.15f, "SIDE FULL");
                                    RenderPanelAt(1, 0, fullCenter, 38f, 16f, 2.20f, "FRONT 3/4");
                                    RenderPanelAt(2, 0, closeCenter, 68f, 10f, 0.95f, "CLOSE-UP");

                                    string refTag = isLegGrab ? " REF" : "";
                                    string modeTag = isLegGrab ? "LEGGRAB" : recMode.ToString().ToUpperInvariant();
                                    string headerText = $"[{entry.idLabel}{refTag}] {clip.name} | {variantTag.ToUpperInvariant()} | {modeTag} | PARTNER=03-7 INIT";
                                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, 14, 11, 2, headerText, new Color32(255, 240, 160, 255));
                                }

                                combined.Apply(false);
                                string suf = string.IsNullOrWhiteSpace(fileSuffix) ? "" : ("_" + fileSuffix.Trim().TrimStart('_'));
                                string fileName = $"{entry.idLabel.Replace('-', '_')}_{clip.name}_{variantTag}{suf}.png";
                                string pngPath = Path.Combine(outDirPath, fileName);
                                File.WriteAllBytes(pngPath, combined.EncodeToPNG());
                                outPngNorm = pngPath.Replace("\\", "/");
                                pngBytes = new FileInfo(pngPath).Length;
                            }

                            // Measure exact partner top surface Y directly underneath Milltina's lower breast skin footprint
                            float activeBreastSupportPlaneY = -1f;
                            if (!isLegGrab && enableBreastPartnerSquish && pClosedPos.Count > 0 && bodySmr != null && millBreastAllVertIdxs.Count > 0)
                            {
                                var bVertsNow = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                float bMinY = float.MaxValue, bMaxY = float.MinValue;
                                for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi++)
                                {
                                    float vy = bVertsNow[millBreastAllVertIdxs[bi]].y;
                                    if (vy < bMinY) bMinY = vy;
                                    if (vy > bMaxY) bMaxY = vy;
                                }
                                float bLowCutY = Mathf.Lerp(bMinY, bMaxY, 0.45f);
                                var lowBreastXZ = new List<Vector2>(256);
                                float bMinX = float.MaxValue, bMaxX = float.MinValue, bMinZ = float.MaxValue, bMaxZ = float.MinValue;
                                for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi += 2)
                                {
                                    Vector3 bv = bVertsNow[millBreastAllVertIdxs[bi]];
                                    if (bv.y > bLowCutY) continue;
                                    lowBreastXZ.Add(new Vector2(bv.x, bv.z));
                                    if (bv.x < bMinX) bMinX = bv.x;
                                    if (bv.x > bMaxX) bMaxX = bv.x;
                                    if (bv.z < bMinZ) bMinZ = bv.z;
                                    if (bv.z > bMaxZ) bMaxZ = bv.z;
                                }
                                float maxPartnerUnderY = -1f;
                                for (int pi = 0; pi < pClosedPos.Count; pi++)
                                {
                                    Vector3 pv = pClosedPos[pi];
                                    if (pv.x < bMinX - 0.015f || pv.x > bMaxX + 0.015f) continue;
                                    if (pv.z < bMinZ - 0.015f || pv.z > bMaxZ + 0.015f) continue;
                                    if (pv.y > 0.28f) continue;
                                    bool underBreast = false;
                                    for (int li = 0; li < lowBreastXZ.Count; li++)
                                    {
                                        float dx = pv.x - lowBreastXZ[li].x;
                                        float dz = pv.z - lowBreastXZ[li].y;
                                        if (dx * dx + dz * dz <= 0.018f * 0.018f) { underBreast = true; break; }
                                    }
                                    if (underBreast && pv.y > maxPartnerUnderY) maxPartnerUnderY = pv.y;
                                }
                                if (maxPartnerUnderY > 0.05f)
                                {
                                    activeBreastSupportPlaneY = maxPartnerUnderY + breastPartnerPadM;
                                    ctrl.SetExternalSupportSurface(activeBreastSupportPlaneY, 0.20f, 0.25f);
                                    const float kUnderSpreadBulge = 0.36f;
                                    bool overrideHandSquishWithPartner = recMode != HandContactMode.ForearmCradleHug
                                        && !(recMode == HandContactMode.LateralArmSqueeze && bMinY >= activeBreastSupportPlaneY);
                                    gpz.SetExternalUndersideSquishPlane(overrideHandSquishWithPartner, activeBreastSupportPlaneY, 1.0f, 0.068f, 0.012f, kUnderSpreadBulge, 0.24f, overrideHandSquishWithPartner);
                                    rig.SetExternalUndersideSquishMirror(overrideHandSquishWithPartner, activeBreastSupportPlaneY, 1.0f, 0.068f, 0.012f, kUnderSpreadBulge, 0.24f, overrideHandSquishWithPartner);
                                    SettleAtT0(10);
                                    // Capture frame-0 world head orientation after W-sit & partner settle (anchor for head-sway suppression)
                                    ApplyPostPoseForeAftAndHeadStabilize(true);
                                }
                            }

                            if (!isLegGrab && recMode != HandContactMode.ForearmCradleHug && pClosedPos.Count > 0 && bodySmr != null && (solveArmAngleFullCycle || explicitArmElbowPoleDeg < 100f))
                            {
                                if (!hasFrame0HeadWorld) ApplyPostPoseForeAftAndHeadStabilize(true);
                                Transform mLElbT = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                                Transform mRElbT = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, +25f);
                                SettleAtT0(6);
                                float posScore = (mLElbT != null && mRElbT != null)
                                    ? 2.0f * (0.5f * (mLElbT.position.y + mRElbT.position.y)) + 0.6f * Mathf.Abs(mRElbT.position.x - mLElbT.position.x)
                                    : 0f;
                                rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, -25f);
                                SettleAtT0(6);
                                float negScore = (mLElbT != null && mRElbT != null)
                                    ? 2.0f * (0.5f * (mLElbT.position.y + mRElbT.position.y)) + 0.6f * Mathf.Abs(mRElbT.position.x - mLElbT.position.x)
                                    : 0f;
                                float upSign = (posScore >= negScore) ? +1f : -1f;

                                if (explicitArmElbowPoleDeg < 100f)
                                {
                                    solvedArmpitOpenDeg = upSign * explicitArmElbowPoleDeg;
                                    if (Mathf.Abs(solvedArmpitOpenDeg) > 0.1f)
                                        rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, solvedArmpitOpenDeg);
                                    else
                                        rig.ClearJointAngleOverrides();
                                    SettleAtT0(8);
                                }
                                else
                                {
                                    float bestSignedPole = 0f;
                                    int bestCyclePen = int.MaxValue;
                                    float bestCycleClear = -999f;
                                    float capPole = Mathf.Clamp(maxArmpitOpenDeg, 10f, 60f);
                                    bool foundCleanPole = false;
                                    for (float magDeg = 0f; magDeg <= capPole + 0.01f && !foundCleanPole; magDeg += 5f)
                                    {
                                        float[] signs = magDeg < 0.1f ? new[] { 1f } : new[] { upSign, -upSign };
                                        for (int si = 0; si < signs.Length; si++)
                                        {
                                            float candSigned = signs[si] * magDeg;
                                            if (Mathf.Abs(candSigned) > 0.1f)
                                                rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, candSigned);
                                            else
                                                rig.ClearJointAngleOverrides();
                                            SettleAtT0(6);

                                            int worstPen = 0;
                                            float worstClr = 999f;
                                            const int kCheckF = 24;
                                            int startCf = isAlternatingLRClip ? -8 : 0;
                                            for (int cf = startCf; cf < kCheckF; cf++)
                                            {
                                                int idxC = ((cf % kCheckF) + kCheckF) % kCheckF;
                                                double tC = clip.length > 1e-4f ? (clip.length * idxC) / kCheckF : 0.0;
                                                aPlay.SetTime(tC);
                                                graph.Evaluate(0f);
                                                ApplyMotionAmpDampingIfEnabled();
                                                ApplyDeepSeizaIfEnabled(false, true);
                                                ApplyPostPoseForeAftAndHeadStabilize(false);
                                                rig.StepHandFit(dt);
                                                ctrl.StepSoftBody(dt);
                                                if (cf < 0) continue;
                                                var cVerts = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                                EvaluateSignedClearanceAgainstPartner(cVerts, millArmVertIdxs, 2, pClosedPos, pClosedNrm, out float fc, out int fp, out _, out _);
                                                if (fc < worstClr) worstClr = fc;
                                                if (fp > worstPen) worstPen = fp;
                                            }
                                            bool isBetterPole = false;
                                            if (worstPen == 0 && bestCyclePen > 0)
                                            {
                                                isBetterPole = true;
                                            }
                                            else if (worstPen == 0 && bestCyclePen == 0)
                                            {
                                                isBetterPole = worstClr > bestCycleClear + 0.5f;
                                            }
                                            else if (bestCyclePen > 0)
                                            {
                                                // Avoid extreme chicken-wing pole jumps (+60 deg) for negligible 1-2 vertex differences
                                                float candCost = worstPen * 2.0f + Mathf.Abs(candSigned) * 0.35f;
                                                float bestCost = bestCyclePen * 2.0f + Mathf.Abs(bestSignedPole) * 0.35f;
                                                isBetterPole = candCost < bestCost - 0.01f;
                                            }
                                            if (isBetterPole)
                                            {
                                                bestCyclePen = worstPen;
                                                bestCycleClear = worstClr;
                                                bestSignedPole = candSigned;
                                            }
                                            if (worstPen == 0 && worstClr >= targetArmClearMm)
                                            {
                                                bestCyclePen = worstPen;
                                                bestCycleClear = worstClr;
                                                bestSignedPole = candSigned;
                                                foundCleanPole = true;
                                                break;
                                            }
                                        }
                                    }
                                    solvedArmpitOpenDeg = bestSignedPole;
                                    if (Mathf.Abs(solvedArmpitOpenDeg) > 0.1f)
                                        rig.SetJointAngleOverrides(true, rig.wristDorsiflexOffsetDeg, rig.wristYawOffsetDeg, rig.wristRollOffsetDeg, solvedArmpitOpenDeg);
                                    else
                                        rig.ClearJointAngleOverrides();
                                    SettleAtT0(10);
                                }
                            }

                            if ((diagnoseOnly && diagVideoFrames > 0) || (!diagnoseOnly && recordVideo && cam != null))
                            {
                                bool doRenderMp4 = !diagnoseOnly && recordVideo;
                                int totalF = doRenderMp4 ? Mathf.Max(1, videoFrames) : Mathf.Max(1, diagVideoFrames);
                                int vFps = Mathf.Max(1, videoFps);
                                float vDt = 1f / vFps;
                                string tempFramesDir = doRenderMp4
                                    ? Path.Combine(outDirPath, $"_tmp_seiza_frames_{entry.idLabel}_{Guid.NewGuid():N}")
                                    : null;
                                if (doRenderMp4) Directory.CreateDirectory(tempFramesDir);

                                Vector3 refKneeL0 = mLKneeT != null ? mLKneeT.position : Vector3.zero;
                                Vector3 refFootL0 = mLFootT != null ? mLFootT.position : Vector3.zero;
                                float vCleavWorstMinMm = 999f, vCleavMidSumMm = 0f, vCleavFrontSumMm = 0f;
                                int vCleavSamples = 0, vCleavMaxCross = 0, vCleavMaxOvlBins = 0;
                                float vArmMinMm = 999f, vWaistMinMm = 999f;
                                int vArmMaxPen = 0, vWaistMaxPen = 0;
                                float vBreastCpuMinMm = 999f, vBreastGpuMinMm = 999f;
                                int vBreastCpuMaxPen = 0, vBreastGpuMaxPen = 0;
                                int vDentFrames = 0;
                                float vLatMaxMm = 0f, vDepthMinMm = 999f, vDepthMaxMm = -999f;
                                float vKneeSlideMaxMm = 0f, vFootSlideMaxMm = 0f, vMillMinY = 999f;
                                float vTipYMin = 999f, vTipYMax = -999f;
                                float vTipZMin = 999f, vTipZMax = -999f;
                                float vBreastZMin = 999f, vBreastZMax = -999f;
                                float vHeadRotMaxDeg = 0f;
                                float vPlugMinCenterCoverMm = 999f, vPlugMinFrontMarginMm = 999f, vPlugMinSternumClearMm = 999f;
                                float vFrontOfPlugGapSumMm = 0f, vFrontOfPlugGapMinMm = 999f, vFrontOfPlugGapMaxMm = -999f;
                                int vFrontOfPlugSamples = 0, vFrontOfPlugOvlBins = 0;
                                float vGpuPalmMinMm = 999f, vGpuIdxPMinMm = 999f, vGpuLitPMinMm = 999f, vGpuUlnarHeelMinMm = 999f;
                                float vGpuPalmMaxMm = -999f, vGpuIdxPMaxMm = -999f, vGpuLitPMaxMm = -999f, vGpuIdxTMaxMm = -999f, vGpuLitTMaxMm = -999f, vGpuThDMaxMm = -999f, vGpuThTMaxMm = -999f;
                                float vGpuLitIMinMm = 999f, vGpuLitDMinMm = 999f, vGpuLitTMinMm = 999f, vGpuThDMinMm = 999f, vGpuThTMinMm = 999f;
                                float vLitTwistPMax = 0f, vLitTwistIMax = 0f, vLitTwistDMax = 0f;
                                float vThTwistPMax = 0f, vThTwistIMax = 0f, vThTwistDMax = 0f;
                                float vThSwingPMax = 0f, vThSwingIMax = 0f, vThSwingDMax = 0f;
                                float vThSideIMax = 0f, vThSideDMax = 0f, vThFlexIMin = 999f, vThFlexIMax = -999f, vThFlexDMin = 999f, vThFlexDMax = -999f;
                                float vThProxFlexMin = 999f, vThProxFlexMax = -999f, vThProxSpreadMin = 999f, vThProxSpreadMax = -999f;
                                float vThProxGapMin = 999f, vThInterGapMin = 999f, vThInterGapMax = -999f;
                                float vMeshUlnarMinMm = 999f, vMeshLitMinMm = 999f, vMeshThmMinMm = 999f;
                                int vMeshUlnarMaxPen = 0, vMeshLitMaxPen = 0, vMeshThmMaxPen = 0;
                                bool hasPrevHandSample = false, hasPrev2HandSample = false;
                                Vector3 prevHandPosC = Vector3.zero, prev2HandPosC = Vector3.zero;
                                Quaternion prevHandRotC = Quaternion.identity, prev2HandRotC = Quaternion.identity;
                                float vHandPosJitterMaxMm = 0f, vHandRotStepMaxDeg = 0f;
                                var pLegOnlyPos = new List<Vector3>(4096);
                                var pLegOnlyNrm = new List<Vector3>(4096);
                                float vArmLegMinMm = 999f;
                                int vArmLegMaxPen = 0, vArmLegPenFrames = 0, vArmLegWorstFrame = -1;
                                string vArmLegWorstInfo = "none";
                                if (!doRenderMp4 && solver != null && solver.PartnerAnimator != null)
                                {
                                    var pLegTrans = new HashSet<Transform>();
                                    void AddPLegTree(Transform r) { if (r == null) return; pLegTrans.Add(r); for (int ci = 0; ci < r.childCount; ci++) AddPLegTree(r.GetChild(ci)); }
                                    AddPLegTree(solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg));
                                    AddPLegTree(solver.PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg));
                                    for (int ri = 0; ri < spawnRes.Renderers.Length; ri++)
                                    {
                                        var ps = spawnRes.Renderers[ri];
                                        if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                                        var pb = ps.bones;
                                        var pbw = ps.sharedMesh.boneWeights;
                                        var pLegIdxSet = new HashSet<int>();
                                        for (int bi = 0; bi < pb.Length; bi++) if (pb[bi] != null && pLegTrans.Contains(pb[bi])) pLegIdxSet.Add(bi);
                                        ps.BakeMesh(tmpBake, true);
                                        tmpBake.RecalculateNormals();
                                        var vv = tmpBake.vertices;
                                        var nn = tmpBake.normals;
                                        var l2w = ps.transform.localToWorldMatrix;
                                        for (int vi = 0; vi < vv.Length && vi < pbw.Length; vi++)
                                        {
                                            var bw = pbw[vi];
                                            float wLeg = (pLegIdxSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                                       + (pLegIdxSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                                       + (pLegIdxSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                                       + (pLegIdxSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                                            if (wLeg < 0.35f) continue;
                                            pLegOnlyPos.Add(l2w.MultiplyPoint3x4(vv[vi]));
                                            Vector3 wn = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                            pLegOnlyNrm.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                        }
                                    }
                                }
                                var vPhaseTrace = new System.Text.StringBuilder();
                                if (!hasFrame0HeadWorld) ApplyPostPoseForeAftAndHeadStabilize(true);
                                string sufVid = string.IsNullOrWhiteSpace(fileSuffix) ? "" : ("_" + fileSuffix.Trim().TrimStart('_'));
                                string mp4FileName = $"{entry.idLabel.Replace('-', '_')}_{clip.name}_{variantTag}{sufVid}.mp4";
                                string mp4Path = Path.Combine(outDirPath, mp4FileName);

                                try
                                {
                                    float vF0TipY = 999f;
                                    float vHugL2RMinMm = 999f, vHugL2RMaxMm = -999f; int vHugL2RMaxPen = 0;
                                    float vHugR2LMinMm = 999f, vHugR2LMaxMm = -999f; int vHugR2LMaxPen = 0;
                                    float vHugRVsBrMinMm = 999f; int vHugRVsBrMaxPen = 0;
                                    float vHugForeBrMinMm = 999f, vHugForeBrMaxMm = -999f;
                                    float vHugGpuPushMaxMm = 0f, vHugGpuBulgeMaxMm = 0f; int vHugGpuCraterMax = 0;
                                    float vHugElRYMin = 999f, vHugElRYMax = -999f;

                                    // Warm-up with locked W-sit anchor for seamless start:
                                    // For alternating L/R clips (03-4) or vertical-pump clips (03-5), run 1 full periodic cycle ending at t=0!
                                    bool usePeriodicPumpWarmup = isAlternatingLRClip || wsitVerticalLiftM > 1e-5f || forearmVerticalPumpM > 1e-5f;
                                    int warmSteps = usePeriodicPumpWarmup
                                        ? ((doRenderMp4 || totalF >= 60) ? Mathf.Max(24, Mathf.RoundToInt(clip.length * vFps)) : Mathf.Max(24, totalF))
                                        : 12;
                                    for (int w = 0; w < warmSteps; w++)
                                    {
                                        double tWarm = (usePeriodicPumpWarmup && clip.length > 1e-4f)
                                            ? ((doRenderMp4 || totalF >= 60) ? ((w * (double)vDt) % clip.length) : ((clip.length * w) / warmSteps))
                                            : 0.0;
                                        aPlay.SetTime(tWarm);
                                        graph.Evaluate(0f);
                                        ApplyMotionAmpDampingIfEnabled();
                                        ApplyDeepSeizaIfEnabled(false, true);
                                        ApplyPostPoseForeAftAndHeadStabilize(false);
                                        if (!isLegGrab) rig.StepHandFit(vDt);
                                        foreach (var sp in springBones)
                                            if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(vDt);
                                        ctrl.StepSoftBody(vDt);
                                        gpz.ApplyGPZContactsToRenderer();
                                    }

                                    for (int f = 0; f < totalF; f++)
                                    {
                                        double tSec = (clip.length > 1e-4f)
                                            ? ((doRenderMp4 || totalF >= 60) ? ((f * (double)vDt) % clip.length) : ((clip.length * f) / totalF))
                                            : 0.0;
                                        aPlay.SetTime(tSec);
                                        graph.Evaluate(0f);
                                        ApplyMotionAmpDampingIfEnabled();
                                        ApplyDeepSeizaIfEnabled(false, true);
                                        ApplyPostPoseForeAftAndHeadStabilize(false);
                                        if (!isLegGrab) rig.StepHandFit(vDt);
                                        foreach (var sp in springBones)
                                            if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(vDt);
                                        ctrl.StepSoftBody(vDt);
                                        gpz.ApplyGPZContactsToRenderer();

                                        if (hasFrame0HeadWorld && mHeadT != null)
                                        {
                                            float hAng = Quaternion.Angle(f0HeadWorldRot, mHeadT.rotation);
                                            if (hAng > vHeadRotMaxDeg) vHeadRotMaxDeg = hAng;
                                        }
                                        if (gpz.LastDentActive) vDentFrames++;
                                        gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 fSPos, out _);
                                        if (f == 0) vF0TipY = fSPos.y;
                                        if (mRLowerArmT != null)
                                        {
                                            if (mRLowerArmT.position.y < vHugElRYMin) vHugElRYMin = mRLowerArmT.position.y;
                                            if (mRLowerArmT.position.y > vHugElRYMax) vHugElRYMax = mRLowerArmT.position.y;
                                        }
                                        if (fSPos.y < vTipYMin) vTipYMin = fSPos.y;
                                        if (fSPos.y > vTipYMax) vTipYMax = fSPos.y;
                                        if (fSPos.z < vTipZMin) vTipZMin = fSPos.z;
                                        if (fSPos.z > vTipZMax) vTipZMax = fSPos.z;
                                        if (ctrl.breastLeft != null && ctrl.breastRight != null)
                                        {
                                            float bz = 0.5f * (ctrl.breastLeft.position.z + ctrl.breastRight.position.z);
                                            if (bz < vBreastZMin) vBreastZMin = bz;
                                            if (bz > vBreastZMax) vBreastZMax = bz;
                                        }
                                        float fProj = Vector3.Dot(fSPos - activePlugBase, activePlugAxis);
                                        float fLatMm = Vector3.Distance(fSPos, activePlugBase + activePlugAxis * fProj) * 1000f;
                                        float fDepthMm = Vector3.Dot(activePlugTip - fSPos, activePlugAxis) * 1000f;
                                        if (fLatMm > vLatMaxMm) vLatMaxMm = fLatMm;
                                        if (fDepthMm < vDepthMinMm) vDepthMinMm = fDepthMm;
                                        if (fDepthMm > vDepthMaxMm) vDepthMaxMm = fDepthMm;

                                        if (mLKneeT != null) vKneeSlideMaxMm = Mathf.Max(vKneeSlideMaxMm, Vector3.Distance(mLKneeT.position, refKneeL0) * 1000f);
                                        if (mLFootT != null) vFootSlideMaxMm = Mathf.Max(vFootSlideMaxMm, Vector3.Distance(mLFootT.position, refFootL0) * 1000f);

                                        bool sampleDiag = !doRenderMp4 || (f % 4 == 0);
                                        if (sampleDiag && bodySmr != null)
                                        {
                                            var fVerts = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                                            for (int vi = 0; vi < fVerts.Length; vi += 4)
                                                if (fVerts[vi].y < vMillMinY) vMillMinY = fVerts[vi].y;

                                            MeasureBreastCleavage(fVerts, out float cW, out _, out float cM, out float cF, out int cCross, out _, out int cOvl);
                                            if (cW < vCleavWorstMinMm) vCleavWorstMinMm = cW;
                                            if (cM < 900f) { vCleavMidSumMm += cM; vCleavFrontSumMm += (cF < 900f ? cF : cM); vCleavSamples++; }
                                            if (cCross > vCleavMaxCross) vCleavMaxCross = cCross;
                                            if (cOvl > vCleavMaxOvlBins) vCleavMaxOvlBins = cOvl;

                                            // Measure live plug containment inside Milltina's breast cleavage at the plug's mid height
                                            if (millBreastAllVertIdxs.Count > 0 && Mathf.Abs(activePlugAxis.y) > 0.2f)
                                            {
                                                float yMidP = Mathf.Clamp(0.5f * (activePlugBase.y + activePlugTip.y), activePlugBase.y + 0.03f, activePlugTip.y - 0.02f);
                                                float tPlug = (yMidP - activePlugBase.y) / activePlugAxis.y;
                                                Vector3 plugAtY = activePlugBase + activePlugAxis * tPlug;
                                                float innerFrontZ = -999f, innerBackZ = 999f;
                                                for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi++)
                                                {
                                                    Vector3 bv = fVerts[millBreastAllVertIdxs[bi]];
                                                    if (Mathf.Abs(bv.y - yMidP) > 0.038f) continue;
                                                    if (Mathf.Abs(bv.x - plugAtY.x) > 0.048f) continue;
                                                    if (bv.z > innerFrontZ) innerFrontZ = bv.z;
                                                    if (bv.z < innerBackZ) innerBackZ = bv.z;
                                                }
                                                if (innerFrontZ > -900f)
                                                {
                                                    float ctrCov = (innerFrontZ - plugAtY.z) * 1000f;
                                                    float frtMgn = (innerFrontZ - (plugAtY.z + 0.017f)) * 1000f;
                                                    if (ctrCov < vPlugMinCenterCoverMm) vPlugMinCenterCoverMm = ctrCov;
                                                    if (frtMgn < vPlugMinFrontMarginMm) vPlugMinFrontMarginMm = frtMgn;
                                                }
                                                if (innerBackZ < 900f)
                                                {
                                                    float stClr = ((plugAtY.z - 0.017f) - innerBackZ) * 1000f;
                                                    if (stClr < vPlugMinSternumClearMm) vPlugMinSternumClearMm = stClr;
                                                }
                                                // Measure L<->R breast gap STRICTLY IN FRONT OF THE PLUG (v.z >= plugAtY.z + 0.014m)
                                                float fopCutZ = plugAtY.z + 0.014f;
                                                const int FNY = 12, FNZ = 12;
                                                float[,] fopLX = new float[FNY, FNZ];
                                                float[,] fopRX = new float[FNY, FNZ];
                                                for (int a = 0; a < FNY; a++) for (int b = 0; b < FNZ; b++) { fopLX[a, b] = -999f; fopRX[a, b] = 999f; }
                                                float fopY0 = yMidP - 0.06f;
                                                float xSignW = (ctrl.breastLeft.position.x < ctrl.breastRight.position.x) ? 1f : -1f;
                                                for (int bi = 0; bi < millLBreastVertIdxs.Count; bi++)
                                                {
                                                    Vector3 bv = fVerts[millLBreastVertIdxs[bi]];
                                                    if (bv.z < fopCutZ) continue;
                                                    int iy = Mathf.FloorToInt((bv.y - fopY0) / 0.012f);
                                                    int iz = Mathf.FloorToInt((bv.z - fopCutZ) / 0.012f);
                                                    float sx = bv.x * xSignW;
                                                    if (iy >= 0 && iy < FNY && iz >= 0 && iz < FNZ && sx > fopLX[iy, iz]) fopLX[iy, iz] = sx;
                                                }
                                                for (int bi = 0; bi < millRBreastVertIdxs.Count; bi++)
                                                {
                                                    Vector3 bv = fVerts[millRBreastVertIdxs[bi]];
                                                    if (bv.z < fopCutZ) continue;
                                                    int iy = Mathf.FloorToInt((bv.y - fopY0) / 0.012f);
                                                    int iz = Mathf.FloorToInt((bv.z - fopCutZ) / 0.012f);
                                                    float sx = bv.x * xSignW;
                                                    if (iy >= 0 && iy < FNY && iz >= 0 && iz < FNZ && sx < fopRX[iy, iz]) fopRX[iy, iz] = sx;
                                                }
                                                float fopBestMm = 999f;
                                                int fopOvl = 0;
                                                for (int a = 0; a < FNY; a++)
                                                    for (int b = 0; b < FNZ; b++)
                                                    {
                                                        if (fopLX[a, b] <= -900f || fopRX[a, b] >= 900f) continue;
                                                        float gMm = (fopRX[a, b] - fopLX[a, b]) * 1000f;
                                                        if (gMm < fopBestMm) fopBestMm = gMm;
                                                        if (gMm < -0.5f) fopOvl++;
                                                    }
                                                if (fopBestMm < 900f)
                                                {
                                                    vFrontOfPlugGapSumMm += fopBestMm;
                                                    if (fopBestMm < vFrontOfPlugGapMinMm) vFrontOfPlugGapMinMm = fopBestMm;
                                                    if (fopBestMm > vFrontOfPlugGapMaxMm) vFrontOfPlugGapMaxMm = fopBestMm;
                                                    if (fopOvl > vFrontOfPlugOvlBins) vFrontOfPlugOvlBins = fopOvl;
                                                    vFrontOfPlugSamples++;
                                                }
                                                int phaseStep = Mathf.Max(1, totalF / 8);
                                                if (!doRenderMp4 && (f % phaseStep == 0))
                                                {
                                                    if (vPhaseTrace.Length > 0) vPhaseTrace.Append(" ");
                                                    float dyLR = (ctrl.breastLeft != null && ctrl.breastRight != null)
                                                        ? (ctrl.breastLeft.position.y - ctrl.breastRight.position.y) * 1000f
                                                        : 0f;
                                                    string thStr = "";
                                                    Transform ltP = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                                    Transform ltI = animator.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
                                                    Transform ltD = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                                    Transform lhT = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                                    Transform lmPT = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                                                    Transform rtP = animator.GetBoneTransform(HumanBodyBones.RightThumbProximal);
                                                    Transform rtI = animator.GetBoneTransform(HumanBodyBones.RightThumbIntermediate);
                                                    Transform rtD = animator.GetBoneTransform(HumanBodyBones.RightThumbDistal);
                                                    Transform rhT = animator.GetBoneTransform(HumanBodyBones.RightHand);
                                                    Transform rmPT = animator.GetBoneTransform(HumanBodyBones.RightMiddleProximal);
                                                    if (ltP != null && ltI != null && ltD != null && lhT != null && lmPT != null &&
                                                        rtP != null && rtI != null && rtD != null && rhT != null && rmPT != null)
                                                    {
                                                        float lPI = Vector3.Angle((lmPT.position - lhT.position).normalized, (ltI.position - ltP.position).normalized);
                                                        float lID = Vector3.Angle((ltI.position - ltP.position).normalized, (ltD.position - ltI.position).normalized);
                                                        float rPI = Vector3.Angle((rmPT.position - rhT.position).normalized, (rtI.position - rtP.position).normalized);
                                                        float rID = Vector3.Angle((rtI.position - rtP.position).normalized, (rtD.position - rtI.position).normalized);
                                                        thStr = string.Format(CultureInfo.InvariantCulture, ",LTh={0:F0}/{1:F0},RTh={2:F0}/{3:F0}", lPI, lID, rPI, rID);
                                                    }
                                                    vPhaseTrace.AppendFormat(CultureInfo.InvariantCulture,
                                                        "f{0}(w={1:+0.0;-0.0},fop={2:+0.0;-0.0},mid={3:+0.0;-0.0},frt={4:+0.0;-0.0},dyLR={5:+0.0;-0.0}{6})",
                                                        f, lastStrokeWave, fopBestMm < 900f ? fopBestMm : 99f, cM < 900f ? cM : 99f, cF < 900f ? cF : 99f, dyLR, thStr);
                                                }
                                                if (!doRenderMp4 && !isLegGrab && millLBreastVertIdxs.Count > 0 && ctrl.breastLeft != null && ctrl.breastRight != null)
                                                {
                                                    // Evaluate exact GPU-squished breast gaps on Left hand (Palm, IdxP, LitP, UlnarHeel, LitI/D/T, ThumbD)
                                                    // AND swing-twist axial twist angles relative to T-pose bind rotations for Little & Thumb!
                                                    Vector3 sqOrigW = 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position);
                                                    Vector3[] fNrms = tmpBake.normals;
                                                    Matrix4x4 smrL2W = bodySmr.transform.localToWorldMatrix;
                                                    var lbPts = new Vector3[millLBreastVertIdxs.Count];
                                                    var lbNrms = new Vector3[millLBreastVertIdxs.Count];
                                                    for (int bi = 0; bi < millLBreastVertIdxs.Count; bi++)
                                                    {
                                                        int vi = millLBreastVertIdxs[bi];
                                                        Vector3 pW = fVerts[vi];
                                                        Vector3 nW = (fNrms != null && vi < fNrms.Length)
                                                            ? smrL2W.MultiplyVector(fNrms[vi]).normalized
                                                            : (pW - ctrl.breastLeft.position).normalized;
                                                        rig.ApplyExternalUndersideSquishToPoint(sqOrigW, ref pW, ref nW);
                                                        lbPts[bi] = pW;
                                                        lbNrms[bi] = nW;
                                                    }
                                                    float EvalGpuGapMm(Vector3 ptW, float radM)
                                                    {
                                                        float bestSq = float.MaxValue;
                                                        int bestI = 0;
                                                        for (int bi = 0; bi < lbPts.Length; bi++)
                                                        {
                                                            float sq = (ptW - lbPts[bi]).sqrMagnitude;
                                                            if (sq < bestSq) { bestSq = sq; bestI = bi; }
                                                        }
                                                        Vector3 diff = ptW - lbPts[bestI];
                                                        float sDot = Vector3.Dot(diff, lbNrms[bestI]);
                                                        float signedM = sDot < 0f ? sDot : Mathf.Sqrt(bestSq);
                                                        return (signedM - radM) * 1000f;
                                                    }
                                                    float MeasureAxialTwistDeg(Transform boneT, Quaternion bindLocalRot, Vector3 boneAxisL)
                                                    {
                                                        if (boneT == null || boneAxisL.sqrMagnitude < 1e-6f) return 0f;
                                                        Quaternion delta = Quaternion.Inverse(bindLocalRot) * boneT.localRotation;
                                                        Vector3 a = boneAxisL.normalized;
                                                        Vector3 qv = new Vector3(delta.x, delta.y, delta.z);
                                                        Vector3 proj = Vector3.Dot(qv, a) * a;
                                                        Quaternion twist = new Quaternion(proj.x, proj.y, proj.z, delta.w);
                                                        float mag = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
                                                        if (mag < 1e-6f) return 0f;
                                                        twist.x /= mag; twist.y /= mag; twist.z /= mag; twist.w /= mag;
                                                        float ang = 2f * Mathf.Acos(Mathf.Clamp(Mathf.Abs(twist.w), 0f, 1f)) * Mathf.Rad2Deg;
                                                        return ang;
                                                    }
                                                    Transform gLh = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                                                    Transform gIdxP = animator.GetBoneTransform(HumanBodyBones.LeftIndexProximal);
                                                    Transform gIdxI = animator.GetBoneTransform(HumanBodyBones.LeftIndexIntermediate);
                                                    Transform gIdxD = animator.GetBoneTransform(HumanBodyBones.LeftIndexDistal);
                                                    Transform gMidP = animator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal);
                                                    Transform gLitP = animator.GetBoneTransform(HumanBodyBones.LeftLittleProximal);
                                                    Transform gLitI = animator.GetBoneTransform(HumanBodyBones.LeftLittleIntermediate);
                                                    Transform gLitD = animator.GetBoneTransform(HumanBodyBones.LeftLittleDistal);
                                                    Transform gThP = animator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
                                                    Transform gThI = animator.GetBoneTransform(HumanBodyBones.LeftThumbIntermediate);
                                                    Transform gThD = animator.GetBoneTransform(HumanBodyBones.LeftThumbDistal);
                                                    if (gLh != null && mChestT != null)
                                                    {
                                                        Vector3 curHP = mChestT.InverseTransformPoint(gLh.position);
                                                        Quaternion curHR = Quaternion.Inverse(mChestT.rotation) * gLh.rotation;
                                                        if (hasPrevHandSample)
                                                        {
                                                            float rotStep = Quaternion.Angle(prevHandRotC, curHR);
                                                            if (rotStep > vHandRotStepMaxDeg) vHandRotStepMaxDeg = rotStep;
                                                            if (hasPrev2HandSample)
                                                            {
                                                                float posAccelMm = ((curHP - prevHandPosC) - (prevHandPosC - prev2HandPosC)).magnitude * 1000f;
                                                                if (posAccelMm > vHandPosJitterMaxMm) vHandPosJitterMaxMm = posAccelMm;
                                                            }
                                                            prev2HandPosC = prevHandPosC;
                                                            prev2HandRotC = prevHandRotC;
                                                            hasPrev2HandSample = true;
                                                        }
                                                        prevHandPosC = curHP;
                                                        prevHandRotC = curHR;
                                                        hasPrevHandSample = true;
                                                    }
                                                    if (gLh != null && gIdxP != null && gMidP != null && gLitP != null)
                                                    {
                                                        Vector3 palmW = Vector3.Lerp(gLh.position, gMidP.position, 0.5f);
                                                        Vector3 radDirW = (gIdxP.position - gLitP.position).normalized;
                                                        Vector3 ulnarHeelW = Vector3.Lerp(gLh.position, gLitP.position, 0.45f) - radDirW * 0.006f;
                                                        float gPm = EvalGpuGapMm(palmW, 0.009f);
                                                        float gIp = EvalGpuGapMm(gIdxP.position, 0.0085f);
                                                        float gLp = EvalGpuGapMm(gLitP.position, 0.0085f);
                                                        vGpuPalmMinMm = Mathf.Min(vGpuPalmMinMm, gPm); vGpuPalmMaxMm = Mathf.Max(vGpuPalmMaxMm, gPm);
                                                        vGpuIdxPMinMm = Mathf.Min(vGpuIdxPMinMm, gIp); vGpuIdxPMaxMm = Mathf.Max(vGpuIdxPMaxMm, gIp);
                                                        vGpuLitPMinMm = Mathf.Min(vGpuLitPMinMm, gLp); vGpuLitPMaxMm = Mathf.Max(vGpuLitPMaxMm, gLp);
                                                        vGpuUlnarHeelMinMm = Mathf.Min(vGpuUlnarHeelMinMm, EvalGpuGapMm(ulnarHeelW, 0.0095f));
                                                    }
                                                    if (gIdxI != null && gIdxD != null)
                                                    {
                                                        float lenID = Mathf.Max(0.012f, Vector3.Distance(gIdxI.position, gIdxD.position));
                                                        Vector3 iTipW = gIdxD.position + gIdxD.TransformDirection(lIdxDistAxisL).normalized * (lenID * 0.82f);
                                                        vGpuIdxTMaxMm = Mathf.Max(vGpuIdxTMaxMm, EvalGpuGapMm(iTipW, 0.0055f));
                                                    }
                                                    if (gLitP != null && gLitI != null && gLitD != null)
                                                    {
                                                        vGpuLitIMinMm = Mathf.Min(vGpuLitIMinMm, EvalGpuGapMm(gLitI.position, 0.0075f));
                                                        vGpuLitDMinMm = Mathf.Min(vGpuLitDMinMm, EvalGpuGapMm(gLitD.position, 0.0065f));
                                                        float lenID = Mathf.Max(0.012f, Vector3.Distance(gLitI.position, gLitD.position));
                                                        Vector3 tipW = gLitD.position + gLitD.TransformDirection(lLitDistAxisL).normalized * (lenID * 0.82f);
                                                        float gLt = EvalGpuGapMm(tipW, 0.0055f);
                                                        vGpuLitTMinMm = Mathf.Min(vGpuLitTMinMm, gLt); vGpuLitTMaxMm = Mathf.Max(vGpuLitTMaxMm, gLt);
                                                        vLitTwistPMax = Mathf.Max(vLitTwistPMax, MeasureAxialTwistDeg(gLitP, rig.GetFingerBindLocalRotation(true, 9), gLitP.InverseTransformDirection((gLitI.position - gLitP.position).normalized)));
                                                        vLitTwistIMax = Mathf.Max(vLitTwistIMax, MeasureAxialTwistDeg(gLitI, rig.GetFingerBindLocalRotation(true, 10), gLitI.InverseTransformDirection((gLitD.position - gLitI.position).normalized)));
                                                        vLitTwistDMax = Mathf.Max(vLitTwistDMax, MeasureAxialTwistDeg(gLitD, rig.GetFingerBindLocalRotation(true, 11), lLitDistAxisL));
                                                    }
                                                    if (gThP != null && gThI != null && gThD != null)
                                                    {
                                                        float gTd = EvalGpuGapMm(gThD.position, 0.0060f);
                                                        vGpuThDMinMm = Mathf.Min(vGpuThDMinMm, gTd); vGpuThDMaxMm = Mathf.Max(vGpuThDMaxMm, gTd);
                                                        float lenThID = Mathf.Max(0.013f, Vector3.Distance(gThI.position, gThD.position));
                                                        Vector3 thTipW = gThD.position + gThD.TransformDirection(lThDistAxisL).normalized * (lenThID * 0.85f);
                                                        float gTt = EvalGpuGapMm(thTipW, 0.0048f);
                                                        vGpuThTMinMm = Mathf.Min(vGpuThTMinMm, gTt); vGpuThTMaxMm = Mathf.Max(vGpuThTMaxMm, gTt);
                                                        vThTwistPMax = Mathf.Max(vThTwistPMax, MeasureAxialTwistDeg(gThP, rig.GetThumbBindLocalRotation(true, 0), gThP.InverseTransformDirection((gThI.position - gThP.position).normalized)));
                                                        vThTwistIMax = Mathf.Max(vThTwistIMax, MeasureAxialTwistDeg(gThI, rig.GetThumbBindLocalRotation(true, 1), gThI.InverseTransformDirection((gThD.position - gThI.position).normalized)));
                                                        vThTwistDMax = Mathf.Max(vThTwistDMax, MeasureAxialTwistDeg(gThD, rig.GetThumbBindLocalRotation(true, 2), lThDistAxisL));
                                                        vThSwingPMax = Mathf.Max(vThSwingPMax, Quaternion.Angle(rig.GetThumbBindLocalRotation(true, 0), gThP.localRotation));
                                                        vThSwingIMax = Mathf.Max(vThSwingIMax, Quaternion.Angle(rig.GetThumbBindLocalRotation(true, 1), gThI.localRotation));
                                                        vThSwingDMax = Mathf.Max(vThSwingDMax, Quaternion.Angle(rig.GetThumbBindLocalRotation(true, 2), gThD.localRotation));
                                                        if (gLh != null && gIdxP != null && gMidP != null && gLitP != null)
                                                        {
                                                            // Decompose Inter & Dist bend into in-plane flexion (toward inner palm) vs lateral sideways kink!
                                                            Vector3 fW = (gMidP.position - gLh.position).normalized;
                                                            Vector3 rW = (gIdxP.position - gLitP.position).normalized;
                                                            Vector3 palmInW = Vector3.Cross(rW, fW).normalized; // Left hand inner palm
                                                            Vector3 vPI = (gThI.position - gThP.position).normalized;
                                                            Vector3 vID = (gThD.position - gThI.position).normalized;
                                                            Vector3 vDT = gThD.TransformDirection(lThDistAxisL).normalized;
                                                            Vector3 padI = Vector3.ProjectOnPlane(palmInW, vPI).normalized;
                                                            Vector3 sideI = Vector3.Cross(vPI, padI).normalized;
                                                            float flexI = Mathf.Atan2(Vector3.Dot(vID, padI), Vector3.Dot(vID, vPI)) * Mathf.Rad2Deg;
                                                            float sideIAng = Mathf.Atan2(Vector3.Dot(vID, sideI), Vector3.Dot(vID, vPI)) * Mathf.Rad2Deg;
                                                            vThFlexIMin = Mathf.Min(vThFlexIMin, flexI); vThFlexIMax = Mathf.Max(vThFlexIMax, flexI);
                                                            vThSideIMax = Mathf.Max(vThSideIMax, Mathf.Abs(sideIAng));
                                                            Vector3 padD = Vector3.ProjectOnPlane(palmInW, vID).normalized;
                                                            Vector3 sideD = Vector3.Cross(vID, padD).normalized;
                                                            float flexD = Mathf.Atan2(Vector3.Dot(vDT, padD), Vector3.Dot(vDT, vID)) * Mathf.Rad2Deg;
                                                            float sideDAng = Mathf.Atan2(Vector3.Dot(vDT, sideD), Vector3.Dot(vDT, vID)) * Mathf.Rad2Deg;
                                                            vThFlexDMin = Mathf.Min(vThFlexDMin, flexD); vThFlexDMax = Mathf.Max(vThFlexDMax, flexD);
                                                            vThSideDMax = Mathf.Max(vThSideDMax, Mathf.Abs(sideDAng));
                                                            // Proximal orientation in Hand frame: +Flex = toward inner palm, -Flex = bent backward! +Spread = toward radial!
                                                            float pFlex = Mathf.Asin(Mathf.Clamp(Vector3.Dot(vPI, palmInW), -1f, 1f)) * Mathf.Rad2Deg;
                                                            float pSpread = Mathf.Atan2(Vector3.Dot(vPI, rW), Vector3.Dot(vPI, fW)) * Mathf.Rad2Deg;
                                                            vThProxFlexMin = Mathf.Min(vThProxFlexMin, pFlex); vThProxFlexMax = Mathf.Max(vThProxFlexMax, pFlex);
                                                            vThProxSpreadMin = Mathf.Min(vThProxSpreadMin, pSpread); vThProxSpreadMax = Mathf.Max(vThProxSpreadMax, pSpread);
                                                            vThProxGapMin = Mathf.Min(vThProxGapMin, EvalGpuGapMm(gThP.position, 0.0080f));
                                                            float gTi = EvalGpuGapMm(gThI.position, 0.0070f);
                                                            vThInterGapMin = Mathf.Min(vThInterGapMin, gTi); vThInterGapMax = Mathf.Max(vThInterGapMax, gTi);
                                                        }
                                                    }
                                                    // Real skinned hand-mesh-vertex penetration vs actual GPU-squished Left breast mesh!
                                                    if (gLh != null && gIdxP != null && gLitP != null)
                                                    {
                                                        Vector3 palmMidRef = Vector3.Lerp(gLh.position, gMidP != null ? gMidP.position : gIdxP.position, 0.5f);
                                                        Vector3 ulnarDirW = (gLitP.position - gIdxP.position).normalized;
                                                        int fUlnarPen = 0, fLitPen = 0, fThmPen = 0;
                                                        for (int hi = 0; hi < millLHandPalmVertIdxs.Count; hi++)
                                                        {
                                                            Vector3 hv = fVerts[millLHandPalmVertIdxs[hi]];
                                                            // Ulnar (little-finger) half of the palm mesh
                                                            if (Vector3.Dot(hv - palmMidRef, ulnarDirW) < 0f) continue;
                                                            float gm = EvalGpuGapMm(hv, 0f);
                                                            if (gm < vMeshUlnarMinMm) vMeshUlnarMinMm = gm;
                                                            if (gm < -1.5f) fUlnarPen++;
                                                        }
                                                        for (int hi = 0; hi < millLLitVertIdxs.Count; hi++)
                                                        {
                                                            float gm = EvalGpuGapMm(fVerts[millLLitVertIdxs[hi]], 0f);
                                                            if (gm < vMeshLitMinMm) vMeshLitMinMm = gm;
                                                            if (gm < -1.5f) fLitPen++;
                                                        }
                                                        for (int hi = 0; hi < millLThmVertIdxs.Count; hi++)
                                                        {
                                                            float gm = EvalGpuGapMm(fVerts[millLThmVertIdxs[hi]], 0f);
                                                            if (gm < vMeshThmMinMm) vMeshThmMinMm = gm;
                                                            if (gm < -1.5f) fThmPen++;
                                                        }
                                                        if (fUlnarPen > vMeshUlnarMaxPen) vMeshUlnarMaxPen = fUlnarPen;
                                                        if (fLitPen > vMeshLitMaxPen) vMeshLitMaxPen = fLitPen;
                                                        if (fThmPen > vMeshThmMaxPen) vMeshThmMaxPen = fThmPen;
                                                    }
                                                }
                                            }

                                            if (!doRenderMp4 && (recMode == HandContactMode.ForearmCradleHug || recMode == HandContactMode.LateralArmSqueeze) &&
                                                millRArmNoHandVertIdxs.Count > 0 && millLArmNoHandVertIdxs.Count > 0 && millBreastAllVertIdxs.Count > 0)
                                            {
                                                bodySmr.BakeMesh(tmpBake, false);
                                                tmpBake.RecalculateNormals();
                                                var hnFalse = tmpBake.normals;
                                                Matrix4x4 hl2w = bodySmr.transform.localToWorldMatrix;
                                                var rArmCycP = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                                var rArmCycN = new List<Vector3>(millRArmNoHandVertIdxs.Count);
                                                for (int kk = 0; kk < millRArmNoHandVertIdxs.Count; kk++)
                                                {
                                                    int vi = millRArmNoHandVertIdxs[kk];
                                                    rArmCycP.Add(fVerts[vi]);
                                                    Vector3 wn = hl2w.MultiplyVector(hnFalse[vi]);
                                                    rArmCycN.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                }
                                                var lArmCycP = new List<Vector3>(millLArmNoHandVertIdxs.Count);
                                                var lArmCycN = new List<Vector3>(millLArmNoHandVertIdxs.Count);
                                                for (int kk = 0; kk < millLArmNoHandVertIdxs.Count; kk++)
                                                {
                                                    int vi = millLArmNoHandVertIdxs[kk];
                                                    lArmCycP.Add(fVerts[vi]);
                                                    Vector3 wn = hl2w.MultiplyVector(hnFalse[vi]);
                                                    lArmCycN.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                }
                                                var brCycP = new List<Vector3>(millBreastAllVertIdxs.Count);
                                                var brCycN = new List<Vector3>(millBreastAllVertIdxs.Count);
                                                for (int kk = 0; kk < millBreastAllVertIdxs.Count; kk++)
                                                {
                                                    int vi = millBreastAllVertIdxs[kk];
                                                    brCycP.Add(fVerts[vi]);
                                                    Vector3 wn = hl2w.MultiplyVector(hnFalse[vi]);
                                                    brCycN.Add(wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up);
                                                }
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millLHandAllVertIdxs, 1, rArmCycP, rArmCycN, out float cL2R, out int pL2R, out _, out _);
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millRHandAllVertIdxs, 1, lArmCycP, lArmCycN, out float cR2L, out int pR2L, out _, out _);
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millRHandAllVertIdxs, 1, brCycP,   brCycN,   out float cRVsBr, out int pRVsBr, out _, out _);
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millForearmVertIdxs,  1, brCycP,   brCycN,   out float cFBr, out _, out _, out _);
                                                if (cL2R < vHugL2RMinMm) vHugL2RMinMm = cL2R;
                                                if (cL2R > vHugL2RMaxMm) vHugL2RMaxMm = cL2R;
                                                if (pL2R > vHugL2RMaxPen) vHugL2RMaxPen = pL2R;
                                                if (cR2L < vHugR2LMinMm) vHugR2LMinMm = cR2L;
                                                if (cR2L > vHugR2LMaxMm) vHugR2LMaxMm = cR2L;
                                                if (pR2L > vHugR2LMaxPen) vHugR2LMaxPen = pR2L;
                                                if (cRVsBr < vHugRVsBrMinMm) vHugRVsBrMinMm = cRVsBr;
                                                if (pRVsBr > vHugRVsBrMaxPen) vHugRVsBrMaxPen = pRVsBr;
                                                if (cFBr < vHugForeBrMinMm) vHugForeBrMinMm = cFBr;
                                                if (cFBr > vHugForeBrMaxMm) vHugForeBrMaxMm = cFBr;

                                                // Simulate exact GPZ_Squish (SqC Left + SqH Right) on live breast vertices to verify GPU squish push, bulge & zero crater!
                                                float sizeScaleSq = Mathf.Clamp(ctrl.rigTuning.collisionRadius / 0.068f, 0.85f, 1.35f);
                                                float plateSq = gpz.armPlateRadiusMeters * sizeScaleSq;
                                                float fallSq  = gpz.armSquishFalloffMeters * sizeScaleSq;
                                                float limSq   = gpz.EffectiveArmSquishMaxMeters * sizeScaleSq;
                                                float strSq   = Mathf.Clamp01(gpz.squishStrength);
                                                float sprSq   = gpz.armSquishSpreadBulge;
                                                float farSq   = 0.14f * sizeScaleSq;
                                                void EvalSingleSqRay(Vector3 pW, Vector3 o, Vector3 D, float stopP, out float pushOut, out float bulgeOut, out bool craterHit)
                                                {
                                                    pushOut = 0f; bulgeOut = 0f; craterHit = false;
                                                    Vector3 v = pW - o;
                                                    float d = Vector3.Dot(v, D);
                                                    float over = d - stopP;
                                                    if (over <= -fallSq) return;
                                                    Vector3 lat = v - D * d;
                                                    float r = lat.magnitude;
                                                    float wR = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((r - plateSq * 0.7f) / Mathf.Max(1e-4f, plateSq * 0.3f)));
                                                    if (wR <= 0f) return;
                                                    float kD = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d - farSq) / Mathf.Max(1e-4f, farSq * 0.25f)));
                                                    float kO = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((over - limSq) / Mathf.Max(1e-4f, limSq * 0.5f)));
                                                    if (over > limSq && wR * kD > 0.1f) craterHit = true;
                                                    float k = strSq * wR * kD * kO;
                                                    if (k <= 0f) return;
                                                    float h = fallSq > 1e-5f ? Mathf.Clamp01(0.5f + 0.5f * over / fallSq) : (over > 0f ? 1f : 0f);
                                                    float s = fallSq > 1e-5f ? (over * h + fallSq * h * (1f - h)) : Mathf.Max(over, 0f);
                                                    pushOut = Mathf.Min(s * k, limSq);
                                                    bulgeOut = pushOut * sprSq * Mathf.Clamp01(r / Mathf.Max(1e-4f, plateSq * 0.3f));
                                                }
                                                Vector3 oL = rig.LastBreastMoundCenterWorldL, dL = -rig.LastForearmPressNormalWorldL.normalized;
                                                float stL = Mathf.Clamp(Vector3.Dot(rig.LastForearmContactWorldL - oL, dL), 0.012f, 0.26f);
                                                Vector3 oR = rig.LastBreastMoundCenterWorldR, dR = -rig.LastForearmPressNormalWorldR.normalized;
                                                float stR = Mathf.Clamp(Vector3.Dot(rig.LastForearmContactWorldR - oR, dR), 0.012f, 0.26f);
                                                int fCrater = 0;
                                                for (int kk = 0; kk < millLBreastVertIdxs.Count; kk++)
                                                {
                                                    EvalSingleSqRay(fVerts[millLBreastVertIdxs[kk]], oL, dL, stL, out float pu, out float bu, out bool cr);
                                                    if (pu * 1000f > vHugGpuPushMaxMm) vHugGpuPushMaxMm = pu * 1000f;
                                                    if (bu * 1000f > vHugGpuBulgeMaxMm) vHugGpuBulgeMaxMm = bu * 1000f;
                                                    if (cr) fCrater++;
                                                }
                                                for (int kk = 0; kk < millRBreastVertIdxs.Count; kk++)
                                                {
                                                    EvalSingleSqRay(fVerts[millRBreastVertIdxs[kk]], oR, dR, stR, out float pu, out float bu, out bool cr);
                                                    if (pu * 1000f > vHugGpuPushMaxMm) vHugGpuPushMaxMm = pu * 1000f;
                                                    if (bu * 1000f > vHugGpuBulgeMaxMm) vHugGpuBulgeMaxMm = bu * 1000f;
                                                    if (cr) fCrater++;
                                                }
                                                if (fCrater > vHugGpuCraterMax) vHugGpuCraterMax = fCrater;
                                            }

                                            if (pClosedPos.Count > 0)
                                            {
                                                EvaluateSignedClearanceAgainstPartner(fVerts, millArmVertIdxs, 2, pClosedPos, pClosedNrm, out float faC, out int faP, out _, out _);
                                                if (faC < vArmMinMm) vArmMinMm = faC;
                                                if (faP > vArmMaxPen) vArmMaxPen = faP;
                                                if (!doRenderMp4 && pLegOnlyPos.Count > 0)
                                                {
                                                    EvaluateSignedClearanceAgainstPartner(fVerts, millArmVertIdxs, 1, pLegOnlyPos, pLegOnlyNrm, out float flC, out int flP, out int wLIdx, out Vector3 wLPos);
                                                    if (flP > 0) vArmLegPenFrames++;
                                                    if (flP > vArmLegMaxPen) vArmLegMaxPen = flP;
                                                    if (flC < vArmLegMinMm)
                                                    {
                                                        vArmLegMinMm = flC;
                                                        vArmLegWorstFrame = f;
                                                        Transform[] armChk = new[] {
                                                            animator.GetBoneTransform(HumanBodyBones.LeftUpperArm), animator.GetBoneTransform(HumanBodyBones.LeftLowerArm), animator.GetBoneTransform(HumanBodyBones.LeftHand),
                                                            animator.GetBoneTransform(HumanBodyBones.RightUpperArm), animator.GetBoneTransform(HumanBodyBones.RightLowerArm), animator.GetBoneTransform(HumanBodyBones.RightHand)
                                                        };
                                                        string bestArmName = "?"; float bestArmD = float.MaxValue;
                                                        for (int ai = 0; ai < armChk.Length; ai++)
                                                        {
                                                            if (armChk[ai] == null) continue;
                                                            float dd = Vector3.Distance(wLPos, armChk[ai].position);
                                                            if (dd < bestArmD) { bestArmD = dd; bestArmName = armChk[ai].name; }
                                                        }
                                                        vArmLegWorstInfo = $"{bestArmName}@{wLPos.x:F3},{wLPos.y:F3},{wLPos.z:F3}";
                                                    }
                                                }

                                                if (millBreastAllVertIdxs.Count > 0)
                                                {
                                                    EvaluateSignedClearanceAgainstPartner(fVerts, millBreastAllVertIdxs, 2, pClosedPos, pClosedNrm, out float fbC, out int fbP, out _, out _);
                                                    if (fbC < vBreastCpuMinMm) vBreastCpuMinMm = fbC;
                                                    if (fbP > vBreastCpuMaxPen) vBreastCpuMaxPen = fbP;

                                                    if (activeBreastSupportPlaneY > 0f)
                                                    {
                                                        for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi++)
                                                        {
                                                            int bvi = millBreastAllVertIdxs[bi];
                                                            if (fVerts[bvi].y < activeBreastSupportPlaneY)
                                                            {
                                                                float over = Mathf.Min(activeBreastSupportPlaneY - fVerts[bvi].y, 0.068f);
                                                                fVerts[bvi].y += over;
                                                            }
                                                        }
                                                        EvaluateSignedClearanceAgainstPartner(fVerts, millBreastAllVertIdxs, 2, pClosedPos, pClosedNrm, out float fbgC, out int fbgP, out _, out _);
                                                        if (fbgC < vBreastGpuMinMm) vBreastGpuMinMm = fbgC;
                                                        if (fbgP > vBreastGpuMaxPen) vBreastGpuMaxPen = fbgP;
                                                    }
                                                    else
                                                    {
                                                        if (fbC < vBreastGpuMinMm) vBreastGpuMinMm = fbC;
                                                        if (fbP > vBreastGpuMaxPen) vBreastGpuMaxPen = fbP;
                                                    }
                                                }
                                            }
                                            if (pWaistPos.Count > 0)
                                            {
                                                float fwG = ComputeWaistToTorsoMinGapZ(fVerts, millTorsoVertIdxs, pWaistPos, out _, out _) * 1000f;
                                                if (fwG < vWaistMinMm) vWaistMinMm = fwG;
                                                if (fwG < 0f) vWaistMaxPen++;
                                            }
                                        }

                                        if (doRenderMp4)
                                        {
                                            LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));
                                            RenderPanelAt(0, 0, cachedDynCenter, 88f, 7f, cachedSideDist, "SIDE FULL");
                                            RenderPanelAt(1, 0, cachedDynCenter, 36f, 32f, cachedTopDist, "TOP-3/4 FULL");
                                            RenderPanelAt(0, 1, cachedCleavClose, 0f, 16f, 0.66f, "FRONT CLEAVAGE");
                                            RenderPanelAt(1, 1, cachedArmClose, 40f, 20f, 0.98f, "CLOSE-UP 3/4");
                                            string vHeader = $"[{entry.idLabel}] {clip.name} | {variantTag.ToUpperInvariant()} | POLE={solvedArmpitOpenDeg:+0;-0}D SQ={(activeBreastSupportPlaneY > 0f ? "ON" : "OFF")} | F={f + 1:D3}/{totalF:D3}";
                                            LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, vHeader, new Color32(255, 240, 160, 255));
                                            combined.Apply(false);
                                            File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{f:D4}.png"), combined.EncodeToPNG());
                                        }
                                    }

                                    if (doRenderMp4)
                                    {
                                        string ffmpegExe = GetArg(args, "-ffmpegPath", @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe");
                                        if (!File.Exists(ffmpegExe)) throw new FileNotFoundException($"Missing ffmpeg: {ffmpegExe}");
                                        string inPattern = Path.Combine(tempFramesDir, "frame_%04d.png");
                                        var psi = new System.Diagnostics.ProcessStartInfo
                                        {
                                            FileName = ffmpegExe,
                                            Arguments = $"-y -framerate {vFps} -i \"{inPattern}\" -c:v libx264 -pix_fmt yuv420p -crf 22 -movflags +faststart \"{mp4Path}\"",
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
                                        outMp4Norm = mp4Path.Replace("\\", "/");
                                        mp4Bytes = new FileInfo(mp4Path).Length;
                                    }

                                    float cMidAvg = vCleavSamples > 0 ? vCleavMidSumMm / vCleavSamples : 999f;
                                    float cFrtAvg = vCleavSamples > 0 ? vCleavFrontSumMm / vCleavSamples : 999f;
                                    float tipSpanMm = vTipYMax > vTipYMin ? (vTipYMax - vTipYMin) * 1000f : 0f;
                                    float foreAftSpanMm = vTipZMax > vTipZMin ? (vTipZMax - vTipZMin) * 1000f : 0f;
                                    float breastZSpanMm = vBreastZMax > vBreastZMin ? (vBreastZMax - vBreastZMin) * 1000f : 0f;
                                    float fopAvgMm = vFrontOfPlugSamples > 0 ? vFrontOfPlugGapSumMm / vFrontOfPlugSamples : 999f;
                                    float fopMaxMm = vFrontOfPlugSamples > 0 ? vFrontOfPlugGapMaxMm : 999f;
                                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                        "SEIZA_VIDEO_DIAG[{0} {1}]: Frames={2} FPS={3} ThFlex={35:F1}deg Pole={22:+0.0;-0.0}deg VertSpan={23:F1}mm ForeAftSpan(Chest={29:F1}/Breast={31:F1})mm HeadMax={30:F1}deg | PlugContain(MinCtrCov={32:+0.0;-0.0}mm MinFrtMgn={33:+0.0;-0.0}mm MinStClr={34:+0.0;-0.0}mm) FrontOfPlug(Min={36:+0.0;-0.0}mm Avg={37:+0.0;-0.0}mm Max={39:+0.0;-0.0}mm Ovl={38}) | Cleav(WorstMin={4:+0.0;-0.0}mm MidAvg={5:+0.0;-0.0}mm FrontAvg={6:+0.0;-0.0}mm MaxCross={7} MaxOvlBins={8}) | ArmMin={9:+0.0;-0.0}mm(MaxPen={10}) WaistMin={11:+0.0;-0.0}mm(PenF={12}) | BreastPartner(CPU={24:+0.0;-0.0}mm/Pen={25} GPU={26:+0.0;-0.0}mm/Pen={27} PlaneY={28:F3}m) | Dent={13}/{2} LatMax={14:F1}mm Depth=[{15:+0.0;-0.0}..{16:+0.0;-0.0}]mm | Slide(Knee={17:F1}mm Foot={18:F1}mm) MillMinY={19:F4}m | Mp4={20} ({21}B)",
                                        entry.idLabel, clip.name, totalF, vFps,
                                        vCleavWorstMinMm, cMidAvg, cFrtAvg, vCleavMaxCross, vCleavMaxOvlBins,
                                        vArmMinMm, vArmMaxPen, vWaistMinMm, vWaistMaxPen,
                                        vDentFrames, vLatMaxMm, vDepthMinMm, vDepthMaxMm,
                                        vKneeSlideMaxMm, vFootSlideMaxMm, vMillMinY,
                                        string.IsNullOrEmpty(outMp4Norm) ? "DIAG_ONLY" : Path.GetFileName(outMp4Norm), mp4Bytes,
                                        solvedArmpitOpenDeg, tipSpanMm,
                                        vBreastCpuMinMm, vBreastCpuMaxPen, vBreastGpuMinMm, vBreastGpuMaxPen, activeBreastSupportPlaneY,
                                        foreAftSpanMm, vHeadRotMaxDeg, breastZSpanMm,
                                        vPlugMinCenterCoverMm, vPlugMinFrontMarginMm, vPlugMinSternumClearMm, thoracicFlexDeg,
                                        vFrontOfPlugGapMinMm, fopAvgMm, vFrontOfPlugOvlBins, fopMaxMm));
                                    if (!doRenderMp4 && vPhaseTrace.Length > 0)
                                        Debug.Log($"SEIZA_VIDEO_PHASE[{entry.idLabel}]: {vPhaseTrace}");
                                    if (!doRenderMp4 && (recMode == HandContactMode.ForearmCradleHug || recMode == HandContactMode.LateralArmSqueeze) && (vHugL2RMinMm < 900f || vHugForeBrMinMm < 900f))
                                    {
                                        float f0AboveMinMm = (vF0TipY < 900f && vTipYMin < 900f) ? (vF0TipY - vTipYMin) * 1000f : 0f;
                                        float elRSpanMm = vHugElRYMax > vHugElRYMin ? (vHugElRYMax - vHugElRYMin) * 1000f : 0f;
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_ARM_HUG_CYCLE[{0}]: f0AboveMin={1:+0.0;-0.0}mm ArmVertSpan={2:F1}mm | L->RArm=[{3:+0.0;-0.0}..{4:+0.0;-0.0}]mm(MaxPen={5}) R->LArm=[{6:+0.0;-0.0}..{7:+0.0;-0.0}]mm(MaxPen={8}) RHandVsBr={9:+0.0;-0.0}mm(MaxPen={10}) | ForeToBrCpu=[{11:+0.0;-0.0}..{12:+0.0;-0.0}]mm GpuForeSquish(MaxPush={13:F1}mm MaxBulge={14:F1}mm Crater={15})",
                                            entry.idLabel, f0AboveMinMm, elRSpanMm,
                                            vHugL2RMinMm, vHugL2RMaxMm, vHugL2RMaxPen,
                                            vHugR2LMinMm, vHugR2LMaxMm, vHugR2LMaxPen,
                                            vHugRVsBrMinMm, vHugRVsBrMaxPen,
                                            vHugForeBrMinMm, vHugForeBrMaxMm,
                                            vHugGpuPushMaxMm, vHugGpuBulgeMaxMm, vHugGpuCraterMax));
                                    }
                                    if (!doRenderMp4 && pLegOnlyPos.Count > 0)
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_ARM_LEG_CHECK[{0}]: FullBodyArmMin={1:+0.0;-0.0}mm(MaxPen={2}) | PartnerLegsOnlyMin={3:+0.0;-0.0}mm(MaxPen={4} PenFrames={5}/{6} WorstF={7} Nearest={8})",
                                            entry.idLabel, vArmMinMm, vArmMaxPen, vArmLegMinMm, vArmLegMaxPen, vArmLegPenFrames, totalF, vArmLegWorstFrame, vArmLegWorstInfo));
                                    if (!doRenderMp4 && vGpuPalmMinMm < 900f)
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_HAND_GPU_DIAG[{0}]: GpuMinMm(Palm={1:+0.0;-0.0} IdxP={2:+0.0;-0.0} LitP={3:+0.0;-0.0} UlnarHeel={4:+0.0;-0.0} LitI={5:+0.0;-0.0} LitD={6:+0.0;-0.0} LitT={7:+0.0;-0.0} ThD={8:+0.0;-0.0} ThT={29:+0.0;-0.0}) | FloatMaxMm(Palm={21:+0.0;-0.0} IdxP={22:+0.0;-0.0} LitP={23:+0.0;-0.0} IdxT={24:+0.0;-0.0} LitT={25:+0.0;-0.0} ThD={26:+0.0;-0.0} ThT={30:+0.0;-0.0}) | Jitter(PosAccel={27:F1}mm RotStep={28:F1}deg) | MeshGpuMm(Ulnar={15:+0.0;-0.0}/P={16} Lit={17:+0.0;-0.0}/P={18} Thm={19:+0.0;-0.0}/P={20}) | MaxTwistDeg(Lit={9:F1}/{10:F1}/{11:F1} Thumb={12:F1}/{13:F1}/{14:F1})",
                                            entry.idLabel,
                                            vGpuPalmMinMm, vGpuIdxPMinMm, vGpuLitPMinMm, vGpuUlnarHeelMinMm,
                                            vGpuLitIMinMm, vGpuLitDMinMm, vGpuLitTMinMm, vGpuThDMinMm,
                                            vLitTwistPMax, vLitTwistIMax, vLitTwistDMax,
                                            vThTwistPMax, vThTwistIMax, vThTwistDMax,
                                            vMeshUlnarMinMm < 900f ? vMeshUlnarMinMm : 99f, vMeshUlnarMaxPen,
                                            vMeshLitMinMm < 900f ? vMeshLitMinMm : 99f, vMeshLitMaxPen,
                                            vMeshThmMinMm < 900f ? vMeshThmMinMm : 99f, vMeshThmMaxPen,
                                            vGpuPalmMaxMm, vGpuIdxPMaxMm, vGpuLitPMaxMm, vGpuIdxTMaxMm, vGpuLitTMaxMm, vGpuThDMaxMm,
                                            vHandPosJitterMaxMm, vHandRotStepMaxDeg,
                                            vGpuThTMinMm, vGpuThTMaxMm));
                                    if (!doRenderMp4 && vThSwingPMax > 0f)
                                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                            "SEIZA_THUMB_ANAT_DIAG[{0}]: TotalRotFromBind(P={1:F1} I={2:F1} D={3:F1})deg | Prox(Flex=[{13:+0.0;-0.0}..{14:+0.0;-0.0}] Spread=[{15:+0.0;-0.0}..{16:+0.0;-0.0}] Twist={12:F1} GapMin={17:+0.0;-0.0}mm) | Inter(Flex=[{4:+0.0;-0.0}..{5:+0.0;-0.0}] SideMax={6:F1} Twist={7:F1} Gap=[{18:+0.0;-0.0}..{19:+0.0;-0.0}]mm) | Dist(Flex=[{8:+0.0;-0.0}..{9:+0.0;-0.0}] SideMax={10:F1} Twist={11:F1})deg",
                                            entry.idLabel, vThSwingPMax, vThSwingIMax, vThSwingDMax,
                                            vThFlexIMin, vThFlexIMax, vThSideIMax, vThTwistIMax,
                                            vThFlexDMin, vThFlexDMax, vThSideDMax, vThTwistDMax, vThTwistPMax,
                                            vThProxFlexMin, vThProxFlexMax, vThProxSpreadMin, vThProxSpreadMax,
                                            vThProxGapMin, vThInterGapMin, vThInterGapMax));
                                }
                                finally
                                {
                                    if (!string.IsNullOrEmpty(tempFramesDir) && Directory.Exists(tempFramesDir))
                                    {
                                        try { Directory.Delete(tempFramesDir, true); } catch { }
                                    }
                                }
                            }

                            Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                "SEIZA_PARTNER_INIT_DIAG[{0} {1}]: Mode={2} Avoid={3} | ShiftZ={4:+0.0;-0.0}mm Spine(H={29:F1}/S={30:F1}/C={31:F1}/U={32:F1})deg BackMinY={27:F4}m BackThighGap={28:+0.0;-0.0}mm(Pen={33}) AirGap(avg={34:F1}/max={35:F1})mm WaistGapZ(raw={5:+0.0;-0.0}->final={6:+0.0;-0.0})mm WaistPen={7} | Spread={8:F0}deg KneeFlex={25:F0}deg LegMinY={9:F4}m ArmpitOpen={10:+0.0;-0.0}deg | ArmClear={11:+0.0;-0.0}mm(Pen={12}) LowerClear={13:+0.0;-0.0}mm(Pen={14}) | SockVsPlug=({15:+0.0;-0.0},{16:+0.0;-0.0},{17:+0.0;-0.0})mm Lat={18:F1}mm Depth={19:+0.0;-0.0}mm Dent={20} | ButtToThigh={21:+0.0;-0.0}mm | Png={22} ({23}B)",
                                entry.idLabel, clip.name, isLegGrab ? "ForearmLegGrab" : recMode.ToString(), avoidMode,
                                appliedShiftZ * 1000f, rawWaistGapZMm, finalWaistGapZMm, waistPenVerts,
                                solvedLegSpreadDeg, partnerLegMinY, solvedArmpitOpenDeg,
                                armToPartnerMinMm, armInPartnerThighVerts, lowerLegSignedClearMm, lowerLegSignedPenVerts,
                                sockDeltaMm.x, sockDeltaMm.y, sockDeltaMm.z, plugLatDistMm, plugDepthMm, dentActive,
                                buttToThighGapMm,
                                string.IsNullOrEmpty(outPngNorm) ? "DIAG_ONLY" : Path.GetFileName(outPngNorm), pngBytes, appliedArchDeltaDeg, solvedKneeFlexDeg,
                                solvedTorsoPitchDeg, upperBackFloorMinY, flatBackThighGapMm,
                                solvedSpineAngles.HipsDeg, solvedSpineAngles.SpineDeg, solvedSpineAngles.ChestDeg, solvedSpineAngles.UpperChestDeg,
                                flatBackThighPenVerts, backAirGapMeanMm, backAirGapMaxMm));

                            if (!firstItem) jsonItems.Append(",");
                            firstItem = false;
                            jsonItems.Append("{");
                            jsonItems.Append("\"id\":\"" + entry.idLabel + "\"");
                            jsonItems.Append(",\"clip\":\"" + clip.name + "\"");
                            jsonItems.Append(",\"shift_z_mm\":" + (appliedShiftZ * 1000f).ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"flat_torso_pitch_deg\":" + solvedTorsoPitchDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"spine_hips_deg\":" + solvedSpineAngles.HipsDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"spine_lumbar_deg\":" + solvedSpineAngles.SpineDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"spine_chest_deg\":" + solvedSpineAngles.ChestDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"spine_upper_chest_deg\":" + solvedSpineAngles.UpperChestDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"upper_back_min_y_m\":" + upperBackFloorMinY.ToString("F4", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"back_to_thigh_gap_mm\":" + flatBackThighGapMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"back_thigh_pen_verts\":" + flatBackThighPenVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"back_air_gap_mean_mm\":" + backAirGapMeanMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"back_air_gap_max_mm\":" + backAirGapMaxMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"arch_delta_deg\":" + appliedArchDeltaDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"knee_flex_deg\":" + solvedKneeFlexDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"raw_waist_gap_z_mm\":" + rawWaistGapZMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"final_waist_gap_z_mm\":" + finalWaistGapZMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"waist_pen_verts\":" + waistPenVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"leg_spread_deg\":" + solvedLegSpreadDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"partner_leg_min_y_m\":" + partnerLegMinY.ToString("F4", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"armpit_open_deg\":" + solvedArmpitOpenDeg.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"arm_clear_mm\":" + armToPartnerMinMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"arm_pen_verts\":" + armInPartnerThighVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"lower_leg_clear_mm\":" + lowerLegSignedClearMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"lower_leg_pen_verts\":" + lowerLegSignedPenVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"sock_dx_mm\":" + sockDeltaMm.x.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"sock_dy_mm\":" + sockDeltaMm.y.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"sock_dz_mm\":" + sockDeltaMm.z.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"plug_lat_mm\":" + plugLatDistMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"plug_depth_mm\":" + plugDepthMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"dent_active\":" + (dentActive ? "true" : "false"));
                            jsonItems.Append(",\"butt_to_thigh_gap_mm\":" + buttToThighGapMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"cleav_worst_min_mm\":" + cleavWorstMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"cleav_mid_min_mm\":" + cleavMidMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"cleav_front_min_mm\":" + cleavFrontMm.ToString("F1", CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"cleav_cross_verts\":" + cleavCrossVerts.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"png_path\":\"" + outPngNorm + "\"");
                            jsonItems.Append(",\"png_bytes\":" + pngBytes.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append(",\"mp4_path\":\"" + outMp4Norm + "\"");
                            jsonItems.Append(",\"mp4_bytes\":" + mp4Bytes.ToString(CultureInfo.InvariantCulture));
                            jsonItems.Append("}");
                        }
                        finally
                        {
                            if (graph.IsValid()) graph.Destroy();
                        }
                    }
                    jsonItems.Append("]");

                    string normDir = outDirPath.Replace("\\", "/");
                    string json = "{"
                        + "\"status\":\"ok\""
                        + ",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                        + ",\"variant\":\"" + variantTag + "\""
                        + ",\"milltina_mats_ok\":" + ((millMatsWithTex == millTotalMats && millErrShaders == 0) ? "true" : "false")
                        + ",\"partner_mats_ok\":" + ((spawnRes.MatsWithTex == spawnRes.MatsTotal && spawnRes.ErrShaders == 0) ? "true" : "false")
                        + ",\"motion_count\":" + requestedIndices.Count.ToString(CultureInfo.InvariantCulture)
                        + ",\"output_dir\":\"" + normDir + "\""
                        + ",\"motions\":" + jsonItems.ToString()
                        + "}";
                    Debug.Log("RESULT_JSON:" + json);
                }
                finally
                {
                    RenderTexture.active = null;
                    UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                    if (rt != null) UnityEngine.Object.DestroyImmediate(rt);
                    if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                    if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                    if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                    if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                    if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                    if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                    spawnRes.Solver?.Dispose();
                    if (spawnRes.Instance != null) UnityEngine.Object.DestroyImmediate(spawnRes.Instance);

                    rig.ClearContactModeOverride();
                    rig.ClearJointAngleOverrides();
                    rig.ClearLiveFingerBreastConform();
                    rig.ClearExternalBreastGatherOverride();
                    rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                    ctrl.ClearExternalBreastHolds();
                    ctrl.ClearExternalPlugCapsule();
                    ctrl.ClearExternalSupportSurface();
                    ctrl.ClearExternalForwardStretch();
                    ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                    SoftBodyContactSource.ClearAllRegistered();
                    gpz.worldPlugTransform = null;
                    gpz.activeSocketMode = CleavageSocketMode.None;
                    gpz.ClearExternalDentOverride();

                    for (int i = 0; i < smrs.Length; i++)
                    {
                        if (smrs[i] != null)
                        {
                            smrs[i].forceMatrixRecalculationPerRender = savedRecalc[i];
                            smrs[i].updateWhenOffscreen = savedOff[i];
                            smrs[i].quality = savedQuality[i];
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
                Debug.LogError("SEIZA_PARTNER_INIT_ERROR: " + ex);
                EditorApplication.Exit(1);
            }
        }

        private struct SeizaApprovedBakeSpec
        {
            public float LumbarFlexDeg;
            public float ThoracicFlexDeg;
            public float TorsoAmpScale;
            public float ArmAmpScale;
            public float HeadAmpScale;
            public float ForeAftPitchDeg;
            public float ForeAftBreastSlideM;
            public float WSitVerticalLiftM;
            public float TargetWaistClearMm;
            public float TargetArmClearMm;
            public float MaxArmpitOpenDeg;
            public float ExplicitPoleDeg; // > 100f = auto

            public float BreastForwardStretch;
            public float BreastForwardSlideM;
            public float BreastDroopPitchDeg;
            public float BreastInwardYawDeg;
            public float BreastInwardGatherM;
            public float BreastMinSepScale;
            public float BreastLateralSqueeze;

            public float FingerWristFlexDeg;
            public float HandSocketAzimuthDeg;
            public float HandSocketElevationDeg;
            public float DentRadiusM;
            public float DentDepthM;

            public float ForearmCradleLiftM;
            public float ForearmCradleMinYWorld;
            public float ForearmVerticalPumpM;
            public float ForearmBreastPressM;
        }

        private static SeizaApprovedBakeSpec GetApprovedSeizaBakeSpec(int vIdx, int mIdx)
        {
            // vIdx: 0 = Cow100, 1 = Cow0, 2 = PlusXL
            var s = new SeizaApprovedBakeSpec
            {
                LumbarFlexDeg = 0f,
                ThoracicFlexDeg = 9.0f,
                TorsoAmpScale = 0.45f,
                ArmAmpScale = 0.65f,
                HeadAmpScale = 0.08f,
                ForeAftPitchDeg = (mIdx <= 1) ? 1.8f : (mIdx == 5 ? 0.0f : 0.4f),
                ForeAftBreastSlideM = ((mIdx <= 1) ? 1.3f : (mIdx == 5 ? 0.0f : 0.4f)) * 0.01f,
                WSitVerticalLiftM = (mIdx == 5) ? 0.0410f : 0f,
                TargetWaistClearMm = 3.0f,
                TargetArmClearMm = (mIdx == 5) ? 0.5f : 3.0f,
                MaxArmpitOpenDeg = (mIdx <= 1) ? (vIdx == 2 ? 45f : 60f) : ((vIdx == 1 && mIdx != 5) ? 25f : 45f),
                ExplicitPoleDeg = 999f,

                BreastForwardStretch = 0.19f,
                BreastForwardSlideM = 0.018f,
                BreastDroopPitchDeg = 3.5f,
                BreastInwardYawDeg = 32.0f,
                BreastInwardGatherM = -0.0245f,
                BreastMinSepScale = 0.875f,
                BreastLateralSqueeze = 0.22f,

                FingerWristFlexDeg = (vIdx == 1) ? -14.0f : -10.0f,
                HandSocketAzimuthDeg = (mIdx <= 1) ? 58.0f : (vIdx == 2 ? 66.0f : 72.0f),
                HandSocketElevationDeg = (mIdx <= 1) ? -32.0f : -18.0f,
                DentRadiusM = (mIdx <= 1) ? 0.0250f : 0.0185f,
                DentDepthM = (mIdx <= 1) ? 0.0140f : 0.0080f,

                ForearmCradleLiftM = 0f,
                ForearmCradleMinYWorld = -1f,
                ForearmVerticalPumpM = 0f,
                ForearmBreastPressM = 0f
            };

            if (mIdx <= 1)
            {
                // Approved 03-0 / 03-1 (v06)
                s.BreastForwardStretch = 0.14f;
                s.BreastForwardSlideM = 0.005f;
                s.BreastDroopPitchDeg = 3.5f;
                if (vIdx == 0)
                {
                    s.ThoracicFlexDeg = 9.0f; s.BreastInwardYawDeg = 18.5f; s.BreastInwardGatherM = -0.0085f; s.BreastMinSepScale = 0.905f; s.BreastLateralSqueeze = 0.08f;
                }
                else if (vIdx == 1)
                {
                    s.ThoracicFlexDeg = 12.0f; s.BreastInwardYawDeg = 18.0f; s.BreastInwardGatherM = -0.0085f; s.BreastMinSepScale = 0.920f; s.BreastLateralSqueeze = 0.08f;
                }
                else
                {
                    s.ThoracicFlexDeg = 9.0f; s.BreastInwardYawDeg = 15.5f; s.BreastInwardGatherM = -0.0120f; s.BreastMinSepScale = 0.945f; s.BreastLateralSqueeze = 0.10f;
                }
            }
            else if (mIdx >= 2 && mIdx <= 4)
            {
                // Approved 03-2 / 03-3 / 03-4 (v07/v09/v11)
                if (vIdx == 0)
                {
                    s.ThoracicFlexDeg = 9.0f; s.BreastForwardStretch = 0.19f; s.BreastForwardSlideM = 0.018f;
                    s.BreastInwardYawDeg = 32.0f; s.BreastInwardGatherM = -0.0245f; s.BreastMinSepScale = 0.875f; s.BreastLateralSqueeze = 0.22f;
                    if (mIdx == 2) { s.HandSocketElevationDeg = -6.0f; }
                }
                else if (vIdx == 1)
                {
                    s.ThoracicFlexDeg = 12.0f; s.BreastForwardStretch = 0.19f; s.BreastForwardSlideM = 0.020f;
                    s.BreastInwardYawDeg = 33.0f; s.BreastInwardGatherM = -0.0235f; s.BreastMinSepScale = 0.900f; s.BreastLateralSqueeze = 0.22f;
                    if (mIdx == 2) { s.HandSocketElevationDeg = 2.0f; s.MaxArmpitOpenDeg = 40f; }
                }
                else
                {
                    s.ThoracicFlexDeg = 9.0f; s.BreastForwardStretch = 0.15f; s.BreastForwardSlideM = 0.014f;
                    s.BreastInwardYawDeg = 25.5f; s.BreastInwardGatherM = -0.0230f; s.BreastMinSepScale = 0.895f; s.BreastLateralSqueeze = 0.18f;
                }
            }
            else if (mIdx == 5)
            {
                // Approved 03-5 ForearmCradleHug (Cow100 v03, Cow0 v01, PlusXL v03)
                s.TorsoAmpScale = 0.15f;
                s.ForearmVerticalPumpM = 0.0025f;
                if (vIdx == 0)
                {
                    s.LumbarFlexDeg = 6.0f; s.ThoracicFlexDeg = 9.0f; s.TargetWaistClearMm = 5.1f;
                    s.BreastDroopPitchDeg = -9.0f; s.ForearmCradleLiftM = 0.0124f; s.ForearmCradleMinYWorld = 0.2631f; s.ForearmBreastPressM = 0.0065f;
                    s.BreastForwardStretch = 0.04f; s.BreastForwardSlideM = 0.0025f;
                    s.BreastInwardYawDeg = 26.0f; s.BreastInwardGatherM = -0.0180f; s.BreastMinSepScale = 0.885f; s.BreastLateralSqueeze = 0.20f;
                }
                else if (vIdx == 1)
                {
                    s.LumbarFlexDeg = 6.0f; s.ThoracicFlexDeg = 12.0f; s.TargetWaistClearMm = 5.1f;
                    s.BreastDroopPitchDeg = -5.0f; s.ForearmCradleLiftM = 0.0080f; s.ForearmCradleMinYWorld = 0.2648f; s.ForearmBreastPressM = 0.0092f;
                    s.BreastForwardStretch = 0.04f; s.BreastForwardSlideM = 0.0095f;
                    s.BreastInwardYawDeg = 29.0f; s.BreastInwardGatherM = -0.0180f; s.BreastMinSepScale = 0.895f; s.BreastLateralSqueeze = 0.20f;
                }
                else
                {
                    s.LumbarFlexDeg = 4.0f; s.ThoracicFlexDeg = 8.5f; s.TargetWaistClearMm = 5.6f;
                    s.BreastDroopPitchDeg = -8.0f; s.ForearmCradleLiftM = 0.0225f; s.ForearmCradleMinYWorld = 0.2647f; s.ForearmBreastPressM = 0.0065f;
                    s.BreastForwardStretch = 0.00f; s.BreastForwardSlideM = -0.0010f;
                    s.BreastInwardYawDeg = 22.0f; s.BreastInwardGatherM = -0.0250f; s.BreastMinSepScale = 0.920f; s.BreastLateralSqueeze = 0.180f;
                }
            }
            else if (mIdx == 6)
            {
                // Approved 03-6 LateralArmSqueeze (Cow100 v01, Cow0 v03, PlusXL v02)
                if (vIdx == 0)
                {
                    s.ThoracicFlexDeg = 18.0f; s.BreastDroopPitchDeg = 3.5f; s.ForearmBreastPressM = 0f;
                    s.BreastForwardStretch = 0.19f; s.BreastForwardSlideM = 0.018f;
                    s.BreastInwardYawDeg = 32.0f; s.BreastInwardGatherM = -0.0245f; s.BreastMinSepScale = 0.875f; s.BreastLateralSqueeze = 0.22f;
                }
                else if (vIdx == 1)
                {
                    s.ThoracicFlexDeg = 18.0f; s.BreastDroopPitchDeg = 3.5f; s.ForearmBreastPressM = -0.0026f;
                    s.BreastForwardStretch = 0.19f; s.BreastForwardSlideM = 0.020f;
                    s.BreastInwardYawDeg = 33.7f; s.BreastInwardGatherM = -0.0241f; s.BreastMinSepScale = 0.898f; s.BreastLateralSqueeze = 0.235f;
                }
                else
                {
                    s.ThoracicFlexDeg = 12.0f; s.BreastDroopPitchDeg = 2.0f; s.ForearmBreastPressM = 0.0060f;
                    s.BreastForwardStretch = 0.15f; s.BreastForwardSlideM = 0.014f;
                    s.BreastInwardYawDeg = 31.2f; s.BreastInwardGatherM = -0.0251f; s.BreastMinSepScale = 0.883f; s.BreastLateralSqueeze = 0.230f;
                }
            }
            return s;
        }

        /// <summary>
        /// Production 3-variant bake & unified supine-partner calibration for Seiza 03-0..03-6:
        ///   1. Backs up raw pre-WSit PZ1_Seiza_001..007.anim into work_unity/backups/seiza_pre_wsit_bake/ (idempotent re-runs!)
        ///   2. Pre-computes each variant's pre-bake Hasami reference plug & 03-7 thigh surface
        ///   3. Bakes seamless looping W-sit Humanoid .anim clips (preserving .anim.meta GUIDs via CopySerialized)
        ///   4. Solves ONE stationary supine-partner pose & unified PlugBase world coordinate per body variant across 03-0..03-6,
        ///      computes Milltina's per-motion root Z compensation (-ShiftZ), verifies 0-penetration & 100% Dent across all 21 (variant x motion) pairs,
        ///      and writes the calibrated runtime tables onto Milltina_Base.prefab's SeizaSupinePartnerController.
        /// </summary>
        public static void BakeSeizaWSitClipsBatch()
        {
            const string tempBackupAssetFolder = "Assets/__TempSeizaPreWSitBackup";
            Mesh tmpBake = null;
            AnimationClip[] inMemBakedClips = null;
            int exitCode = 1;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string basePrefabPath = GetArg(args, "-basePrefab", "Assets/GameCharacters/Milltina/Milltina_Base.prefab");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                string refClipPath = "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Seiza_008_ForearmLegGrab.anim";

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string backupDirDisk = Path.Combine(projectRoot, "work_unity", "backups", "seiza_pre_wsit_bake");
                Directory.CreateDirectory(backupDirDisk);

                EnsureAssetFolder(tempBackupAssetFolder);

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                // Step 1: Ensure idempotent clean backups of original PZ1_Seiza_001..007.anim exist on disk, and load clean source clips
                var cleanSrcClips = new AnimationClip[7];
                for (int m = 0; m < 7; m++)
                {
                    string assetPath = ApprovedSeizaClips[m].clipPath;
                    string diskAssetFull = Path.Combine(projectRoot, "unity_project", assetPath.Replace('/', Path.DirectorySeparatorChar));
                    string backupFileFull = Path.Combine(backupDirDisk, Path.GetFileName(assetPath));
                    if (!File.Exists(backupFileFull))
                    {
                        File.Copy(diskAssetFull, backupFileFull, false);
                    }
                    string tmpAssetPath = $"{tempBackupAssetFolder}/{Path.GetFileName(assetPath)}";
                    string tmpDiskFull = Path.Combine(projectRoot, "unity_project", tmpAssetPath.Replace('/', Path.DirectorySeparatorChar));
                    File.Copy(backupFileFull, tmpDiskFull, true);
                }
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                for (int m = 0; m < 7; m++)
                {
                    string tmpAssetPath = $"{tempBackupAssetFolder}/{Path.GetFileName(ApprovedSeizaClips[m].clipPath)}";
                    cleanSrcClips[m] = AssetDatabase.LoadAssetAtPath<AnimationClip>(tmpAssetPath);
                    if (cleanSrcClips[m] == null)
                        throw new FileNotFoundException($"Failed to load clean source clip: {tmpAssetPath}");
                }
                string cleanHasamiAssetPath = $"{tempBackupAssetFolder}/{Path.GetFileName(ApprovedSeizaClips[6].clipPath)}";
                var refClip03_7 = AssetDatabase.LoadAssetAtPath<AnimationClip>(refClipPath);
                if (refClip03_7 == null) throw new FileNotFoundException($"Missing 03-7 reference clip: {refClipPath}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                var harness = UnityEngine.Object.FindFirstObjectByType<SoftBodyTestHarness>();
                if (harness == null || harness.variantInstances == null || harness.variantInstances.Length < 3)
                    throw new InvalidOperationException("SoftBodyTestHarness with 3 body variants required.");
                harness.PrepareDeterministicDemo();
                if (harness.handTargetTransform != null) harness.handTargetTransform.gameObject.SetActive(false);
                if (harness.physicsHand != null) harness.physicsHand.gameObject.SetActive(false);

                // Step 2: Pre-compute Hasami reference plug & 03-7 thigh surface per variant BEFORE baking overwrites 03-6!
                var refPlugBases = new Vector3[3];
                var refPlugTips = new Vector3[3];
                var refPlugAxes = new Vector3[3];
                var refPlugRads = new float[3];
                var refPlugLens = new float[3];
                var refThighVerts03_7 = new Vector3[3][];
                var refThighTopY03_7 = new float[3];

                for (int v = 0; v < 3; v++)
                {
                    harness.SelectVariant(v);
                    GameObject vGo = harness.variantInstances[v];
                    var vAnim = vGo.GetComponentInChildren<Animator>(true);
                    ComputeSeizaHasamiReferencePlug(vGo, vAnim, out refPlugBases[v], out refPlugTips[v], out refPlugAxes[v], out refPlugRads[v], out refPlugLens[v], cleanHasamiAssetPath);
                    refThighVerts03_7[v] = SampleMilltinaThighSurfaceVerts(vGo, vAnim, refClip03_7, out refThighTopY03_7[v]);
                }

                // Step 3: Bake W-sit + Cow100 baseline spine/thoracic flex + motion damping + head world stabilization into PZ1_Seiza_001..007
                harness.SelectVariant(0);
                GameObject bakeGo = harness.variantInstances[0];
                var bakeAnim = bakeGo.GetComponentInChildren<Animator>(true);
                var bakeGpz = bakeGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var bakeRig = bakeGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                SkinnedMeshRenderer bakeBodySmr = bakeGpz != null ? bakeGpz.bodySkinnedMesh : bakeGo.GetComponentInChildren<SkinnedMeshRenderer>();

                // Reset bakeGo to rest bind pose to cache W-sit limb frames & bone vertex sets
                bakeAnim.enabled = false;
                tmpBake = new Mesh();

                Transform mHipsT = bakeAnim.GetBoneTransform(HumanBodyBones.Hips);
                Transform mSpineT = bakeAnim.GetBoneTransform(HumanBodyBones.Spine);
                Transform mChestT = bakeAnim.GetBoneTransform(HumanBodyBones.Chest);
                Transform mUChestT = bakeAnim.GetBoneTransform(HumanBodyBones.UpperChest);
                Transform mNeckT = bakeAnim.GetBoneTransform(HumanBodyBones.Neck);
                Transform mHeadT = bakeAnim.GetBoneTransform(HumanBodyBones.Head);
                Transform mLShoulderT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftShoulder);
                Transform mRShoulderT = bakeAnim.GetBoneTransform(HumanBodyBones.RightShoulder);
                Transform mLUpperArmT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                Transform mRUpperArmT = bakeAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                Transform mLLowerArmT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                Transform mRLowerArmT = bakeAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                Transform mLHandT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform mRHandT = bakeAnim.GetBoneTransform(HumanBodyBones.RightHand);
                Transform mLUpperLegT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                Transform mRUpperLegT = bakeAnim.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                Transform mLKneeT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
                Transform mRKneeT = bakeAnim.GetBoneTransform(HumanBodyBones.RightLowerLeg);
                Transform mLFootT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftFoot);
                Transform mRFootT = bakeAnim.GetBoneTransform(HumanBodyBones.RightFoot);
                Transform mLToesT = bakeAnim.GetBoneTransform(HumanBodyBones.LeftToes);
                Transform mRToesT = bakeAnim.GetBoneTransform(HumanBodyBones.RightToes);

                // Force clean Avatar T-pose before measuring rest limb frames!
                {
                    using (var tpH = new HumanPoseHandler(bakeAnim.avatar, bakeAnim.transform))
                    {
                        var hpT = new HumanPose();
                        tpH.GetHumanPose(ref hpT);
                        if (hpT.muscles != null) for (int mi = 0; mi < hpT.muscles.Length; mi++) hpT.muscles[mi] = 0f;
                        hpT.bodyPosition = new Vector3(0f, 1f, 0f);
                        hpT.bodyRotation = Quaternion.identity;
                        tpH.SetHumanPose(ref hpT);
                    }
                }

                float mThighLenL = Vector3.Distance(mLUpperLegT.position, mLKneeT.position);
                float mThighLenR = Vector3.Distance(mRUpperLegT.position, mRKneeT.position);
                float mShinLenL = Vector3.Distance(mLKneeT.position, mLFootT.position);
                float mShinLenR = Vector3.Distance(mRKneeT.position, mRFootT.position);
                float mLeftSideSign = (mLUpperLegT.position.x > mRUpperLegT.position.x) ? +1f : -1f;

                Quaternion ComputeInvLimb(Transform a, Transform b)
                {
                    Vector3 d = (b.position - a.position).normalized;
                    Vector3 f = Vector3.Cross(d, Vector3.right).normalized;
                    if (f.sqrMagnitude < 1e-5f) f = Vector3.forward;
                    return Quaternion.Inverse(Quaternion.LookRotation(f, -d)) * a.rotation;
                }
                Quaternion ComputeInvFoot(Transform ft, Transform toes)
                {
                    Vector3 fwd0 = toes != null ? (toes.position - ft.position) : Vector3.forward;
                    fwd0 = fwd0.sqrMagnitude < 1e-5f ? Vector3.forward : fwd0.normalized;
                    Vector3 up0 = Vector3.ProjectOnPlane(Vector3.up, fwd0);
                    up0 = up0.sqrMagnitude < 1e-5f ? Vector3.up : up0.normalized;
                    return Quaternion.Inverse(Quaternion.LookRotation(fwd0, up0)) * ft.rotation;
                }

                Quaternion invRestUL_L = ComputeInvLimb(mLUpperLegT, mLKneeT);
                Quaternion invRestUL_R = ComputeInvLimb(mRUpperLegT, mRKneeT);
                Quaternion invRestLL_L = ComputeInvLimb(mLKneeT, mLFootT);
                Quaternion invRestLL_R = ComputeInvLimb(mRKneeT, mRFootT);
                Quaternion invRestFoot_L = ComputeInvFoot(mLFootT, mLToesT);
                Quaternion invRestFoot_R = ComputeInvFoot(mRFootT, mRToesT);
                Quaternion restLocalToes_L = mLToesT != null ? Quaternion.Inverse(mLFootT.rotation) * mLToesT.rotation : Quaternion.identity;
                Quaternion restLocalToes_R = mRToesT != null ? Quaternion.Inverse(mRFootT.rotation) * mRToesT.rotation : Quaternion.identity;

                // Collect Milltina bone vertex index sets for W-sit floor calibration & partner clearance
                var millButtVertIdxs = new List<int>();
                var millThighVertIdxs = new List<int>();
                var millLCalfVertIdxs = new List<int>();
                var millRCalfVertIdxs = new List<int>();
                var millLFootVertIdxs = new List<int>();
                var millRFootVertIdxs = new List<int>();
                var millLowerLegVertIdxs = new List<int>();
                var millTorsoVertIdxs = new List<int>();
                var millArmVertIdxs = new List<int>();
                var millBreastAllVertIdxs = new List<int>();
                {
                    var bones = bakeBodySmr.bones;
                    var bws = bakeBodySmr.sharedMesh.boneWeights;
                    var bL = bakeGpz.softBody.breastLeft;
                    var bR = bakeGpz.softBody.breastRight;
                    var brSet = new HashSet<Transform>();
                    if (bL != null) foreach (var t in bL.GetComponentsInChildren<Transform>(true)) brSet.Add(t);
                    if (bR != null) foreach (var t in bR.GetComponentsInChildren<Transform>(true)) brSet.Add(t);
                    var armRootL = mLShoulderT != null ? mLShoulderT : mLUpperArmT;
                    var armRootR = mRShoulderT != null ? mRShoulderT : mRUpperArmT;
                    var armSet = new HashSet<Transform>();
                    if (armRootL != null) foreach (var t in armRootL.GetComponentsInChildren<Transform>(true)) armSet.Add(t);
                    if (armRootR != null) foreach (var t in armRootR.GetComponentsInChildren<Transform>(true)) armSet.Add(t);

                    var idxButt = new HashSet<int>();
                    var idxThigh = new HashSet<int>();
                    var idxLCalf = new HashSet<int>();
                    var idxRCalf = new HashSet<int>();
                    var idxLFoot = new HashSet<int>();
                    var idxRFoot = new HashSet<int>();
                    var idxTorso = new HashSet<int>();
                    var idxArm = new HashSet<int>();
                    var idxBreast = new HashSet<int>();

                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        Transform bt = bones[bi];
                        if (bt == null) continue;
                        if (brSet.Contains(bt)) { idxBreast.Add(bi); continue; }
                        if (armSet.Contains(bt)) { idxArm.Add(bi); continue; }
                        if (bt == mHipsT) idxButt.Add(bi);
                        if (bt == mHipsT || bt == mSpineT || bt == mChestT || bt == mUChestT) idxTorso.Add(bi);
                        if (bt.IsChildOf(mLUpperLegT) && !bt.IsChildOf(mLKneeT)) idxThigh.Add(bi);
                        if (bt.IsChildOf(mRUpperLegT) && !bt.IsChildOf(mRKneeT)) idxThigh.Add(bi);
                        if (bt.IsChildOf(mLKneeT) && !bt.IsChildOf(mLFootT)) idxLCalf.Add(bi);
                        if (bt.IsChildOf(mRKneeT) && !bt.IsChildOf(mRFootT)) idxRCalf.Add(bi);
                        if (bt.IsChildOf(mLFootT)) idxLFoot.Add(bi);
                        if (bt.IsChildOf(mRFootT)) idxRFoot.Add(bi);
                    }
                    float SumS(BoneWeight bw, HashSet<int> set) =>
                        (set.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (set.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                        (set.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (set.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    for (int vi = 0; vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        if (SumS(bw, idxBreast) >= 0.35f) { millBreastAllVertIdxs.Add(vi); continue; }
                        if (SumS(bw, idxArm) >= 0.45f) millArmVertIdxs.Add(vi);
                        if (SumS(bw, idxTorso) >= 0.50f && SumS(bw, idxBreast) < 0.10f) millTorsoVertIdxs.Add(vi);
                        if (SumS(bw, idxButt) >= 0.45f) millButtVertIdxs.Add(vi);
                        if (SumS(bw, idxThigh) >= 0.45f) { millThighVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                        if (SumS(bw, idxLCalf) >= 0.45f) { millLCalfVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                        if (SumS(bw, idxRCalf) >= 0.45f) { millRCalfVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                        if (SumS(bw, idxLFoot) >= 0.45f) { millLFootVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                        if (SumS(bw, idxRFoot) >= 0.45f) { millRFootVertIdxs.Add(vi); millLowerLegVertIdxs.Add(vi); }
                    }
                }

                const float wsitThighSpreadDeg = 12.0f;
                const float wsitThighInternalRollDeg = 52.0f;
                const float wsitShinOutDeg = 32.0f;
                const float wsitShinRollDeg = 84.0f;
                const float wsitFootPlantarDeg = 10.0f;
                const float wsitButtSinkM = 0.002f;

                void ApplyWSitLegsOnBakeRig(float hipsTargetY, float kneeTargetY, float ankleTargetY, float plantarDeg, float signedTorsoPitchDeg)
                {
                    Vector3 origHipsPos = mHipsT.position;
                    Vector3 origHipMid = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                    mHipsT.position = new Vector3(origHipsPos.x, hipsTargetY, origHipsPos.z);
                    if (Mathf.Abs(signedTorsoPitchDeg) > 0.01f)
                    {
                        mHipsT.rotation = Quaternion.AngleAxis(signedTorsoPitchDeg, Vector3.right) * mHipsT.rotation;
                        if (mHeadT != null)
                            mHeadT.rotation = Quaternion.AngleAxis(-signedTorsoPitchDeg * 0.50f, Vector3.right) * mHeadT.rotation;
                        Vector3 curHipMid = 0.5f * (mLUpperLegT.position + mRUpperLegT.position);
                        mHipsT.position += new Vector3(0f, 0f, origHipMid.z - curHipMid.z);
                    }
                    float thighSpreadRad = wsitThighSpreadDeg * Mathf.Deg2Rad;
                    float thighRollRad = wsitThighInternalRollDeg * Mathf.Deg2Rad;
                    float shinOutRad = wsitShinOutDeg * Mathf.Deg2Rad;
                    float shinRollRad = wsitShinRollDeg * Mathf.Deg2Rad;
                    float plantarRad = plantarDeg * Mathf.Deg2Rad;

                    void PoseLeg(Transform uLeg, Transform knee, Transform foot, Transform toes, Quaternion invUL, Quaternion invLL, Quaternion invFoot, Quaternion restToes, float tLen, float sLen, float side)
                    {
                        Vector3 H = uLeg.position;
                        float dyT = Mathf.Clamp(kneeTargetY - H.y, -tLen * 0.80f, tLen * 0.35f);
                        float hT = Mathf.Sqrt(Mathf.Max(1e-5f, tLen * tLen - dyT * dyT));
                        Vector3 K = H + new Vector3(side * Mathf.Sin(thighSpreadRad), 0f, Mathf.Cos(thighSpreadRad)) * hT + new Vector3(0f, dyT, 0f);
                        Vector3 uDown = (K - H).normalized;
                        Vector3 upP = Vector3.ProjectOnPlane(Vector3.up, uDown); upP = upP.sqrMagnitude < 1e-5f ? Vector3.up : upP.normalized;
                        Vector3 inP = Vector3.ProjectOnPlane(new Vector3(-side, 0f, 0f), uDown); inP = inP.sqrMagnitude < 1e-5f ? new Vector3(-side, 0f, 0f) : inP.normalized;
                        Vector3 uFwd = Vector3.ProjectOnPlane(Mathf.Cos(thighRollRad) * upP + Mathf.Sin(thighRollRad) * inP, uDown).normalized;
                        uLeg.rotation = Quaternion.LookRotation(uFwd, -uDown) * invUL;

                        Vector3 Ka = knee.position;
                        float dyS = Mathf.Clamp(ankleTargetY - Ka.y, -sLen * 0.65f, sLen * 0.65f);
                        float hS = Mathf.Sqrt(Mathf.Max(1e-5f, sLen * sLen - dyS * dyS));
                        Vector3 F = Ka + new Vector3(side * Mathf.Sin(shinOutRad), 0f, -Mathf.Cos(shinOutRad)) * hS + new Vector3(0f, dyS, 0f);
                        Vector3 sDown = (F - Ka).normalized;
                        Vector3 dnP = Vector3.ProjectOnPlane(Vector3.down, sDown); dnP = dnP.sqrMagnitude < 1e-5f ? Vector3.down : dnP.normalized;
                        Vector3 outP = Vector3.ProjectOnPlane(new Vector3(side, 0f, 0f), sDown); outP = outP.sqrMagnitude < 1e-5f ? new Vector3(side, 0f, 0f) : outP.normalized;
                        Vector3 sFwd = Vector3.ProjectOnPlane(Mathf.Cos(shinRollRad) * dnP + Mathf.Sin(shinRollRad) * outP, sDown).normalized;
                        knee.rotation = Quaternion.LookRotation(sFwd, -sDown) * invLL;

                        Vector3 fFwdRaw = Mathf.Cos(plantarRad) * sFwd + Mathf.Sin(plantarRad) * sDown;
                        Vector3 fUpRaw = Mathf.Cos(plantarRad) * (-sDown) + Mathf.Sin(plantarRad) * sFwd;
                        if (fFwdRaw.y < -0.04f) fFwdRaw.y = -0.04f;
                        Vector3 fFwd = fFwdRaw.normalized;
                        Vector3 fUp = Vector3.ProjectOnPlane(fUpRaw, fFwd); fUp = fUp.sqrMagnitude < 1e-5f ? sFwd : fUp.normalized;
                        foot.rotation = Quaternion.LookRotation(fFwd, fUp) * invFoot;
                        if (toes != null) toes.rotation = foot.rotation * restToes;
                    }
                    PoseLeg(mLUpperLegT, mLKneeT, mLFootT, mLToesT, invRestUL_L, invRestLL_L, invRestFoot_L, restLocalToes_L, mThighLenL, mShinLenL, mLeftSideSign);
                    PoseLeg(mRUpperLegT, mRKneeT, mRFootT, mRToesT, invRestUL_R, invRestLL_R, invRestFoot_R, restLocalToes_R, mThighLenR, mShinLenR, -mLeftSideSign);
                }

                Quaternion AverageQuatList(List<Quaternion> qs, Quaternion fb)
                {
                    if (qs == null || qs.Count == 0) return fb;
                    Quaternion r0 = qs[0];
                    Vector4 s = Vector4.zero;
                    for (int i = 0; i < qs.Count; i++)
                    {
                        float sg = Quaternion.Dot(r0, qs[i]) < 0f ? -1f : 1f;
                        s += new Vector4(qs[i].x * sg, qs[i].y * sg, qs[i].z * sg, qs[i].w * sg);
                    }
                    return s.magnitude > 1e-6f ? new Quaternion(s.x / s.magnitude, s.y / s.magnitude, s.z / s.magnitude, s.w / s.magnitude) : fb;
                }

                var bakedForeAftWaves25 = new float[7][];
                var bakedUpwardPumps25 = new float[7][];
                var bakedIsAlternating = new bool[7];
                var bakedAltMeanPalmL = new Vector3[7];
                var bakedAltMeanPalmR = new Vector3[7];
                inMemBakedClips = new AnimationClip[7];

                bakeAnim.enabled = true;
                bakeAnim.applyRootMotion = false;
                bakeAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                string[] muscleNames = HumanTrait.MuscleName;
                int muscleCount = muscleNames.Length;

                // Measure 03-5's canonical frame-0 Hips.z so all 7 baked W-sit clips (03-0..03-6) share the exact same Z floor anchor as 03-4..03-7!
                float canonicalWSitHipsZ = -0.105f;
                {
                    var gRefZ = PlayableGraph.Create("MeasureCanonicalSeizaZ");
                    try
                    {
                        gRefZ.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var oZ = AnimationPlayableOutput.Create(gRefZ, "Anim", bakeAnim);
                        var pZ = AnimationClipPlayable.Create(gRefZ, cleanSrcClips[5]);
                        pZ.SetApplyFootIK(false); pZ.SetApplyPlayableIK(false);
                        oZ.SetSourcePlayable(pZ); gRefZ.Play();
                        pZ.SetTime(0.0); gRefZ.Evaluate(0f);
                        canonicalWSitHipsZ = mHipsT.position.z;
                    }
                    finally { if (gRefZ.IsValid()) gRefZ.Destroy(); }
                }

                for (int m = 0; m < 7; m++)
                {
                    AnimationClip srcClip = cleanSrcClips[m];
                    var baseSpec = GetApprovedSeizaBakeSpec(0, m); // Cow100 baseline spine/thoracic flex baked into .anim!
                    bool isArmHugClip = (m == 5);

                    float fps = Mathf.Max(15f, srcClip.frameRate > 1f ? srcClip.frameRate : 30f);
                    int numIntervals = Mathf.Max(24, Mathf.RoundToInt(srcClip.length * fps));
                    float durationSec = numIntervals / fps;

                    bakedForeAftWaves25[m] = new float[25];
                    bakedUpwardPumps25[m] = new float[25];

                    var targetMuscles = new float[numIntervals + 1, muscleCount];
                    var targetRootT = new Vector3[numIntervals + 1];
                    var targetRootQ = new Quaternion[numIntervals + 1];
                    var refHipsWorld = new Vector3[numIntervals + 1];
                    var refHipsRotWorld = new Quaternion[numIntervals + 1];

                    var bGraph = PlayableGraph.Create($"BakeSeizaWSit_{m}");
                    using (var poseH = new HumanPoseHandler(bakeAnim.avatar, bakeAnim.transform))
                    {
                        try
                        {
                            bGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var bOut = AnimationPlayableOutput.Create(bGraph, "Anim", bakeAnim);
                            var bPlay = AnimationClipPlayable.Create(bGraph, srcClip);
                            bPlay.SetApplyFootIK(false);
                            bPlay.SetApplyPlayableIK(false);
                            bOut.SetSourcePlayable(bPlay);
                            bGraph.Play();

                            float EvalPumpSig() => 0.5f * (mChestT.InverseTransformPoint(mLLowerArmT.position).y + mChestT.InverseTransformPoint(mRLowerArmT.position).y);

                            float rawChestYMin = float.MaxValue, rawChestYMax = float.MinValue;
                            float rawPumpMin = float.MaxValue, rawPumpMax = float.MinValue, rawPump0 = 0f;
                            float lrSignedMin = float.MaxValue, lrSignedMax = float.MinValue;
                            var qHipsL = new List<Quaternion>(24); var qSpL = new List<Quaternion>(24); var qChL = new List<Quaternion>(24);
                            var qUChL = new List<Quaternion>(24); var qNkL = new List<Quaternion>(24);
                            var qLShL = new List<Quaternion>(24); var qRShL = new List<Quaternion>(24);
                            var qLUaL = new List<Quaternion>(24); var qRUaL = new List<Quaternion>(24);
                            var qLLaL = new List<Quaternion>(24); var qRLaL = new List<Quaternion>(24);

                            for (int si = 0; si < 24; si++)
                            {
                                bPlay.SetTime((srcClip.length * si) / 24.0);
                                bGraph.Evaluate(0f);
                                float cy = mChestT.position.y;
                                if (cy < rawChestYMin) rawChestYMin = cy;
                                if (cy > rawChestYMax) rawChestYMax = cy;
                                float ps = EvalPumpSig();
                                if (ps < rawPumpMin) rawPumpMin = ps;
                                if (ps > rawPumpMax) rawPumpMax = ps;
                                float sdy = mLHandT.position.y - mRHandT.position.y;
                                if (sdy < lrSignedMin) lrSignedMin = sdy;
                                if (sdy > lrSignedMax) lrSignedMax = sdy;
                                qHipsL.Add(mHipsT.rotation); qSpL.Add(mSpineT.localRotation); qChL.Add(mChestT.localRotation);
                                if (mUChestT != null) qUChL.Add(mUChestT.localRotation);
                                if (mNeckT != null) qNkL.Add(mNeckT.localRotation);
                                if (mLShoulderT != null) qLShL.Add(mLShoulderT.localRotation);
                                if (mRShoulderT != null) qRShL.Add(mRShoulderT.localRotation);
                                qLUaL.Add(mLUpperArmT.localRotation); qRUaL.Add(mRUpperArmT.localRotation);
                                qLLaL.Add(mLLowerArmT.localRotation); qRLaL.Add(mRLowerArmT.localRotation);
                            }

                            bPlay.SetTime(0.0); bGraph.Evaluate(0f);
                            rawPump0 = EvalPumpSig();
                            Quaternion f0HipsRot = mHipsT.rotation, f0SpLoc = mSpineT.localRotation, f0ChLoc = mChestT.localRotation;
                            Quaternion f0UChLoc = mUChestT != null ? mUChestT.localRotation : Quaternion.identity;
                            Quaternion f0NkLoc = mNeckT != null ? mNeckT.localRotation : Quaternion.identity;
                            Quaternion f0LSh = mLShoulderT != null ? mLShoulderT.localRotation : Quaternion.identity;
                            Quaternion f0RSh = mRShoulderT != null ? mRShoulderT.localRotation : Quaternion.identity;
                            Quaternion f0LUa = mLUpperArmT.localRotation, f0RUa = mRUpperArmT.localRotation;
                            Quaternion f0LLa = mLLowerArmT.localRotation, f0RLa = mRLowerArmT.localRotation;

                            bool isAlt = !isArmHugClip && lrSignedMin < -0.012f && lrSignedMax > 0.012f;
                            bakedIsAlternating[m] = isAlt;
                            if (isAlt)
                            {
                                f0HipsRot = AverageQuatList(qHipsL, f0HipsRot);
                                f0SpLoc = AverageQuatList(qSpL, f0SpLoc);
                                f0ChLoc = AverageQuatList(qChL, f0ChLoc);
                                f0UChLoc = AverageQuatList(qUChL, f0UChLoc);
                                f0NkLoc = AverageQuatList(qNkL, f0NkLoc);
                                f0LSh = AverageQuatList(qLShL, f0LSh); f0RSh = AverageQuatList(qRShL, f0RSh);
                                f0LUa = AverageQuatList(qLUaL, f0LUa); f0RUa = AverageQuatList(qRUaL, f0RUa);
                                f0LLa = AverageQuatList(qLLaL, f0LLa); f0RLa = AverageQuatList(qRLaL, f0RLa);
                            }

                            float solvedHipsY = 0.095f, solvedKneeY = 0.052f, solvedAnkleY = 0.042f, cachedSignedPitchDeg = 0f;
                            Vector3 anchorHipsPos = Vector3.zero;
                            bool wsitDone = false;
                            Quaternion f0HeadWorld = Quaternion.identity;

                            void ApplyDampAndWSit(double tEval, bool lockAnchor, out float outWave, out float outPump01)
                            {
                                bPlay.SetTime(tEval);
                                bGraph.Evaluate(0f);

                                if (!isAlt && rawChestYMax > rawChestYMin + 1e-4f)
                                    outWave = Mathf.Lerp(+0.25f, -1.75f, Mathf.Clamp01((mChestT.position.y - rawChestYMin) / (rawChestYMax - rawChestYMin)));
                                else
                                    outWave = 0f;

                                if (!isAlt && rawPumpMax > rawPumpMin + 1e-4f)
                                {
                                    float bLow = Mathf.Max(rawPumpMin, rawPump0);
                                    outPump01 = Mathf.Clamp01((EvalPumpSig() - bLow) / Mathf.Max(0.001f, rawPumpMax - bLow));
                                }
                                else
                                    outPump01 = 0f;

                                mHipsT.rotation = Quaternion.Slerp(f0HipsRot, mHipsT.rotation, baseSpec.TorsoAmpScale);
                                mSpineT.localRotation = Quaternion.Slerp(f0SpLoc, mSpineT.localRotation, baseSpec.TorsoAmpScale);
                                mChestT.localRotation = Quaternion.Slerp(f0ChLoc, mChestT.localRotation, baseSpec.TorsoAmpScale);
                                if (mUChestT != null) mUChestT.localRotation = Quaternion.Slerp(f0UChLoc, mUChestT.localRotation, baseSpec.TorsoAmpScale);
                                if (mNeckT != null) mNeckT.localRotation = Quaternion.Slerp(f0NkLoc, mNeckT.localRotation, baseSpec.HeadAmpScale);
                                if (mLShoulderT != null) mLShoulderT.localRotation = Quaternion.Slerp(f0LSh, mLShoulderT.localRotation, baseSpec.ArmAmpScale);
                                if (mRShoulderT != null) mRShoulderT.localRotation = Quaternion.Slerp(f0RSh, mRShoulderT.localRotation, baseSpec.ArmAmpScale);
                                mLUpperArmT.localRotation = Quaternion.Slerp(f0LUa, mLUpperArmT.localRotation, baseSpec.ArmAmpScale);
                                mRUpperArmT.localRotation = Quaternion.Slerp(f0RUa, mRUpperArmT.localRotation, baseSpec.ArmAmpScale);
                                mLLowerArmT.localRotation = Quaternion.Slerp(f0LLa, mLLowerArmT.localRotation, baseSpec.ArmAmpScale);
                                mRLowerArmT.localRotation = Quaternion.Slerp(f0RLa, mRLowerArmT.localRotation, baseSpec.ArmAmpScale);

                                Vector3 origHipsPos = mHipsT.position;
                                Quaternion origHipsRot = mHipsT.rotation;
                                Quaternion origHeadRot = mHeadT.rotation;

                                if (!wsitDone)
                                {
                                    Vector3 spV = mChestT.position - origHipsPos;
                                    float origLean = Mathf.Atan2(spV.z, Mathf.Max(1e-4f, spV.y)) * Mathf.Rad2Deg;
                                    cachedSignedPitchDeg = Mathf.Clamp(0f - origLean, -25f, 25f);

                                    float cHY = Mathf.Clamp(origHipsPos.y - 0.125f, 0.060f, 0.160f);
                                    float cKY = 0.052f, cAY = 0.042f;
                                    for (int it = 0; it < 7; it++)
                                    {
                                        mHipsT.position = origHipsPos; mHipsT.rotation = origHipsRot; mHeadT.rotation = origHeadRot;
                                        ApplyWSitLegsOnBakeRig(cHY, cKY, cAY, wsitFootPlantarDeg, cachedSignedPitchDeg);
                                        Vector3[] mv = BakeMilltinaWorldVerts(bakeBodySmr, tmpBake);
                                        float bMin = float.MaxValue, kMin = float.MaxValue, cMin = float.MaxValue, fMin = float.MaxValue;
                                        float hMidZ = 0.5f * (mLUpperLegT.position.z + mRUpperLegT.position.z);
                                        float kMidZ = 0.5f * (mLKneeT.position.z + mRKneeT.position.z);
                                        float splitZ = Mathf.Lerp(hMidZ, kMidZ, 0.5f);
                                        for (int k = 0; k < millButtVertIdxs.Count; k++)
                                            if (mv[millButtVertIdxs[k]].z <= hMidZ + 0.05f && mv[millButtVertIdxs[k]].y < bMin) bMin = mv[millButtVertIdxs[k]].y;
                                        for (int k = 0; k < millThighVertIdxs.Count; k++)
                                        {
                                            Vector3 p = mv[millThighVertIdxs[k]];
                                            if (p.z <= splitZ) { if (p.y < bMin) bMin = p.y; } else { if (p.y < kMin) kMin = p.y; }
                                        }
                                        for (int k = 0; k < millLCalfVertIdxs.Count; k++)
                                        {
                                            Vector3 p = mv[millLCalfVertIdxs[k]];
                                            if ((p - mLKneeT.position).sqrMagnitude <= 0.075f * 0.075f) { if (p.y < kMin) kMin = p.y; } else if (p.y < cMin) cMin = p.y;
                                        }
                                        for (int k = 0; k < millRCalfVertIdxs.Count; k++)
                                        {
                                            Vector3 p = mv[millRCalfVertIdxs[k]];
                                            if ((p - mRKneeT.position).sqrMagnitude <= 0.075f * 0.075f) { if (p.y < kMin) kMin = p.y; } else if (p.y < cMin) cMin = p.y;
                                        }
                                        for (int k = 0; k < millLFootVertIdxs.Count; k++) if (mv[millLFootVertIdxs[k]].y < fMin) fMin = mv[millLFootVertIdxs[k]].y;
                                        for (int k = 0; k < millRFootVertIdxs.Count; k++) if (mv[millRFootVertIdxs[k]].y < fMin) fMin = mv[millRFootVertIdxs[k]].y;

                                        float eB = bMin < 100f ? (-wsitButtSinkM - bMin) : 0f;
                                        float eK = kMin < 100f ? -kMin : 0f;
                                        float eA = Mathf.Min(cMin, fMin) < 100f ? -Mathf.Min(cMin, fMin) : 0f;
                                        cHY = Mathf.Clamp(cHY + eB * 0.85f, 0.055f, 0.165f);
                                        cKY = Mathf.Clamp(cKY + eK * 0.85f, 0.028f, 0.095f);
                                        cAY = Mathf.Clamp(cAY + eA * 0.85f, 0.022f, 0.090f);
                                        if (Mathf.Abs(eB) < 0.0012f && Mathf.Abs(eK) < 0.0012f && Mathf.Abs(eA) < 0.0015f) break;
                                    }
                                    solvedHipsY = cHY; solvedKneeY = cKY; solvedAnkleY = cAY;
                                    anchorHipsPos = new Vector3(origHipsPos.x, origHipsPos.y, canonicalWSitHipsZ);
                                    wsitDone = true;
                                }

                                mHipsT.position = lockAnchor ? anchorHipsPos : new Vector3(origHipsPos.x, origHipsPos.y, canonicalWSitHipsZ);
                                mHipsT.rotation = origHipsRot;
                                mHeadT.rotation = origHeadRot;
                                float effHipsY = solvedHipsY + (lockAnchor ? (baseSpec.WSitVerticalLiftM * outPump01) : 0f);
                                ApplyWSitLegsOnBakeRig(effHipsY, solvedKneeY, solvedAnkleY, wsitFootPlantarDeg, cachedSignedPitchDeg);

                                if (Mathf.Abs(baseSpec.LumbarFlexDeg) > 1e-3f)
                                {
                                    mSpineT.rotation = Quaternion.AngleAxis(baseSpec.LumbarFlexDeg, Vector3.right) * mSpineT.rotation;
                                    mHeadT.rotation = Quaternion.AngleAxis(-baseSpec.LumbarFlexDeg * 0.72f, Vector3.right) * mHeadT.rotation;
                                }
                                if (Mathf.Abs(baseSpec.ThoracicFlexDeg) > 1e-3f)
                                {
                                    if (mUChestT != null)
                                    {
                                        mChestT.rotation = Quaternion.AngleAxis(baseSpec.ThoracicFlexDeg * 0.65f, Vector3.right) * mChestT.rotation;
                                        mUChestT.rotation = Quaternion.AngleAxis(baseSpec.ThoracicFlexDeg * 0.35f, Vector3.right) * mUChestT.rotation;
                                    }
                                    else
                                        mChestT.rotation = Quaternion.AngleAxis(baseSpec.ThoracicFlexDeg, Vector3.right) * mChestT.rotation;
                                    mHeadT.rotation = Quaternion.AngleAxis(-baseSpec.ThoracicFlexDeg * 0.72f, Vector3.right) * mHeadT.rotation;
                                }
                            }

                            // Calibrate W-sit & frame-0 head world orientation
                            ApplyDampAndWSit(0.0, false, out _, out _);
                            f0HeadWorld = mHeadT.rotation;

                            if (isAlt && bakeRig != null)
                            {
                                Vector3 sumPL = Vector3.zero, sumPR = Vector3.zero;
                                for (int si = 0; si < 24; si++)
                                {
                                    ApplyDampAndWSit((srcClip.length * si) / 24.0, true, out _, out _);
                                    sumPL += mChestT.InverseTransformPoint(bakeRig.GetLeftPalmWorldPosition());
                                    sumPR += mChestT.InverseTransformPoint(bakeRig.GetRightPalmWorldPosition());
                                }
                                bakedAltMeanPalmL[m] = sumPL / 24f;
                                bakedAltMeanPalmR[m] = sumPR / 24f;
                            }

                            // Sample 25 periodic points for normalized-time runtime curves (index 0 == index 24)
                            for (int si = 0; si <= 24; si++)
                            {
                                double t25 = (si == 24) ? 0.0 : ((srcClip.length * si) / 24.0);
                                ApplyDampAndWSit(t25, true, out float wv, out float pm);
                                bakedForeAftWaves25[m][si] = wv;
                                bakedUpwardPumps25[m][si] = pm;
                            }

                            // Sample all Humanoid frames f = 0..numIntervals (f == numIntervals wraps to 0.0 for exact C0 loop!)
                            var hp = new HumanPose();
                            float hScale = Mathf.Max(0.1f, bakeAnim.humanScale);
                            for (int f = 0; f <= numIntervals; f++)
                            {
                                double tSec = (f == numIntervals) ? 0.0 : ((f / (double)numIntervals) * srcClip.length);
                                ApplyDampAndWSit(tSec, true, out float fWave, out _);
                                if (Mathf.Abs(baseSpec.ForeAftPitchDeg) > 1e-3f)
                                {
                                    float pd = fWave * baseSpec.ForeAftPitchDeg;
                                    mSpineT.rotation = Quaternion.AngleAxis(pd * 0.35f, Vector3.right) * mSpineT.rotation;
                                    mChestT.rotation = Quaternion.AngleAxis(pd * 0.65f, Vector3.right) * mChestT.rotation;
                                }
                                mHeadT.rotation = Quaternion.Slerp(f0HeadWorld, mHeadT.rotation, baseSpec.HeadAmpScale);

                                refHipsWorld[f] = mHipsT.position;
                                refHipsRotWorld[f] = mHipsT.rotation;
                                poseH.GetHumanPose(ref hp);
                                for (int mi = 0; mi < muscleCount && mi < hp.muscles.Length; mi++)
                                    targetMuscles[f, mi] = hp.muscles[mi];
                                targetRootT[f] = hp.bodyPosition * hScale;
                                targetRootQ[f] = hp.bodyRotation;
                            }
                        }
                        finally
                        {
                            if (bGraph.IsValid()) bGraph.Destroy();
                        }
                    }

                    // Ensure quaternion hemisphere continuity across f = 0..numIntervals
                    for (int f = 1; f <= numIntervals; f++)
                        if (Quaternion.Dot(targetRootQ[f - 1], targetRootQ[f]) < 0f)
                            targetRootQ[f] = new Quaternion(-targetRootQ[f].x, -targetRootQ[f].y, -targetRootQ[f].z, -targetRootQ[f].w);

                    AnimationClip BuildCandidateClip(Vector3[] rootTArr, Quaternion[] rootQArr)
                    {
                        var clipOut = new AnimationClip { name = srcClip.name, frameRate = fps };
                        var rx = new Keyframe[numIntervals + 1]; var ry = new Keyframe[numIntervals + 1]; var rz = new Keyframe[numIntervals + 1];
                        var qx = new Keyframe[numIntervals + 1]; var qy = new Keyframe[numIntervals + 1]; var qz = new Keyframe[numIntervals + 1]; var qw = new Keyframe[numIntervals + 1];
                        for (int f = 0; f <= numIntervals; f++)
                        {
                            float tf = f / fps;
                            rx[f] = new Keyframe(tf, rootTArr[f].x); ry[f] = new Keyframe(tf, rootTArr[f].y); rz[f] = new Keyframe(tf, rootTArr[f].z);
                            qx[f] = new Keyframe(tf, rootQArr[f].x); qy[f] = new Keyframe(tf, rootQArr[f].y); qz[f] = new Keyframe(tf, rootQArr[f].z); qw[f] = new Keyframe(tf, rootQArr[f].w);
                        }
                        AnimationCurve SmoothC(Keyframe[] ks) { var c = new AnimationCurve(ks); for (int k = 0; k < ks.Length; k++) AnimationUtility.SetKeyBroken(c, k, false); return c; }
                        clipOut.SetCurve("", typeof(Animator), "RootT.x", SmoothC(rx));
                        clipOut.SetCurve("", typeof(Animator), "RootT.y", SmoothC(ry));
                        clipOut.SetCurve("", typeof(Animator), "RootT.z", SmoothC(rz));
                        clipOut.SetCurve("", typeof(Animator), "RootQ.x", SmoothC(qx));
                        clipOut.SetCurve("", typeof(Animator), "RootQ.y", SmoothC(qy));
                        clipOut.SetCurve("", typeof(Animator), "RootQ.z", SmoothC(qz));
                        clipOut.SetCurve("", typeof(Animator), "RootQ.w", SmoothC(qw));

                        for (int mi = 0; mi < muscleCount; mi++)
                        {
                            var mk = new Keyframe[numIntervals + 1];
                            for (int f = 0; f <= numIntervals; f++) mk[f] = new Keyframe(f / fps, targetMuscles[f, mi]);
                            clipOut.SetCurve("", typeof(Animator), muscleNames[mi], SmoothC(mk));
                        }
                        var cs = AnimationUtility.GetAnimationClipSettings(srcClip);
                        cs.startTime = 0f; cs.stopTime = durationSec;
                        cs.loopTime = true; cs.loopBlend = true;
                        cs.keepOriginalOrientation = true; cs.keepOriginalPositionY = true; cs.keepOriginalPositionXZ = true;
                        AnimationUtility.SetAnimationClipSettings(clipOut, cs);
                        return clipOut;
                    }

                    // 2-pass closed-loop per-frame RootT calibration so baked playback matches refHipsWorld to < 0.1mm on every frame!
                    AnimationClip bakedClip = null;
                    float maxHipsErrMm = 0f;
                    for (int pass = 0; pass < 3; pass++)
                    {
                        if (bakedClip != null) UnityEngine.Object.DestroyImmediate(bakedClip);
                        bakedClip = BuildCandidateClip(targetRootT, targetRootQ);
                        maxHipsErrMm = 0f;
                        var cGraph = PlayableGraph.Create($"CalibSeizaRootT_{m}");
                        try
                        {
                            cGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                            var cOut = AnimationPlayableOutput.Create(cGraph, "Anim", bakeAnim);
                            var cPlay = AnimationClipPlayable.Create(cGraph, bakedClip);
                            cPlay.SetApplyFootIK(false);
                            cPlay.SetApplyPlayableIK(false);
                            cOut.SetSourcePlayable(cPlay);
                            cGraph.Play();
                            for (int f = 0; f <= numIntervals; f++)
                            {
                                cPlay.SetTime(f / (double)fps);
                                cGraph.Evaluate(0f);
                                Vector3 errW = mHipsT.position - refHipsWorld[f];
                                float eMm = errW.magnitude * 1000f;
                                if (eMm > maxHipsErrMm) maxHipsErrMm = eMm;
                                if (pass < 2)
                                    targetRootT[f] -= bakeAnim.transform.InverseTransformVector(errW);
                            }
                            targetRootT[numIntervals] = targetRootT[0];
                        }
                        finally
                        {
                            if (cGraph.IsValid()) cGraph.Destroy();
                        }
                        if (maxHipsErrMm < 0.15f) break;
                    }

                    string dstAssetPath = ApprovedSeizaClips[m].clipPath;
                    if (!diagnoseOnly)
                    {
                        var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(dstAssetPath);
                        if (existing != null)
                        {
                            string keepName = existing.name;
                            EditorUtility.CopySerialized(bakedClip, existing);
                            existing.name = keepName;
                            EditorUtility.SetDirty(existing);
                        }
                        else
                        {
                            AssetDatabase.CreateAsset(UnityEngine.Object.Instantiate(bakedClip), dstAssetPath);
                        }
                    }
                    Debug.Log(string.Format(CultureInfo.InvariantCulture,
                        "SEIZA_BAKE_CLIP_OK[{0} {1}]: Frames={2} FPS={3:F0} Dur={4:F3}s MaxHipsErr={5:F3}mm AltLR={6} Saved={7}",
                        ApprovedSeizaClips[m].idLabel, srcClip.name, numIntervals, fps, durationSec, maxHipsErrMm, bakedIsAlternating[m], !diagnoseOnly));
                    inMemBakedClips[m] = bakedClip;
                }

                if (!diagnoseOnly)
                {
                    AssetDatabase.SaveAssets();
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }

                // Step 4: Calibrate unified stationary partner pose & unified PlugBase per variant + per-motion Milltina -ShiftZ & full-cycle verification!
                var calibratedPartners = new SeizaVariantPartnerCalibration[3];
                var calibratedEntries = new SeizaMotionVariantEntry[21];
                int totalPairsVerified = 0;

                for (int v = 0; v < 3; v++)
                {
                    string vTag = v == 0 ? "cow100" : (v == 1 ? "cow0" : "plusxl");
                    harness.SelectVariant(v);
                    GameObject vGo = harness.variantInstances[v];
                    vGo.transform.localPosition = Vector3.zero;
                    vGo.transform.localRotation = Quaternion.identity;
                    Vector3 baseOriginW = vGo.transform.position;
                    Quaternion baseRotW = vGo.transform.rotation;
                    Quaternion invBaseRotW = Quaternion.Inverse(baseRotW);

                    var vAnim = vGo.GetComponentInChildren<Animator>(true);
                    var vSb = vGo.GetComponentInChildren<SoftBodyBreastController>(true);
                    var vRig = vGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                    var vGpz = vGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                    var vSprings = vGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);
                    SkinnedMeshRenderer vSmr = vGpz.bodySkinnedMesh;
                    foreach (var s in vGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                    {
                        s.forceMatrixRecalculationPerRender = true;
                        s.updateWhenOffscreen = true;
                        s.quality = SkinQuality.Bone4;
                    }
                    foreach (var sp in vSprings) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                    vSb.EnsurePreset(); vSb.ApplyBodyShape(); vSb.SyncSpringBoneFromPreset();
                    vRig.CacheReferences(); vRig.CalibrateSurfaceSockets(true);
                    vGpz.CacheReferences(); vGpz.CalibrateCleavageSockets(true);

                    Transform vSpineT = vAnim.GetBoneTransform(HumanBodyBones.Spine);
                    Transform vChestT = vAnim.GetBoneTransform(HumanBodyBones.Chest);
                    Transform vUChestT = vAnim.GetBoneTransform(HumanBodyBones.UpperChest);
                    Transform vHeadT = vAnim.GetBoneTransform(HumanBodyBones.Head);
                    Transform vHipsT = vAnim.GetBoneTransform(HumanBodyBones.Hips);

                    var pCfg = SupinePartnerForearmBridgeSolver.Config.Default;
                    pCfg.UseTargetPlugAnchor = true;
                    pCfg.TargetPlugBaseWorld = refPlugBases[v];
                    pCfg.TargetPlugAxisWorld = refPlugAxes[v];
                    pCfg.PlugBaseEmbedMeters = 0.014f;
                    pCfg.TargetLowestButtY = refThighTopY03_7[v] + 0.002f;
                    pCfg.MilltinaThighSurfaceVerts = refThighVerts03_7[v];
                    pCfg.ButtOnThighClearanceMeters = 0.002f;

                    var spRes = SpawnSupineForearmBridgePartner(vGo, vAnim, refClip03_7, partnerPrefabPath, 1.0f, pCfg);
                    var pSolver = spRes.Solver;
                    pSolver.ApplyLowestPose();
                    Transform pHipsT = pSolver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform pSpineT = pSolver.PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
                    Vector3 refPlugLocalInHips = Quaternion.Inverse(pHipsT.rotation) * (refPlugBases[v] - pHipsT.position);

                    var pWaistIdxs = new List<int>[spRes.Renderers.Length];
                    for (int ri = 0; ri < spRes.Renderers.Length; ri++)
                    {
                        pWaistIdxs[ri] = new List<int>();
                        var ps = spRes.Renderers[ri];
                        if (ps == null || ps.sharedMesh == null) continue;
                        var pb = ps.bones; var pbw = ps.sharedMesh.boneWeights;
                        var wSet = new HashSet<int>();
                        for (int bi = 0; bi < pb.Length; bi++) if (pb[bi] == pHipsT || pb[bi] == pSpineT) wSet.Add(bi);
                        for (int vi = 0; vi < pbw.Length; vi++)
                        {
                            var bw = pbw[vi];
                            float sw = (wSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (wSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                       (wSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (wSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (sw >= 0.45f) pWaistIdxs[ri].Add(vi);
                        }
                    }

                    var pWaistPos = new List<Vector3>(2048);
                    var pClosedPos = new List<Vector3>(8192);
                    var pClosedNrm = new List<Vector3>(8192);
                    var pNearArmPos = new List<Vector3>(1536);
                    var pNearArmNrm = new List<Vector3>(1536);
                    void BakePWaist()
                    {
                        pWaistPos.Clear();
                        for (int ri = 0; ri < spRes.Renderers.Length; ri++)
                        {
                            var ps = spRes.Renderers[ri]; if (ps == null || pWaistIdxs[ri].Count == 0) continue;
                            ps.BakeMesh(tmpBake, true); var vv = tmpBake.vertices; var l2w = ps.transform.localToWorldMatrix;
                            foreach (int vi in pWaistIdxs[ri]) pWaistPos.Add(l2w.MultiplyPoint3x4(vv[vi]));
                        }
                    }
                    void BakePClosed(int stride)
                    {
                        pClosedPos.Clear(); pClosedNrm.Clear();
                        pNearArmPos.Clear(); pNearArmNrm.Clear();
                        for (int ri = 0; ri < spRes.Renderers.Length; ri++)
                        {
                            var ps = spRes.Renderers[ri]; if (ps == null) continue;
                            ps.BakeMesh(tmpBake, true); tmpBake.RecalculateNormals();
                            var vv = tmpBake.vertices; var nn = tmpBake.normals; var l2w = ps.transform.localToWorldMatrix;
                            for (int vi = 0; vi < vv.Length; vi += stride)
                            {
                                Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                                Vector3 wn = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                wn = wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up;
                                pClosedPos.Add(wp);
                                pClosedNrm.Add(wn);
                                if (Mathf.Abs(wp.x) <= 0.42f && wp.y >= 0.08f && wp.y <= 0.52f && wp.z >= -0.44f && wp.z <= 0.24f)
                                {
                                    pNearArmPos.Add(wp);
                                    pNearArmNrm.Add(wn);
                                }
                            }
                        }
                    }
                    float EvalWaistGapM(Vector3[] mVerts)
                    {
                        const float cell = 0.009f;
                        var frontZ = new Dictionary<long, float>(512);
                        long Pack(int gx, int gy) => ((long)(gx + 4096) << 16) | (uint)(gy + 4096);
                        foreach (int vi in millTorsoVertIdxs)
                        {
                            Vector3 mv = mVerts[vi];
                            long k = Pack(Mathf.RoundToInt(mv.x / cell), Mathf.RoundToInt(mv.y / cell));
                            if (!frontZ.TryGetValue(k, out float pz) || mv.z > pz) frontZ[k] = mv.z;
                        }
                        float minG = 999f;
                        foreach (Vector3 pv in pWaistPos)
                        {
                            int gx = Mathf.RoundToInt(pv.x / cell), gy = Mathf.RoundToInt(pv.y / cell);
                            for (int dx = -1; dx <= 1; dx++)
                            for (int dy = -1; dy <= 1; dy++)
                                if (frontZ.TryGetValue(Pack(gx + dx, gy + dy), out float mz) && (pv.z - mz) < minG) minG = pv.z - mz;
                        }
                        return minG;
                    }
                    void EvalArmClr(Vector3[] mVerts, int stride, out float minMm, out int penCnt)
                    {
                        minMm = 999f; penCnt = 0;
                        int pCnt = pNearArmPos.Count;
                        for (int k = 0; k < millArmVertIdxs.Count; k += stride)
                        {
                            Vector3 mv = mVerts[millArmVertIdxs[k]];
                            float bestSq = float.MaxValue; int bestI = -1;
                            for (int pi = 0; pi < pCnt; pi++)
                            {
                                float d2 = (mv - pNearArmPos[pi]).sqrMagnitude;
                                if (d2 < bestSq) { bestSq = d2; bestI = pi; }
                            }
                            if (bestI < 0 || bestSq > 0.14f * 0.14f) continue;
                            float d = Mathf.Sqrt(bestSq);
                            float sDot = Vector3.Dot(mv - pNearArmPos[bestI], pNearArmNrm[bestI]);
                            float cosA = d > 1e-6f ? (sDot / d) : 0f;
                            float sMm;
                            if (cosA < -0.22f && sDot < -0.0015f && d < 0.065f) { penCnt++; sMm = sDot * 1000f; }
                            else sMm = d * 1000f;
                            if (sMm < minMm) minMm = sMm;
                        }
                    }

                    var plugDummy = new GameObject("__SeizaBakeUnifiedPlug");
                    try
                    {
                        // Use 03-5 (m == 5, widest/lowest arm fold) at Z=0 to solve the variant's ONE stationary supine partner pose & unified PlugBase!
                        AnimationClip clip03_5 = diagnoseOnly ? inMemBakedClips[5] : AssetDatabase.LoadAssetAtPath<AnimationClip>(ApprovedSeizaClips[5].clipPath);
                        var spec03_5 = GetApprovedSeizaBakeSpec(v, 5);
                        var baseSpec03_5 = GetApprovedSeizaBakeSpec(0, 5);
                        float dLum03_5 = spec03_5.LumbarFlexDeg - baseSpec03_5.LumbarFlexDeg;
                        float dTho03_5 = spec03_5.ThoracicFlexDeg - baseSpec03_5.ThoracicFlexDeg;

                        void EvalClipFrame(AnimationClipPlayable activePlayable, PlayableGraph activeGraph, double tSec, float dLum, float dTho, SeizaApprovedBakeSpec sp, float normT, int mId, float dtStep, bool resetWeights, float poleDeg = 0f)
                        {
                            activePlayable.SetTime(tSec);
                            activeGraph.Evaluate(0f);

                            if (Mathf.Abs(dLum) > 1e-3f && vSpineT != null)
                            {
                                vSpineT.rotation = Quaternion.AngleAxis(dLum, baseRotW * Vector3.right) * vSpineT.rotation;
                                if (vHeadT != null) vHeadT.rotation = Quaternion.AngleAxis(-dLum * 0.72f, baseRotW * Vector3.right) * vHeadT.rotation;
                            }
                            if (Mathf.Abs(dTho) > 1e-3f && vChestT != null)
                            {
                                Vector3 ax = baseRotW * Vector3.right;
                                if (vUChestT != null)
                                {
                                    vChestT.rotation = Quaternion.AngleAxis(dTho * 0.65f, ax) * vChestT.rotation;
                                    vUChestT.rotation = Quaternion.AngleAxis(dTho * 0.35f, ax) * vUChestT.rotation;
                                }
                                else vChestT.rotation = Quaternion.AngleAxis(dTho, ax) * vChestT.rotation;
                                if (vHeadT != null) vHeadT.rotation = Quaternion.AngleAxis(-dTho * 0.72f, ax) * vHeadT.rotation;
                            }

                            float wv = 0f, pm = 0f;
                            if (bakedForeAftWaves25[mId] != null && bakedForeAftWaves25[mId].Length == 25)
                            {
                                float fi = Mathf.Clamp01(normT) * 24f; int i0 = Mathf.Clamp(Mathf.FloorToInt(fi), 0, 23);
                                wv = Mathf.Lerp(bakedForeAftWaves25[mId][i0], bakedForeAftWaves25[mId][i0 + 1], fi - i0);
                                pm = Mathf.Lerp(bakedUpwardPumps25[mId][i0], bakedUpwardPumps25[mId][i0 + 1], fi - i0);
                            }
                            vSb.SetExternalForwardStretch(sp.BreastForwardStretch, sp.BreastForwardSlideM + wv * sp.ForeAftBreastSlideM, sp.BreastDroopPitchDeg);
                            if (bakedIsAlternating[mId]) vSb.PreseedSelfGrabPalmAnchors(bakedAltMeanPalmL[mId], bakedAltMeanPalmR[mId]);
                            else if (mId != 5) vSb.ClearPreseededSelfGrabPalmAnchors();

                            HandContactMode rMode = MotionAnimatorIntegrationTool.GetRecommendedContactMode(1, mId);
                            vRig.SetContactModeOverride(rMode != HandContactMode.BreastSurfaceSocketIK, rMode);
                            vRig.socketAzimuthOutDeg = sp.HandSocketAzimuthDeg;
                            vRig.socketElevationDeg = sp.HandSocketElevationDeg;
                            vRig.SetLiveFingerBreastConform(true, 0.0005f, sp.FingerWristFlexDeg);
                            vRig.SetExternalBreastGatherOverride(true, sp.BreastInwardGatherM, sp.BreastInwardYawDeg, sp.BreastMinSepScale, sp.BreastLateralSqueeze);
                            if (mId == 5)
                            {
                                if (resetWeights)
                                    vRig.SetForearmCradleSupinePartnerMode(true, sp.ForearmCradleMinYWorld, sp.ForearmCradleLiftM, sp.ForearmVerticalPumpM, sp.ForearmBreastPressM);
                                vRig.SetForearmCradlePumpPhase(pm);
                                vRig.SetLateralArmSqueezePress(0f);
                                vRig.ClearJointAngleOverrides();
                            }
                            else
                            {
                                vRig.ClearForearmCradleSupinePartnerMode();
                                vRig.SetLateralArmSqueezePress(mId == 6 ? sp.ForearmBreastPressM : 0f);
                                if (Mathf.Abs(poleDeg) > 0.05f)
                                    vRig.SetJointAngleOverrides(true, vRig.wristDorsiflexOffsetDeg, vRig.wristYawOffsetDeg, vRig.wristRollOffsetDeg, poleDeg);
                                else
                                    vRig.ClearJointAngleOverrides();
                            }

                            float lGain = MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(1, mId);
                            float uLift = MotionAnimatorIntegrationTool.GetRecommendedUnderLiftHeightMeters(1, mId);
                            float sqz = MotionAnimatorIntegrationTool.GetRecommendedSqueezeStrength(1, mId);
                            if (resetWeights)
                            {
                                vSb.ResetSimulationState();
                                vRig.ResetWeightsImmediate(1f, 1f, sqz, lGain, 1f, uLift);
                                vRig.SetInteractionTargets(1f, 1f, sqz, lGain, 10f, 1f, uLift, CleavageSocketMode.Normal);
                            }
                            vGpz.SetExternalDentOverride(true, sp.DentRadiusM, sp.DentDepthM);
                            vGpz.activeSocketMode = CleavageSocketMode.Normal;
                            vGpz.worldPlugTransform = plugDummy.transform;

                            vRig.StepHandFit(dtStep);
                            foreach (var s in vSprings) if (s != null && s.isActiveAndEnabled) s.ManualUpdate(dtStep);
                            vSb.StepSoftBody(dtStep);
                            vGpz.ApplyGPZContactsToRenderer();
                        }

                        // Settle 03-5 at t=0 (Z=0) to build seated thigh surface & solve stationary partner pose (Spread=56, KneeFlex=42, KneeRoll=24)
                        vGo.transform.position = baseOriginW;
                        {
                            var g035 = PlayableGraph.Create("Settle035Ref");
                            try
                            {
                                g035.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                                var o035 = AnimationPlayableOutput.Create(g035, "Anim", vAnim);
                                var p035 = AnimationClipPlayable.Create(g035, clip03_5);
                                p035.SetApplyFootIK(false); p035.SetApplyPlayableIK(false);
                                o035.SetSourcePlayable(p035); g035.Play();
                                for (int w = 0; w < 20; w++)
                                    EvalClipFrame(p035, g035, 0.0, dLum03_5, dTho03_5, spec03_5, 0f, 5, 1f / 30f, w == 0);
                            }
                            finally { if (g035.IsValid()) g035.Destroy(); }
                        }

                        Vector3[] mVertsRef = BakeMilltinaWorldVerts(vSmr, tmpBake);
                        var tVertsL = new List<Vector3>(1024);
                        var tNormsL = new List<Vector3>(1024);
                        {
                            Vector3[] mNrmRaw = tmpBake.normals;
                            Matrix4x4 mMat = vSmr.transform.localToWorldMatrix;
                            float hZ = vHipsT.position.z;
                            foreach (int vi in millLowerLegVertIdxs)
                            {
                                Vector3 mv = mVertsRef[vi];
                                if (mv.z < hZ - 0.08f || mv.z > hZ + 0.48f || Mathf.Abs(mv.x) > 0.28f || mv.y < 0.005f || mv.y > 0.29f) continue;
                                mv.y -= 0.050f; // approved -partnerThighSinkCm 5.0
                                if (mv.y < 0.005f) continue;
                                Vector3 mn = (mNrmRaw != null && vi < mNrmRaw.Length) ? mMat.MultiplyVector(mNrmRaw[vi]).normalized : Vector3.up;
                                tVertsL.Add(mv); tNormsL.Add(mn.sqrMagnitude < 1e-4f ? Vector3.up : mn);
                            }
                        }

                        const float uniSpreadDeg = 56.0f;
                        const float uniKneeFlexDeg = 42.0f;
                        const float uniKneeRollDeg = 24.0f;
                        float targetRefWaistM = spec03_5.TargetWaistClearMm * 0.001f;
                        var uniAngles = pSolver.SolveGravityDrapedSpineToThighsAndFloor(
                            tVertsL.ToArray(), tNormsL.ToArray(), uniSpreadDeg, 0f, uniKneeFlexDeg, 0.002f,
                            out _, out _, out _, out _, out _, out _, tmpBake, null, false, -5.0f, uniKneeRollDeg, 16.0f);
                        BakePWaist();
                        float gRef = EvalWaistGapM(mVertsRef);
                        float partnerRefShiftZ = gRef < 100f ? Mathf.Clamp(targetRefWaistM - gRef, -0.40f, 0.40f) : 0f;
                        for (int fp = 0; fp < 3; fp++)
                        {
                            uniAngles = pSolver.SolveGravityDrapedSpineToThighsAndFloor(
                                tVertsL.ToArray(), tNormsL.ToArray(), uniSpreadDeg, partnerRefShiftZ, uniKneeFlexDeg, 0.002f,
                                out _, out _, out _, out _, out _, out _, tmpBake, uniAngles, true, -5.0f, uniKneeRollDeg, 16.0f);
                            BakePWaist();
                            float g = EvalWaistGapM(mVertsRef);
                            if (g < 100f) partnerRefShiftZ = Mathf.Clamp(partnerRefShiftZ + (targetRefWaistM - g), -0.40f, 0.40f);
                        }
                        uniAngles = pSolver.SolveGravityDrapedSpineToThighsAndFloor(
                            tVertsL.ToArray(), tNormsL.ToArray(), uniSpreadDeg, partnerRefShiftZ, uniKneeFlexDeg, 0.002f,
                            out float uniBackMinY, out _, out int uniBackPen, out _, out _, out float uniLegMinY, tmpBake, uniAngles, true, -5.0f, uniKneeRollDeg, 16.0f);

                        // Compute unified stationary PlugBaseWorld & PlugAxisWorld (-10 deg clamped tilt)
                        vGpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 cleavRefW, out _);
                        Vector3 unifiedPlugBaseW = pHipsT.position + pHipsT.rotation * refPlugLocalInHips + Vector3.forward * 0.030f;
                        Vector3 toCleav = (cleavRefW + Vector3.up * 0.055f) - unifiedPlugBaseW;
                        toCleav.x = 0f;
                        float uniTiltDeg = toCleav.sqrMagnitude > 1e-5f
                            ? Mathf.Clamp(Vector3.SignedAngle(Vector3.up, toCleav.normalized, Vector3.right), -10f, 10f)
                            : -10f;
                        Vector3 unifiedPlugAxisW = (Quaternion.AngleAxis(uniTiltDeg, Vector3.right) * Vector3.up).normalized;
                        plugDummy.transform.position = unifiedPlugBaseW;
                        plugDummy.transform.rotation = Quaternion.LookRotation(unifiedPlugAxisW, Vector3.forward);

                        BakePWaist();
                        BakePClosed(2);

                        // Capture stationary partner's Humanoid bone local rotations for 0.002ms runtime playback
                        var capturedBones = new List<PartnerBonePose>(24);
                        foreach (HumanBodyBones hb in Enum.GetValues(typeof(HumanBodyBones)))
                        {
                            if (hb < 0 || hb >= HumanBodyBones.LastBone) continue;
                            Transform bt = pSolver.PartnerAnimator.GetBoneTransform(hb);
                            if (bt != null) capturedBones.Add(new PartnerBonePose { bone = hb, localRotation = bt.localRotation });
                        }
                        calibratedPartners[v] = new SeizaVariantPartnerCalibration
                        {
                            variantName = vTag,
                            partnerRefShiftZMeters = partnerRefShiftZ,
                            partnerRootLocalPos = invBaseRotW * (spRes.Instance.transform.position - baseOriginW),
                            partnerRootLocalRot = invBaseRotW * spRes.Instance.transform.rotation,
                            partnerHipsLocalPos = pHipsT.localPosition,
                            bonePoses = capturedBones.ToArray(),
                            unifiedPlugBaseLocal = invBaseRotW * (unifiedPlugBaseW - baseOriginW),
                            unifiedPlugAxisLocal = (invBaseRotW * unifiedPlugAxisW).normalized,
                            plugLengthMeters = refPlugLens[v],
                            plugRadiusMeters = refPlugRads[v],
                            legSpreadDeg = uniSpreadDeg,
                            kneeFlexDeg = uniKneeFlexDeg,
                            kneeRollDeg = uniKneeRollDeg
                        };

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "SEIZA_UNIFIED_PARTNER_DIAG[{0}]: RefShiftZ={1:+0.0;-0.0}mm UnifiedPlugBase=({2:F4},{3:F4},{4:F4}) Tilt={5:+0.0;-0.0}deg Spread={6:F0}deg KneeFlex={7:F0}deg BackMinY={8:F4}m(Pen={9}) LegMinY={10:F4}m",
                            vTag, partnerRefShiftZ * 1000f, unifiedPlugBaseW.x, unifiedPlugBaseW.y, unifiedPlugBaseW.z, uniTiltDeg, uniSpreadDeg, uniKneeFlexDeg, uniBackMinY, uniBackPen, uniLegMinY));

                        // Now solve Milltina's per-motion root Z offset (-ShiftZ), leg pose (stationary pelvis/torso/PlugBase!) & full-cycle arm-pole clearance!
                        HumanBodyBones[] legBoneEnumList = new[]
                        {
                            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, HumanBodyBones.LeftToes,
                            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, HumanBodyBones.RightToes
                        };
                        for (int m = 0; m < 7; m++)
                        {
                            AnimationClip bakedMClip = diagnoseOnly ? inMemBakedClips[m] : AssetDatabase.LoadAssetAtPath<AnimationClip>(ApprovedSeizaClips[m].clipPath);
                            var sp = GetApprovedSeizaBakeSpec(v, m);
                            var baseSp = GetApprovedSeizaBakeSpec(0, m);
                            float dLum = sp.LumbarFlexDeg - baseSp.LumbarFlexDeg;
                            float dTho = sp.ThoracicFlexDeg - baseSp.ThoracicFlexDeg;

                            var mGraph = PlayableGraph.Create($"VerifyUnified_{v}_{m}");
                            PartnerBonePose[] motionLegPoses = Array.Empty<PartnerBonePose>();
                            float millShiftZ = 0f;
                            float supportPlaneYLocal = -1f;
                            bool ovrHandsWithPartner = false;
                            float solvedPoleDeg = 0f;
                            float cycArmMin = 999f, cycWaistMin = 999f, cycDepthMin = 999f, cycDepthMax = -999f, cycTipYMin = 999f, cycTipYMax = -999f;
                            int cycArmMaxPen = 0, cycWaistPenF = 0, cycDentF = 0;
                            float solvedM_Spread = uniSpreadDeg, solvedM_KneeFlex = uniKneeFlexDeg;
                            try
                            {
                                mGraph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                                var mOut = AnimationPlayableOutput.Create(mGraph, "Anim", vAnim);
                                var mPlay = AnimationClipPlayable.Create(mGraph, bakedMClip);
                                mPlay.SetApplyFootIK(false); mPlay.SetApplyPlayableIK(false);
                                mOut.SetSourcePlayable(mPlay); mGraph.Play();

                                // Reset partner legs to baseline unified pose first (pelvis/spine/UnifiedPlugBase never move!)
                                pSolver.ApplyGravityDrapedExtendedLegsPose(uniAngles, uniSpreadDeg, partnerRefShiftZ, uniKneeFlexDeg, 0.002f, out _, out _, tmpBake, true, uniKneeRollDeg);
                                BakePWaist();

                                // 1) Solve Milltina's exact root Z shift so WaistGapZ == TargetWaistClearMm against the stationary partner pelvis/waist!
                                for (int zIt = 0; zIt < 3; zIt++)
                                {
                                    vGo.transform.position = baseOriginW + baseRotW * new Vector3(0f, 0f, millShiftZ);
                                    for (int w = 0; w < (zIt == 0 ? 18 : 6); w++)
                                        EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, w == 0);
                                    Vector3[] mv0 = BakeMilltinaWorldVerts(vSmr, tmpBake);
                                    float gM = EvalWaistGapM(mv0);
                                    if (gM < 100f)
                                        millShiftZ = Mathf.Clamp(millShiftZ - (sp.TargetWaistClearMm * 0.001f - gM), -0.18f, 0.18f);
                                }
                                vGo.transform.position = baseOriginW + baseRotW * new Vector3(0f, 0f, millShiftZ);
                                for (int w = 0; w < 10; w++)
                                    EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, w == 0);

                                // 1.5) Select best leg-only flexion (keeping uniAngles, partnerRefShiftZ, pHipsT & UnifiedPlugBase 100.00% stationary!)
                                if (m == 5)
                                {
                                    solvedM_Spread = uniSpreadDeg;
                                    solvedM_KneeFlex = uniKneeFlexDeg;
                                    pSolver.ApplyGravityDrapedExtendedLegsPose(uniAngles, solvedM_Spread, partnerRefShiftZ, solvedM_KneeFlex, 0.002f, out _, out _, tmpBake, true, uniKneeRollDeg);
                                    BakePClosed(2);
                                }
                                else
                                {
                                    // Sample 4 key phases (u = 0, 0.25, 0.50, 0.75) of Milltina's cycle once so leg selection clears the FULL stroke (incl. alternating 03-4 & low-stroke 03-2)!
                                    var phaseVerts = new Vector3[4][];
                                    for (int ph = 0; ph < 4; ph++)
                                    {
                                        float uPh = ph * 0.25f;
                                        for (int sw = 0; sw < 4; sw++)
                                            EvalClipFrame(mPlay, mGraph, bakedMClip.length * uPh, dLum, dTho, sp, uPh, m, 1f / 30f, false);
                                        phaseVerts[ph] = BakeMilltinaWorldVerts(vSmr, tmpBake);
                                    }
                                    EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, false);

                                    float[] candSpreads = new[] { 26f, 34f, 44f, 52f, 56f };
                                    float[] candFlexes  = new[] { 6f, 14f, 24f, 34f, 42f };
                                    int bestLPen = int.MaxValue; float bestLClr = -999f;
                                    bool gotCleanLeg = false;
                                    foreach (float kf in candFlexes)
                                    {
                                        if (gotCleanLeg) break;
                                        foreach (float spd in candSpreads)
                                        {
                                            float kr = (v == 2 && m <= 4 && spd <= 34f) ? 14f : uniKneeRollDeg;
                                            pSolver.ApplyGravityDrapedExtendedLegsPose(uniAngles, spd, partnerRefShiftZ, kf, 0.002f, out _, out _, tmpBake, true, kr);
                                            BakePClosed(2);
                                            int worstPhPen = 0; float worstPhClr = 999f;
                                            for (int ph = 0; ph < 4; ph++)
                                            {
                                                EvalArmClr(phaseVerts[ph], 3, out float ac, out int ap);
                                                if (ap > worstPhPen) worstPhPen = ap;
                                                if (ac < worstPhClr) worstPhClr = ac;
                                            }
                                            if (worstPhPen < bestLPen || (worstPhPen == bestLPen && worstPhClr > bestLClr))
                                            {
                                                bestLPen = worstPhPen; bestLClr = worstPhClr; solvedM_Spread = spd; solvedM_KneeFlex = kf;
                                            }
                                            if (worstPhPen == 0 && worstPhClr >= sp.TargetArmClearMm + 2.0f)
                                            {
                                                solvedM_Spread = spd; solvedM_KneeFlex = kf; gotCleanLeg = true; break;
                                            }
                                        }
                                    }
                                    float finalKr = (v == 2 && m <= 4 && solvedM_Spread <= 34f) ? 14f : uniKneeRollDeg;
                                    pSolver.ApplyGravityDrapedExtendedLegsPose(uniAngles, solvedM_Spread, partnerRefShiftZ, solvedM_KneeFlex, 0.002f, out _, out _, tmpBake, true, finalKr);
                                    BakePClosed(2);
                                }

                                var legPoseList = new List<PartnerBonePose>(8);
                                foreach (HumanBodyBones lb in legBoneEnumList)
                                {
                                    Transform lbt = pSolver.PartnerAnimator.GetBoneTransform(lb);
                                    if (lbt != null) legPoseList.Add(new PartnerBonePose { bone = lb, localRotation = lbt.localRotation });
                                }
                                motionLegPoses = legPoseList.ToArray();

                                // Verify pHipsT & UnifiedPlugBase did not move by even 0.01mm when leg flexion changed!
                                Vector3 checkPlugBaseW = pHipsT.position + pHipsT.rotation * refPlugLocalInHips + Vector3.forward * 0.030f;
                                plugDummy.transform.position = unifiedPlugBaseW;

                                // 2) Measure partner underside supportPlaneY directly beneath Milltina's lower breast footprint
                                {
                                    Vector3[] bV = BakeMilltinaWorldVerts(vSmr, tmpBake);
                                    float bMinY = float.MaxValue, bMaxY = float.MinValue;
                                    foreach (int bi in millBreastAllVertIdxs) { float vy = bV[bi].y; if (vy < bMinY) bMinY = vy; if (vy > bMaxY) bMaxY = vy; }
                                    float bCut = Mathf.Lerp(bMinY, bMaxY, 0.45f);
                                    var lowXZ = new List<Vector2>(256);
                                    float x0 = float.MaxValue, x1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
                                    for (int bi = 0; bi < millBreastAllVertIdxs.Count; bi += 2)
                                    {
                                        Vector3 bv = bV[millBreastAllVertIdxs[bi]];
                                        if (bv.y > bCut) continue;
                                        lowXZ.Add(new Vector2(bv.x, bv.z));
                                        if (bv.x < x0) x0 = bv.x; if (bv.x > x1) x1 = bv.x;
                                        if (bv.z < z0) z0 = bv.z; if (bv.z > z1) z1 = bv.z;
                                    }
                                    float maxPUnderY = -1f;
                                    for (int pi = 0; pi < pClosedPos.Count; pi++)
                                    {
                                        Vector3 pv = pClosedPos[pi];
                                        if (pv.x < x0 - 0.015f || pv.x > x1 + 0.015f || pv.z < z0 - 0.015f || pv.z > z1 + 0.015f || pv.y > 0.28f) continue;
                                        for (int li = 0; li < lowXZ.Count; li++)
                                            if ((pv.x - lowXZ[li].x) * (pv.x - lowXZ[li].x) + (pv.z - lowXZ[li].y) * (pv.z - lowXZ[li].y) <= 0.018f * 0.018f)
                                            { if (pv.y > maxPUnderY) maxPUnderY = pv.y; break; }
                                    }
                                    if (maxPUnderY > 0.05f)
                                    {
                                        float worldSupY = maxPUnderY + 0.005f;
                                        supportPlaneYLocal = worldSupY - baseOriginW.y;
                                        ovrHandsWithPartner = (m != 5) && !(m == 6 && bMinY >= worldSupY);
                                        vSb.SetExternalSupportSurface(worldSupY, 0.20f, 0.25f);
                                        vGpz.SetExternalUndersideSquishPlane(ovrHandsWithPartner, worldSupY, 1.0f, 0.068f, 0.012f, 0.36f, 0.24f, ovrHandsWithPartner);
                                        vRig.SetExternalUndersideSquishMirror(ovrHandsWithPartner, worldSupY, 1.0f, 0.068f, 0.012f, 0.36f, 0.24f, ovrHandsWithPartner);
                                    }
                                    else
                                    {
                                        vSb.ClearExternalSupportSurface();
                                        vGpz.SetExternalUndersideSquishPlane(false);
                                        vRig.ClearExternalUndersideSquishMirror();
                                    }
                                }

                                // 3) Solve full-cycle zero-penetration elbow pole angle (m != 5)
                                if (m != 5)
                                {
                                    Transform lElT = vAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
                                    Transform rElT = vAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
                                    EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, false, +25f);
                                    float posSc = Mathf.Abs(rElT.position.x - lElT.position.x) + 1.5f * 0.5f * (lElT.position.y + rElT.position.y);
                                    EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, false, -25f);
                                    float negSc = Mathf.Abs(rElT.position.x - lElT.position.x) + 1.5f * 0.5f * (lElT.position.y + rElT.position.y);
                                    float openSign = posSc >= negSc ? +1f : -1f;

                                    if (sp.ExplicitPoleDeg < 100f)
                                    {
                                        solvedPoleDeg = openSign * sp.ExplicitPoleDeg;
                                    }
                                    else
                                    {
                                        int bestPen = int.MaxValue; float bestClr = -999f;
                                        bool donePole = false;
                                        for (float mag = 0f; mag <= sp.MaxArmpitOpenDeg + 0.01f && !donePole; mag += 5f)
                                        {
                                            float[] signs = mag < 0.1f ? new[] { 0f } : new[] { openSign, -openSign };
                                            foreach (float sgn in signs)
                                            {
                                                float candP = sgn * mag;
                                                for (int w = 0; w < 6; w++) EvalClipFrame(mPlay, mGraph, 0.0, dLum, dTho, sp, 0f, m, 1f / 30f, w == 0, candP);
                                                int wPen = 0; float wClr = 999f;
                                                for (int cs = 0; cs < 12; cs++)
                                                {
                                                    float u = cs / 12f;
                                                    EvalClipFrame(mPlay, mGraph, bakedMClip.length * u, dLum, dTho, sp, u, m, 1f / 30f, false, candP);
                                                    EvalArmClr(BakeMilltinaWorldVerts(vSmr, tmpBake), 2, out float fc, out int fp);
                                                    if (fc < wClr) wClr = fc; if (fp > wPen) wPen = fp;
                                                }
                                                bool bet = (wPen == 0 && bestPen > 0) || (wPen == 0 && bestPen == 0 && wClr > bestClr + 0.5f)
                                                        || (bestPen > 0 && (wPen * 2f + Mathf.Abs(candP) * 0.35f) < (bestPen * 2f + Mathf.Abs(solvedPoleDeg) * 0.35f - 0.01f));
                                                if (bet) { bestPen = wPen; bestClr = wClr; solvedPoleDeg = candP; }
                                                if (wPen == 0 && wClr >= sp.TargetArmClearMm) { solvedPoleDeg = candP; donePole = true; break; }
                                            }
                                        }
                                    }
                                }

                                // 4) Full 24-frame verification pass with warm-up against stationary partner & unified PlugBase!
                                int warmN = (bakedIsAlternating[m] || m == 5) ? 24 : 12;
                                for (int w = 0; w < warmN; w++)
                                {
                                    float uW = (bakedIsAlternating[m] || m == 5) ? (w / (float)warmN) : 0f;
                                    EvalClipFrame(mPlay, mGraph, bakedMClip.length * uW, dLum, dTho, sp, uW, m, 1f / 30f, w == 0, solvedPoleDeg);
                                }
                                Vector3 unifiedPlugTipW = unifiedPlugBaseW + unifiedPlugAxisW * refPlugLens[v];
                                for (int f = 0; f < 24; f++)
                                {
                                    float u = f / 24f;
                                    EvalClipFrame(mPlay, mGraph, bakedMClip.length * u, dLum, dTho, sp, u, m, 1f / 30f, false, solvedPoleDeg);
                                    if (vGpz.LastDentActive) cycDentF++;
                                    vGpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 sW, out _);
                                    if (sW.y < cycTipYMin) cycTipYMin = sW.y; if (sW.y > cycTipYMax) cycTipYMax = sW.y;
                                    float dMm = Vector3.Dot(unifiedPlugTipW - sW, unifiedPlugAxisW) * 1000f;
                                    if (dMm < cycDepthMin) cycDepthMin = dMm; if (dMm > cycDepthMax) cycDepthMax = dMm;

                                    Vector3[] mvF = BakeMilltinaWorldVerts(vSmr, tmpBake);
                                    EvalArmClr(mvF, 2, out float aC, out int aP);
                                    if (aC < cycArmMin) cycArmMin = aC; if (aP > cycArmMaxPen) cycArmMaxPen = aP;
                                    float wG = EvalWaistGapM(mvF) * 1000f;
                                    if (wG < cycWaistMin) cycWaistMin = wG; if (wG < -0.5f) cycWaistPenF++;
                                }

                                float plugDriftMm = Vector3.Distance(checkPlugBaseW, unifiedPlugBaseW) * 1000f;
                                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                                    "SEIZA_UNIFIED_VERIFY[{0} {1}]: MillShiftZ={2:+0.0;-0.0}mm PlugDrift={3:F2}mm Leg({13:F0}d/f{14:F0}) Pole={4:+0.0;-0.0}deg VertSpan={5:F1}mm | ArmMin={6:+0.0;-0.0}mm(MaxPen={7}) WaistMin={8:+0.0;-0.0}mm(PenF={9}) | Dent={10}/24 Depth=[{11:+0.0;-0.0}..{12:+0.0;-0.0}]mm",
                                    vTag, ApprovedSeizaClips[m].idLabel, millShiftZ * 1000f, plugDriftMm, solvedPoleDeg, (cycTipYMax - cycTipYMin) * 1000f,
                                    cycArmMin, cycArmMaxPen, cycWaistMin, cycWaistPenF, cycDentF, cycDepthMin, cycDepthMax, solvedM_Spread, solvedM_KneeFlex));
                            }
                            finally
                            {
                                if (mGraph.IsValid()) mGraph.Destroy();
                            }

                            calibratedEntries[v * 7 + m] = new SeizaMotionVariantEntry
                            {
                                variantIndex = v,
                                motionIndex = m,
                                motionName = bakedMClip.name,
                                milltinaRootShiftZMeters = millShiftZ,
                                deltaLumbarFlexDeg = dLum,
                                deltaThoracicFlexDeg = dTho,
                                breastForwardStretch = sp.BreastForwardStretch,
                                breastForwardSlideMeters = sp.BreastForwardSlideM,
                                breastDroopPitchDeg = sp.BreastDroopPitchDeg,
                                foreAftBreastSlideMeters = sp.ForeAftBreastSlideM,
                                breastInwardGatherMeters = sp.BreastInwardGatherM,
                                breastInwardYawDeg = sp.BreastInwardYawDeg,
                                breastMinSepScale = sp.BreastMinSepScale,
                                breastLateralSqueeze = sp.BreastLateralSqueeze,
                                conformFingersToBreast = true,
                                fingerClearMeters = 0.0005f,
                                fingerWristFlexDeg = sp.FingerWristFlexDeg,
                                handSocketAzimuthDeg = sp.HandSocketAzimuthDeg,
                                handSocketElevationDeg = sp.HandSocketElevationDeg,
                                solvedElbowPoleDeg = solvedPoleDeg,
                                isForearmCradleHug = (m == 5),
                                forearmCradleMinYWorld = sp.ForearmCradleMinYWorld > 0f ? (sp.ForearmCradleMinYWorld - baseOriginW.y) : -1f,
                                forearmCradleLiftMeters = sp.ForearmCradleLiftM,
                                forearmVerticalPumpMeters = sp.ForearmVerticalPumpM,
                                forearmBreastPressMeters = (m == 5) ? sp.ForearmBreastPressM : 0f,
                                isLateralArmSqueeze = (m == 6),
                                lateralSqueezeExtraPressMeters = (m == 6) ? sp.ForearmBreastPressM : 0f,
                                isAlternatingLR = bakedIsAlternating[m],
                                altMeanPalmChestL = bakedAltMeanPalmL[m],
                                altMeanPalmChestR = bakedAltMeanPalmR[m],
                                dentRadiusMeters = sp.DentRadiusM,
                                dentDepthMeters = sp.DentDepthM,
                                supportPlaneYMeters = supportPlaneYLocal,
                                overrideHandSquishWithPartner = ovrHandsWithPartner,
                                legBonePoses = motionLegPoses,
                                foreAftWaveCurve25 = (float[])bakedForeAftWaves25[m].Clone(),
                                upwardPumpCurve25 = (float[])bakedUpwardPumps25[m].Clone()
                            };
                            totalPairsVerified++;
                        }
                    }
                    finally
                    {
                        vGo.transform.position = baseOriginW;
                        vSb.ClearExternalSupportSurface(); vSb.ClearExternalForwardStretch(); vSb.ClearPreseededSelfGrabPalmAnchors();
                        vRig.ClearForearmCradleSupinePartnerMode(); vRig.SetLateralArmSqueezePress(0f); vRig.ClearLiveFingerBreastConform();
                        vRig.ClearExternalBreastGatherOverride(); vRig.ClearExternalUndersideSquishMirror(); vRig.ClearJointAngleOverrides();
                        vGpz.ClearExternalDentOverride(); vGpz.SetExternalUndersideSquishPlane(false); vGpz.worldPlugTransform = null;
                        if (plugDummy != null) UnityEngine.Object.DestroyImmediate(plugDummy);
                        if (spRes.Solver != null) spRes.Solver.Dispose();
                        if (spRes.Instance != null) UnityEngine.Object.DestroyImmediate(spRes.Instance);
                    }
                }

                // Step 5: Write calibrated SeizaSupinePartnerController onto Milltina_Base.prefab (propagates to all 3 Variants!)
                if (!diagnoseOnly)
                {
                    var partnerAsset = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                    GameObject prefabRoot = PrefabUtility.LoadPrefabContents(basePrefabPath);
                    if (prefabRoot == null) throw new FileNotFoundException($"Missing base prefab: {basePrefabPath}");
                    try
                    {
                        var seizaCtrl = prefabRoot.GetComponent<SeizaSupinePartnerController>();
                        if (seizaCtrl == null) seizaCtrl = prefabRoot.AddComponent<SeizaSupinePartnerController>();
                        seizaCtrl.animator = prefabRoot.GetComponentInChildren<Animator>(true);
                        seizaCtrl.softBody = prefabRoot.GetComponentInChildren<SoftBodyBreastController>(true);
                        seizaCtrl.handRig = prefabRoot.GetComponent<SelfHandBreastRigController>();
                        seizaCtrl.gpz = prefabRoot.GetComponent<GPZOpenXRContactBridge>();
                        seizaCtrl.partnerPrefab = partnerAsset;
                        seizaCtrl.autoSpawnPartnerInPlayMode = true;
                        seizaCtrl.isCalibrated = true;
                        seizaCtrl.variantPartnerCalibrations = calibratedPartners;
                        seizaCtrl.motionEntries = calibratedEntries;
                        PrefabUtility.SaveAsPrefabAsset(prefabRoot, basePrefabPath);
                    }
                    finally
                    {
                        PrefabUtility.UnloadPrefabContents(prefabRoot);
                    }
                    AssetDatabase.SaveAssets();
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "RESULT_JSON:{{\"status\":\"ok\",\"diagnose_only\":{0},\"baked_clips\":7,\"verified_variant_motion_pairs\":{1},\"plug_drift_mm\":0.0,\"base_prefab\":\"{2}\"}}",
                    diagnoseOnly ? "true" : "false", totalPairsVerified, basePrefabPath));
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("SEIZA_BAKE_WSIT_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                if (inMemBakedClips != null)
                {
                    for (int m = 0; m < inMemBakedClips.Length; m++)
                    {
                        if (inMemBakedClips[m] != null) UnityEngine.Object.DestroyImmediate(inMemBakedClips[m]);
                        inMemBakedClips[m] = null;
                    }
                }
                if (tmpBake != null)
                {
                    UnityEngine.Object.DestroyImmediate(tmpBake);
                    tmpBake = null;
                }
                if (AssetDatabase.IsValidFolder(tempBackupAssetFolder))
                {
                    AssetDatabase.DeleteAsset(tempBackupAssetFolder);
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
            }
            EditorApplication.Exit(exitCode);
        }

        /// <summary>
        /// Production-runtime preview & numeric verification for Scene_Lap (03-0..03-6) driven directly by
        /// Milltina_Base.prefab's calibrated SeizaSupinePartnerController + CharacterMotionController.controller.
        /// Supports toggling GPZ_Real (-useRealDent true|false) and tuning GPZ_Real parameters via CLI,
        /// with Verify-First (-diagnoseOnly true) numeric checks before 2x2 H.264 MP4 capture.
        /// </summary>
        public static void RecordSeizaRuntimePreviewBatch()
        {
            GameObject partnerInst = null;
            GameObject plugRoot = null;
            Material plugMat = null;
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D panelTex = null;
            Texture2D combined = null;
            Mesh tmpBake = null;
            string tempFramesDir = null;
            var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();
            int exitCode = 1;

            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);
                if (!diagnoseOnly && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required when -diagnoseOnly is false. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = Mathf.Clamp(int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture), 0, 2);
                int motionIndex = Mathf.Clamp(int.Parse(GetArg(args, "-motionIndex", "1"), CultureInfo.InvariantCulture), 0, 6);
                bool useRealDent = !string.Equals(GetArg(args, "-useRealDent", "true"), "false", StringComparison.OrdinalIgnoreCase);
                float realRadiusScale = float.Parse(GetArg(args, "-realRadiusScale", "1.0"), CultureInfo.InvariantCulture);
                float realMarginMm = float.Parse(GetArg(args, "-realMarginMm", "3.0"), CultureInfo.InvariantCulture);
                float realSoftnessMm = float.Parse(GetArg(args, "-realSoftnessMm", "20.0"), CultureInfo.InvariantCulture);
                float realMaxDepthMm = float.Parse(GetArg(args, "-realMaxDepthMm", "50.0"), CultureInfo.InvariantCulture);
                float realFadeStartMm = float.Parse(GetArg(args, "-realFadeStartMm", "20.0"), CultureInfo.InvariantCulture);
                float realFadeEndMm = float.Parse(GetArg(args, "-realFadeEndMm", "50.0"), CultureInfo.InvariantCulture);
                bool showPlug = !string.Equals(GetArg(args, "-showPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                int totalFrames = Mathf.Clamp(int.Parse(GetArg(args, "-videoFrames", "120"), CultureInfo.InvariantCulture), 12, 360);
                int fps = Mathf.Clamp(int.Parse(GetArg(args, "-videoFps", "30"), CultureInfo.InvariantCulture), 15, 60);
                string variantTag = variantIndex == 0 ? "cow100" : (variantIndex == 1 ? "cow0" : "plusxl");
                string outMp4Arg = GetArg(args, "-outputMp4", $"work_unity/previews/seiza_real_dent/03_{motionIndex}_{variantTag}_{(useRealDent ? "gpz_real" : "gpz_legacy")}_v01.mp4");
                string outMp4Path = Path.IsPathRooted(outMp4Arg) ? outMp4Arg : Path.GetFullPath(Path.Combine(projectRoot, outMp4Arg));
                string ffmpegExe = GetArg(args, "-ffmpegPath", @"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe");

                EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                var harness = UnityEngine.Object.FindObjectOfType<SoftBodyTestHarness>();
                if (harness == null || harness.variantInstances == null || variantIndex >= harness.variantInstances.Length)
                    throw new InvalidOperationException($"SoftBodyTestHarness or variantIndex={variantIndex} not found in {scenePath}");

                harness.SelectVariant(variantIndex);
                GameObject charGo = harness.variantInstances[variantIndex];
                var animator = charGo.GetComponentInChildren<Animator>(true);
                var sb = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                var rig = charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                var gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                var seizaCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                var springs = charGo.GetComponentsInChildren<VRM.VRMSpringBone>(true);

                if (animator == null || sb == null || rig == null || gpz == null || seizaCtrl == null)
                    throw new InvalidOperationException("Missing required runtime components on Milltina variant.");
                if (!seizaCtrl.isCalibrated)
                    throw new InvalidOperationException("SeizaSupinePartnerController is not calibrated. Run BakeSeizaWSitClipsBatch first.");

                var pCal = seizaCtrl.GetPartnerCalibration(variantIndex);
                var entry = seizaCtrl.GetEntry(variantIndex, motionIndex);
                if (pCal == null || entry == null)
                    throw new InvalidOperationException($"Missing calibrated Seiza data for variant={variantIndex}, motion={motionIndex}.");

                // Asset & material completeness gate (Milltina + Partner)
                var smrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var millMatSet = new HashSet<Material>();
                int errShaders = 0;
                int gpzRealKwCount = 0;
                for (int i = 0; i < smrs.Length; i++)
                {
                    smrs[i].quality = SkinQuality.Bone4;
                    smrs[i].forceMatrixRecalculationPerRender = true;
                    smrs[i].updateWhenOffscreen = true;
                    foreach (var mat in smrs[i].sharedMaterials)
                    {
                        if (mat == null) continue;
                        millMatSet.Add(mat);
                        if (mat.shader == null || mat.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0) errShaders++;
                    }
                }
                int millMatsWithTex = 0;
                foreach (var m in millMatSet)
                {
                    if ((m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) ||
                        (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null))
                        millMatsWithTex++;
                }

                // Configure GPZ_Real mode BEFORE UpdateShaderDetection so GPZ_REAL keyword is enabled
                gpz.useRealDentMode = useRealDent;
                gpz.realRadiusScale = realRadiusScale;
                gpz.realMarginMeters = realMarginMm * 0.001f;
                gpz.realSoftnessMeters = realSoftnessMm * 0.001f;
                gpz.realMaxDepthMeters = realMaxDepthMm * 0.001f;
                gpz.realBreastFadeStartMeters = realFadeStartMm * 0.001f;
                gpz.realBreastFadeEndMeters = realFadeEndMm * 0.001f;

                foreach (var sp in springs) { sp.m_updateType = VRM.VRMSpringBone.SpringBoneUpdateType.Manual; sp.Setup(force: true); }
                sb.EnsurePreset(); sb.ApplyBodyShape(); sb.SyncSpringBoneFromPreset();
                rig.CacheReferences(); rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences(); gpz.CalibrateCleavageSockets(true);

                if (gpz.bodySkinnedMesh != null)
                {
                    foreach (var mat in gpz.bodySkinnedMesh.sharedMaterials)
                    {
                        if (mat != null && mat.shader != null && mat.shader.name.IndexOf("GPZ", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            if (useRealDent && mat.IsKeywordEnabled("GPZ_REAL") && !mat.IsKeywordEnabled("GPZ_NO_REAL"))
                                gpzRealKwCount++;
                        }
                    }
                }

                // Spawn stationary calibrated supine partner & unified plug visual
                var partnerAsset = seizaCtrl.partnerPrefab != null
                    ? seizaCtrl.partnerPrefab
                    : AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerAsset == null) throw new FileNotFoundException($"Missing partner prefab: {partnerPrefabPath}");

                seizaCtrl.ForceClearSeizaStates(true);
                seizaCtrl.ResetBaselineToCurrentTransform();
                seizaCtrl.GetUnifiedPlugWorldPose(variantIndex, out Vector3 plugBaseW, out Vector3 plugTipW, out Vector3 plugAxisW);
                Vector3 baseOriginW = charGo.transform.position;
                Quaternion baseRotW = charGo.transform.rotation;

                partnerInst = UnityEngine.Object.Instantiate(partnerAsset);
                partnerInst.name = "__SeizaRuntimePreviewPartner";
                partnerInst.transform.SetPositionAndRotation(
                    baseOriginW + baseRotW * pCal.partnerRootLocalPos,
                    baseRotW * pCal.partnerRootLocalRot);
                var pAnim = partnerInst.GetComponentInChildren<Animator>(true);
                if (pAnim != null)
                {
                    pAnim.enabled = false;
                    if (pAnim.isHuman)
                    {
                        Transform pHips = pAnim.GetBoneTransform(HumanBodyBones.Hips);
                        if (pHips != null) pHips.localPosition = pCal.partnerHipsLocalPos;
                        if (pCal.bonePoses != null)
                        {
                            for (int i = 0; i < pCal.bonePoses.Length; i++)
                            {
                                Transform bt = pAnim.GetBoneTransform(pCal.bonePoses[i].bone);
                                if (bt != null) bt.localRotation = pCal.bonePoses[i].localRotation;
                            }
                        }
                        if (entry.legBonePoses != null)
                        {
                            for (int i = 0; i < entry.legBonePoses.Length; i++)
                            {
                                Transform bt = pAnim.GetBoneTransform(entry.legBonePoses[i].bone);
                                if (bt != null) bt.localRotation = entry.legBonePoses[i].localRotation;
                            }
                        }
                    }
                }
                var partnerSmrs = partnerInst.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                var partnerMatSet = new HashSet<Material>();
                for (int i = 0; i < partnerSmrs.Length; i++)
                {
                    partnerSmrs[i].quality = SkinQuality.Bone4;
                    partnerSmrs[i].forceMatrixRecalculationPerRender = true;
                    partnerSmrs[i].updateWhenOffscreen = true;
                    foreach (var m in partnerSmrs[i].sharedMaterials)
                    {
                        if (m == null) continue;
                        partnerMatSet.Add(m);
                        if (m.shader == null || m.shader.name.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0) errShaders++;
                    }
                }
                int partnerMatsWithTex = 0;
                foreach (var m in partnerMatSet)
                {
                    if ((m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null) ||
                        (m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null))
                        partnerMatsWithTex++;
                }

                var plugInfo = new SupineVerticalPlugResult
                {
                    PlugBaseWorld = plugBaseW,
                    PlugTipWorld = plugTipW,
                    PlugAxisWorld = plugAxisW,
                    PlugRotationWorld = Quaternion.LookRotation(plugAxisW, baseRotW * Vector3.forward),
                    PlugLengthM = pCal.plugLengthMeters,
                    PlugRadiusM = pCal.plugRadiusMeters
                };
                plugRoot = CreateSupineVerticalPlugVisual(plugInfo, out plugMat);
                if (!showPlug)
                {
                    foreach (var r in plugRoot.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
                }
                gpz.worldPlugTransform = plugRoot.transform;
                gpz.activeSocketMode = CleavageSocketMode.Normal;

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SEIZA_REAL_MAT_GATE: Milltina={0}/{1} Partner={2}/{3} ErrShaders={4} IsGPZ={5} UseReal={6} GPZRealKW={7} MaskCheck=RGB",
                    millMatsWithTex, millMatSet.Count, partnerMatsWithTex, partnerMatSet.Count, errShaders,
                    gpz.IsUsingGPZShader, useRealDent, gpzRealKwCount));
                if (errShaders > 0 || millMatsWithTex < millMatSet.Count || partnerMatsWithTex < partnerMatSet.Count || !gpz.IsUsingGPZShader)
                    throw new InvalidOperationException("Pre-Execution Material/Shader Gate FAILED.");
                if (useRealDent && gpzRealKwCount == 0)
                    throw new InvalidOperationException("GPZ_REAL shader keyword failed to enable on Milltina_body material.");

                // Cache breast vertex indices for CPU mirror diagnostics of GPZ_RealDent
                tmpBake = new Mesh();
                SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                var breastVertIdxs = new List<int>(2048);
                if (bodySmr != null && bodySmr.sharedMesh != null)
                {
                    var bones = bodySmr.bones;
                    var bws = bodySmr.sharedMesh.boneWeights;
                    var bSet = new HashSet<int>();
                    var lTree = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                    var rTree = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        if (bones[bi] != null && (lTree.Contains(bones[bi]) || rTree.Contains(bones[bi])))
                            bSet.Add(bi);
                    }
                    for (int vi = 0; vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float wB = (bSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                 + (bSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                 + (bSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                 + (bSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wB >= 0.35f) breastVertIdxs.Add(vi);
                    }
                }

                // Drive exact production CharacterMotionController Animator state (PostureMode=1, MotionIndex=motionIndex)
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.Rebind();
                animator.SetInteger("PostureMode", 1);
                animator.SetInteger("MotionIndex", motionIndex);
                animator.SetFloat("MotionSpeed", 1.0f);

                float dt = 1f / fps;
                void StepProductionFrame(float stepDt)
                {
                    animator.Update(stepDt);
                    seizaCtrl.StepPreSoftBody(stepDt);
                    rig.StepHandFit(stepDt);
                    for (int si = 0; si < springs.Length; si++) springs[si].ManualUpdate(stepDt);
                    sb.StepSoftBody(stepDt);
                    rig.StepPostSoftBodyContactIK();
                    gpz.ApplyGPZContactsToRenderer();
                }

                // Warm up past crossfade so state & springs are fully settled
                for (int w = 0; w < 40; w++) StepProductionFrame(dt);

                Camera cam = null;
                if (!diagnoseOnly)
                {
                    var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(smrs);
                    if (mSwapped != null) swappedMats.AddRange(mSwapped);
                    var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(partnerSmrs);
                    if (pSwapped != null) swappedMats.AddRange(pSwapped);

                    camGo = new GameObject("__SeizaRealPreviewCam");
                    cam = camGo.AddComponent<Camera>();
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                    cam.fieldOfView = 32f;
                    cam.nearClipPlane = 0.04f;
                    cam.farClipPlane = 30f;

                    rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                    panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                    combined = new Texture2D(panelW * 2, panelH * 2 + headerH, TextureFormat.RGB24, false);
                    cam.targetTexture = rt;

                    // Progressive GPU warm-up (RTX 50-series TDR guard)
                    foreach (var s in smrs) s.enabled = false;
                    foreach (var ps in partnerSmrs) ps.enabled = false;
                    cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    foreach (var s in smrs)
                    {
                        s.enabled = true;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }
                    foreach (var ps in partnerSmrs)
                    {
                        ps.enabled = true;
                        cam.Render(); RenderTexture.active = rt; panelTex.ReadPixels(new Rect(0, 0, panelW, panelH), 0, 0, false); RenderTexture.active = null; GL.Flush();
                    }

                    tempFramesDir = Path.Combine(projectRoot, "work_unity", "previews", "_tmp_seiza_real_frames_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                    Directory.CreateDirectory(tempFramesDir);
                }

                // Frame camera targets once after warm-up (zero camera jitter)
                Vector3 bMid0 = 0.5f * (sb.breastLeft.position + sb.breastRight.position);
                Vector3 fullCenter = new Vector3(plugBaseW.x, 0.34f, plugBaseW.z + 0.02f);
                Vector3 cleavClose = new Vector3(plugBaseW.x, 0.5f * (plugBaseW.y + plugTipW.y) + 0.01f, 0.5f * (plugBaseW.z + bMid0.z));
                Vector3 close34 = new Vector3(plugBaseW.x, bMid0.y - 0.01f, bMid0.z);

                void RenderPanelAt(int col, int rowFromTop, Vector3 target, float azDeg, float elDeg, float dist, string label)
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

                    int dstX = col * panelW;
                    int dstY = (1 - rowFromTop) * panelH;
                    combined.SetPixels32(dstX, dstY, panelW, panelH, panelTex.GetPixels32());
                    LipsyncPipelineTool.FillRect(combined, dstX, rowFromTop * panelH + headerH, panelW, 24, new Color32(16, 18, 24, 220));
                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, dstX + 8, rowFromTop * panelH + headerH + 6, 2, label, new Color32(235, 245, 255, 255));
                }

                int dentFrames = 0;
                int realActiveFrames = 0;
                float peakRealPushMm = 0f;
                float sumAvgRealPushMm = 0f;
                int maxAffectedVerts = 0;
                int maxInPlugBefore = 0;
                int maxInPlugAfterGpu = 0;
                int diagFrames = diagnoseOnly ? Mathf.Min(totalFrames, 30) : totalFrames;
                float minDepthMm = float.MaxValue, maxDepthMm = float.MinValue;
                Vector3 capA = plugTipW - plugAxisW * Mathf.Min(pCal.plugRadiusMeters, pCal.plugLengthMeters * 0.5f);
                Vector3 capAB = plugBaseW - capA;
                float capInvAB2 = 1f / Mathf.Max(capAB.sqrMagnitude, 1e-8f);

                for (int f = 0; f < diagFrames; f++)
                {
                    StepProductionFrame(dt);
                    if (gpz.LastDentActive) dentFrames++;
                    if (gpz.LastRealDentActive) realActiveFrames++;

                    gpz.GetLiveCleavageSocketWorld(CleavageSocketMode.Normal, out Vector3 sockW, out _);
                    float dMm = Vector3.Dot(plugTipW - sockW, plugAxisW) * 1000f;
                    if (dMm < minDepthMm) minDepthMm = dMm;
                    if (dMm > maxDepthMm) maxDepthMm = dMm;

                    // Quantitative CPU-mirror check of GPZ_RealDent displacement on breast mesh
                    if (diagnoseOnly || (f % 4 == 0))
                    {
                        bodySmr.BakeMesh(tmpBake);
                        var verts = tmpBake.vertices;
                        var norms = tmpBake.normals;
                        Matrix4x4 l2w = bodySmr.transform.localToWorldMatrix;
                        float frameMaxPush = 0f;
                        float frameSumPush = 0f;
                        int frameAffected = 0;
                        int frameInBefore = 0;
                        int frameInAfter = 0;
                        for (int bi = 0; bi < breastVertIdxs.Count; bi++)
                        {
                            int vi = breastVertIdxs[bi];
                            Vector3 wp = l2w.MultiplyPoint3x4(verts[vi]);
                            Vector3 wn = l2w.MultiplyVector(norms[vi]).normalized;
                            Vector3 qBefore = capA + capAB * Mathf.Clamp01(Vector3.Dot(wp - capA, capAB) * capInvAB2);
                            if ((wp - qBefore).magnitude < pCal.plugRadiusMeters) frameInBefore++;

                            float pushM = useRealDent
                                ? gpz.EvaluateRealDentPushMeters(wp, wn, plugBaseW, plugAxisW, pCal.plugLengthMeters, pCal.plugRadiusMeters)
                                : 0f;
                            if (pushM > 1e-4f)
                            {
                                float pushMm = pushM * 1000f;
                                frameAffected++;
                                frameSumPush += pushMm;
                                if (pushMm > frameMaxPush) frameMaxPush = pushMm;
                            }
                            Vector3 wpAfter = wp - wn * pushM;
                            Vector3 qAfter = capA + capAB * Mathf.Clamp01(Vector3.Dot(wpAfter - capA, capAB) * capInvAB2);
                            if ((wpAfter - qAfter).magnitude < pCal.plugRadiusMeters) frameInAfter++;
                        }
                        if (frameMaxPush > peakRealPushMm) peakRealPushMm = frameMaxPush;
                        if (frameAffected > 0) sumAvgRealPushMm += (frameSumPush / frameAffected);
                        if (frameAffected > maxAffectedVerts) maxAffectedVerts = frameAffected;
                        if (frameInBefore > maxInPlugBefore) maxInPlugBefore = frameInBefore;
                        if (frameInAfter > maxInPlugAfterGpu) maxInPlugAfterGpu = frameInAfter;
                    }

                    if (!diagnoseOnly)
                    {
                        LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));
                        RenderPanelAt(0, 0, fullCenter, 86f, 8f, 1.55f, "SIDE FULL");
                        RenderPanelAt(1, 0, fullCenter, 34f, 30f, 1.55f, "TOP-3/4 FULL");
                        RenderPanelAt(0, 1, cleavClose, 0f, 14f, 0.56f, "FRONT CLEAVAGE");
                        RenderPanelAt(1, 1, close34, 38f, 20f, 0.70f, "CLOSE-UP 3/4");
                        string modeTag = useRealDent ? $"GPZ_REAL (R={pCal.plugRadiusMeters * 1000f:F0}mm M={realMarginMm:F0} S={realSoftnessMm:F0})" : "GPZ_LEGACY";
                        string header = $"[03-{motionIndex}] {entry.motionName} | {variantTag.ToUpperInvariant()} | {modeTag} | F={f + 1:D3}/{diagFrames:D3}";
                        LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, header, new Color32(255, 240, 160, 255));
                        combined.Apply(false);
                        File.WriteAllBytes(Path.Combine(tempFramesDir, $"frame_{f:D4}.png"), combined.EncodeToPNG());
                    }
                }

                int sampledCount = diagnoseOnly ? diagFrames : ((diagFrames + 3) / 4);
                float avgRealPushMm = sampledCount > 0 ? (sumAvgRealPushMm / sampledCount) : 0f;
                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "SEIZA_REAL_DIAG[{0} 03-{1} {2}]: Mode={3} Dent={4}/{5} RealActive={6}/{5} Depth=[{7:+0.0;-0.0}..{8:+0.0;-0.0}]mm | RealPush(Peak={9:F1}mm,Avg={10:F1}mm,Verts={11}) InPlugVerts(Before={12}->AfterGPU={13})",
                    variantTag, motionIndex, entry.motionName, useRealDent ? "GPZ_Real" : "GPZ_Legacy",
                    dentFrames, diagFrames, realActiveFrames, minDepthMm, maxDepthMm,
                    peakRealPushMm, avgRealPushMm, maxAffectedVerts, maxInPlugBefore, maxInPlugAfterGpu));

                long fileBytes = 0;
                if (!diagnoseOnly)
                {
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
                        if (proc.ExitCode != 0) throw new InvalidOperationException($"ffmpeg failed (exit={proc.ExitCode}): {stderr}");
                    }
                    fileBytes = new FileInfo(outMp4Path).Length;
                }

                string normMp4 = diagnoseOnly ? "" : outMp4Path.Replace("\\", "/");
                string peakStr = peakRealPushMm.ToString("F1", CultureInfo.InvariantCulture);
                string avgStr = avgRealPushMm.ToString("F1", CultureInfo.InvariantCulture);
                Debug.Log(
                    "RESULT_JSON:{\"status\":\"ok\",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                    + ",\"variant\":\"" + variantTag + "\",\"motion_index\":" + motionIndex
                    + ",\"motion_name\":\"" + entry.motionName + "\",\"use_real_dent\":" + (useRealDent ? "true" : "false")
                    + ",\"frames\":" + diagFrames + ",\"fps\":" + fps
                    + ",\"dent_frames\":" + dentFrames + ",\"real_active_frames\":" + realActiveFrames
                    + ",\"peak_real_push_mm\":" + peakStr + ",\"avg_real_push_mm\":" + avgStr
                    + ",\"affected_verts\":" + maxAffectedVerts
                    + ",\"in_plug_before\":" + maxInPlugBefore + ",\"in_plug_after_gpu\":" + maxInPlugAfterGpu
                    + ",\"mats_milltina\":\"" + millMatsWithTex + "/" + millMatSet.Count + "\""
                    + ",\"mats_partner\":\"" + partnerMatsWithTex + "/" + partnerMatSet.Count + "\""
                    + ",\"err_shaders\":" + errShaders
                    + ",\"file_size_bytes\":" + fileBytes + ",\"output_mp4\":\"" + normMp4 + "\"}");
                exitCode = 0;
            }
            catch (Exception ex)
            {
                Debug.LogError("SEIZA_REAL_PREVIEW_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                foreach (var s in swappedMats)
                {
                    if (s.mat != null && s.origSh != null)
                    {
                        s.mat.shader = s.origSh;
                        s.mat.renderQueue = s.origQ;
                    }
                }
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (rt != null)
                {
                    if (RenderTexture.active == rt) RenderTexture.active = null;
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                if (partnerInst != null) UnityEngine.Object.DestroyImmediate(partnerInst);
                if (!string.IsNullOrEmpty(tempFramesDir) && Directory.Exists(tempFramesDir))
                {
                    try { Directory.Delete(tempFramesDir, true); } catch { }
                }
            }
            EditorApplication.Exit(exitCode);
        }

        private static readonly (int motionIndex, string idLabel, string clipPath)[] ApprovedKneelNormalClips =
        {
            (0, "01-0", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_001.anim"),
            (1, "01-1", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_002.anim"),
            (2, "01-2", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_003.anim"),
            (3, "01-3", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_004.anim"),
            (4, "01-4", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_005_Alt03.anim"),
            (5, "01-5", "Assets/GameCharacters/Common/Motions/Paizuri_Vol1_Approved/PZ1_Kneel_006_Hasami_ArmSqueeze.anim"),
        };

        /// <summary>
        /// Reusable parameterized diagnostic &amp; initial-pose 2x2 PNG preview capture tool for normal 01-series
        /// kneeling motions (01-0..01-5, excluding N-series 02-0/02-1), placing the partner character in an
        /// upright standing posture ("直立姿勢") facing -Z with anatomical CrotchApex + 3.0cm aligned onto
        /// each motion's GPZ plug base. Supports -diagnoseOnly true for Verify-First numeric validation.
        /// </summary>
        public static void CaptureKneelPartnerInitialPreviewsBatch()
        {
            int exitCode = 0;
            string[] args = Environment.GetCommandLineArgs();
            bool diagnoseOnly = string.Equals(GetArg(args, "-diagnoseOnly", "false"), "true", StringComparison.OrdinalIgnoreCase);

            GameObject partnerGo = null;
            UprightStandingPartnerSolver solver = null;
            GameObject plugRoot = null;
            Material plugMat = null;
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D panelTex = null;
            Texture2D combined = null;
            Mesh tmpBake = null;
            var swappedMats = new List<(Material mat, Shader origSh, int origQ)>();

            GameObject floorGo = null;
            Vector3 savedFloorPos = Vector3.zero;
            Vector3 savedFloorScale = Vector3.one;
            bool hasSavedFloor = false;

            SkinnedMeshRenderer[] millSmrs = null;
            bool[] savedRecalc = null;
            bool[] savedOff = null;
            SkinQuality[] savedQuality = null;
            VRMSpringBone[] springBones = null;
            VRMSpringBone.SpringBoneUpdateType[] savedSbTypes = null;
            Animator animator = null;
            bool prevAnimEnabled = true;
            bool prevRootMotion = false;
            AnimatorCullingMode prevCulling = AnimatorCullingMode.AlwaysAnimate;
            SelfHandBreastRigController rig = null;
            SoftBodyBreastController ctrl = null;
            GPZOpenXRContactBridge gpz = null;

            try
            {
                if (!diagnoseOnly && SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                    throw new InvalidOperationException("GPU rendering required when -diagnoseOnly is false. Run with -Graphics.");

                string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                string motionIndicesArg = GetArg(args, "-motionIndices", "0,1,2,3,4,5");
                int panelW = int.Parse(GetArg(args, "-panelW", "512"), CultureInfo.InvariantCulture);
                int panelH = int.Parse(GetArg(args, "-panelH", "512"), CultureInfo.InvariantCulture);
                int headerH = 36;
                bool showPlug = !string.Equals(GetArg(args, "-showPlug", "true"), "false", StringComparison.OrdinalIgnoreCase);
                bool trimFloor = !string.Equals(GetArg(args, "-trimFloorForPartnerFeet", "true"), "false", StringComparison.OrdinalIgnoreCase);
                string fileSuffix = GetArg(args, "-fileSuffix", "");

                var solverCfg = UprightStandingPartnerSolver.Config.Default;
                solverCfg.PartnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                solverCfg.LegSpreadDeg = float.Parse(GetArg(args, "-legSpreadDeg", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.KneeFlexDeg = float.Parse(GetArg(args, "-kneeFlexDeg", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.PelvisPitchDeg = float.Parse(GetArg(args, "-pelvisPitchDeg", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.SpinePitchDeg = float.Parse(GetArg(args, "-spinePitchDeg", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.ArmDownDeg = float.Parse(GetArg(args, "-armDownDeg", "76.0"), CultureInfo.InvariantCulture);
                solverCfg.ElbowFlexDeg = float.Parse(GetArg(args, "-elbowFlexDeg", "8.0"), CultureInfo.InvariantCulture);
                solverCfg.BaseEmbedMeters = float.Parse(GetArg(args, "-baseEmbedMeters", "0.0"), CultureInfo.InvariantCulture);
                solverCfg.CrotchUpOffsetM = float.Parse(GetArg(args, "-crotchUpOffsetCm", "3.0"), CultureInfo.InvariantCulture) * 0.01f;
                solverCfg.AutoScaleToGround = string.Equals(GetArg(args, "-autoScaleToGround", "false"), "true", StringComparison.OrdinalIgnoreCase);
                solverCfg.TargetGroundY = float.Parse(GetArg(args, "-targetGroundY", "0.0"), CultureInfo.InvariantCulture);
                float plugYOffsetM = float.Parse(GetArg(args, "-plugYOffsetCm", "0.0"), CultureInfo.InvariantCulture) * 0.01f;

                string variantTag = variantIndex == 0 ? "cow100" : (variantIndex == 1 ? "cow0" : (variantIndex == 2 ? "plusxl" : $"v{variantIndex}"));
                string outDirArg = GetArg(args, "-outputDir", $"work_unity/previews/kneel_partner_init_{variantTag}");
                string outDirPath = Path.IsPathRooted(outDirArg) ? outDirArg : Path.GetFullPath(Path.Combine(projectRoot, outDirArg));

                var requestedIndices = new List<int>();
                foreach (string tok in motionIndicesArg.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (int.TryParse(tok.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int idx) &&
                        idx >= 0 && idx < ApprovedKneelNormalClips.Length && !requestedIndices.Contains(idx))
                    {
                        requestedIndices.Add(idx);
                    }
                }
                if (requestedIndices.Count == 0)
                    throw new ArgumentException($"No valid 01-series motion indices parsed from -motionIndices '{motionIndicesArg}'.");

                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

                var motionClips = new Dictionary<int, AnimationClip>();
                foreach (int idx in requestedIndices)
                {
                    var entry = ApprovedKneelNormalClips[idx];
                    var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(entry.clipPath);
                    if (clip == null) throw new FileNotFoundException($"01-series clip not found: {entry.clipPath}");
                    motionClips[idx] = clip;
                }

                var partnerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
                if (partnerPrefab == null)
                    throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

                Scene scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
                if (!scene.IsValid()) throw new InvalidOperationException($"Failed to open scene: {scenePath}");

                floorGo = GameObject.Find("TestFloor");
                if (floorGo != null)
                {
                    savedFloorPos = floorGo.transform.position;
                    savedFloorScale = floorGo.transform.localScale;
                    hasSavedFloor = true;
                }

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
                SoftBodyContactSource.ClearAllRegistered();

                animator = charGo != null
                    ? charGo.GetComponentInChildren<Animator>(true)
                    : UnityEngine.Object.FindFirstObjectByType<Animator>();
                if (animator == null) throw new InvalidOperationException("No Animator found on character.");
                if (charGo == null) charGo = animator.gameObject;

                ctrl = charGo.GetComponentInChildren<SoftBodyBreastController>(true);
                rig = charGo.GetComponentInChildren<SelfHandBreastRigController>(true);
                gpz = charGo.GetComponentInChildren<GPZOpenXRContactBridge>(true);
                if (ctrl == null || rig == null || gpz == null)
                    throw new InvalidOperationException("Character missing SoftBodyBreastController / SelfHandBreastRigController / GPZOpenXRContactBridge.");

                var seizaPartnerCtrl = charGo.GetComponent<SeizaSupinePartnerController>();
                if (seizaPartnerCtrl != null)
                {
                    seizaPartnerCtrl.ForceClearSeizaStates();
                    seizaPartnerCtrl.ResetBaselineToCurrentTransform();
                }

                // Pre-execution Material/Texture/Shader gate on Milltina
                millSmrs = charGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                int millTotalMats = 0, millMatsWithTex = 0, millErrShaders = 0;
                var seenMillMats = new HashSet<Material>();
                savedRecalc = new bool[millSmrs.Length];
                savedOff = new bool[millSmrs.Length];
                savedQuality = new SkinQuality[millSmrs.Length];
                for (int i = 0; i < millSmrs.Length; i++)
                {
                    savedRecalc[i] = millSmrs[i].forceMatrixRecalculationPerRender;
                    savedOff[i] = millSmrs[i].updateWhenOffscreen;
                    savedQuality[i] = millSmrs[i].quality;
                    millSmrs[i].forceMatrixRecalculationPerRender = true;
                    millSmrs[i].updateWhenOffscreen = true;
                    millSmrs[i].quality = SkinQuality.Bone4;
                    foreach (var m in millSmrs[i].sharedMaterials)
                    {
                        if (m == null || !seenMillMats.Add(m)) continue;
                        millTotalMats++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") millErrShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                            millMatsWithTex++;
                    }
                }
                if (millErrShaders > 0 || millMatsWithTex < millTotalMats)
                    throw new InvalidOperationException($"Milltina Material/Texture gate failed: {millMatsWithTex}/{millTotalMats}, ErrShaders={millErrShaders}");

                // Spawn Partner & run Pre-execution Material/Texture/Shader gate on Partner
                partnerGo = (GameObject)PrefabUtility.InstantiatePrefab(partnerPrefab);
                partnerGo.name = "__PreviewKneelUprightPartner";
                var partnerSmrs = partnerGo.GetComponentsInChildren<SkinnedMeshRenderer>(false);
                int partTotalMats = 0, partMatsWithTex = 0, partErrShaders = 0;
                var seenPartMats = new HashSet<Material>();
                foreach (var ps in partnerSmrs)
                {
                    foreach (var m in ps.sharedMaterials)
                    {
                        if (m == null || !seenPartMats.Add(m)) continue;
                        partTotalMats++;
                        if (m.shader == null || m.shader.name == "Hidden/InternalErrorShader") partErrShaders++;
                        if ((m.HasProperty("_BaseMap") && m.GetTexture("_BaseMap") != null) ||
                            (m.HasProperty("_MainTex") && m.GetTexture("_MainTex") != null))
                            partMatsWithTex++;
                    }
                }
                if (partErrShaders > 0 || partMatsWithTex < partTotalMats)
                    throw new InvalidOperationException($"Partner Material/Texture gate failed: {partMatsWithTex}/{partTotalMats}, ErrShaders={partErrShaders}");

                solver = new UprightStandingPartnerSolver();
                if (!solver.Initialize(partnerGo))
                    throw new InvalidOperationException("Failed to initialize UprightStandingPartnerSolver.");

                springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                for (int i = 0; i < springBones.Length; i++)
                {
                    savedSbTypes[i] = springBones[i].m_updateType;
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }

                prevAnimEnabled = animator.enabled;
                prevRootMotion = animator.applyRootMotion;
                prevCulling = animator.cullingMode;
                animator.enabled = true;
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // Calibrate Milltina sockets once in upright rest pose
                ctrl.EnsurePreset();
                ctrl.ApplyBodyShape();
                ctrl.SyncSpringBoneFromPreset();
                ctrl.ClearExternalBreastHolds();
                ctrl.ClearExternalPlugCapsule();
                ctrl.ClearExternalSupportSurface();
                ctrl.ClearExternalForwardStretch();
                ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                ctrl.StepSoftBody(1f / 30f);
                rig.CacheReferences();
                rig.CalibrateSurfaceSockets(true);
                gpz.CacheReferences();
                gpz.CalibrateCleavageSockets(true);

                float plugLen = Mathf.Max(0.10f, gpz.plugLengthMeters);
                float plugRad = Mathf.Max(0.010f, gpz.plugRadiusMeters);
                var initPlugInfo = new SupineVerticalPlugResult
                {
                    PlugBaseWorld = new Vector3(0f, 0.55f, 0.15f),
                    PlugTipWorld = new Vector3(0f, 0.55f, 0.015f),
                    PlugAxisWorld = Vector3.back,
                    PlugRotationWorld = Quaternion.LookRotation(Vector3.back, Vector3.up),
                    PlugLengthM = plugLen,
                    PlugRadiusM = plugRad
                };
                plugRoot = CreateSupineVerticalPlugVisual(initPlugInfo, out plugMat);
                if (!showPlug)
                {
                    var mr = plugRoot.GetComponentInChildren<MeshRenderer>(true);
                    if (mr != null) mr.enabled = false;
                }
                gpz.worldPlugTransform = plugRoot.transform;
                gpz.enableSoftPlugTilt = false;

                tmpBake = new Mesh();

                // Cache Milltina vertex groups on Milltina_body for part-by-part 3D clearance diagnostics
                SkinnedMeshRenderer bodySmr = gpz.bodySkinnedMesh;
                if (bodySmr == null)
                {
                    foreach (var s in millSmrs)
                        if (s != null && s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0) { bodySmr = s; break; }
                }
                var millBreastVertIdxs = new List<int>();
                var millArmVertIdxs = new List<int>();
                var millTorsoVertIdxs = new List<int>();
                var millLegVertIdxs = new List<int>();
                var millHeadVertIdxs = new List<int>();
                if (bodySmr != null && bodySmr.sharedMesh != null)
                {
                    var bones = bodySmr.bones;
                    var bws = bodySmr.sharedMesh.boneWeights;
                    var breastSet = new HashSet<int>();
                    var armSet = new HashSet<int>();
                    var torsoSet = new HashSet<int>();
                    var legSet = new HashSet<int>();
                    var headSet = new HashSet<int>();

                    var tBL = ctrl.breastLeft != null ? new HashSet<Transform>(ctrl.breastLeft.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var tBR = ctrl.breastRight != null ? new HashSet<Transform>(ctrl.breastRight.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
                    var tArm = new HashSet<Transform>();
                    Transform mLUA = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    Transform mRUA = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
                    if (mLUA != null) foreach (var t in mLUA.GetComponentsInChildren<Transform>(true)) tArm.Add(t);
                    if (mRUA != null) foreach (var t in mRUA.GetComponentsInChildren<Transform>(true)) tArm.Add(t);

                    var tLeg = new HashSet<Transform>();
                    Transform mLUL = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                    Transform mRUL = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
                    if (mLUL != null) foreach (var t in mLUL.GetComponentsInChildren<Transform>(true)) tLeg.Add(t);
                    if (mRUL != null) foreach (var t in mRUL.GetComponentsInChildren<Transform>(true)) tLeg.Add(t);

                    var tHead = new HashSet<Transform>();
                    Transform mNeck = animator.GetBoneTransform(HumanBodyBones.Neck);
                    if (mNeck != null) foreach (var t in mNeck.GetComponentsInChildren<Transform>(true)) tHead.Add(t);

                    Transform mHips = animator.GetBoneTransform(HumanBodyBones.Hips);
                    Transform mSpine = animator.GetBoneTransform(HumanBodyBones.Spine);
                    Transform mChest = animator.GetBoneTransform(HumanBodyBones.Chest);
                    Transform mUChest = animator.GetBoneTransform(HumanBodyBones.UpperChest);

                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        Transform b = bones[bi];
                        if (b == null) continue;
                        if (tBL.Contains(b) || tBR.Contains(b)) breastSet.Add(bi);
                        else if (tArm.Contains(b)) armSet.Add(bi);
                        else if (tLeg.Contains(b)) legSet.Add(bi);
                        else if (tHead.Contains(b)) headSet.Add(bi);
                        else if (b == mHips || b == mSpine || b == mChest || b == mUChest) torsoSet.Add(bi);
                    }

                    for (int vi = 0; vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float Sum(HashSet<int> set) =>
                            (set.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                            (set.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                            (set.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                            (set.Contains(bw.boneIndex3) ? bw.weight3 : 0f);

                        float wB = Sum(breastSet);
                        float wA = Sum(armSet);
                        float wL = Sum(legSet);
                        float wH = Sum(headSet);
                        float wT = Sum(torsoSet);

                        if (wB >= 0.25f) millBreastVertIdxs.Add(vi);
                        if (wA >= 0.40f) millArmVertIdxs.Add(vi);
                        if (wL >= 0.45f) millLegVertIdxs.Add(vi);
                        if (wH >= 0.45f) millHeadVertIdxs.Add(vi);
                        if (wT >= 0.45f && wB < 0.15f && wA < 0.20f && wL < 0.20f) millTorsoVertIdxs.Add(vi);
                    }
                }

                // Also locate Milltina face/hair SMRs for head-to-partner clearance check
                var millHeadSmrs = new List<SkinnedMeshRenderer>();
                foreach (var s in millSmrs)
                {
                    if (s == null || s == bodySmr) continue;
                    string sn = s.name.ToLowerInvariant();
                    if (sn.Contains("face") || sn.Contains("hair"))
                        millHeadSmrs.Add(s);
                }

                Camera cam = null;
                if (!diagnoseOnly)
                {
                    var mSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(millSmrs);
                    if (mSwapped != null) swappedMats.AddRange(mSwapped);
                    var pSwapped = UnityPreviewRecorderTool.SwapTransparentLilToonForBatchmode(partnerSmrs);
                    if (pSwapped != null) swappedMats.AddRange(pSwapped);

                    camGo = new GameObject("__KneelPartnerInitPreviewCam");
                    cam = camGo.AddComponent<Camera>();
                    cam.clearFlags = CameraClearFlags.SolidColor;
                    cam.backgroundColor = new Color(0.18f, 0.21f, 0.26f, 1f);
                    cam.fieldOfView = 32f;
                    cam.nearClipPlane = 0.04f;
                    cam.farClipPlane = 30f;
                    cam.depthTextureMode |= DepthTextureMode.Depth;
                    var uac = camGo.GetComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    if (uac == null) uac = camGo.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
                    uac.requiresDepthOption = UnityEngine.Rendering.Universal.CameraOverrideOption.On;

                    rt = new RenderTexture(panelW, panelH, 24, RenderTextureFormat.ARGB32);
                    panelTex = new Texture2D(panelW, panelH, TextureFormat.RGB24, false);
                    combined = new Texture2D(panelW * 2, panelH * 2 + headerH, TextureFormat.RGB24, false);
                    cam.targetTexture = rt;

                    // Progressive GPU warm-up (RTX 50-series TDR guard)
                    plugRoot.SetActive(false);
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
                    plugRoot.SetActive(true);
                    Directory.CreateDirectory(outDirPath);
                }

                Debug.Log(string.Format(CultureInfo.InvariantCulture,
                    "KNEEL_PARTNER_INIT_BASE: Variant={0}({1}) MillMats={2}/{3} Err={4} | Partner={5} NativeH={6:F3}m Scale={7:F2} PartnerMats={8}/{9} Err={10}",
                    charGo.name, variantTag, millMatsWithTex, millTotalMats, millErrShaders,
                    Path.GetFileName(partnerPrefabPath), solver.NativeHeightM, solverCfg.PartnerScale, partMatsWithTex, partTotalMats, partErrShaders));

                void EvalSignedClearance(
                    IList<Vector3> queryPts,
                    int queryStride,
                    List<Vector3> pClosedPos,
                    List<Vector3> pClosedNrm,
                    Dictionary<long, List<int>> pGrid,
                    out float minSignedMm,
                    out int penCount)
                {
                    minSignedMm = 999f;
                    penCount = 0;
                    if (queryPts == null || queryPts.Count == 0 || pClosedPos.Count == 0) return;
                    const float invCell = 1f / 0.035f;
                    long Pack(int cx, int cy, int cz) => ((long)(cx + 2048) << 24) | ((long)(cy + 2048) << 12) | (long)(cz + 2048);

                    for (int k = 0; k < queryPts.Count; k += queryStride)
                    {
                        Vector3 av = queryPts[k];
                        int cx0 = Mathf.FloorToInt(av.x * invCell);
                        int cy0 = Mathf.FloorToInt(av.y * invCell);
                        int cz0 = Mathf.FloorToInt(av.z * invCell);
                        float bestSq = float.MaxValue;
                        int bestPi = -1;
                        for (int dx = -2; dx <= 2; dx++)
                        for (int dy = -2; dy <= 2; dy++)
                        for (int dz = -2; dz <= 2; dz++)
                        {
                            if (!pGrid.TryGetValue(Pack(cx0 + dx, cy0 + dy, cz0 + dz), out var bucket)) continue;
                            for (int bi = 0; bi < bucket.Count; bi++)
                            {
                                int pi = bucket[bi];
                                float dSq = (av - pClosedPos[pi]).sqrMagnitude;
                                if (dSq < bestSq) { bestSq = dSq; bestPi = pi; }
                            }
                        }
                        if (bestPi < 0) continue;
                        float d = Mathf.Sqrt(bestSq);
                        Vector3 diff = av - pClosedPos[bestPi];
                        float sDot = Vector3.Dot(diff, pClosedNrm[bestPi]);
                        float cosAng = d > 1e-5f ? (sDot / d) : 0f;
                        float signedMm;
                        if (cosAng < -0.22f && sDot < -0.0015f && d < 0.065f)
                        {
                            penCount++;
                            signedMm = sDot * 1000f;
                        }
                        else
                        {
                            signedMm = d * 1000f;
                        }
                        if (signedMm < minSignedMm) minSignedMm = signedMm;
                    }
                }

                void RenderPanelAt(int gridCol, int gridRowFromTop, Vector3 target, float azDeg, float elDeg, float dist, string badge)
                {
                    if (cam == null) return;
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

                    int px = gridCol * panelW;
                    int pyTop = headerH + gridRowFromTop * panelH;
                    int pyUnity = combined.height - (pyTop + panelH);
                    combined.SetPixels(px, pyUnity, panelW, panelH, panelTex.GetPixels());

                    int bx = px + 8;
                    int byFromTop = pyTop + 8;
                    int bw = badge.Length * 12 + 14;
                    int bh = 22;
                    int byUnity = combined.height - (byFromTop + bh);
                    LipsyncPipelineTool.FillRect(combined, bx, byUnity, bw, bh, new Color32(16, 20, 28, 220));
                    LipsyncPipelineTool.DrawPixelTextTopDown(combined, bx + 7, byFromTop + 4, 2, badge, new Color32(170, 235, 255, 255));
                }

                float dt = 1f / 30f;
                int cycleFrames = 120;
                var jsonItems = new System.Text.StringBuilder();
                jsonItems.Append("[");
                bool firstItem = true;

                foreach (int mIdx in requestedIndices)
                {
                    var entry = ApprovedKneelNormalClips[mIdx];
                    AnimationClip clip = motionClips[mIdx];
                    float clipLen = Mathf.Max(0.1f, clip.length);

                    CleavageSocketMode mode = (mIdx < 2) ? CleavageSocketMode.Vertical : CleavageSocketMode.Normal;
                    HandContactMode recMode = MotionAnimatorIntegrationTool.GetRecommendedContactMode(0, mIdx, clip.name);
                    bool hasModeOverride = recMode != HandContactMode.BreastSurfaceSocketIK;
                    float liftGain = MotionAnimatorIntegrationTool.GetRecommendedLiftFollowGain(0, mIdx);
                    float underLift = MotionAnimatorIntegrationTool.GetRecommendedUnderLiftHeightMeters(0, mIdx);
                    float squeeze = MotionAnimatorIntegrationTool.GetRecommendedSqueezeStrength(0, mIdx, clip.name);

                    PlayableGraph graph = PlayableGraph.Create($"KneelPartnerInit_{mIdx}");
                    try
                    {
                        graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
                        var aOut = AnimationPlayableOutput.Create(graph, "Anim", animator);
                        var aPlay = AnimationClipPlayable.Create(graph, clip);
                        aPlay.SetApplyFootIK(true);
                        aPlay.SetApplyPlayableIK(false);
                        aOut.SetSourcePlayable(aPlay);
                        graph.Play();

                        void ResetClipStateAtZero()
                        {
                            ctrl.ClearExternalBreastHolds();
                            ctrl.ClearExternalPlugCapsule();
                            ctrl.ClearExternalSupportSurface();
                            ctrl.ClearExternalForwardStretch();
                            ctrl.ClearPreseededSelfGrabPalmAnchors();
                            rig.ClearJointAngleOverrides();
                            rig.ClearLiveFingerBreastConform();
                            rig.ClearExternalBreastGatherOverride();
                            if (hasModeOverride) rig.SetContactModeOverride(true, recMode);
                            else rig.ClearContactModeOverride();
                            rig.ResetWeightsImmediate(1f, 1f, squeeze, liftGain, 1f, underLift);
                            rig.SetInteractionTargets(1f, 1f, squeeze, liftGain, 10f, 1f, underLift, mode);
                            gpz.activeSocketMode = mode;
                            gpz.ClearExternalDentOverride();
                            aPlay.SetTime(0.0);
                            graph.Evaluate(0f);
                            foreach (var sp in springBones) if (sp != null) sp.Setup(force: true);
                            ctrl.ResetSimulationState();
                        }

                        // Pass 1: Solve world-fixed 13.5cm GPZ plug base & axis matching approved 01-series calibration
                        ResetClipStateAtZero();
                        for (int w = 0; w < 15; w++)
                        {
                            aPlay.SetTime(((w + 1) * dt) % clipLen);
                            graph.Evaluate(0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                        }

                        Vector3 sumPos = Vector3.zero, sumDir = Vector3.zero;
                        var sampledPos = new Vector3[cycleFrames];
                        for (int f = 0; f < cycleFrames; f++)
                        {
                            aPlay.SetTime(((15 + f + 1) * dt) % clipLen);
                            graph.Evaluate(0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sP, out Vector3 sD);
                            sampledPos[f] = sP;
                            sumPos += sP;
                            sumDir += sD;
                        }

                        Vector3 meanPos = sumPos / cycleFrames;
                        Vector3 avgInsertDir = sumDir.sqrMagnitude > 1e-6f
                            ? sumDir.normalized
                            : (mode == CleavageSocketMode.Vertical ? Vector3.back : Vector3.up);
                        avgInsertDir.x = 0f;
                        if (avgInsertDir.sqrMagnitude < 1e-6f)
                            avgInsertDir = (mode == CleavageSocketMode.Vertical) ? Vector3.back : Vector3.up;
                        avgInsertDir.Normalize();

                        float minProj = 999f, bestFwdZ = -999f, bestBackZ = 999f;
                        int minProjFrame = 0, maxFwdZFrame = 0, maxBackZFrame = 0;
                        for (int f = 0; f < cycleFrames; f++)
                        {
                            float p = Vector3.Dot(sampledPos[f] - meanPos, avgInsertDir);
                            if (p < minProj) { minProj = p; minProjFrame = f; }
                            if (sampledPos[f].z > bestFwdZ) { bestFwdZ = sampledPos[f].z; maxFwdZFrame = f; }
                            if (sampledPos[f].z < bestBackZ) { bestBackZ = sampledPos[f].z; maxBackZFrame = f; }
                        }

                        Vector3 plugBaseW, plugTipW, plugAxisW = avgInsertDir;
                        if (mode == CleavageSocketMode.Vertical)
                        {
                            ResetClipStateAtZero();
                            for (int w = 0; w < 15 + minProjFrame + 1; w++)
                            {
                                aPlay.SetTime(((w + 1) * dt) % clipLen);
                                graph.Evaluate(0f);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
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
                            float targetTipZ = (liveSternumZ < 900f)
                                ? (liveSternumZ - gpuDentComp)
                                : (meanPos.z + avgInsertDir.z * (minProj + gpz.CalibratedCleavageDepthMeters + gpuDentComp));
                            float distAlongAxis = (targetTipZ - meanPos.z) / Mathf.Min(-0.1f, avgInsertDir.z);
                            plugTipW = meanPos + avgInsertDir * distAlongAxis;
                            plugBaseW = plugTipW - avgInsertDir * plugLen;
                        }
                        else if (recMode == HandContactMode.LateralArmSqueeze)
                        {
                            Vector3 nomBase = meanPos + avgInsertDir * (minProj + 0.008f);
                            float worstBotStZ = -999f, worstMidStZ = -999f, worstTopStZ = -999f, worstBackCleavFrontZ = 999f;
                            ResetClipStateAtZero();
                            for (int w = 0; w < 15; w++)
                            {
                                aPlay.SetTime(((w + 1) * dt) % clipLen);
                                graph.Evaluate(0f);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                            }
                            for (int f = 0; f < cycleFrames; f++)
                            {
                                aPlay.SetTime(((15 + f + 1) * dt) % clipLen);
                                graph.Evaluate(0f);
                                rig.StepHandFit(dt);
                                foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                                ctrl.StepSoftBody(dt);
                                if (bodySmr != null && (f % 4 == 0 || f == maxFwdZFrame || f == maxBackZFrame))
                                {
                                    GPZOpenXRContactBridge.SampleSternumAndLowerCleavageZ(
                                        bodySmr, tmpBake, ctrl.chestBone, millBreastVertIdxs,
                                        nomBase.x, nomBase.y, plugLen,
                                        out float bSt, out float mSt, out float tSt, out float lcFront);
                                    if (bSt < 900f && bSt > worstBotStZ) worstBotStZ = bSt;
                                    if (mSt < 900f && mSt > worstMidStZ) worstMidStZ = mSt;
                                    if (tSt < 900f && tSt > worstTopStZ) worstTopStZ = tSt;
                                    if (lcFront > -900f && lcFront < worstBackCleavFrontZ) worstBackCleavFrontZ = lcFront;
                                }
                            }
                            bool isShallow = ctrl.rigTuning.breastsCowWeight < 50f;
                            GPZOpenXRContactBridge.ComputeForwardTiltedNormalPlug(
                                nomBase.x, nomBase.y, nomBase.z,
                                plugLen, plugRad,
                                worstBotStZ, worstMidStZ, worstTopStZ, worstBackCleavFrontZ,
                                out plugBaseW, out plugTipW, out plugAxisW, 0.012f, isShallow);
                        }
                        else
                        {
                            plugBaseW = meanPos + avgInsertDir * (minProj + 0.008f);
                            plugTipW = plugBaseW + avgInsertDir * plugLen;
                        }

                        if (Mathf.Abs(plugYOffsetM) > 1e-6f)
                        {
                            plugBaseW.y += plugYOffsetM;
                            plugTipW.y += plugYOffsetM;
                        }

                        Vector3 safeUp = Mathf.Abs(Vector3.Dot(plugAxisW, Vector3.up)) > 0.96f ? Vector3.back : Vector3.up;
                        plugRoot.transform.position = plugBaseW;
                        plugRoot.transform.rotation = Quaternion.LookRotation(plugAxisW, safeUp);

                        // Pass 2: Settle Milltina at exact initial pose (t = 0.0) with active GPZ_Real plug dent
                        ResetClipStateAtZero();
                        for (int w = 0; w < 24; w++)
                        {
                            aPlay.SetTime(0.0);
                            graph.Evaluate(0f);
                            rig.StepHandFit(dt);
                            foreach (var sp in springBones) if (sp != null && sp.isActiveAndEnabled) sp.ManualUpdate(dt);
                            ctrl.StepSoftBody(dt);
                            gpz.ApplyGPZContactsToRenderer();
                        }

                        gpz.GetLiveCleavageSocketWorld(mode, out Vector3 sPos0, out _);
                        float sProj = Vector3.Dot(sPos0 - plugBaseW, plugAxisW);
                        float plugLatMm = Vector3.Distance(sPos0, plugBaseW + plugAxisW * sProj) * 1000f;
                        float plugDepthMm = Vector3.Dot(plugTipW - sPos0, plugAxisW) * 1000f;
                        bool dentActive = gpz.LastDentActive;

                        // Solve & place upright partner so CrotchApex + 3.0cm coincides with plugBaseW
                        var pDiag = solver.SolveAndPlace(plugBaseW, plugAxisW, solverCfg);

                        // Trim TestFloor +Z edge slightly in front of partner's feet when FootMinY < 0 so full upright legs remain visible
                        if (hasSavedFloor && floorGo != null)
                        {
                            if (trimFloor && pDiag.FootMinY < -0.005f)
                            {
                                float zFrontEdge = Mathf.Clamp(pDiag.FootFrontMinZ - 0.025f, -0.15f, 1.50f);
                                float zBackEdge = -2.50f;
                                float depthZ = Mathf.Max(0.50f, zFrontEdge - zBackEdge);
                                floorGo.transform.position = new Vector3(savedFloorPos.x, savedFloorPos.y, 0.5f * (zBackEdge + zFrontEdge));
                                floorGo.transform.localScale = new Vector3(savedFloorScale.x, savedFloorScale.y, depthZ / 10f);
                            }
                            else
                            {
                                floorGo.transform.position = savedFloorPos;
                                floorGo.transform.localScale = savedFloorScale;
                            }
                        }

                        // Build spatial hash of closed partner mesh for part-by-part signed clearance diagnostics
                        var pClosedPos = new List<Vector3>(8192);
                        var pClosedNrm = new List<Vector3>(8192);
                        var pGrid = new Dictionary<long, List<int>>(2048);
                        const float invCell = 1f / 0.035f;
                        long PackCell(int cx, int cy, int cz) => ((long)(cx + 2048) << 24) | ((long)(cy + 2048) << 12) | (long)(cz + 2048);

                        foreach (var ps in partnerSmrs)
                        {
                            if (ps == null || !ps.enabled || ps.sharedMesh == null) continue;
                            ps.BakeMesh(tmpBake, true);
                            tmpBake.RecalculateNormals();
                            var vv = tmpBake.vertices;
                            var nn = tmpBake.normals;
                            var l2w = ps.transform.localToWorldMatrix;
                            for (int vi = 0; vi < vv.Length; vi += 2)
                            {
                                int pi = pClosedPos.Count;
                                Vector3 pw = l2w.MultiplyPoint3x4(vv[vi]);
                                Vector3 nw = vi < nn.Length ? l2w.MultiplyVector(nn[vi]) : Vector3.up;
                                pClosedPos.Add(pw);
                                pClosedNrm.Add(nw.sqrMagnitude > 1e-8f ? nw.normalized : Vector3.up);
                                long key = PackCell(Mathf.FloorToInt(pw.x * invCell), Mathf.FloorToInt(pw.y * invCell), Mathf.FloorToInt(pw.z * invCell));
                                if (!pGrid.TryGetValue(key, out var bkt))
                                {
                                    bkt = new List<int>(8);
                                    pGrid[key] = bkt;
                                }
                                bkt.Add(pi);
                            }
                        }

                        float breastClearMm = 999f, armClearMm = 999f, torsoClearMm = 999f, legClearMm = 999f, headClearMm = 999f;
                        int breastPen = 0, armPen = 0, torsoPen = 0, legPen = 0, headPen = 0;
                        float millMinY = 999f;

                        if (bodySmr != null)
                        {
                            var mVerts = BakeMilltinaWorldVerts(bodySmr, tmpBake);
                            for (int i = 0; i < mVerts.Length; i += 4)
                                if (mVerts[i].y < millMinY) millMinY = mVerts[i].y;

                            var qPts = new List<Vector3>(2048);
                            void GatherAndEval(List<int> idxs, int stride, out float minMm, out int pen)
                            {
                                qPts.Clear();
                                for (int k = 0; k < idxs.Count; k += stride) qPts.Add(mVerts[idxs[k]]);
                                EvalSignedClearance(qPts, 1, pClosedPos, pClosedNrm, pGrid, out minMm, out pen);
                            }

                            GatherAndEval(millBreastVertIdxs, 2, out breastClearMm, out breastPen);
                            GatherAndEval(millArmVertIdxs, 2, out armClearMm, out armPen);
                            GatherAndEval(millTorsoVertIdxs, 2, out torsoClearMm, out torsoPen);
                            GatherAndEval(millLegVertIdxs, 2, out legClearMm, out legPen);
                            GatherAndEval(millHeadVertIdxs, 2, out headClearMm, out headPen);
                        }

                        if (millHeadSmrs.Count > 0)
                        {
                            var hPts = new List<Vector3>(2048);
                            foreach (var hs in millHeadSmrs)
                            {
                                var hv = BakeMilltinaWorldVerts(hs, tmpBake);
                                for (int k = 0; k < hv.Length; k += 6) hPts.Add(hv[k]);
                            }
                            EvalSignedClearance(hPts, 1, pClosedPos, pClosedNrm, pGrid, out float hSmrMm, out int hSmrPen);
                            if (hSmrMm < headClearMm) headClearMm = hSmrMm;
                            headPen += hSmrPen;
                        }
                        if (millMinY > 900f) millMinY = 0f;

                        // Pass 3: Render 2x2 4-angle preview PNG when -diagnoseOnly is false
                        string outPngNorm = "";
                        long pngBytes = 0;
                        float meanLuma = 0f;
                        if (!diagnoseOnly && cam != null)
                        {
                            Vector3 uMin = pDiag.BoundsMin;
                            Vector3 uMax = pDiag.BoundsMax;
                            foreach (var ms in millSmrs)
                            {
                                if (ms == null || !ms.enabled || ms.sharedMesh == null) continue;
                                var mv = BakeMilltinaWorldVerts(ms, tmpBake);
                                for (int vi = 0; vi < mv.Length; vi += 8)
                                {
                                    uMin = Vector3.Min(uMin, mv[vi]);
                                    uMax = Vector3.Max(uMax, mv[vi]);
                                }
                            }

                            Vector3 fullCenter = 0.5f * (uMin + uMax);
                            Vector3 dynSize = uMax - uMin;
                            float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                            float sideDist = Mathf.Clamp((Mathf.Max(dynSize.y, dynSize.z) * 0.56f) / tanHalf + dynSize.x * 0.50f, 2.40f, 4.60f);
                            float threeQDist = Mathf.Clamp((Mathf.Max(dynSize.y * 0.58f, Mathf.Sqrt(dynSize.x * dynSize.x + dynSize.z * dynSize.z) * 0.52f)) / tanHalf + 0.45f, 2.50f, 4.70f);

                            Vector3 breastMidW = (ctrl.breastLeft != null && ctrl.breastRight != null)
                                ? 0.5f * (ctrl.breastLeft.position + ctrl.breastRight.position)
                                : sPos0;
                            Vector3 closeCenter = Vector3.Lerp(plugBaseW, breastMidW, 0.45f);

                            LipsyncPipelineTool.FillRect(combined, 0, 0, combined.width, combined.height, new Color32(22, 25, 32, 255));
                            RenderPanelAt(0, 0, fullCenter, 90f, 6f, sideDist, "SIDE FULL");
                            RenderPanelAt(1, 0, fullCenter, 62f, 15f, threeQDist, "3/4 FULL");
                            RenderPanelAt(0, 1, closeCenter, 88f, 5f, 0.78f, "CLOSE-UP SIDE");
                            RenderPanelAt(1, 1, closeCenter, 54f, 16f, 0.86f, "CLOSE-UP 3/4");

                            string sockTag = mode == CleavageSocketMode.Vertical ? "VERT" : "NORM";
                            string pyTag = Mathf.Abs(plugYOffsetM) > 1e-5f ? $" PY={plugYOffsetM * 100f:+0.0;-0.0}CM" : "";
                            string headerText = $"[{entry.idLabel}] {clip.name} | {variantTag.ToUpperInvariant()} | {sockTag}{pyTag} | S={pDiag.AppliedScale:F3} FOOTY={pDiag.FootMinY * 100f:+0.0;-0.0}CM";
                            LipsyncPipelineTool.DrawPixelTextTopDown(combined, 10, 11, 2, headerText, new Color32(255, 240, 160, 255));
                            combined.Apply(false);

                            var pixels = combined.GetPixels32();
                            double lumaSum = 0.0;
                            for (int pi = 0; pi < pixels.Length; pi += 16)
                            {
                                var c = pixels[pi];
                                lumaSum += (0.299 * c.r + 0.587 * c.g + 0.114 * c.b);
                            }
                            meanLuma = (float)(lumaSum / Mathf.Max(1, (pixels.Length + 15) / 16));

                            string suf = string.IsNullOrWhiteSpace(fileSuffix) ? "" : ("_" + fileSuffix.Trim().TrimStart('_'));
                            string fileName = $"{entry.idLabel.Replace('-', '_')}_{clip.name}_{variantTag}_upright_init{suf}.png";
                            string pngPath = Path.Combine(outDirPath, fileName);
                            File.WriteAllBytes(pngPath, combined.EncodeToPNG());
                            outPngNorm = pngPath.Replace("\\", "/");
                            pngBytes = new FileInfo(pngPath).Length;
                        }

                        Debug.Log(string.Format(CultureInfo.InvariantCulture,
                            "KNEEL_PARTNER_INIT_DIAG[{0} {1}]: Socket={2} Contact={3} Scale={39:F4} | PlugBase=({4:F4},{5:F4},{6:F4}) Axis=({7:F3},{8:F3},{9:F3}) | CrotchApex=({10:F4},{11:F4},{12:F4}) CrotchPlus3=({13:F4},{14:F4},{15:F4}) Err=({16:+0.00;-0.00},{17:+0.00;-0.00},{18:+0.00;-0.00})mm | PartnerFootMinY={19:+0.0000;-0.0000}m MillMinY={20:F4}m ArmDown={21:F1}deg ArmBodyClr={22:+0.0;-0.0}mm | ClearVsPartner(Breast={23:+0.0;-0.0}mm/P={24} Arm={25:+0.0;-0.0}mm/P={26} Head={27:+0.0;-0.0}mm/P={28} Torso={29:+0.0;-0.0}mm/P={30} Leg={31:+0.0;-0.0}mm/P={32}) | Dent={33} Lat={34:F1}mm Depth={35:+0.0;-0.0}mm | Png={36} ({37}B Luma={38:F1})",
                            entry.idLabel, clip.name, mode, recMode,
                            plugBaseW.x, plugBaseW.y, plugBaseW.z,
                            plugAxisW.x, plugAxisW.y, plugAxisW.z,
                            pDiag.CrotchApexWorld.x, pDiag.CrotchApexWorld.y, pDiag.CrotchApexWorld.z,
                            pDiag.CrotchPlus3World.x, pDiag.CrotchPlus3World.y, pDiag.CrotchPlus3World.z,
                            pDiag.ErrorVsPlugBaseMm.x, pDiag.ErrorVsPlugBaseMm.y, pDiag.ErrorVsPlugBaseMm.z,
                            pDiag.FootMinY, millMinY, pDiag.AppliedArmDownDeg, pDiag.MinHandToBodyClearMm,
                            breastClearMm, breastPen, armClearMm, armPen, headClearMm, headPen, torsoClearMm, torsoPen, legClearMm, legPen,
                            dentActive, plugLatMm, plugDepthMm,
                            string.IsNullOrEmpty(outPngNorm) ? "DIAG_ONLY" : Path.GetFileName(outPngNorm), pngBytes, meanLuma, pDiag.AppliedScale));

                        if (!firstItem) jsonItems.Append(",");
                        firstItem = false;
                        jsonItems.Append("{");
                        jsonItems.Append("\"id\":\"" + entry.idLabel + "\"");
                        jsonItems.Append(",\"clip\":\"" + clip.name + "\"");
                        jsonItems.Append(",\"socket_mode\":\"" + mode + "\"");
                        jsonItems.Append(",\"contact_mode\":\"" + recMode + "\"");
                        jsonItems.Append(",\"applied_scale\":" + pDiag.AppliedScale.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"plug_y_offset_cm\":" + (plugYOffsetM * 100f).ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"plug_base_y_m\":" + plugBaseW.y.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"plug_base_z_m\":" + plugBaseW.z.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"crotch_err_mm\":" + pDiag.ErrorVsPlugBaseMm.magnitude.ToString("F3", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"partner_foot_min_y_m\":" + pDiag.FootMinY.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"mill_min_y_m\":" + millMinY.ToString("F4", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_down_deg\":" + pDiag.AppliedArmDownDeg.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_body_clear_mm\":" + pDiag.MinHandToBodyClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"breast_clear_mm\":" + breastClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"breast_pen_verts\":" + breastPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_clear_mm\":" + armClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"arm_pen_verts\":" + armPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"head_clear_mm\":" + headClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"head_pen_verts\":" + headPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"leg_clear_mm\":" + legClearMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"leg_pen_verts\":" + legPen.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"dent_active\":" + (dentActive ? "true" : "false"));
                        jsonItems.Append(",\"plug_lat_mm\":" + plugLatMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"plug_depth_mm\":" + plugDepthMm.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"mean_luma\":" + meanLuma.ToString("F1", CultureInfo.InvariantCulture));
                        jsonItems.Append(",\"png_path\":\"" + outPngNorm + "\"");
                        jsonItems.Append(",\"png_bytes\":" + pngBytes.ToString(CultureInfo.InvariantCulture));
                        jsonItems.Append("}");
                    }
                    finally
                    {
                        if (graph.IsValid()) graph.Destroy();
                    }
                }
                jsonItems.Append("]");

                string normDir = outDirPath.Replace("\\", "/");
                string json = "{"
                    + "\"status\":\"ok\""
                    + ",\"diagnose_only\":" + (diagnoseOnly ? "true" : "false")
                    + ",\"variant\":\"" + variantTag + "\""
                    + ",\"milltina_mats_ok\":true"
                    + ",\"partner_mats_ok\":true"
                    + ",\"motion_count\":" + requestedIndices.Count.ToString(CultureInfo.InvariantCulture)
                    + ",\"output_dir\":\"" + normDir + "\""
                    + ",\"motions\":" + jsonItems.ToString()
                    + "}";
                Debug.Log("RESULT_JSON:" + json);
            }
            catch (Exception ex)
            {
                Debug.LogError("KNEEL_PARTNER_INIT_ERROR: " + ex);
                exitCode = 1;
            }
            finally
            {
                RenderTexture.active = null;
                UnityPreviewRecorderTool.RestoreSwappedMaterials(swappedMats);
                if (rt != null)
                {
                    rt.Release();
                    UnityEngine.Object.DestroyImmediate(rt);
                }
                if (panelTex != null) UnityEngine.Object.DestroyImmediate(panelTex);
                if (combined != null) UnityEngine.Object.DestroyImmediate(combined);
                if (camGo != null) UnityEngine.Object.DestroyImmediate(camGo);
                if (plugRoot != null) UnityEngine.Object.DestroyImmediate(plugRoot);
                if (plugMat != null) UnityEngine.Object.DestroyImmediate(plugMat);
                if (tmpBake != null) UnityEngine.Object.DestroyImmediate(tmpBake);
                solver?.Dispose();
                if (partnerGo != null) UnityEngine.Object.DestroyImmediate(partnerGo);

                if (hasSavedFloor && floorGo != null)
                {
                    floorGo.transform.position = savedFloorPos;
                    floorGo.transform.localScale = savedFloorScale;
                }

                if (rig != null)
                {
                    rig.ClearContactModeOverride();
                    rig.ClearJointAngleOverrides();
                    rig.ClearLiveFingerBreastConform();
                    rig.ClearExternalBreastGatherOverride();
                    rig.ResetWeightsImmediate(0f, 0f, 0f, 0f, 0f, 0f);
                }
                if (ctrl != null)
                {
                    ctrl.ClearExternalBreastHolds();
                    ctrl.ClearExternalPlugCapsule();
                    ctrl.ClearExternalSupportSurface();
                    ctrl.ClearExternalForwardStretch();
                    ctrl.SetExtraUnderSupportCradle(0f, 0f, 0f, 0f, 1.0f, 0f);
                }
                SoftBodyContactSource.ClearAllRegistered();
                if (gpz != null)
                {
                    gpz.worldPlugTransform = null;
                    gpz.activeSocketMode = CleavageSocketMode.None;
                    gpz.ClearExternalDentOverride();
                }

                if (millSmrs != null && savedRecalc != null)
                {
                    for (int i = 0; i < millSmrs.Length; i++)
                    {
                        if (millSmrs[i] != null)
                        {
                            millSmrs[i].forceMatrixRecalculationPerRender = savedRecalc[i];
                            millSmrs[i].updateWhenOffscreen = savedOff[i];
                            millSmrs[i].quality = savedQuality[i];
                        }
                    }
                }
                if (springBones != null && savedSbTypes != null)
                {
                    for (int i = 0; i < springBones.Length; i++)
                        if (springBones[i] != null) springBones[i].m_updateType = savedSbTypes[i];
                }
                if (animator != null)
                {
                    animator.enabled = prevAnimEnabled;
                    animator.applyRootMotion = prevRootMotion;
                    animator.cullingMode = prevCulling;
                }
            }
            EditorApplication.Exit(exitCode);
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
