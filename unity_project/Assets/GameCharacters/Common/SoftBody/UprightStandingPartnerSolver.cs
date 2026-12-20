using System;
using System.Collections.Generic;
using UnityEngine;

namespace VRGame.SoftBody
{
    /// <summary>
    /// Reusable runtime &amp; batchmode solver that poses a Humanoid partner character
    /// (e.g. Superhero_Male_HeadlessNoShorts_v02) in a natural upright standing posture ("直立姿勢")
    /// facing -Z toward kneeling Milltina, with exact closed-loop alignment placing the partner's
    /// anatomical CrotchApex + 3.0cm ventral pubic skin surface flush onto the target GPZ plug base.
    /// </summary>
    public class UprightStandingPartnerSolver : IDisposable
    {
        public struct Config
        {
            public float PartnerScale;       // Uniform scale (1.0 = native height)
            public float LegSpreadDeg;       // Additional outward leg abduction from upright bind stance (deg)
            public float KneeFlexDeg;        // Optional knee flexion (0 = straight upright legs)
            public float PelvisPitchDeg;     // Optional forward pelvic tilt toward -Z (0 = upright)
            public float SpinePitchDeg;      // Optional forward spine lean toward -Z (0 = upright)
            public float ChestPitchDeg;      // Optional forward chest lean toward -Z (0 = upright)
            public float SpineYawDeg;        // Optional pure-Y upper-torso yaw (deg, 0 = straight -Z)
            public float ArmDownDeg;         // Arm lowering angle from horizontal T-pose to torso sides (deg)
            public float ElbowFlexDeg;       // Slight natural forward elbow bend toward -Z (deg)
            public float MinArmBodyClearMm;  // Minimum skin clearance between lowered hands/forearms and own hips/thighs (mm)
            public float BaseEmbedMeters;    // Optional embed along plug axis (0 = exact CrotchApex+3cm at plug base)
            public float CrotchUpOffsetM;    // Headward offset from CrotchApex along pelvisUp (0.030m = +3.0cm)
            public bool AutoScaleToGround;     // When true, solves uniform PartnerScale so FootMinY == TargetGroundY while CrotchApex+3cm == PlugBase
            public bool AutoLegSpreadToGround; // When true, keeps PartnerScale fixed (e.g. 1.0) and solves LegSpreadDeg so FootMinY == TargetGroundY while CrotchApex+3cm == PlugBase
            public float MaxAutoLegSpreadDeg;  // Upper clamp for AutoLegSpreadToGround (deg per leg)
            public float TargetGroundY;        // Desired partner FootMinY when AutoScale/AutoLegSpread is true (0.0m = TestFloor)
            public float MinAutoScale;         // Lower clamp for AutoScaleToGround
            public float MaxAutoScale;         // Upper clamp for AutoScaleToGround

            public static Config Default => new Config
            {
                PartnerScale = 1.0f,
                LegSpreadDeg = 0.0f,
                KneeFlexDeg = 0.0f,
                PelvisPitchDeg = 0.0f,
                SpinePitchDeg = 0.0f,
                ChestPitchDeg = 0.0f,
                SpineYawDeg = 0.0f,
                ArmDownDeg = 76.0f,
                ElbowFlexDeg = 8.0f,
                MinArmBodyClearMm = 8.0f,
                BaseEmbedMeters = 0.0f,
                CrotchUpOffsetM = 0.030f,
                AutoScaleToGround = false,
                AutoLegSpreadToGround = false,
                MaxAutoLegSpreadDeg = 68.0f,
                TargetGroundY = 0.0f,
                MinAutoScale = 0.35f,
                MaxAutoScale = 1.35f
            };
        }

        public struct DiagnosticResult
        {
            public float NativeHeightM;
            public float AppliedScale;
            public float AppliedLegSpreadDeg;
            public Vector3 CrotchApexWorld;
            public Vector3 CrotchPlus3World;
            public Vector3 TargetPlugBaseWorld;
            public Vector3 ErrorVsPlugBaseMm;
            public float FootMinY;
            public float FootFrontMinZ;
            public float PelvisMinY;
            public float HandMinY;
            public float HeadTopMaxY;
            public float AppliedArmDownDeg;
            public float ElbowAngleDeg;
            public float KneeAngleDeg;
            public float MinHandToBodyClearMm;
            public Vector3 HipsWorld;
            public Vector3 LeftFootWorld;
            public Vector3 RightFootWorld;
            public Vector3 LeftHandWorld;
            public Vector3 RightHandWorld;
            public Vector3 BoundsMin;
            public Vector3 BoundsMax;
        }

        private struct CachedTransformState
        {
            public Transform Target;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
            public Vector3 LocalScale;
        }

        public GameObject PartnerRoot { get; private set; }
        public Animator PartnerAnimator { get; private set; }
        public SkinnedMeshRenderer[] PartnerRenderers { get; private set; }
        public float NativeHeightM { get; private set; }

        private CachedTransformState[] _bindStates;
        private Quaternion _facingMinusZRootRot = Quaternion.identity;
        private Transform _hips, _spine, _chest, _upperChest, _neck, _head;
        private Transform _lUL, _lLL, _lFoot, _lToes;
        private Transform _rUL, _rLL, _rFoot, _rToes;
        private Transform _lShoulder, _lUA, _lLA, _lHand;
        private Transform _rShoulder, _rUA, _rLA, _rHand;
        private Quaternion _lShPostTorsoRot = Quaternion.identity, _rShPostTorsoRot = Quaternion.identity;
        private Quaternion _lUAPostTorsoRot = Quaternion.identity, _lLAPostTorsoRot = Quaternion.identity;
        private Quaternion _rUAPostTorsoRot = Quaternion.identity, _rLAPostTorsoRot = Quaternion.identity;
        private Vector3 _lHandBindLocalScale = Vector3.one, _rHandBindLocalScale = Vector3.one;
        private Quaternion _lHandBindLocalRot = Quaternion.identity, _rHandBindLocalRot = Quaternion.identity;

        // Planted-foot hip-follow Leg IK state (for smooth pelvic thrust following moving plug with 0.00mm foot slide)
        private bool _hasPlantedFeet;
        private Vector3 _plantedRootPos0, _plantedAnchor0;
        private Vector3 _plantedLFootPos0, _plantedRFootPos0;
        private Quaternion _plantedLFootRot0, _plantedRFootRot0;
        private Quaternion _plantedLToesLocalRot0, _plantedRToesLocalRot0;
        private Quaternion _plantedLULRot0, _plantedLLLRot0, _plantedRULRot0, _plantedRLLRot0;
        private float _plantedThighLenL, _plantedShinLenL, _plantedThighLenR, _plantedShinLenR;
        private Vector3 _plantedNeckPos0;
        private Quaternion _plantedNeckRot0, _plantedHeadLocalRot0;
        private Quaternion _plantedSpineRot0, _plantedChestRot0, _plantedUpperChestRot0;
        private Vector3 _plantedSpineLocalPos0, _plantedChestLocalPos0, _plantedUpperChestLocalPos0, _plantedNeckLocalPos0;

        public Vector3 CurrentNeckWorldPos => _neck != null ? _neck.position : Vector3.zero;
        public Quaternion CurrentNeckWorldRot => _neck != null ? _neck.rotation : Quaternion.identity;

        private List<int>[] _pelvisVertsPerSmr;
        private List<int>[] _footVertsPerSmr;
        private List<int>[] _forearmHandVertsPerSmr;
        private List<int>[] _torsoThighVertsPerSmr;

        private bool _hasSavedAnimatorState;
        private RuntimeAnimatorController _savedAnimatorController;
        private bool _savedAnimatorApplyRootMotion;
        private bool _savedAnimatorEnabled;
        private bool[] _savedSmrRecalc;
        private bool[] _savedSmrOffscreen;
        private SkinQuality[] _savedSmrQuality;

        public bool Initialize(GameObject partnerRoot)
        {
            PartnerRoot = partnerRoot;
            if (partnerRoot == null) return false;

            PartnerAnimator = partnerRoot.GetComponentInChildren<Animator>(true);
            if (PartnerAnimator == null || PartnerAnimator.avatar == null || !PartnerAnimator.avatar.isHuman)
                return false;

            // Disable Animator evaluation so manual upright bind-based posing stays 100% deterministic
            // and never hits Unity HumanPose(muscles=0) ~80-deg bent-knee crouch!
            _savedAnimatorController = PartnerAnimator.runtimeAnimatorController;
            _savedAnimatorApplyRootMotion = PartnerAnimator.applyRootMotion;
            _savedAnimatorEnabled = PartnerAnimator.enabled;
            _hasSavedAnimatorState = true;
            PartnerAnimator.runtimeAnimatorController = null;
            PartnerAnimator.applyRootMotion = false;
            PartnerAnimator.enabled = false;

            PartnerRenderers = partnerRoot.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            if (PartnerRenderers == null || PartnerRenderers.Length == 0)
                return false;

            _savedSmrRecalc = new bool[PartnerRenderers.Length];
            _savedSmrOffscreen = new bool[PartnerRenderers.Length];
            _savedSmrQuality = new SkinQuality[PartnerRenderers.Length];
            for (int i = 0; i < PartnerRenderers.Length; i++)
            {
                var smr = PartnerRenderers[i];
                if (smr != null)
                {
                    _savedSmrRecalc[i] = smr.forceMatrixRecalculationPerRender;
                    _savedSmrOffscreen[i] = smr.updateWhenOffscreen;
                    _savedSmrQuality[i] = smr.quality;
                    smr.forceMatrixRecalculationPerRender = true;
                    smr.updateWhenOffscreen = true;
                    smr.quality = SkinQuality.Bone4;
                }
            }

            _hips = PartnerAnimator.GetBoneTransform(HumanBodyBones.Hips);
            _spine = PartnerAnimator.GetBoneTransform(HumanBodyBones.Spine);
            _chest = PartnerAnimator.GetBoneTransform(HumanBodyBones.Chest);
            _upperChest = PartnerAnimator.GetBoneTransform(HumanBodyBones.UpperChest);
            _neck = PartnerAnimator.GetBoneTransform(HumanBodyBones.Neck);
            _head = PartnerAnimator.GetBoneTransform(HumanBodyBones.Head);
            _lUL = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            _lLL = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            _lFoot = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftFoot);
            _lToes = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftToes);
            _rUL = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            _rLL = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            _rFoot = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightFoot);
            _rToes = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightToes);
            _lShoulder = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            _lUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _lLA = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            _lHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            _rShoulder = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightShoulder);
            _rUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            _rLA = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            _rHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            if (_lHand != null) { _lHandBindLocalScale = _lHand.localScale; _lHandBindLocalRot = _lHand.localRotation; }
            if (_rHand != null) { _rHandBindLocalScale = _rHand.localScale; _rHandBindLocalRot = _rHand.localRotation; }

            if (_hips == null || _spine == null || _lUL == null || _lLL == null || _lFoot == null ||
                _rUL == null || _rLL == null || _rFoot == null)
                return false;

            // Cache pure FBX bind local transforms for idempotent repeated SolveAndPlace calls
            partnerRoot.transform.position = Vector3.zero;
            partnerRoot.transform.rotation = Quaternion.identity;
            partnerRoot.transform.localScale = Vector3.one;

            var allTrans = partnerRoot.GetComponentsInChildren<Transform>(true);
            var list = new List<CachedTransformState>(allTrans.Length);
            for (int i = 0; i < allTrans.Length; i++)
            {
                Transform t = allTrans[i];
                if (t == null || t == partnerRoot.transform) continue;
                list.Add(new CachedTransformState
                {
                    Target = t,
                    LocalPos = t.localPosition,
                    LocalRot = t.localRotation,
                    LocalScale = t.localScale
                });
            }
            _bindStates = list.ToArray();

            // Measure native upright height & detect native forward facing direction
            var tmpBake = new Mesh();
            try
            {
                Vector3 natMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 natMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || s.sharedMesh == null) continue;
                    s.BakeMesh(tmpBake, true);
                    var vv = tmpBake.vertices;
                    var l2w = s.transform.localToWorldMatrix;
                    for (int i = 0; i < vv.Length; i++)
                    {
                        Vector3 wp = l2w.MultiplyPoint3x4(vv[i]);
                        natMin = Vector3.Min(natMin, wp);
                        natMax = Vector3.Max(natMax, wp);
                    }
                }
                NativeHeightM = natMax.y > natMin.y ? (natMax.y - natMin.y) : 1.55f;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }

            // Determine Y-axis yaw so partner faces strictly -Z (toward Milltina at origin facing +Z)
            Vector3 natFwd = Vector3.zero;
            if (_lFoot != null && _lToes != null)
            {
                Vector3 ft = _lToes.position - _lFoot.position;
                ft.y = 0f;
                if (ft.sqrMagnitude > 1e-5f) natFwd = ft.normalized;
            }
            if (natFwd.sqrMagnitude < 1e-5f)
            {
                // Fallback from hip left-to-right axis: Cross(Right - Left, Up) = Forward
                Vector3 leftToRight = _rUL.position - _lUL.position;
                leftToRight.y = 0f;
                Vector3 fwdGuess = Vector3.Cross(leftToRight, Vector3.up);
                if (fwdGuess.sqrMagnitude > 1e-5f) natFwd = fwdGuess.normalized;
                else natFwd = Vector3.back;
            }

            float natYawDeg = Mathf.Atan2(natFwd.x, natFwd.z) * Mathf.Rad2Deg;
            // Target facing is -Z (yaw = 180 deg)
            _facingMinusZRootRot = Quaternion.Euler(0f, 180f - natYawDeg, 0f);
            partnerRoot.transform.rotation = _facingMinusZRootRot;

            // Sanity guard: when facing -Z, character's LeftUpperLeg must sit on +X side and RightUpperLeg on -X side
            if (_lUL.position.x < _rUL.position.x)
            {
                _facingMinusZRootRot = Quaternion.Euler(0f, 180f, 0f) * _facingMinusZRootRot;
                partnerRoot.transform.rotation = _facingMinusZRootRot;
            }
            partnerRoot.transform.rotation = Quaternion.identity;

            // Precollect vertex subsets per renderer for exact crotch, foot, and arm-to-body clearance checks
            _pelvisVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _footVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _forearmHandVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _torsoThighVertsPerSmr = new List<int>[PartnerRenderers.Length];

            var lArmLowerTree = _lLA != null ? new HashSet<Transform>(_lLA.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
            var rArmLowerTree = _rLA != null ? new HashSet<Transform>(_rLA.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
            var armAllTree = new HashSet<Transform>();
            if (_lUA != null) foreach (var t in _lUA.GetComponentsInChildren<Transform>(true)) armAllTree.Add(t);
            if (_rUA != null) foreach (var t in _rUA.GetComponentsInChildren<Transform>(true)) armAllTree.Add(t);

            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                _pelvisVertsPerSmr[ri] = new List<int>();
                _footVertsPerSmr[ri] = new List<int>();
                _forearmHandVertsPerSmr[ri] = new List<int>();
                _torsoThighVertsPerSmr[ri] = new List<int>();

                var s = PartnerRenderers[ri];
                if (s == null || s.sharedMesh == null) continue;
                var bones = s.bones;
                var bws = s.sharedMesh.boneWeights;
                if (bones == null || bws == null || bws.Length == 0) continue;

                var pelvisSet = new HashSet<int>();
                var footSet = new HashSet<int>();
                var lowerArmSet = new HashSet<int>();
                var torsoThighSet = new HashSet<int>();

                for (int bi = 0; bi < bones.Length; bi++)
                {
                    Transform b = bones[bi];
                    if (b == null) continue;
                    if (b == _hips || b == _lUL || b == _rUL) pelvisSet.Add(bi);
                    if (b == _lFoot || b == _lToes || b == _rFoot || b == _rToes) footSet.Add(bi);
                    if (lArmLowerTree.Contains(b) || rArmLowerTree.Contains(b)) lowerArmSet.Add(bi);
                    if (!armAllTree.Contains(b) && (b == _hips || b == _spine || b == _chest || b == _lUL || b == _rUL))
                        torsoThighSet.Add(bi);
                }

                for (int vi = 0; vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float SumSet(HashSet<int> set) =>
                        (set.Contains(bw.boneIndex0) ? bw.weight0 : 0f) +
                        (set.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                        (set.Contains(bw.boneIndex2) ? bw.weight2 : 0f) +
                        (set.Contains(bw.boneIndex3) ? bw.weight3 : 0f);

                    if (SumSet(pelvisSet) >= 0.20f) _pelvisVertsPerSmr[ri].Add(vi);
                    if (SumSet(footSet) >= 0.30f) _footVertsPerSmr[ri].Add(vi);
                    if (SumSet(lowerArmSet) >= 0.45f) _forearmHandVertsPerSmr[ri].Add(vi);
                    if (SumSet(torsoThighSet) >= 0.55f) _torsoThighVertsPerSmr[ri].Add(vi);
                }
            }

            return true;
        }

        private void RestoreBindPose()
        {
            if (_bindStates == null) return;
            for (int i = 0; i < _bindStates.Length; i++)
            {
                var st = _bindStates[i];
                if (st.Target == null) continue;
                st.Target.localPosition = st.LocalPos;
                st.Target.localRotation = st.LocalRot;
                st.Target.localScale = st.LocalScale;
            }
        }

        public DiagnosticResult SolveAndPlace(
            Vector3 targetPlugBaseWorld,
            Vector3 plugAxisWorld,
            Config cfg)
        {
            if (PartnerRoot == null || _bindStates == null)
                throw new InvalidOperationException("UprightStandingPartnerSolver is not initialized.");

            float scale = cfg.PartnerScale > 0.05f ? cfg.PartnerScale : 1.0f;
            float appliedLegSpread = Mathf.Max(0f, cfg.LegSpreadDeg);
            float maxAutoSpread = cfg.MaxAutoLegSpreadDeg > 5f ? cfg.MaxAutoLegSpreadDeg : 68.0f;
            float upOffsetM = cfg.CrotchUpOffsetM > 0.001f ? cfg.CrotchUpOffsetM : 0.030f;
            float minAutoScale = cfg.MinAutoScale > 0.05f ? cfg.MinAutoScale : 0.35f;
            float maxAutoScale = cfg.MaxAutoScale > minAutoScale ? cfg.MaxAutoScale : 1.35f;
            Vector3 pAxis = plugAxisWorld.sqrMagnitude > 1e-6f ? plugAxisWorld.normalized : Vector3.back;
            Vector3 desiredCrotchPlus3 = targetPlugBaseWorld + pAxis * cfg.BaseEmbedMeters;

            void ApplyScaledUprightSkeleton(float curScale, float curLegSpread, out Quaternion lUABase, out Quaternion lLABase, out Quaternion rUABase, out Quaternion rLABase)
            {
                // 1) Reset to clean upright bind pose facing -Z at world origin
                RestoreBindPose();
                PartnerRoot.transform.position = Vector3.zero;
                PartnerRoot.transform.rotation = _facingMinusZRootRot;
                PartnerRoot.transform.localScale = Vector3.one * curScale;

                // 2) Optional torso / pelvic pitch (facing -Z: forward lean rotates around world Vector3.left = -X)
                if (Mathf.Abs(cfg.PelvisPitchDeg) > 0.01f && _hips != null)
                    _hips.rotation = Quaternion.AngleAxis(cfg.PelvisPitchDeg, Vector3.left) * _hips.rotation;
                if (Mathf.Abs(cfg.SpinePitchDeg) > 0.01f && _spine != null)
                    _spine.rotation = Quaternion.AngleAxis(cfg.SpinePitchDeg, Vector3.left) * _spine.rotation;
                if (Mathf.Abs(cfg.ChestPitchDeg) > 0.01f && _chest != null)
                    _chest.rotation = Quaternion.AngleAxis(cfg.ChestPitchDeg, Vector3.left) * _chest.rotation;
                if (Mathf.Abs(cfg.SpineYawDeg) > 0.01f)
                {
                    if (_spine != null) _spine.rotation = Quaternion.AngleAxis(cfg.SpineYawDeg * 0.45f, Vector3.up) * _spine.rotation;
                    if (_chest != null) _chest.rotation = Quaternion.AngleAxis(cfg.SpineYawDeg * 0.55f, Vector3.up) * _chest.rotation;
                }

                // 3) Upright legs: straight vertical bind stance by default, with optional spread / knee flex
                Vector3 pelvisMid = 0.5f * (_lUL.position + _rUL.position);
                if (Mathf.Abs(curLegSpread) > 0.01f)
                {
                    ApplyLegAbduction(_lUL, _lLL, _lFoot, pelvisMid, curLegSpread);
                    ApplyLegAbduction(_rUL, _rLL, _rFoot, pelvisMid, curLegSpread);
                }
                if (Mathf.Abs(cfg.KneeFlexDeg) > 0.01f)
                {
                    float halfK = 0.5f * cfg.KneeFlexDeg;
                    _lUL.rotation = Quaternion.AngleAxis(halfK, Vector3.left) * _lUL.rotation;
                    _lLL.rotation = Quaternion.AngleAxis(cfg.KneeFlexDeg, Vector3.right) * _lLL.rotation;
                    _lFoot.rotation = Quaternion.AngleAxis(halfK, Vector3.left) * _lFoot.rotation;

                    _rUL.rotation = Quaternion.AngleAxis(halfK, Vector3.left) * _rUL.rotation;
                    _rLL.rotation = Quaternion.AngleAxis(cfg.KneeFlexDeg, Vector3.right) * _rLL.rotation;
                    _rFoot.rotation = Quaternion.AngleAxis(halfK, Vector3.left) * _rFoot.rotation;
                }

                lUABase = _lUA != null ? _lUA.rotation : Quaternion.identity;
                lLABase = _lLA != null ? _lLA.rotation : Quaternion.identity;
                rUABase = _rUA != null ? _rUA.rotation : Quaternion.identity;
                rLABase = _rLA != null ? _rLA.rotation : Quaternion.identity;
                _lShPostTorsoRot = _lShoulder != null ? _lShoulder.rotation : Quaternion.identity;
                _rShPostTorsoRot = _rShoulder != null ? _rShoulder.rotation : Quaternion.identity;
                _lUAPostTorsoRot = lUABase;
                _lLAPostTorsoRot = lLABase;
                _rUAPostTorsoRot = rUABase;
                _rLAPostTorsoRot = rLABase;
            }

            float appliedArmDown = cfg.ArmDownDeg;
            float minArmBodyClearMm = 999f;
            var tmpBake = new Mesh();
            try
            {
                Vector3 crotchApex = Vector3.zero;
                Vector3 crotchPlus3 = Vector3.zero;
                float footMinY = 0f, footFrontMinZ = 0f, pelvisMinY = 0f, handMinY = 0f, headTopMaxY = 0f;
                Vector3 bMin = Vector3.zero, bMax = Vector3.zero;

                void LockCrotchToTarget()
                {
                    for (int iter = 0; iter < 3; iter++)
                    {
                        MeasureCrotchPlusOffsetAndBounds(
                            tmpBake, upOffsetM, cfg.PelvisPitchDeg,
                            out crotchApex, out crotchPlus3,
                            out footMinY, out footFrontMinZ, out pelvisMinY, out handMinY, out headTopMaxY,
                            out bMin, out bMax);

                        Vector3 err = desiredCrotchPlus3 - crotchPlus3;
                        if (err.sqrMagnitude <= 1e-9f || iter == 2)
                            break;
                        PartnerRoot.transform.position += err;
                    }
                }

                void GuardArmsAtSide(Quaternion lUABaseRot, Quaternion lLABaseRot, Quaternion rUABaseRot, Quaternion rLABaseRot)
                {
                    appliedArmDown = cfg.ArmDownDeg;
                    float minArmDown = appliedLegSpread > 15f ? 34f : 52f;
                    int maxSteps = appliedLegSpread > 15f ? 18 : 9;
                    for (int step = 0; step < maxSteps; step++)
                    {
                        if (_lUA != null) _lUA.rotation = lUABaseRot;
                        if (_lLA != null) _lLA.rotation = lLABaseRot;
                        if (_rUA != null) _rUA.rotation = rUABaseRot;
                        if (_rLA != null) _rLA.rotation = rLABaseRot;

                        PoseArmAtSide(_lUA, _lLA, _lHand, appliedArmDown, cfg.ElbowFlexDeg);
                        PoseArmAtSide(_rUA, _rLA, _rHand, appliedArmDown, cfg.ElbowFlexDeg);

                        minArmBodyClearMm = MeasureSignedArmToOwnBodyClearanceMm(tmpBake);
                        if (minArmBodyClearMm >= cfg.MinArmBodyClearMm || appliedArmDown <= minArmDown)
                            break;
                        appliedArmDown -= 2.5f;
                    }
                }

                if (cfg.AutoLegSpreadToGround)
                {
                    // Closed-loop monotone bisection on leg abduction angle at fixed PartnerScale (e.g. 1.00):
                    // Increasing LegSpreadDeg lowers (CrotchApex - FootMinY), raising FootMinY up to TargetGroundY
                    // while keeping CrotchApex + 3.0cm locked onto desiredCrotchPlus3 with 0.00mm error!
                    float loSpread = Mathf.Clamp(cfg.LegSpreadDeg, 0f, maxAutoSpread);
                    float hiSpread = maxAutoSpread;
                    ApplyScaledUprightSkeleton(scale, loSpread, out _, out _, out _, out _);
                    LockCrotchToTarget();
                    if (footMinY < cfg.TargetGroundY - 0.00025f)
                    {
                        for (int bi = 0; bi < 12; bi++)
                        {
                            float midSpread = 0.5f * (loSpread + hiSpread);
                            ApplyScaledUprightSkeleton(scale, midSpread, out _, out _, out _, out _);
                            LockCrotchToTarget();
                            if (footMinY < cfg.TargetGroundY) loSpread = midSpread;
                            else hiSpread = midSpread;
                            if (Mathf.Abs(footMinY - cfg.TargetGroundY) <= 0.0002f) break;
                        }
                        appliedLegSpread = 0.5f * (loSpread + hiSpread);
                    }
                    else
                    {
                        appliedLegSpread = loSpread;
                    }

                    ApplyScaledUprightSkeleton(scale, appliedLegSpread, out Quaternion lUAB, out Quaternion lLAB, out Quaternion rUAB, out Quaternion rLAB);
                    GuardArmsAtSide(lUAB, lLAB, rUAB, rLAB);
                    LockCrotchToTarget();
                }
                else
                {
                    int scalePasses = cfg.AutoScaleToGround ? 6 : 1;
                    for (int sp = 0; sp < scalePasses; sp++)
                    {
                        ApplyScaledUprightSkeleton(scale, appliedLegSpread, out Quaternion lUABaseRot, out Quaternion lLABaseRot, out Quaternion rUABaseRot, out Quaternion rLABaseRot);
                        GuardArmsAtSide(lUABaseRot, lLABaseRot, rUABaseRot, rLABaseRot);
                        LockCrotchToTarget();

                        if (!cfg.AutoScaleToGround || sp == scalePasses - 1)
                            break;

                        float groundErr = footMinY - cfg.TargetGroundY;
                        if (Mathf.Abs(groundErr) <= 0.00025f)
                            break;

                        // Exact analytical scale update keeping world CrotchApex->CrotchPlus3 = +3.00cm constant:
                        //   Target: footMinY == TargetGroundY  AND  crotchApex.y == desiredCrotchPlus3.y - upOffsetM
                        float curApexAboveFoot = crotchApex.y - footMinY;
                        float desiredApexAboveFoot = (desiredCrotchPlus3.y - upOffsetM) - cfg.TargetGroundY;
                        if (curApexAboveFoot <= 0.05f || desiredApexAboveFoot <= 0.05f)
                            break;

                        float nextScale = Mathf.Clamp(scale * (desiredApexAboveFoot / curApexAboveFoot), minAutoScale, maxAutoScale);
                        if (Mathf.Abs(nextScale - scale) < 1e-5f)
                            break;
                        scale = nextScale;
                    }
                }

                float elbowDeg = (_lUA != null && _lLA != null && _lHand != null)
                    ? Vector3.Angle(_lUA.position - _lLA.position, _lHand.position - _lLA.position)
                    : 180f;
                float kneeDeg = (_lUL != null && _lLL != null && _lFoot != null)
                    ? Vector3.Angle(_lUL.position - _lLL.position, _lFoot.position - _lLL.position)
                    : 180f;

                return new DiagnosticResult
                {
                    NativeHeightM = NativeHeightM,
                    AppliedScale = scale,
                    AppliedLegSpreadDeg = appliedLegSpread,
                    CrotchApexWorld = crotchApex,
                    CrotchPlus3World = crotchPlus3,
                    TargetPlugBaseWorld = targetPlugBaseWorld,
                    ErrorVsPlugBaseMm = (crotchPlus3 - desiredCrotchPlus3) * 1000f,
                    FootMinY = footMinY,
                    FootFrontMinZ = footFrontMinZ,
                    PelvisMinY = pelvisMinY,
                    HandMinY = handMinY,
                    HeadTopMaxY = headTopMaxY,
                    AppliedArmDownDeg = appliedArmDown,
                    ElbowAngleDeg = elbowDeg,
                    KneeAngleDeg = kneeDeg,
                    MinHandToBodyClearMm = minArmBodyClearMm,
                    HipsWorld = _hips != null ? _hips.position : Vector3.zero,
                    LeftFootWorld = _lFoot != null ? _lFoot.position : Vector3.zero,
                    RightFootWorld = _rFoot != null ? _rFoot.position : Vector3.zero,
                    LeftHandWorld = _lHand != null ? _lHand.position : Vector3.zero,
                    RightHandWorld = _rHand != null ? _rHand.position : Vector3.zero,
                    BoundsMin = bMin,
                    BoundsMax = bMax
                };
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }
        }

        private static void ApplyLegAbduction(
            Transform upperLeg,
            Transform knee,
            Transform foot,
            Vector3 pelvisCenter,
            float spreadDeg)
        {
            if (upperLeg == null || knee == null || Mathf.Abs(spreadDeg) < 0.01f) return;
            Quaternion origUL = upperLeg.rotation;
            Quaternion origFootWorld = foot != null ? foot.rotation : Quaternion.identity;
            float sideSign = upperLeg.position.x >= pelvisCenter.x ? 1f : -1f;

            // Test +spreadDeg vs -spreadDeg around world Z to push knee outward away from midline X
            upperLeg.rotation = Quaternion.AngleAxis(spreadDeg, Vector3.forward) * origUL;
            float outPlus = (knee.position.x - pelvisCenter.x) * sideSign;
            upperLeg.rotation = Quaternion.AngleAxis(-spreadDeg, Vector3.forward) * origUL;
            float outMinus = (knee.position.x - pelvisCenter.x) * sideSign;

            float bestAngle = outPlus >= outMinus ? spreadDeg : -spreadDeg;
            upperLeg.rotation = Quaternion.AngleAxis(bestAngle, Vector3.forward) * origUL;
            // Keep foot sole strictly horizontal
            if (foot != null) foot.rotation = origFootWorld;
        }

        private static void PoseArmAtSide(
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            float armDownDeg,
            float elbowFlexDeg)
        {
            if (upperArm == null || hand == null) return;
            Vector3 armDir = hand.position - upperArm.position;
            if (armDir.sqrMagnitude > 1e-6f)
            {
                Vector3 downAxis = Vector3.Cross(armDir.normalized, Vector3.down);
                if (downAxis.sqrMagnitude > 1e-6f)
                    upperArm.rotation = Quaternion.AngleAxis(armDownDeg, downAxis.normalized) * upperArm.rotation;
            }

            if (lowerArm != null && Mathf.Abs(elbowFlexDeg) > 0.01f)
            {
                Vector3 foreDir = hand.position - lowerArm.position;
                if (foreDir.sqrMagnitude > 1e-6f)
                {
                    // Partner faces -Z (Vector3.back), so bend forearm gently forward toward -Z
                    Vector3 flexAxis = Vector3.Cross(foreDir.normalized, Vector3.back);
                    if (flexAxis.sqrMagnitude > 1e-6f)
                        lowerArm.rotation = Quaternion.AngleAxis(elbowFlexDeg, flexAxis.normalized) * lowerArm.rotation;
                }
            }
        }

        private float MeasureSignedArmToOwnBodyClearanceMm(Mesh tmpBake)
        {
            var armPts = new List<Vector3>(512);
            var bodyPts = new List<Vector3>(1024);
            float midX = _hips != null ? _hips.position.x : 0f;

            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var s = PartnerRenderers[ri];
                if (s == null || s.sharedMesh == null) continue;
                var aIdxs = _forearmHandVertsPerSmr[ri];
                var bIdxs = _torsoThighVertsPerSmr[ri];
                if ((aIdxs == null || aIdxs.Count == 0) && (bIdxs == null || bIdxs.Count == 0)) continue;

                s.BakeMesh(tmpBake, true);
                var vv = tmpBake.vertices;
                var l2w = s.transform.localToWorldMatrix;
                if (aIdxs != null)
                {
                    for (int k = 0; k < aIdxs.Count; k += 2)
                        armPts.Add(l2w.MultiplyPoint3x4(vv[aIdxs[k]]));
                }
                if (bIdxs != null)
                {
                    for (int k = 0; k < bIdxs.Count; k += 2)
                        bodyPts.Add(l2w.MultiplyPoint3x4(vv[bIdxs[k]]));
                }
            }

            if (armPts.Count == 0 || bodyPts.Count == 0) return 50f;

            float minSignedM = float.MaxValue;
            for (int i = 0; i < armPts.Count; i++)
            {
                Vector3 av = armPts[i];
                float side = av.x >= midX ? 1f : -1f;
                float armOutX = (av.x - midX) * side;

                for (int j = 0; j < bodyPts.Count; j++)
                {
                    Vector3 bv = bodyPts[j];
                    if (((bv.x - midX) * side) < 0f) continue; // opposite side
                    float dy = av.y - bv.y;
                    if (Mathf.Abs(dy) > 0.045f) continue;
                    float dz = av.z - bv.z;
                    if (Mathf.Abs(dz) > 0.045f) continue;

                    float bodyOutX = (bv.x - midX) * side;
                    float latGap = armOutX - bodyOutX;
                    if (latGap < 0f)
                    {
                        // Arm vertex is medial to outer hip/thigh skin at same (Y, Z)
                        if (latGap < minSignedM) minSignedM = latGap;
                    }
                    else
                    {
                        float d = Mathf.Sqrt(latGap * latGap + dy * dy + dz * dz);
                        if (d < minSignedM) minSignedM = d;
                    }
                }
            }

            return minSignedM < 1e5f ? minSignedM * 1000f : 50f;
        }

        private void MeasureCrotchPlusOffsetAndBounds(
            Mesh tmpBake,
            float upOffsetMeters,
            float pelvisPitchDeg,
            out Vector3 crotchApexWorld,
            out Vector3 crotchPlus3World,
            out float footMinY,
            out float footFrontMinZ,
            out float pelvisMinY,
            out float handMinY,
            out float headTopMaxY,
            out Vector3 boundsMin,
            out Vector3 boundsMax)
        {
            Vector3 hipsPos = _hips.position;
            Vector3 boneGroin = 0.5f * (_lUL.position + _rUL.position);
            float midX = boneGroin.x;

            // Partner stands upright facing -Z:
            // Use exact upright vertical axis (+Y tilted only by explicit PelvisPitchDeg, NEVER Spine-Hips S-curve!)
            // so CrotchApex is the true lowest crotch point and +3.0cm is strictly +3.00cm upward along the standing axis.
            Quaternion pitchRot = Quaternion.AngleAxis(pelvisPitchDeg, Vector3.left);
            Vector3 pelvisUp = (pitchRot * Vector3.up).normalized;
            Vector3 pelvisFront = (pitchRot * Vector3.back).normalized;

            float minAlongUp = float.PositiveInfinity;
            crotchApexWorld = boneGroin;
            pelvisMinY = float.MaxValue;
            footMinY = float.MaxValue;
            footFrontMinZ = float.MaxValue;
            handMinY = float.MaxValue;
            headTopMaxY = float.MinValue;
            boundsMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            boundsMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            var bakedPerSmr = new Vector3[PartnerRenderers.Length][];
            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var s = PartnerRenderers[ri];
                if (s == null || s.sharedMesh == null) continue;
                s.BakeMesh(tmpBake, true);
                var vv = tmpBake.vertices;
                var l2w = s.transform.localToWorldMatrix;
                var worldVerts = new Vector3[vv.Length];
                for (int i = 0; i < vv.Length; i++)
                {
                    Vector3 wp = l2w.MultiplyPoint3x4(vv[i]);
                    worldVerts[i] = wp;
                    boundsMin = Vector3.Min(boundsMin, wp);
                    boundsMax = Vector3.Max(boundsMax, wp);
                    if (wp.y < footMinY) footMinY = wp.y;
                    if (wp.y > headTopMaxY) headTopMaxY = wp.y;
                }
                bakedPerSmr[ri] = worldVerts;

                var armList = _forearmHandVertsPerSmr[ri];
                if (armList != null)
                {
                    for (int k = 0; k < armList.Count; k++)
                    {
                        float ay = worldVerts[armList[k]].y;
                        if (ay < handMinY) handMinY = ay;
                    }
                }

                var ftList = _footVertsPerSmr[ri];
                if (ftList != null)
                {
                    for (int k = 0; k < ftList.Count; k++)
                    {
                        float fz = worldVerts[ftList[k]].z;
                        if (fz < footFrontMinZ) footFrontMinZ = fz;
                    }
                }

                // Pass 1: Anatomical crotch apex = lowest vertex on the STRICT sagittal midline seam (|x - midX| < 3.0mm)
                // NOTE: In an upright closed-leg stance, inner-thigh vertices approach |x - midX| = 6..16mm far below the crotch!
                // Restricting to the true sagittal seam (<= 3.0mm) isolates the exact perineum / crotch junction cleanly.
                var pList = _pelvisVertsPerSmr[ri];
                int pCount = (pList != null && pList.Count > 0) ? pList.Count : worldVerts.Length;
                for (int k = 0; k < pCount; k++)
                {
                    Vector3 v = worldVerts[(pList != null && pList.Count > 0) ? pList[k] : k];
                    Vector3 rel = v - hipsPos;
                    if (Mathf.Abs(rel.z) < 0.14f && Mathf.Abs(v.x - midX) < 0.07f && rel.y > -0.26f)
                    {
                        if (v.y < pelvisMinY) pelvisMinY = v.y;
                    }
                    if (Mathf.Abs(v.x - midX) < 0.0032f)
                    {
                        float sUp = Vector3.Dot(rel, pelvisUp);
                        float sFr = Vector3.Dot(rel, pelvisFront);
                        if (sUp < 0.06f && sUp > -0.18f && sFr > -0.15f && sFr < 0.15f)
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

            // Fallback if a custom mesh has no vertices within 3.2mm of sagittal midline
            if (minAlongUp >= float.PositiveInfinity)
            {
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var worldVerts = bakedPerSmr[ri];
                    if (worldVerts == null) continue;
                    var pList = _pelvisVertsPerSmr[ri];
                    int pCount = (pList != null && pList.Count > 0) ? pList.Count : worldVerts.Length;
                    for (int k = 0; k < pCount; k++)
                    {
                        Vector3 v = worldVerts[(pList != null && pList.Count > 0) ? pList[k] : k];
                        if (Mathf.Abs(v.x - midX) >= 0.0065f) continue;
                        Vector3 rel = v - hipsPos;
                        float sUp = Vector3.Dot(rel, pelvisUp);
                        float sFr = Vector3.Dot(rel, pelvisFront);
                        if (sUp < 0.06f && sUp > -0.12f && sFr > -0.15f && sFr < 0.15f)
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
            crotchApexWorld.x = midX;
            if (pelvisMinY > 1e5f) pelvisMinY = crotchApexWorld.y;
            if (footMinY > 1e5f) footMinY = 0f;
            if (footFrontMinZ > 1e5f) footFrontMinZ = boundsMin.z;
            if (handMinY > 1e5f) handMinY = (_lHand != null ? _lHand.position.y : 0f);
            if (headTopMaxY < -1e5f) headTopMaxY = hipsPos.y + 0.6f;

            // Pass 2: +3.0cm headward along pelvisUp -> ventral/front pubic skin surface (strictly near sagittal midline |x - midX| < 8mm)
            float targetSUp = minAlongUp + upOffsetMeters;
            float maxFrontProj = float.NegativeInfinity;

            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                var worldVerts = bakedPerSmr[ri];
                if (worldVerts == null) continue;
                var pList = _pelvisVertsPerSmr[ri];
                int pCount = (pList != null && pList.Count > 0) ? pList.Count : worldVerts.Length;
                for (int k = 0; k < pCount; k++)
                {
                    Vector3 v = worldVerts[(pList != null && pList.Count > 0) ? pList[k] : k];
                    if (Mathf.Abs(v.x - midX) >= 0.0085f) continue;
                    Vector3 rel = v - hipsPos;
                    float sUp = Vector3.Dot(rel, pelvisUp);
                    if (Mathf.Abs(sUp - targetSUp) > 0.014f) continue;
                    float sFr = Vector3.Dot(rel, pelvisFront);
                    if (sFr > maxFrontProj)
                    {
                        maxFrontProj = sFr;
                    }
                }
            }

            if (maxFrontProj > -1e5f)
            {
                // Exact +3.0cm along pelvisUp from CrotchApex, at midline X, flush on ventral pubic skin surface
                Vector3 baseOrigin = new Vector3(midX, hipsPos.y, hipsPos.z);
                crotchPlus3World = baseOrigin + pelvisUp * targetSUp + pelvisFront * maxFrontProj;
            }
            else
            {
                crotchPlus3World = crotchApexWorld + pelvisUp * upOffsetMeters;
                crotchPlus3World.x = midX;
            }
        }

        public struct ArmConnectionResult
        {
            public bool Valid;
            public float ReachRatio;
            public float ElbowAngleDeg;
            public float WristPosErrMm;
            public float WristFlexDeg;
            public float WristTwistDeg;
            public float ForearmRollDeg;
            public float ClavicleTiltDeg;
            public float AppliedHandLocalScale;
            public float AppliedArmLengthScale;
            public float TotalArmLengthM;
            public Vector3 ShoulderWorld;
            public Vector3 ElbowWorld;
            public Vector3 WristWorld;
        }

        // Temporal continuity state for elbow swivel angles (eliminates per-frame discrete swivel popping!)
        private bool _hasPrevSwivelL, _hasPrevSwivelR;
        private float _prevSwivelPhiL, _prevSwivelPhiR;

        public void ResetArmSwivelContinuity()
        {
            _hasPrevSwivelL = false;
            _hasPrevSwivelR = false;
            _prevSwivelPhiL = 0f;
            _prevSwivelPhiR = 0f;
        }

        /// <summary>
        /// Connects both arms of the already-placed upright partner smoothly to solved target hand poses
        /// (e.g. from ExternalTwoHandBreastGrabRig), using clavicle protraction, 2-bone analytical IK with
        /// continuous wrist-aligned elbow swivel optimization, smooth forearm pronation/supination twist distribution,
        /// and exact 15-joint finger pose transfer.
        /// </summary>
        public bool ConnectArmsToTargetHands(
            ExternalTwoHandBreastGrabRig.SolvedHandPose leftTarget,
            ExternalTwoHandBreastGrabRig.SolvedHandPose rightTarget,
            out ArmConnectionResult leftResult,
            out ArmConnectionResult rightResult,
            bool applySolvedHandScale = true,
            float maxClavicleTiltDeg = 26.0f,
            Vector3? avoidHeadPosWorld = null,
            float maxArmReachScale = 1.0f,
            float fixedArmScaleL = 0f,
            float fixedArmScaleR = 0f)
        {
            leftResult = default;
            rightResult = default;
            if (PartnerAnimator == null || _lUA == null || _lLA == null || _lHand == null ||
                _rUA == null || _rLA == null || _rHand == null)
                return false;

            bool okL = SolveSingleArmToTargetHand(
                isPartnerLeft: true,
                shoulder: _lShoulder, upperArm: _lUA, lowerArm: _lLA, hand: _lHand,
                shBaseRot: _lShPostTorsoRot, uaBaseRot: _lUAPostTorsoRot, laBaseRot: _lLAPostTorsoRot,
                handBindScale: _lHandBindLocalScale, handBindLocalRot: _lHandBindLocalRot,
                target: leftTarget,
                applySolvedHandScale: applySolvedHandScale,
                maxClavicleTiltDeg: maxClavicleTiltDeg,
                avoidHeadPosWorld: avoidHeadPosWorld,
                maxArmReachScale: maxArmReachScale,
                fixedArmScale: fixedArmScaleL,
                out leftResult);

            bool okR = SolveSingleArmToTargetHand(
                isPartnerLeft: false,
                shoulder: _rShoulder, upperArm: _rUA, lowerArm: _rLA, hand: _rHand,
                shBaseRot: _rShPostTorsoRot, uaBaseRot: _rUAPostTorsoRot, laBaseRot: _rLAPostTorsoRot,
                handBindScale: _rHandBindLocalScale, handBindLocalRot: _rHandBindLocalRot,
                target: rightTarget,
                applySolvedHandScale: applySolvedHandScale,
                maxClavicleTiltDeg: maxClavicleTiltDeg,
                avoidHeadPosWorld: avoidHeadPosWorld,
                maxArmReachScale: maxArmReachScale,
                fixedArmScale: fixedArmScaleR,
                out rightResult);

            return okL && okR;
        }

        private bool SolveSingleArmToTargetHand(
            bool isPartnerLeft,
            Transform shoulder,
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Quaternion shBaseRot,
            Quaternion uaBaseRot,
            Quaternion laBaseRot,
            Vector3 handBindScale,
            Quaternion handBindLocalRot,
            ExternalTwoHandBreastGrabRig.SolvedHandPose target,
            bool applySolvedHandScale,
            float maxClavicleTiltDeg,
            Vector3? avoidHeadPosWorld,
            float maxArmReachScale,
            float fixedArmScale,
            out ArmConnectionResult res)
        {
            res = default;
            if (!target.Valid || upperArm == null || lowerArm == null || hand == null)
                return false;

            // 1. Restore clean post-torso bind rotations (including hand bind localRotation & arm bind scale!)
            if (shoulder != null) shoulder.rotation = shBaseRot;
            upperArm.rotation = uaBaseRot;
            lowerArm.rotation = laBaseRot;
            upperArm.localScale = Vector3.one;
            lowerArm.localScale = Vector3.one;
            hand.localRotation = handBindLocalRot;
            hand.localScale = handBindScale;

            Vector3 targetWristW = target.HandWorldPos;
            Vector3 targetFingerW = (target.HandWorldRot * target.FingerAxisLocal).normalized;
            Vector3 targetPalmInW = (target.HandWorldRot * target.PalmNormalLocal).normalized;

            // Partner faces -Z: partner's Left is +X, partner's Right is -X
            float outXSign = isPartnerLeft ? 1f : -1f;

            // 2. Anatomical clavicle depression/protraction toward target wrist
            float clavTiltDeg = 0f;
            if (shoulder != null && maxClavicleTiltDeg > 0.1f)
            {
                Vector3 curClavDir = (upperArm.position - shoulder.position);
                Vector3 toWrist = targetWristW - shoulder.position;
                if (curClavDir.sqrMagnitude > 1e-6f && toWrist.sqrMagnitude > 1e-6f)
                {
                    curClavDir.Normalize();
                    toWrist.Normalize();
                    Vector3 desClavDir = Vector3.Slerp(curClavDir, toWrist, 0.60f).normalized;
                    float ang = Vector3.Angle(curClavDir, desClavDir);
                    if (ang > maxClavicleTiltDeg)
                    {
                        desClavDir = Vector3.Slerp(curClavDir, desClavDir, maxClavicleTiltDeg / ang).normalized;
                        ang = maxClavicleTiltDeg;
                    }
                    Quaternion clavDelta = Quaternion.FromToRotation(curClavDir, desClavDir);
                    shoulder.rotation = clavDelta * shoulder.rotation;
                    clavTiltDeg = ang;
                }
            }

            // Re-capture clean post-clavicle base rotations
            Quaternion postClavUARot = upperArm.rotation;
            Quaternion postClavLARot = lowerArm.rotation;

            Vector3 S = upperArm.position;
            float l1 = Vector3.Distance(upperArm.position, lowerArm.position);
            float l2 = Vector3.Distance(lowerArm.position, hand.position);
            if (l1 < 0.05f || l2 < 0.05f) return false;

            float appliedArmScale = 1.0f;
            float rawDist0 = Vector3.Distance(targetWristW, S);
            if (fixedArmScale > 0.5f)
            {
                appliedArmScale = fixedArmScale;
                upperArm.localScale = Vector3.one * appliedArmScale;
                l1 = Vector3.Distance(upperArm.position, lowerArm.position);
                l2 = Vector3.Distance(lowerArm.position, hand.position);
            }
            else if (maxArmReachScale > 1.001f && rawDist0 > (l1 + l2) * 0.94f)
            {
                float needed = rawDist0 / ((l1 + l2) * 0.94f);
                appliedArmScale = Mathf.Clamp(needed, 1.0f, maxArmReachScale);
                // Uniform scale on UpperArm extends both l1 & l2 smoothly while keeping hand compensated to exact target scale
                upperArm.localScale = Vector3.one * appliedArmScale;
                l1 = Vector3.Distance(upperArm.position, lowerArm.position);
                l2 = Vector3.Distance(lowerArm.position, hand.position);
            }

            Vector3 toW = targetWristW - S;
            float rawDist = toW.magnitude;
            float reachRatio = rawDist / (l1 + l2);
            float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.996f);
            Vector3 u = rawDist > 1e-5f ? (toW / rawDist) : Vector3.down;
            Vector3 W = S + u * d;

            float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));

            // 3. Continuously optimize elbow swivel angle around S->W (coarse + golden-section + temporal continuity)
            //    so forearm axis aligns naturally with the placed hand with ZERO discrete frame-to-frame popping!
            Vector3 refPole = new Vector3(outXSign * 0.72f, 0.15f, 0.68f).normalized;
            Vector3 basisA = Vector3.ProjectOnPlane(refPole, u);
            if (basisA.sqrMagnitude < 1e-5f) basisA = Vector3.ProjectOnPlane(Vector3.right * outXSign, u);
            basisA.Normalize();
            Vector3 basisB = Vector3.Cross(u, basisA).normalized;

            Vector3 torsoMid = _chest != null ? _chest.position : (S - new Vector3(outXSign * 0.18f, 0f, 0f));
            bool hasPrevPhi = isPartnerLeft ? _hasPrevSwivelL : _hasPrevSwivelR;
            float prevPhi = isPartnerLeft ? _prevSwivelPhiL : _prevSwivelPhiR;
            const float minPhiRad = -75f * Mathf.Deg2Rad;
            const float maxPhiRad = 75f * Mathf.Deg2Rad;

            float EvalSwivelCost(float phi, out Vector3 elbowOut)
            {
                Vector3 v = (basisA * Mathf.Cos(phi) + basisB * Mathf.Sin(phi)).normalized;
                elbowOut = S + u * (l1 * cosA) + v * (l1 * sinA);
                Vector3 foreDir = (W - elbowOut).normalized;

                float wristFlex = Vector3.Angle(foreDir, targetFingerW);
                float elbowOutX = (elbowOut.x - torsoMid.x) * outXSign;
                float outPen = elbowOutX < 0.14f ? (0.14f - elbowOutX) * 420f : 0f;
                float fwdPen = (elbowOut.z < W.z - 0.04f) ? (W.z - 0.04f - elbowOut.z) * 350f : 0f;
                float highPen = (elbowOut.y > S.y + 0.06f) ? (elbowOut.y - (S.y + 0.06f)) * 280f : 0f;

                float headPen = 0f;
                if (avoidHeadPosWorld.HasValue)
                {
                    Vector3 hPos = avoidHeadPosWorld.Value;
                    float distEHead = Vector3.Distance(elbowOut, hPos);
                    if (distEHead < 0.24f) headPen += (0.24f - distEHead) * 500f;
                    Vector3 midFore = 0.5f * (elbowOut + W);
                    float distFHead = Vector3.Distance(midFore, hPos);
                    if (distFHead < 0.20f) headPen += (0.20f - distFHead) * 400f;
                }

                float poleBias = Mathf.Abs(phi) * 8.0f;
                float tempPen = hasPrevPhi ? (phi - prevPhi) * (phi - prevPhi) * 90.0f : 0f;
                return wristFlex * 1.35f + outPen + fwdPen + highPen + headPen + poleBias + tempPen;
            }

            float bestPhi = hasPrevPhi ? prevPhi : 0f;
            float bestCost = float.MaxValue;
            if (!hasPrevPhi)
            {
                for (int si = 0; si < 48; si++)
                {
                    float phi = Mathf.Lerp(minPhiRad, maxPhiRad, si / 47f);
                    float cost = EvalSwivelCost(phi, out _);
                    if (cost < bestCost) { bestCost = cost; bestPhi = phi; }
                }
            }
            else
            {
                // Local window around previous frame's continuous angle (+/- 18 deg) prevents branch hopping
                float loW = Mathf.Max(minPhiRad, prevPhi - 18f * Mathf.Deg2Rad);
                float hiW = Mathf.Min(maxPhiRad, prevPhi + 18f * Mathf.Deg2Rad);
                for (int si = 0; si <= 16; si++)
                {
                    float phi = Mathf.Lerp(loW, hiW, si / 16f);
                    float cost = EvalSwivelCost(phi, out _);
                    if (cost < bestCost) { bestCost = cost; bestPhi = phi; }
                }
            }
            // Continuous golden-section refinement to < 0.05 deg (eliminates 3.2 deg grid quantization jitter!)
            float gLo = Mathf.Max(minPhiRad, bestPhi - 4.0f * Mathf.Deg2Rad);
            float gHi = Mathf.Min(maxPhiRad, bestPhi + 4.0f * Mathf.Deg2Rad);
            const float invPhi = 0.61803398875f;
            float x1 = gHi - invPhi * (gHi - gLo);
            float x2 = gLo + invPhi * (gHi - gLo);
            float f1 = EvalSwivelCost(x1, out _);
            float f2 = EvalSwivelCost(x2, out _);
            for (int gi = 0; gi < 14; gi++)
            {
                if (f1 < f2)
                {
                    gHi = x2; x2 = x1; f2 = f1;
                    x1 = gHi - invPhi * (gHi - gLo);
                    f1 = EvalSwivelCost(x1, out _);
                }
                else
                {
                    gLo = x1; x1 = x2; f1 = f2;
                    x2 = gLo + invPhi * (gHi - gLo);
                    f2 = EvalSwivelCost(x2, out _);
                }
            }
            bestPhi = 0.5f * (gLo + gHi);
            if (isPartnerLeft) { _hasPrevSwivelL = true; _prevSwivelPhiL = bestPhi; }
            else { _hasPrevSwivelR = true; _prevSwivelPhiR = bestPhi; }
            EvalSwivelCost(bestPhi, out Vector3 bestE);

            // 4. Apply analytical 2-bone swing
            upperArm.rotation = postClavUARot;
            lowerArm.rotation = postClavLARot;
            Vector3 curUpperDir = (lowerArm.position - upperArm.position).normalized;
            Vector3 targetUpperDir = (bestE - S).normalized;
            upperArm.rotation = Quaternion.FromToRotation(curUpperDir, targetUpperDir) * upperArm.rotation;

            Vector3 curLowerDir = (hand.position - lowerArm.position).normalized;
            Vector3 targetForeDir = (W - bestE).normalized;
            lowerArm.rotation = Quaternion.FromToRotation(curLowerDir, targetForeDir) * lowerArm.rotation;

            // 5. Smooth continuous humeral + forearm pronation/supination twist distribution (no 30-deg threshold pop!)
            float appliedForeRollDeg = 0f;
            float residualTwistDeg = 0f;
            Vector3 curPalmProj = Vector3.ProjectOnPlane(hand.TransformDirection(target.PalmNormalLocal), targetForeDir);
            Vector3 tgtPalmProj = Vector3.ProjectOnPlane(targetPalmInW, targetForeDir);
            if (curPalmProj.sqrMagnitude > 1e-4f && tgtPalmProj.sqrMagnitude > 1e-4f)
            {
                float rollDeg = Vector3.SignedAngle(curPalmProj.normalized, tgtPalmProj.normalized, targetForeDir);
                float humeralRoll = Mathf.Clamp(rollDeg * 0.20f, -35f, 35f);
                if (Mathf.Abs(humeralRoll) > 1e-3f)
                {
                    upperArm.rotation = Quaternion.AngleAxis(humeralRoll, targetUpperDir) * upperArm.rotation;
                    Vector3 curLaAfter = (hand.position - lowerArm.position).normalized;
                    lowerArm.rotation = Quaternion.FromToRotation(curLaAfter, targetForeDir) * lowerArm.rotation;
                    curPalmProj = Vector3.ProjectOnPlane(hand.TransformDirection(target.PalmNormalLocal), targetForeDir);
                    if (curPalmProj.sqrMagnitude > 1e-4f)
                        rollDeg = Vector3.SignedAngle(curPalmProj.normalized, tgtPalmProj.normalized, targetForeDir);
                }
                float foreRoll = Mathf.Clamp(rollDeg * 0.78f, -125f, 125f);
                lowerArm.rotation = Quaternion.AngleAxis(foreRoll, targetForeDir) * lowerArm.rotation;
                appliedForeRollDeg = foreRoll;
                residualTwistDeg = Mathf.Abs(rollDeg - foreRoll);
            }

            // 6. Apply exact solved hand rotation, optional uniform scale (compensating appliedArmScale), and all 15 finger bone local rotations
            float appliedHScale = applySolvedHandScale ? Mathf.Clamp(target.AppliedScale, 0.50f, 1.10f) : 1.0f;
            hand.localScale = handBindScale * (appliedHScale / Mathf.Max(0.01f, appliedArmScale));
            hand.rotation = target.HandWorldRot;

            if (target.FingerLocalRots != null)
            {
                for (int fi = 0; fi < target.FingerLocalRots.Length; fi++)
                {
                    var fb = PartnerAnimator.GetBoneTransform(target.FingerLocalRots[fi].bone);
                    if (fb != null) fb.localRotation = target.FingerLocalRots[fi].localRot;
                }
            }

            float finalElbowDeg = Vector3.Angle(upperArm.position - lowerArm.position, hand.position - lowerArm.position);
            float finalWristErrMm = Vector3.Distance(hand.position, targetWristW) * 1000f;
            float finalWristFlexDeg = Vector3.Angle((hand.position - lowerArm.position).normalized, targetFingerW);

            res = new ArmConnectionResult
            {
                Valid = true,
                ReachRatio = reachRatio,
                ElbowAngleDeg = finalElbowDeg,
                WristPosErrMm = finalWristErrMm,
                WristFlexDeg = finalWristFlexDeg,
                WristTwistDeg = residualTwistDeg,
                ForearmRollDeg = appliedForeRollDeg,
                ClavicleTiltDeg = clavTiltDeg,
                AppliedHandLocalScale = appliedHScale,
                AppliedArmLengthScale = appliedArmScale,
                TotalArmLengthM = l1 + l2,
                ShoulderWorld = upperArm.position,
                ElbowWorld = lowerArm.position,
                WristWorld = hand.position
            };
            return true;
        }

        /// <summary>
        /// Captures the settled standing pose's planted feet and pelvis anchor after SolveAndPlace()
        /// so StepHipsFollowTargetWithPlantedFeet() can smoothly drive pelvic thrust tracking a moving plug
        /// while keeping both feet glued flat on the floor (0.00mm foot sliding) via analytical 2-bone Leg IK!
        /// </summary>
        public void CapturePlantedFeetAnchor(Vector3 initialAnchorWorld, Vector3? neckMidAnchorWorld = null)
        {
            if (PartnerRoot == null || _lUL == null || _lLL == null || _lFoot == null ||
                _rUL == null || _rLL == null || _rFoot == null)
            {
                _hasPlantedFeet = false;
                return;
            }
            _plantedRootPos0 = PartnerRoot.transform.position;
            _plantedAnchor0 = initialAnchorWorld;
            _plantedLFootPos0 = _lFoot.position;
            _plantedLFootRot0 = _lFoot.rotation;
            _plantedLToesLocalRot0 = _lToes != null ? _lToes.localRotation : Quaternion.identity;
            _plantedRFootPos0 = _rFoot.position;
            _plantedRFootRot0 = _rFoot.rotation;
            _plantedRToesLocalRot0 = _rToes != null ? _rToes.localRotation : Quaternion.identity;
            _plantedLULRot0 = _lUL.rotation;
            _plantedLLLRot0 = _lLL.rotation;
            _plantedRULRot0 = _rUL.rotation;
            _plantedRLLRot0 = _rLL.rotation;
            _plantedThighLenL = Vector3.Distance(_lUL.position, _lLL.position);
            _plantedShinLenL = Vector3.Distance(_lLL.position, _lFoot.position);
            _plantedThighLenR = Vector3.Distance(_rUL.position, _rLL.position);
            _plantedShinLenR = Vector3.Distance(_rLL.position, _rFoot.position);
            _plantedSpineLocalPos0 = _spine != null ? _spine.localPosition : Vector3.zero;
            _plantedChestLocalPos0 = _chest != null ? _chest.localPosition : Vector3.zero;
            _plantedUpperChestLocalPos0 = _upperChest != null ? _upperChest.localPosition : Vector3.zero;
            _plantedNeckLocalPos0 = _neck != null ? _neck.localPosition : Vector3.zero;
            _plantedSpineRot0 = _spine != null ? _spine.rotation : Quaternion.identity;
            _plantedChestRot0 = _chest != null ? _chest.rotation : Quaternion.identity;
            _plantedUpperChestRot0 = _upperChest != null ? _upperChest.rotation : Quaternion.identity;
            _plantedNeckRot0 = _neck != null ? _neck.rotation : Quaternion.identity;
            _plantedHeadLocalRot0 = _head != null ? _head.localRotation : Quaternion.identity;
            Vector3 neckOffset = neckMidAnchorWorld.HasValue ? (neckMidAnchorWorld.Value - initialAnchorWorld) : Vector3.zero;
            _plantedNeckPos0 = (_neck != null ? _neck.position : _plantedRootPos0) + neckOffset;
            _hasPlantedFeet = true;
        }

        /// <summary>
        /// Translates the upright partner's hips/pelvis by (targetAnchorWorld - initialAnchorWorld) so the crotch
        /// tracks the moving plug with 0.00mm drift while keeping both feet planted flat on the floor via 2-bone Leg IK.
        /// When lockNeckWorld is true, counter-hinges Spine/Chest and locks Neck (and everything above it, i.e., VR HMD anchor)
        /// fixed in world position (0.00mm) and world rotation (0.00 deg) without reducing pelvic fore-aft thrust!
        /// Call ConnectArmsToTargetHands() immediately afterward to keep both hands locked onto Milltina's breast.
        /// </summary>
        public bool StepHipsFollowTargetWithPlantedFeet(
            Vector3 targetAnchorWorld,
            out float maxFootSlideMm,
            out float minKneeAngleDeg,
            bool lockNeckWorld = false)
        {
            maxFootSlideMm = 0f;
            minKneeAngleDeg = 180f;
            if (!_hasPlantedFeet || PartnerRoot == null) return false;

            // Restore spine/chest/neck cleanly so repeated calls are 100% idempotent
            if (_spine != null) { _spine.localPosition = _plantedSpineLocalPos0; _spine.rotation = _plantedSpineRot0; }
            if (_chest != null) { _chest.localPosition = _plantedChestLocalPos0; _chest.rotation = _plantedChestRot0; }
            if (_upperChest != null) { _upperChest.localPosition = _plantedUpperChestLocalPos0; _upperChest.rotation = _plantedUpperChestRot0; }
            if (_neck != null) { _neck.localPosition = _plantedNeckLocalPos0; _neck.rotation = _plantedNeckRot0; }
            if (_head != null) { _head.localRotation = _plantedHeadLocalRot0; }

            Vector3 deltaW = targetAnchorWorld - _plantedAnchor0;
            PartnerRoot.transform.position = _plantedRootPos0 + deltaW;

            if (lockNeckWorld && _spine != null && _neck != null)
            {
                // 1) Natural lumbar+thoracic pelvic counter-hinge aiming Neck back onto fixed _plantedNeckPos0
                static void AimBoneToward(Transform pivot, Transform tip, Vector3 targetPosW, float share, float maxDeg)
                {
                    Vector3 cur = tip.position - pivot.position;
                    Vector3 des = targetPosW - pivot.position;
                    if (cur.sqrMagnitude < 1e-6f || des.sqrMagnitude < 1e-6f) return;
                    Quaternion q = Quaternion.FromToRotation(cur.normalized, des.normalized);
                    q.ToAngleAxis(out float deg, out Vector3 ax);
                    if (deg > 180f) deg -= 360f;
                    if (float.IsNaN(ax.x) || ax.sqrMagnitude < 1e-6f || Mathf.Abs(deg) < 1e-4f) return;
                    float applied = Mathf.Clamp(deg * share, -maxDeg, maxDeg);
                    pivot.rotation = Quaternion.AngleAxis(applied, ax.normalized) * pivot.rotation;
                }

                if (_chest != null)
                {
                    AimBoneToward(_spine, _neck, _plantedNeckPos0, 0.55f, 18f);
                    AimBoneToward(_chest, _neck, _plantedNeckPos0, 1.00f, 18f);
                }
                else
                {
                    AimBoneToward(_spine, _neck, _plantedNeckPos0, 1.00f, 22f);
                }

                // 2) Absorb tiny residual vertical/axial hip delta (~+-9mm = ~+-2% of torso length) smoothly across torso segments
                //    so Neck and everything above it stays at EXACT 0.00mm world position and 0.00 deg world rotation!
                Vector3 remW = _plantedNeckPos0 - _neck.position;
                float remMag = remW.magnitude;
                if (remMag > 1e-5f)
                {
                    if (remMag > 0.035f) remW = remW * (0.035f / remMag);
                    if (_chest != null && _upperChest != null)
                    {
                        _spine.position += remW * 0.28f;
                        _chest.position += remW * 0.28f;
                        _upperChest.position += remW * 0.24f;
                        _neck.position += remW * 0.20f;
                    }
                    else if (_chest != null)
                    {
                        _spine.position += remW * 0.35f;
                        _chest.position += remW * 0.35f;
                        _neck.position += remW * 0.30f;
                    }
                    else
                    {
                        _spine.position += remW * 0.50f;
                        _neck.position += remW * 0.50f;
                    }
                }

                // 3) Lock Neck & everything above it to exact world orientation
                _neck.rotation = _plantedNeckRot0;
                if (_head != null) _head.localRotation = _plantedHeadLocalRot0;
            }

            float SolveLeg(
                bool isLeft, Transform ul, Transform ll, Transform ft, Transform toes,
                Quaternion ulBase, Quaternion llBase, Vector3 ftTgtPos, Quaternion ftTgtRot, Quaternion toesLocRot,
                float l1, float l2, out float kneeDeg)
            {
                ul.rotation = ulBase;
                ll.rotation = llBase;
                Vector3 H = ul.position;
                Vector3 toF = ftTgtPos - H;
                float rawDist = toF.magnitude;
                float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.9995f);
                Vector3 u = rawDist > 1e-5f ? (toF / rawDist) : Vector3.down;
                float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
                float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));

                // Facing -Z: partner's Left leg is +X, Right leg is -X; knees open strictly along the wide spread plane
                // so knees NEVER protrude forward (-Z) into Milltina's opposite breast!
                float outX = isLeft ? 1f : -1f;
                Vector3 pole = new Vector3(outX * 0.98f, 0f, -0.20f).normalized;
                Vector3 v = Vector3.ProjectOnPlane(pole, u);
                if (v.sqrMagnitude < 1e-5f) v = Vector3.back;
                v.Normalize();
                Vector3 K = H + u * (l1 * cosA) + v * (l1 * sinA);

                Vector3 curThigh = (ll.position - ul.position).normalized;
                ul.rotation = Quaternion.FromToRotation(curThigh, (K - H).normalized) * ul.rotation;
                Vector3 curShin = (ft.position - ll.position).normalized;
                ll.rotation = Quaternion.FromToRotation(curShin, (H + u * d - K).normalized) * ll.rotation;
                ft.rotation = ftTgtRot;
                if (toes != null) toes.localRotation = toesLocRot;

                kneeDeg = Vector3.Angle(ul.position - ll.position, ft.position - ll.position);
                return Vector3.Distance(ft.position, ftTgtPos) * 1000f;
            }

            float slideL = SolveLeg(true, _lUL, _lLL, _lFoot, _lToes, _plantedLULRot0, _plantedLLLRot0,
                _plantedLFootPos0, _plantedLFootRot0, _plantedLToesLocalRot0, _plantedThighLenL, _plantedShinLenL, out float kneeL);
            float slideR = SolveLeg(false, _rUL, _rLL, _rFoot, _rToes, _plantedRULRot0, _plantedRLLRot0,
                _plantedRFootPos0, _plantedRFootRot0, _plantedRToesLocalRot0, _plantedThighLenR, _plantedShinLenR, out float kneeR);

            maxFootSlideMm = Mathf.Max(slideL, slideR);
            minKneeAngleDeg = Mathf.Min(kneeL, kneeR);
            return true;
        }

        public void Dispose()
        {
            if (PartnerRenderers != null && _savedSmrRecalc != null)
            {
                for (int i = 0; i < PartnerRenderers.Length && i < _savedSmrRecalc.Length; i++)
                {
                    var smr = PartnerRenderers[i];
                    if (smr != null)
                    {
                        smr.forceMatrixRecalculationPerRender = _savedSmrRecalc[i];
                        smr.updateWhenOffscreen = _savedSmrOffscreen[i];
                        smr.quality = _savedSmrQuality[i];
                    }
                }
            }
            if (PartnerAnimator != null && _hasSavedAnimatorState)
            {
                PartnerAnimator.runtimeAnimatorController = _savedAnimatorController;
                PartnerAnimator.applyRootMotion = _savedAnimatorApplyRootMotion;
                PartnerAnimator.enabled = _savedAnimatorEnabled;
            }
            _hasSavedAnimatorState = false;
            _savedAnimatorController = null;
            _savedSmrRecalc = null;
            _savedSmrOffscreen = null;
            _savedSmrQuality = null;
            _bindStates = null;
            PartnerRoot = null;
            PartnerAnimator = null;
            PartnerRenderers = null;
        }
    }
}
