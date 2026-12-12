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
        public const string DefaultPartnerPrefabPath = "Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts.prefab";
        private const string DefaultScenePath = "Assets/Scenes/MilltinaMotionTest.unity";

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

        public static void DiagnoseSupinePartnerBatch()
        {
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                string scenePath = GetArg(args, "-scenePath", DefaultScenePath);
                string clipPath = GetArg(args, "-clipPath", "Assets/GameCharacters/Common/Motions/Kimodo_Grind_v08/Kimodo_Grind_v08.anim");
                string partnerPrefabPath = GetArg(args, "-partnerPrefab", DefaultPartnerPrefabPath);
                int variantIndex = int.Parse(GetArg(args, "-variantIndex", "0"), CultureInfo.InvariantCulture);
                float partnerScale = float.Parse(GetArg(args, "-partnerScale", "1.0"), CultureInfo.InvariantCulture);
                float legSpreadDeg = float.Parse(GetArg(args, "-legSpreadDeg", "34.0"), CultureInfo.InvariantCulture);
                float armDownDeg = float.Parse(GetArg(args, "-armDownDeg", "62.0"), CultureInfo.InvariantCulture);
                float groinZOffset = float.Parse(GetArg(args, "-groinZOffset", "0.0"), CultureInfo.InvariantCulture);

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
                var springBones = charGo.GetComponentsInChildren<VRMSpringBone>(true);
                var savedSbTypes = new VRMSpringBone.SpringBoneUpdateType[springBones.Length];
                for (int i = 0; i < springBones.Length; i++)
                {
                    savedSbTypes[i] = springBones[i].m_updateType;
                    springBones[i].m_updateType = VRMSpringBone.SpringBoneUpdateType.Manual;
                    springBones[i].Setup(force: true);
                }
                if (ctrl != null)
                {
                    ctrl.EnsurePreset();
                    ctrl.ApplyBodyShape();
                    ctrl.SyncSpringBoneFromPreset();
                    ctrl.ClearExternalBreastHolds();
                }

                var res = SpawnAndPlaceSupinePartner(
                    charGo, animator, ctrl, springBones, clip,
                    partnerPrefabPath, partnerScale, legSpreadDeg, armDownDeg, groinZOffset,
                    runClearanceAudit: true);

                for (int i = 0; i < springBones.Length; i++)
                    if (springBones[i] != null) springBones[i].m_updateType = savedSbTypes[i];

                if (res.Instance != null)
                    UnityEngine.Object.DestroyImmediate(res.Instance);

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
            bool runClearanceAudit = true)
        {
            var res = new SupinePlacementResult { AppliedScale = partnerScale };

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(partnerPrefabPath);
            if (prefab == null)
                throw new FileNotFoundException($"Partner prefab not found: {partnerPrefabPath}");

            // 1) Evaluate Milltina at motion start (t = 0) with settled SoftBody to get exact chest/breast midpoint
            bool prevEnabled = milltinaAnimator.enabled;
            bool prevRootMotion = milltinaAnimator.applyRootMotion;
            AnimatorCullingMode prevCulling = milltinaAnimator.cullingMode;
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
                if (ctrl != null) ctrl.ResetSimulationState();
                // Settle SoftBody at t=0 pose for 20 steps so gravity droop matches recording start
                for (int w = 0; w < 20; w++)
                {
                    t0Play.SetTime(0.0);
                    t0Graph.Evaluate(0f);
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
                        breastMidT0 = Vector3.Lerp(breastMidT0, tipMid, 0.55f);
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
            var partnerGo = UnityEngine.Object.Instantiate(prefab);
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
            var tmpBake = new Mesh();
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

            // 5) Bake posed partner mesh to ground exact floor minY = 0.000m AND compute groin center & groin top Y
            Vector3 pMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 pMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            foreach (var s in pSmrs)
            {
                var verts = BakeWorldVerts(s, tmpBake);
                for (int i = 0; i < verts.Length; i++)
                {
                    pMin = Vector3.Min(pMin, verts[i]);
                    pMax = Vector3.Max(pMax, verts[i]);
                }
            }

            // Groin center: midpoint of hip sockets (crotch/groin sits right at the hip-socket / pubic junction!)
            Vector3 curGroin = (pLUpperLeg != null && pRUpperLeg != null)
                ? 0.5f * (pLUpperLeg.position + pRUpperLeg.position)
                : (pHips != null ? pHips.position : Vector3.zero);
            if (pHips != null && pLUpperLeg != null && pRUpperLeg != null)
            {
                // Blend slightly toward hip sockets (groin/pubic area is slightly caudal to Hips center, right between hip sockets)
                Vector3 hipMid = 0.5f * (pLUpperLeg.position + pRUpperLeg.position);
                curGroin = Vector3.Lerp(pHips.position, hipMid, 0.75f);
            }

            Vector3 shift = new Vector3(
                breastMidT0.x - curGroin.x,
                -pMin.y,
                (breastMidT0.z + groinZOffset) - curGroin.z);
            partnerGo.transform.position += shift;

            // Recompute final groin, bounds, and groin top skin Y after final placement
            Vector3 finalGroin = curGroin + shift;
            float groinTopY = 0f;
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
                    if (Mathf.Abs(wp.x - finalGroin.x) < 0.08f && Mathf.Abs(wp.z - finalGroin.z) < 0.08f)
                        groinTopY = Mathf.Max(groinTopY, wp.y);
                    if (i % 2 == 0)
                    {
                        partnerAllVerts.Add(wp);
                        if (wp.z < finalGroin.z - 0.04f)
                            partnerLegVerts.Add(wp);
                    }
                }
            }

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

            UnityEngine.Object.DestroyImmediate(tmpBake);
            milltinaAnimator.enabled = prevEnabled;
            milltinaAnimator.applyRootMotion = prevRootMotion;
            milltinaAnimator.cullingMode = prevCulling;

            return res;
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

        private static string GetArg(string[] args, string key, string fallback)
        {
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return fallback;
        }
    }
}
