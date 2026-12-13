using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Reusable runtime &amp; batchmode solver that poses a Humanoid partner character
    /// (e.g. Superhero_Male_HeadlessNoShorts_v02) in a grounded kneeling straddle ("膝立ちで跨る")
    /// facing -Z over supine Milltina, with exact closed-loop alignment placing the partner's
    /// anatomical CrotchApex + 3.0cm ventral pubic surface flush onto the target GPZ plug base.
    /// </summary>
    public class KneelingStraddlePartnerSolver
    {
        public struct Config
        {
            public float KneeHalfX;           // Straddle knee half-width outside Milltina's torso/elbows (m)
            public float AnkleHalfX;          // Natural kneeling ankle half-width behind knees (m)
            public float PelvisForwardPitchDeg; // Gentle forward pelvic tilt toward cleavage (deg)
            public float SpineForwardLean;    // Humanoid Spine Front-Back lean
            public float ChestForwardLean;    // Humanoid Chest Front-Back lean
            public float BaseEmbedMeters;     // Optional embed along plug axis (0 = exact CrotchApex+3cm flush)
            public bool AutoLiftClearTorso;          // If true, auto-lifts hips to clear Milltina's torso; if false, keeps OverridePartnerTargetY/v04 hip height
            public float OverridePartnerTargetY;     // Exact Partner CrotchApex+3cm world Y (0.1450m = exact v04 Motion03 height; <=0 uses basePlugPosWorld.y)
            public float TorsoClearanceMarginMeters; // Vertical clearance above Milltina's torso when AutoLiftClearTorso=true (m)
            public float PlugExtraLiftMeters;        // Extra upward plug shift above Partner target height (+0.030m = +3cm above v04)

            public static Config Default => new Config
            {
                KneeHalfX = 0.450f,
                AnkleHalfX = 0.390f,
                PelvisForwardPitchDeg = -10.0f,
                SpineForwardLean = 0.22f,
                ChestForwardLean = 0.10f,
                BaseEmbedMeters = 0.0f,
                AutoLiftClearTorso = false,
                OverridePartnerTargetY = 0.1450f,
                TorsoClearanceMarginMeters = 0.004f,
                PlugExtraLiftMeters = 0.030f
            };
        }

        public struct DiagnosticResult
        {
            public Vector3 CrotchApexWorld;
            public Vector3 CrotchPlus3World;
            public Vector3 TargetPlugBaseWorld;
            public Vector3 FinalPlugBaseWorld;
            public Vector3 ErrorVsPlugBaseMm;
            public float HipLiftY;
            public float MinPelvisToTorsoGap;
            public float KneeMinY;
            public float FootMinY;
            public float ToeTipMinY;
            public float HeelMinY;
            public float ToeRelZ;
            public float PelvisMinY;
            public Vector3 LeftKneeWorld;
            public Vector3 RightKneeWorld;
            public Vector3 LeftAnkleWorld;
            public Vector3 RightAnkleWorld;
            public Vector3 HipsWorld;
            public bool HasToeBones;
            public float ElbowAngleDeg;
            public Vector3 LeftShoulderWorld;
            public Vector3 LeftElbowWorld;
            public Vector3 LeftHandWorld;
            public float HandMinY;
            public float MinHandToOwnLegDist;
            public float HandOwnLegOverlapY;
        }

        public GameObject PartnerRoot { get; private set; }
        public Animator PartnerAnimator { get; private set; }
        public SkinnedMeshRenderer[] PartnerRenderers { get; private set; }

        private HumanPoseHandler _handler;
        private Transform _hips, _spine, _chest;
        private Transform _lUL, _lLL, _lFoot, _lToes, _rUL, _rLL, _rFoot, _rToes;
        private float _thighLenL, _shinLenL, _thighLenR, _shinLenR;
        private Quaternion _invRestUL_L, _invRestLL_L, _invRestFootL, _invRestToesL;
        private Quaternion _invRestUL_R, _invRestLL_R, _invRestFootR, _invRestToesR;
        private List<int>[] _pelvisVertsPerSmr;
        private List<int>[] _kneeVertsPerSmr;
        private List<int>[] _footVertsPerSmr;
        private List<int>[] _handVertsPerSmr;
        private int _mSpineFB, _mChestFB;
        private int _mLArmDU, _mRArmDU, _mLArmFB, _mRArmFB, _mLForeSt, _mRForeSt;
        private int _mLShDU, _mRShDU;

        public bool Initialize(GameObject partnerRoot)
        {
            PartnerRoot = partnerRoot;
            if (partnerRoot == null) return false;

            PartnerAnimator = partnerRoot.GetComponentInChildren<Animator>(true);
            if (PartnerAnimator == null || PartnerAnimator.avatar == null || !PartnerAnimator.avatar.isHuman)
                return false;

            PartnerAnimator.enabled = true;
            PartnerAnimator.applyRootMotion = false;
            PartnerAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            PartnerRenderers = partnerRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            foreach (var smr in PartnerRenderers)
            {
                if (smr != null)
                {
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                }
            }

            _hips = PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
            _spine = PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
            _chest = PartnerAnimator.GetBoneTransform(HumanBodyBones.Chest);
            _lUL = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            _lLL = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            _lFoot = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftFoot);
            _lToes = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftToes);
            _rUL = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            _rLL = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            _rFoot = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
            _rToes = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightToes);
            if (_hips == null || _spine == null || _lUL == null || _lLL == null || _lFoot == null ||
                _rUL == null || _rLL == null || _rFoot == null)
                return false;

            _handler = new HumanPoseHandler(PartnerAnimator.avatar, PartnerAnimator.transform);
            int mc = HumanTrait.MuscleCount;
            string[] names = HumanTrait.MuscleName;
            int FindM(string n) { for (int i = 0; i < mc; i++) if (string.Equals(names[i], n, StringComparison.Ordinal)) return i; return -1; }
            _mSpineFB = FindM("Spine Front-Back");
            _mChestFB = FindM("Chest Front-Back");
            _mLArmDU = FindM("Left Arm Down-Up");
            _mRArmDU = FindM("Right Arm Down-Up");
            _mLArmFB = FindM("Left Arm Front-Back");
            _mRArmFB = FindM("Right Arm Front-Back");
            _mLForeSt = FindM("Left Forearm Stretch");
            _mRForeSt = FindM("Right Forearm Stretch");
            _mLShDU = FindM("Left Shoulder Down-Up");
            _mRShDU = FindM("Right Shoulder Down-Up");

            // Calibrate rest T-pose limb lengths & zero-twist inverse rest frames (standing upright facing +Z)
            partnerRoot.transform.position = Vector3.zero;
            partnerRoot.transform.rotation = Quaternion.identity;
            var tp = new HumanPose { bodyPosition = new Vector3(0f, 1f, 0f), bodyRotation = Quaternion.identity, muscles = new float[mc] };
            _handler.SetHumanPose(ref tp);

            _thighLenL = Vector3.Distance(_lUL.position, _lLL.position);
            _shinLenL = Vector3.Distance(_lLL.position, _lFoot.position);
            _thighLenR = Vector3.Distance(_rUL.position, _rLL.position);
            _shinLenR = Vector3.Distance(_rLL.position, _rFoot.position);

            Quaternion ComputeInvRest(Transform a, Transform b)
            {
                Vector3 d = (b.position - a.position).normalized;
                Vector3 f = Vector3.Cross(d, Vector3.right).normalized;
                if (f.sqrMagnitude < 1e-5f) f = Vector3.forward;
                return Quaternion.Inverse(Quaternion.LookRotation(f, -d)) * a.rotation;
            }
            _invRestUL_L = ComputeInvRest(_lUL, _lLL);
            _invRestLL_L = ComputeInvRest(_lLL, _lFoot);
            _invRestUL_R = ComputeInvRest(_rUL, _rLL);
            _invRestLL_R = ComputeInvRest(_rLL, _rFoot);
            // Measure ACTUAL foot-to-toes vector in current HumanPose (muscles=0 bends knees ~80 deg, so NEVER assume LookRotation(forward, up)!)
            Quaternion ComputeInvRestFoot(Transform ft, Transform ts)
            {
                Vector3 fwd = (ts != null && (ts.position - ft.position).sqrMagnitude > 1e-6f)
                    ? (ts.position - ft.position).normalized
                    : Vector3.forward;
                Vector3 up = Vector3.Cross(fwd, Vector3.right);
                if (up.sqrMagnitude < 1e-5f) up = Vector3.up;
                up.Normalize();
                return Quaternion.Inverse(Quaternion.LookRotation(fwd, up)) * ft.rotation;
            }
            Quaternion ComputeInvRestToes(Transform ft, Transform ts)
            {
                if (ts == null) return Quaternion.identity;
                Vector3 fwd = ((ts.position - ft.position).sqrMagnitude > 1e-6f)
                    ? (ts.position - ft.position).normalized
                    : Vector3.forward;
                Vector3 up = Vector3.Cross(fwd, Vector3.right);
                if (up.sqrMagnitude < 1e-5f) up = Vector3.up;
                up.Normalize();
                return Quaternion.Inverse(Quaternion.LookRotation(fwd, up)) * ts.rotation;
            }
            _invRestFootL = ComputeInvRestFoot(_lFoot, _lToes);
            _invRestFootR = ComputeInvRestFoot(_rFoot, _rToes);
            _invRestToesL = ComputeInvRestToes(_lFoot, _lToes);
            _invRestToesR = ComputeInvRestToes(_rFoot, _rToes);

            // Precollect pelvis, knee, foot, and hand/finger vertex indices per renderer
            _pelvisVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _kneeVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _footVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _handVertsPerSmr = new List<int>[PartnerRenderers.Length];
            Transform pLHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform pRHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            var lHandTree = pLHand != null ? new HashSet<Transform>(pLHand.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
            var rHandTree = pRHand != null ? new HashSet<Transform>(pRHand.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                _pelvisVertsPerSmr[ri] = new List<int>();
                _kneeVertsPerSmr[ri] = new List<int>();
                _footVertsPerSmr[ri] = new List<int>();
                _handVertsPerSmr[ri] = new List<int>();
                var s = PartnerRenderers[ri];
                if (s == null || s.sharedMesh == null) continue;
                var bones = s.bones;
                var pelSet = new HashSet<int>();
                var knSet = new HashSet<int>();
                var ftSet = new HashSet<int>();
                var hndSet = new HashSet<int>();
                var lFootTree = new HashSet<Transform>(_lFoot.GetComponentsInChildren<Transform>(true));
                var rFootTree = new HashSet<Transform>(_rFoot.GetComponentsInChildren<Transform>(true));
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    if (bones[bi] == _hips || bones[bi] == _spine || bones[bi] == _lUL || bones[bi] == _rUL) pelSet.Add(bi);
                    if (bones[bi] == _lUL || bones[bi] == _rUL || bones[bi] == _lLL || bones[bi] == _rLL) knSet.Add(bi);
                    if (lFootTree.Contains(bones[bi]) || rFootTree.Contains(bones[bi])) ftSet.Add(bi);
                    if (lHandTree.Contains(bones[bi]) || rHandTree.Contains(bones[bi])) hndSet.Add(bi);
                }
                var bws = s.sharedMesh.boneWeights;
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float wHips =
                        (bw.boneIndex0 >= 0 && bones[bw.boneIndex0] == _hips ? bw.weight0 : 0f) +
                        (bw.boneIndex1 >= 0 && bones[bw.boneIndex1] == _hips ? bw.weight1 : 0f) +
                        (bw.boneIndex2 >= 0 && bones[bw.boneIndex2] == _hips ? bw.weight2 : 0f) +
                        (bw.boneIndex3 >= 0 && bones[bw.boneIndex3] == _hips ? bw.weight3 : 0f);
                    float wP = (pelSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (pelSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (pelSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (pelSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wK = (knSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (knSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (knSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (knSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wF = (ftSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (ftSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (ftSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (ftSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wH = (hndSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (hndSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (hndSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (hndSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wHips >= 0.25f || wP >= 0.65f) _pelvisVertsPerSmr[ri].Add(vi);
                    if (wK >= 0.45f) _kneeVertsPerSmr[ri].Add(vi);
                    if (wF >= 0.45f) _footVertsPerSmr[ri].Add(vi);
                    if (wH >= 0.35f) _handVertsPerSmr[ri].Add(vi);
                }
            }
            return true;
        }

        /// <summary>
        /// Places Partner over supine Milltina, automatically lifting Partner's hips just enough so Partner's
        /// pelvis/crotch clears Milltina's torso by cfg.TorsoClearanceMarginMeters (zero penetration),
        /// and outputs finalPlugBaseWorld raised by (hipLiftY + cfg.PlugExtraLiftMeters).
        /// </summary>
        public DiagnosticResult SolveAndPlaceOverSupineBody(
            Vector3 basePlugPosWorld,
            Vector3 plugAxisWorld,
            SkinnedMeshRenderer milltinaBodySmr,
            Config cfg,
            out Vector3 finalPartnerTargetWorld,
            out Vector3 finalPlugBaseWorld)
        {
            var millTorsoVerts = new List<Vector3>();
            if (milltinaBodySmr != null && milltinaBodySmr.sharedMesh != null)
            {
                // Restrict to actual torso/belly/hips/chest skin (excluding raised arms/hands so arm pumps never skew torso clearance!)
                var tmpMill = new Mesh();
                try
                {
                    milltinaBodySmr.BakeMesh(tmpMill);
                    var mv = tmpMill.vertices;
                    var ml2w = milltinaBodySmr.transform.localToWorldMatrix;
                    var mbones = milltinaBodySmr.bones;
                    var armBoneSet = new HashSet<int>();
                    for (int bi = 0; bi < mbones.Length; bi++)
                    {
                        if (mbones[bi] == null) continue;
                        string bn = mbones[bi].name;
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
                            armBoneSet.Add(bi);
                    }
                    var mbws = milltinaBodySmr.sharedMesh.boneWeights;
                    for (int i = 0; i < mv.Length; i++)
                    {
                        if (mbws != null && i < mbws.Length)
                        {
                            var bw = mbws[i];
                            float wArm = (armBoneSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                       + (armBoneSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                       + (armBoneSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                       + (armBoneSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                            if (wArm >= 0.35f) continue;
                        }
                        Vector3 wp = ml2w.MultiplyPoint3x4(mv[i]);
                        if (Mathf.Abs(wp.x) <= 0.20f && wp.y >= 0.05f)
                            millTorsoVerts.Add(wp);
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmpMill);
                }
            }

            Vector3 effectiveBase = basePlugPosWorld;
            if (cfg.OverridePartnerTargetY > 0f)
                effectiveBase.y = cfg.OverridePartnerTargetY;

            float hipLiftY = 0f;
            float minGap = 0f;
            DiagnosticResult diag = default;
            finalPartnerTargetWorld = effectiveBase;

            if (cfg.AutoLiftClearTorso && millTorsoVerts.Count > 0)
            {
                for (int pass = 0; pass < 4; pass++)
                {
                    finalPartnerTargetWorld = effectiveBase + Vector3.up * hipLiftY;
                    diag = SolveAndPlace(finalPartnerTargetWorld, plugAxisWorld, cfg);

                    minGap = MeasureMinPelvisToTorsoGap(millTorsoVerts);
                    float deltaLift = cfg.TorsoClearanceMarginMeters - minGap;
                    if (Mathf.Abs(deltaLift) < 0.0008f && minGap >= cfg.TorsoClearanceMarginMeters - 0.0010f)
                        break;
                    hipLiftY = Mathf.Clamp(hipLiftY + deltaLift, 0f, 0.22f);
                }
            }

            finalPartnerTargetWorld = effectiveBase + Vector3.up * hipLiftY;
            diag = SolveAndPlace(finalPartnerTargetWorld, plugAxisWorld, cfg);
            minGap = millTorsoVerts.Count > 0 ? MeasureMinPelvisToTorsoGap(millTorsoVerts) : 0f;

            finalPlugBaseWorld = effectiveBase + Vector3.up * (hipLiftY + cfg.PlugExtraLiftMeters);
            diag.HipLiftY = hipLiftY;
            diag.MinPelvisToTorsoGap = minGap;
            diag.FinalPlugBaseWorld = finalPlugBaseWorld;
            return diag;
        }

        /// <summary>
        /// Measures exact 3D vertical clearance between Partner's pelvis/crotch/inner-thigh surface directly
        /// over Milltina's torso (|x| <= 0.16m) and Milltina's torso top surface within horizontal radius 2.8cm.
        /// Negative = penetration into Milltina's torso.
        /// </summary>
        public float MeasureMinPelvisToTorsoGap(List<Vector3> millTorsoVerts)
        {
            if (millTorsoVerts == null || millTorsoVerts.Count == 0) return 0f;
            float minGap = float.MaxValue;
            Vector3 hipsPos = _hips.position;
            float rSq = 0.028f * 0.028f;
            var tmpBake = new Mesh();
            try
            {
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || s.sharedMesh == null) continue;
                    s.BakeMesh(tmpBake, true);
                    var vv = tmpBake.vertices;
                    var l2w = s.transform.localToWorldMatrix;
                    var pList = _pelvisVertsPerSmr[ri];
                    int count = pList.Count > 0 ? pList.Count : vv.Length;
                    for (int k = 0; k < count; k++)
                    {
                        Vector3 pv = l2w.MultiplyPoint3x4(vv[pList.Count > 0 ? pList[k] : k]);
                        if (Mathf.Abs(pv.x) > 0.16f) continue;
                        if (pv.y > hipsPos.y + 0.04f) continue;

                        float maxMillY = float.MinValue;
                        for (int mi = 0; mi < millTorsoVerts.Count; mi++)
                        {
                            Vector3 mv = millTorsoVerts[mi];
                            float dx = pv.x - mv.x;
                            float dz = pv.z - mv.z;
                            if (dx * dx + dz * dz <= rSq)
                            {
                                if (mv.y > maxMillY) maxMillY = mv.y;
                            }
                        }
                        if (maxMillY > -1e5f)
                        {
                            float gap = pv.y - maxMillY;
                            if (gap < minGap) minGap = gap;
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }
            return minGap < 1e5f ? minGap : 0f;
        }

        public DiagnosticResult SolveAndPlace(
            Vector3 targetPlugBaseWorld,
            Vector3 plugAxisWorld,
            Config cfg)
        {
            if (PartnerRoot == null || _handler == null)
                throw new InvalidOperationException("KneelingStraddlePartnerSolver not initialized.");

            Vector3 pAxis = plugAxisWorld.sqrMagnitude > 1e-6f ? plugAxisWorld.normalized : Vector3.back;
            Vector3 desiredCrotchPlus3 = targetPlugBaseWorld + pAxis * cfg.BaseEmbedMeters;

            // Partner root sits at world origin, rotated 180 deg so local +Z faces -Z (toward Milltina's chest/face)
            PartnerRoot.transform.position = Vector3.zero;
            PartnerRoot.transform.rotation = Quaternion.identity;

            int mc = HumanTrait.MuscleCount;
            float hScale = Mathf.Max(0.1f, PartnerAnimator.humanScale);

            // Facing -Z (Yaw = 180 deg), pitched slightly forward toward -Z (+PelvisForwardPitchDeg around partner's local +X = world -X)
            Quaternion bodyRot = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(cfg.PelvisForwardPitchDeg, 0f, 0f);
            var hp = new HumanPose
            {
                bodyPosition = new Vector3(desiredCrotchPlus3.x, desiredCrotchPlus3.y + 0.08f, desiredCrotchPlus3.z + 0.10f) / hScale,
                bodyRotation = bodyRot,
                muscles = new float[mc]
            };

            // Gentle natural forward torso lean + shoulders rotated back & elbows bent so hands sit cleanly beside torso above thighs!
            if (_mSpineFB >= 0) hp.muscles[_mSpineFB] = cfg.SpineForwardLean;
            if (_mChestFB >= 0) hp.muscles[_mChestFB] = cfg.ChestForwardLean;
            if (_mLShDU >= 0) hp.muscles[_mLShDU] = -0.10f;
            if (_mRShDU >= 0) hp.muscles[_mRShDU] = -0.10f;
            if (_mLArmDU >= 0) hp.muscles[_mLArmDU] = -0.72f;
            if (_mRArmDU >= 0) hp.muscles[_mRArmDU] = -0.72f;
            if (_mLArmFB >= 0) hp.muscles[_mLArmFB] = 0.72f;
            if (_mRArmFB >= 0) hp.muscles[_mRArmFB] = 0.72f;
            if (_mLForeSt >= 0) hp.muscles[_mLForeSt] = -0.05f;
            if (_mRForeSt >= 0) hp.muscles[_mRForeSt] = -0.05f;

            // Apply upper-body/pelvis pose ONCE, then translate PartnerRoot directly in world space so
            // CrotchApex + 3.0cm locks to targetPlugBaseWorld with 0.00mm error while knees & tucked toes ground at y = 0.0mm!
            _handler.SetHumanPose(ref hp);
            float kneeTargetY = 0.055f;
            float ankleTargetY = 0.145f; // Tucked-toe kneeling lifts ankle ~14-20cm so toe tips rest flush on y = 0.0mm!
            var tmpBake = new Mesh();
            Vector3 crotchApex = Vector3.zero, crotchPlus3 = Vector3.zero;
            float pelvisMinY = 0f, kneeMinY = 0f, footMinY = 0f, toeTipMinY = 0f, heelMinY = 0f, toeRelZ = 0f;

            try
            {
                for (int iter = 0; iter < 10; iter++)
                {
                    SolveKneelingLeg(_lUL, _lLL, _lFoot, _lToes, _invRestUL_L, _invRestLL_L, _invRestFootL, _invRestToesL, _thighLenL, _shinLenL, +1f, cfg.KneeHalfX, cfg.AnkleHalfX, kneeTargetY, ankleTargetY);
                    SolveKneelingLeg(_rUL, _rLL, _rFoot, _rToes, _invRestUL_R, _invRestLL_R, _invRestFootR, _invRestToesR, _thighLenR, _shinLenR, -1f, cfg.KneeHalfX, cfg.AnkleHalfX, kneeTargetY, ankleTargetY);

                    MeasureCrotchPlus3cmAndGrounding(tmpBake, out crotchApex, out crotchPlus3, out pelvisMinY, out kneeMinY, out footMinY, out toeTipMinY, out heelMinY, out toeRelZ);

                    Vector3 err = desiredCrotchPlus3 - crotchPlus3;
                    if (iter < 9)
                    {
                        PartnerRoot.transform.position += err;
                        // Re-measure floor contact after shifting PartnerRoot
                        SolveKneelingLeg(_lUL, _lLL, _lFoot, _lToes, _invRestUL_L, _invRestLL_L, _invRestFootL, _invRestToesL, _thighLenL, _shinLenL, +1f, cfg.KneeHalfX, cfg.AnkleHalfX, kneeTargetY, ankleTargetY);
                        SolveKneelingLeg(_rUL, _rLL, _rFoot, _rToes, _invRestUL_R, _invRestLL_R, _invRestFootR, _invRestToesR, _thighLenR, _shinLenR, -1f, cfg.KneeHalfX, cfg.AnkleHalfX, kneeTargetY, ankleTargetY);
                        MeasureCrotchPlus3cmAndGrounding(tmpBake, out _, out _, out _, out kneeMinY, out footMinY, out _, out _, out _);
                        kneeTargetY = Mathf.Clamp(kneeTargetY - kneeMinY * 0.85f, 0.015f, 0.16f);
                        ankleTargetY = Mathf.Clamp(ankleTargetY - footMinY * 0.85f, 0.04f, 0.30f);
                    }
                }
                // Final pass with exact solved targets
                SolveKneelingLeg(_lUL, _lLL, _lFoot, _lToes, _invRestUL_L, _invRestLL_L, _invRestFootL, _invRestToesL, _thighLenL, _shinLenL, +1f, cfg.KneeHalfX, cfg.AnkleHalfX, kneeTargetY, ankleTargetY);
                SolveKneelingLeg(_rUL, _rLL, _rFoot, _rToes, _invRestUL_R, _invRestLL_R, _invRestFootR, _invRestToesR, _thighLenR, _shinLenR, -1f, cfg.KneeHalfX, cfg.AnkleHalfX, kneeTargetY, ankleTargetY);
                MeasureCrotchPlus3cmAndGrounding(tmpBake, out crotchApex, out crotchPlus3, out pelvisMinY, out kneeMinY, out footMinY, out toeTipMinY, out heelMinY, out toeRelZ);
                Vector3 finalErr = desiredCrotchPlus3 - crotchPlus3;
                if (finalErr.magnitude > 0.0005f && finalErr.magnitude < 0.03f)
                {
                    PartnerRoot.transform.position += finalErr;
                    SolveKneelingLeg(_lUL, _lLL, _lFoot, _lToes, _invRestUL_L, _invRestLL_L, _invRestFootL, _invRestToesL, _thighLenL, _shinLenL, +1f, cfg.KneeHalfX, cfg.AnkleHalfX, kneeTargetY, ankleTargetY);
                    SolveKneelingLeg(_rUL, _rLL, _rFoot, _rToes, _invRestUL_R, _invRestLL_R, _invRestFootR, _invRestToesR, _thighLenR, _shinLenR, -1f, cfg.KneeHalfX, cfg.AnkleHalfX, kneeTargetY, ankleTargetY);
                    MeasureCrotchPlus3cmAndGrounding(tmpBake, out crotchApex, out crotchPlus3, out pelvisMinY, out kneeMinY, out footMinY, out toeTipMinY, out heelMinY, out toeRelZ);
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }

            Transform pLUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform pLLA = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform pLH  = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform pRH  = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            float elbowDeg = (pLUA != null && pLLA != null && pLH != null)
                ? Vector3.Angle(pLUA.position - pLLA.position, pLH.position - pLLA.position)
                : 0f;
            float handMinY = 999f;
            if (pLH != null)
            {
                foreach (var t in pLH.GetComponentsInChildren<Transform>(true))
                    if (t.position.y < handMinY) handMinY = t.position.y;
            }
            if (pRH != null)
            {
                foreach (var t in pRH.GetComponentsInChildren<Transform>(true))
                    if (t.position.y < handMinY) handMinY = t.position.y;
            }
            float minHandToOwnLegDist = float.MaxValue;
            float handOwnLegOverlapY = float.NegativeInfinity;
            var handCheckMesh = new Mesh();
            try
            {
                var handWorld = new List<Vector3>(256);
                var legWorld = new List<Vector3>(1024);
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || s.sharedMesh == null) continue;
                    s.BakeMesh(handCheckMesh, true);
                    var vv = handCheckMesh.vertices;
                    var l2w = s.transform.localToWorldMatrix;
                    var hl = _handVertsPerSmr[ri];
                    for (int k = 0; k < hl.Count; k += 2) handWorld.Add(l2w.MultiplyPoint3x4(vv[hl[k]]));
                    var kl = _kneeVertsPerSmr[ri];
                    for (int k = 0; k < kl.Count; k += 2) legWorld.Add(l2w.MultiplyPoint3x4(vv[kl[k]]));
                    var fl = _footVertsPerSmr[ri];
                    for (int k = 0; k < fl.Count; k += 2) legWorld.Add(l2w.MultiplyPoint3x4(vv[fl[k]]));
                }
                for (int i = 0; i < handWorld.Count; i++)
                {
                    Vector3 hv = handWorld[i];
                    if (hv.y < handMinY) handMinY = hv.y;
                    for (int j = 0; j < legWorld.Count; j++)
                    {
                        Vector3 lv = legWorld[j];
                        float dx = hv.x - lv.x;
                        float dz = hv.z - lv.z;
                        float d2xz = dx * dx + dz * dz;
                        if (d2xz <= 0.035f * 0.035f)
                        {
                            float ov = lv.y - hv.y;
                            if (ov > handOwnLegOverlapY) handOwnLegOverlapY = ov;
                        }
                        float dy = hv.y - lv.y;
                        float d2 = d2xz + dy * dy;
                        if (d2 < minHandToOwnLegDist) minHandToOwnLegDist = d2;
                    }
                }
                minHandToOwnLegDist = minHandToOwnLegDist < 1e5f ? Mathf.Sqrt(minHandToOwnLegDist) : 0f;
                if (handOwnLegOverlapY < -1e5f) handOwnLegOverlapY = -1f;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(handCheckMesh);
            }
            if (handMinY > 1e5f) handMinY = 0f;

            return new DiagnosticResult
            {
                CrotchApexWorld = crotchApex,
                CrotchPlus3World = crotchPlus3,
                TargetPlugBaseWorld = targetPlugBaseWorld,
                FinalPlugBaseWorld = targetPlugBaseWorld,
                ErrorVsPlugBaseMm = (crotchPlus3 - desiredCrotchPlus3) * 1000f,
                KneeMinY = kneeMinY,
                FootMinY = footMinY,
                ToeTipMinY = toeTipMinY,
                HeelMinY = heelMinY,
                ToeRelZ = toeRelZ,
                PelvisMinY = pelvisMinY,
                LeftKneeWorld = _lLL.position,
                RightKneeWorld = _rLL.position,
                LeftAnkleWorld = _lFoot.position,
                RightAnkleWorld = _rFoot.position,
                HipsWorld = _hips.position,
                HasToeBones = (_lToes != null && _rToes != null),
                ElbowAngleDeg = elbowDeg,
                LeftShoulderWorld = pLUA != null ? pLUA.position : Vector3.zero,
                LeftElbowWorld = pLLA != null ? pLLA.position : Vector3.zero,
                LeftHandWorld = pLH != null ? pLH.position : Vector3.zero,
                HandMinY = handMinY,
                MinHandToOwnLegDist = minHandToOwnLegDist,
                HandOwnLegOverlapY = handOwnLegOverlapY
            };
        }

        private static void SolveKneelingLeg(
            Transform upperLeg, Transform lowerLeg, Transform foot, Transform toes,
            Quaternion invRestUL, Quaternion invRestLL, Quaternion invRestFoot, Quaternion invRestToes,
            float L1, float L2,
            float worldXSign, // Partner faces -Z: Left leg is +X, Right leg is -X!
            float kneeHalfX, float ankleHalfX,
            float kneeY, float ankleY)
        {
            Vector3 hipPos = upperLeg.position;
            float dy = hipPos.y - kneeY;
            float clampedDy = Mathf.Clamp(dy, -L1 * 0.90f, L1 * 0.92f);
            float rHorizSq = Mathf.Max(0.01f, L1 * L1 - clampedDy * clampedDy);

            float targetKneeX = worldXSign * kneeHalfX;
            float dx = targetKneeX - hipPos.x;
            float maxDx = Mathf.Sqrt(rHorizSq) * 0.97f;
            if (Mathf.Abs(dx) > maxDx)
            {
                dx = Mathf.Sign(dx) * maxDx;
                targetKneeX = hipPos.x + dx;
            }
            float dz = Mathf.Sqrt(Mathf.Max(0.0010f, rHorizSq - dx * dx));
            // Knees go FORWARD in partner's facing direction (-Z)!
            Vector3 kneeTarget = new Vector3(targetKneeX, kneeY, hipPos.z - dz);

            // Orient UpperLeg (Hip -> Knee), knee cap facing forward/down (-Z / -Y) with zero twist
            Vector3 uDown = (kneeTarget - hipPos).normalized;
            // Partner's local right is -X in world when facing -Z
            Vector3 partnerRight = Vector3.left;
            Vector3 uFwd = Vector3.Cross(uDown, partnerRight);
            if (uFwd.sqrMagnitude < 1e-5f) uFwd = Vector3.back;
            uFwd.Normalize();
            upperLeg.rotation = Quaternion.LookRotation(uFwd, -uDown) * invRestUL;

            // Orient LowerLeg (Knee -> Ankle), running BACKWARD (+Z) from knee to elevated ankle for tucked-toe kneeling!
            Vector3 actualKnee = lowerLeg.position;
            float sDy = Mathf.Clamp(ankleY - actualKnee.y, -L2 * 0.80f, L2 * 0.80f);
            float targetAnkleX = worldXSign * ankleHalfX;
            float sDx = Mathf.Clamp(targetAnkleX - actualKnee.x, -L2 * 0.45f, L2 * 0.45f);
            float sDz = Mathf.Sqrt(Mathf.Max(0.005f, L2 * L2 - sDy * sDy - sDx * sDx));
            Vector3 ankleTarget = new Vector3(actualKnee.x + sDx, actualKnee.y + sDy, actualKnee.z + sDz);

            Vector3 sDown = (ankleTarget - actualKnee).normalized;
            Vector3 sFwd = Vector3.Cross(sDown, partnerRight);
            if (sFwd.sqrMagnitude < 1e-5f) sFwd = Vector3.down;
            sFwd.Normalize();
            lowerLeg.rotation = Quaternion.LookRotation(sFwd, -sDown) * invRestLL;

            // Dorsiflex foot naturally so toes curl under onto the floor (pointing DOWN & slightly forward -Z,
            // instep facing forward -Z toward knees, sole facing back +Z, heel raised up in air!)
            Vector3 fFwd = new Vector3(0f, -0.92f, -0.39f).normalized;
            Vector3 fUp = Vector3.Cross(fFwd, partnerRight).normalized; // (0, +0.39, -0.92): instep toward knees (-Z)!
            foot.rotation = Quaternion.LookRotation(fFwd, fUp) * invRestFoot;

            // Flatten toe phalanges horizontally forward (-Z) onto the ground plane y = 0.0mm!
            if (toes != null)
            {
                Vector3 tFwd = Vector3.back; // -Z (forward along ground toward knees)
                Vector3 tUp = Vector3.up;    // +Y (dorsal top of toes facing sky)
                toes.rotation = Quaternion.LookRotation(tFwd, tUp) * invRestToes;
            }
        }

        private void MeasureCrotchPlus3cmAndGrounding(
            Mesh tmpBake,
            out Vector3 crotchApexWorld,
            out Vector3 crotchPlus3World,
            out float pelvisMinY,
            out float kneeMinY,
            out float footMinY,
            out float toeTipMinY,
            out float heelMinY,
            out float toeRelZ)
        {
            Vector3 hipsPos = _hips.position;
            Vector3 boneGroin = 0.5f * (_lUL.position + _rUL.position);
            float midX = boneGroin.x;

            // Partner faces -Z:
            //   pelvisUp (toward head) = (Spine - Hips) projected to YZ
            //   pelvisFront (toward partner's front = -Z!) = perpendicular to pelvisUp with negative Z component
            Vector3 pelvisUp = _spine.position - hipsPos;
            pelvisUp.x = 0f;
            if (pelvisUp.sqrMagnitude < 1e-6f) pelvisUp = Vector3.up;
            else pelvisUp.Normalize();
            Vector3 pelvisFront = new Vector3(0f, pelvisUp.z, -pelvisUp.y).normalized;
            if (pelvisFront.z > 0f) pelvisFront = -pelvisFront;

            float minAlongUp = float.PositiveInfinity;
            crotchApexWorld = boneGroin;
            pelvisMinY = float.MaxValue;
            kneeMinY = float.MaxValue;
            footMinY = float.MaxValue;
            toeTipMinY = float.MaxValue;
            heelMinY = float.MaxValue;
            float minFootVertZ = float.MaxValue;
            float ankleZRef = 0.5f * (_lFoot.position.z + _rFoot.position.z);

            var bakedPerSmr = new Vector3[PartnerRenderers.Length][];
            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var s = PartnerRenderers[ri];
                if (s == null || s.sharedMesh == null) continue;
                s.BakeMesh(tmpBake, true);
                var vv = tmpBake.vertices;
                var l2w = s.transform.localToWorldMatrix;
                var worldVerts = new Vector3[vv.Length];
                for (int i = 0; i < vv.Length; i++) worldVerts[i] = l2w.MultiplyPoint3x4(vv[i]);
                bakedPerSmr[ri] = worldVerts;

                // Knee grounding (strictly near actual Left/Right knee joints, excluding distal ankle!)
                Vector3 lkPos = _lLL.position;
                Vector3 rkPos = _rLL.position;
                var knList = _kneeVertsPerSmr[ri];
                for (int k = 0; k < knList.Count; k++)
                {
                    Vector3 kv = worldVerts[knList[k]];
                    if ((kv - lkPos).sqrMagnitude <= 0.11f * 0.11f || (kv - rkPos).sqrMagnitude <= 0.11f * 0.11f)
                    {
                        if (kv.y < kneeMinY) kneeMinY = kv.y;
                    }
                }
                // Foot grounding + separate Toe (z < ankleZ - 0.015) vs Heel (z > ankleZ + 0.015) verification
                var ftList = _footVertsPerSmr[ri];
                for (int k = 0; k < ftList.Count; k++)
                {
                    Vector3 fv = worldVerts[ftList[k]];
                    if (fv.y < footMinY) footMinY = fv.y;
                    if (fv.z < minFootVertZ) minFootVertZ = fv.z;
                    if (fv.z <= ankleZRef - 0.015f) { if (fv.y < toeTipMinY) toeTipMinY = fv.y; }
                    if (fv.z >= ankleZRef + 0.015f) { if (fv.y < heelMinY) heelMinY = fv.y; }
                }
                // Pelvis & crotch apex (lowest midline vertex along pelvisUp!)
                var pList = _pelvisVertsPerSmr[ri];
                int pCount = pList.Count > 0 ? pList.Count : worldVerts.Length;
                for (int k = 0; k < pCount; k++)
                {
                    Vector3 v = worldVerts[pList.Count > 0 ? pList[k] : k];
                    Vector3 rel = v - hipsPos;
                    if (Mathf.Abs(rel.z) < 0.14f && Mathf.Abs(v.x - midX) < 0.07f && rel.y > -0.22f)
                    {
                        if (v.y < pelvisMinY) pelvisMinY = v.y;
                    }
                    if (Mathf.Abs(v.x - midX) < 0.016f)
                    {
                        float sUp = Vector3.Dot(rel, pelvisUp);
                        float sFr = Vector3.Dot(rel, pelvisFront);
                        if (sUp < 0.06f && sUp > -0.24f && sFr > -0.15f && sFr < 0.15f)
                        {
                            if (sUp < minAlongUp)
                            {
                                minAlongUp = sUp;
                                crotchApexWorld = v;
                            }
                        }
                    }
                }
            }

            if (minAlongUp >= float.PositiveInfinity)
            {
                minAlongUp = Vector3.Dot(boneGroin - hipsPos, pelvisUp);
                crotchApexWorld = boneGroin;
            }
            if (pelvisMinY > 1e5f) pelvisMinY = hipsPos.y - 0.10f;
            if (kneeMinY > 1e5f) kneeMinY = 0f;
            if (footMinY > 1e5f) footMinY = 0f;
            if (toeTipMinY > 1e5f) toeTipMinY = footMinY;
            if (heelMinY > 1e5f) heelMinY = footMinY;
            toeRelZ = (minFootVertZ < 1e5f) ? (minFootVertZ - ankleZRef) : 0f;

            // Pass 2: +3.0cm headward along pelvisUp -> ventral/front pubic skin surface (max projection along pelvisFront!)
            float targetSUp = minAlongUp + 0.030f;
            float maxFrontProj = float.NegativeInfinity;
            crotchPlus3World = crotchApexWorld + pelvisUp * 0.030f;

            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var worldVerts = bakedPerSmr[ri];
                if (worldVerts == null) continue;
                var pList = _pelvisVertsPerSmr[ri];
                int pCount = pList.Count > 0 ? pList.Count : worldVerts.Length;
                for (int k = 0; k < pCount; k++)
                {
                    Vector3 v = worldVerts[pList.Count > 0 ? pList[k] : k];
                    if (Mathf.Abs(v.x - midX) >= 0.020f) continue;
                    Vector3 rel = v - hipsPos;
                    float sUp = Vector3.Dot(rel, pelvisUp);
                    if (Mathf.Abs(sUp - targetSUp) > 0.015f) continue;
                    float sFr = Vector3.Dot(rel, pelvisFront);
                    if (sFr > maxFrontProj)
                    {
                        maxFrontProj = sFr;
                        crotchPlus3World = v;
                    }
                }
            }
            // Keep exact midline X
            crotchPlus3World.x = midX;
        }
    }
}
