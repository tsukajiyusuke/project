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
    public class KneelingStraddlePartnerSolver : IDisposable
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
        private Transform _hips, _spine, _chest, _upperChest, _neck, _head;
        private Vector3 _headGazeLocal = Vector3.forward;
        private Transform _lUL, _lLL, _lFoot, _lToes, _rUL, _rLL, _rFoot, _rToes;
        private float _thighLenL, _shinLenL, _thighLenR, _shinLenR;
        private Quaternion _invRestUL_L, _invRestLL_L, _invRestFootL, _invRestToesL;
        private Quaternion _invRestUL_R, _invRestLL_R, _invRestFootR, _invRestToesR;
        private Vector3 _lPalmInLocal, _rPalmInLocal, _lFingerLocal, _rFingerLocal, _lUlnarLocal, _rUlnarLocal;
        private float _lPalmHalfThick = 0.014f, _rPalmHalfThick = 0.014f;
        private float _lWristToPalmLen = 0.050f, _rWristToPalmLen = 0.050f;
        private bool _hasPartnerFingers;
        private readonly Dictionary<HumanBodyBones, Quaternion> _openHandBoneLocalRots = new Dictionary<HumanBodyBones, Quaternion>();
        private readonly Dictionary<HumanBodyBones, Vector3> _fingerLocalFlexAxis = new Dictionary<HumanBodyBones, Vector3>();
        private readonly Dictionary<HumanBodyBones, Vector3> _fingerLocalSpreadAxis = new Dictionary<HumanBodyBones, Vector3>();
        private readonly Dictionary<HumanBodyBones, Vector3[]> _bonePalmarSkinLocal = new Dictionary<HumanBodyBones, Vector3[]>();
        private readonly Dictionary<HumanBodyBones, Vector3[]> _boneTipPadSkinLocal = new Dictionary<HumanBodyBones, Vector3[]>();
        private readonly Dictionary<HumanBodyBones, Vector3[]> _boneAllSkinLocal = new Dictionary<HumanBodyBones, Vector3[]>();
        private readonly Dictionary<HumanBodyBones, Vector3[]> _boneTipAllSkinLocal = new Dictionary<HumanBodyBones, Vector3[]>();
        private Vector3[] _lPalmSkinLocal;
        private Vector3[] _rPalmSkinLocal;
        private Vector3[] _lBreastPalmSkinLocal;
        private Vector3[] _rBreastPalmSkinLocal;
        private List<int>[] _pelvisVertsPerSmr;
        private List<int>[] _kneeVertsPerSmr;
        private List<int>[] _footVertsPerSmr;
        private List<int>[] _handVertsPerSmr;
        private List<int>[] _lHandAllVertsPerSmr;
        private List<int>[] _rHandAllVertsPerSmr;
        private List<int>[] _lPalmOnlyVertsPerSmr;
        private List<int>[] _rPalmOnlyVertsPerSmr;
        private List<int>[,] _fingerVertsPerSmr; // [smrIdx, 0..4 Left Thm..Lit, 5..9 Right Thm..Lit]
        private List<int>[,] _phalanxVertsPerSmr; // [smrIdx, 0..29 matching s_AllFingerBones]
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
            if (_hips == null || _spine == null || _lUL == null || _lLL == null || _lFoot == null ||
                _rUL == null || _rLL == null || _rFoot == null)
                return false;

            _handler?.Dispose();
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
            if (_head != null)
            {
                Vector3 gLoc = _head.InverseTransformDirection(Vector3.forward);
                _headGazeLocal = gLoc.sqrMagnitude > 1e-5f ? gLoc.normalized : Vector3.forward;
            }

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
            _lHandAllVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _rHandAllVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _lPalmOnlyVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _rPalmOnlyVertsPerSmr = new List<int>[PartnerRenderers.Length];
            _fingerVertsPerSmr = new List<int>[PartnerRenderers.Length, 10];
            _phalanxVertsPerSmr = new List<int>[PartnerRenderers.Length, 30];
            Transform pLHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform pRHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            Transform pLThmP = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftThumbProximal);
            Transform pRThmP = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightThumbProximal);
            var lHandTree = pLHand != null ? new HashSet<Transform>(pLHand.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
            var rHandTree = pRHand != null ? new HashSet<Transform>(pRHand.GetComponentsInChildren<Transform>(true)) : new HashSet<Transform>();
            var fingerBoneToPhalanx = new Dictionary<Transform, int>(32);
            for (int fi = 0; fi < s_AllFingerBones.Length; fi++)
            {
                Transform ft = PartnerAnimator.GetBoneTransform(s_AllFingerBones[fi]);
                if (ft != null) fingerBoneToPhalanx[ft] = fi; // 0..29 (fg = fi / 3, ph = fi % 3)
            }
            for (int ri = 0; ri < PartnerRenderers.Length; ri++)
            {
                _pelvisVertsPerSmr[ri] = new List<int>();
                _kneeVertsPerSmr[ri] = new List<int>();
                _footVertsPerSmr[ri] = new List<int>();
                _handVertsPerSmr[ri] = new List<int>();
                _lHandAllVertsPerSmr[ri] = new List<int>();
                _rHandAllVertsPerSmr[ri] = new List<int>();
                _lPalmOnlyVertsPerSmr[ri] = new List<int>();
                _rPalmOnlyVertsPerSmr[ri] = new List<int>();
                for (int fg = 0; fg < 10; fg++) _fingerVertsPerSmr[ri, fg] = new List<int>();
                for (int ph = 0; ph < 30; ph++) _phalanxVertsPerSmr[ri, ph] = new List<int>();
                var s = PartnerRenderers[ri];
                if (s == null || s.sharedMesh == null) continue;
                var bones = s.bones;
                var pelSet = new HashSet<int>();
                var knSet = new HashSet<int>();
                var ftSet = new HashSet<int>();
                var hndSet = new HashSet<int>();
                var lHndSet = new HashSet<int>();
                var rHndSet = new HashSet<int>();
                var lPalmBaseSet = new HashSet<int>();
                var rPalmBaseSet = new HashSet<int>();
                var fPhByBi = new int[bones.Length];
                var lFootTree = new HashSet<Transform>(_lFoot.GetComponentsInChildren<Transform>(true));
                var rFootTree = new HashSet<Transform>(_rFoot.GetComponentsInChildren<Transform>(true));
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    fPhByBi[bi] = -1;
                    if (bones[bi] == null) continue;
                    if (bones[bi] == _hips || bones[bi] == _spine || bones[bi] == _lUL || bones[bi] == _rUL) pelSet.Add(bi);
                    if (bones[bi] == _lUL || bones[bi] == _rUL || bones[bi] == _lLL || bones[bi] == _rLL) knSet.Add(bi);
                    if (lFootTree.Contains(bones[bi]) || rFootTree.Contains(bones[bi])) ftSet.Add(bi);
                    if (lHandTree.Contains(bones[bi])) { hndSet.Add(bi); lHndSet.Add(bi); }
                    if (rHandTree.Contains(bones[bi])) { hndSet.Add(bi); rHndSet.Add(bi); }
                    if (bones[bi] == pLHand) lPalmBaseSet.Add(bi);
                    if (bones[bi] == pRHand) rPalmBaseSet.Add(bi);
                    if (fingerBoneToPhalanx.TryGetValue(bones[bi], out int fph)) fPhByBi[bi] = fph;
                }
                var bws = s.sharedMesh.boneWeights;
                var fgWeights = new float[10];
                var phWeights = new float[30];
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
                    float wLH = (lHndSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (lHndSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                (lHndSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (lHndSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wRH = (rHndSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (rHndSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                (rHndSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (rHndSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wHips >= 0.25f || wP >= 0.65f) _pelvisVertsPerSmr[ri].Add(vi);
                    if (wK >= 0.45f) _kneeVertsPerSmr[ri].Add(vi);
                    if (wF >= 0.45f) _footVertsPerSmr[ri].Add(vi);
                    if (wH >= 0.35f) _handVertsPerSmr[ri].Add(vi);
                    if (wLH >= 0.35f) _lHandAllVertsPerSmr[ri].Add(vi);
                    if (wRH >= 0.35f) _rHandAllVertsPerSmr[ri].Add(vi);
                    float wLPalm = (lPalmBaseSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (lPalmBaseSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                   (lPalmBaseSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (lPalmBaseSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wRPalm = (rPalmBaseSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (rPalmBaseSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                   (rPalmBaseSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (rPalmBaseSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (wLPalm >= 0.35f) _lPalmOnlyVertsPerSmr[ri].Add(vi);
                    if (wRPalm >= 0.35f) _rPalmOnlyVertsPerSmr[ri].Add(vi);

                    Array.Clear(fgWeights, 0, 10);
                    Array.Clear(phWeights, 0, 30);
                    if (bw.boneIndex0 >= 0 && bw.boneIndex0 < fPhByBi.Length && fPhByBi[bw.boneIndex0] >= 0) { int p = fPhByBi[bw.boneIndex0]; phWeights[p] += bw.weight0; fgWeights[p / 3] += bw.weight0; }
                    if (bw.boneIndex1 >= 0 && bw.boneIndex1 < fPhByBi.Length && fPhByBi[bw.boneIndex1] >= 0) { int p = fPhByBi[bw.boneIndex1]; phWeights[p] += bw.weight1; fgWeights[p / 3] += bw.weight1; }
                    if (bw.boneIndex2 >= 0 && bw.boneIndex2 < fPhByBi.Length && fPhByBi[bw.boneIndex2] >= 0) { int p = fPhByBi[bw.boneIndex2]; phWeights[p] += bw.weight2; fgWeights[p / 3] += bw.weight2; }
                    if (bw.boneIndex3 >= 0 && bw.boneIndex3 < fPhByBi.Length && fPhByBi[bw.boneIndex3] >= 0) { int p = fPhByBi[bw.boneIndex3]; phWeights[p] += bw.weight3; fgWeights[p / 3] += bw.weight3; }
                    for (int fg = 0; fg < 10; fg++)
                    {
                        if (fgWeights[fg] >= 0.20f) _fingerVertsPerSmr[ri, fg].Add(vi);
                    }
                    for (int ph = 0; ph < 30; ph++)
                    {
                        if (phWeights[ph] >= 0.20f) _phalanxVertsPerSmr[ri, ph].Add(vi);
                    }
                }
            }
            CalibratePartnerHandFrames();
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

        private Vector3 _plantedKneeL, _plantedKneeR;
        private Vector3 _plantedAnkleL, _plantedAnkleR;
        private Quaternion _plantedLLRotL, _plantedLLRotR;
        private Quaternion _plantedFootRotL, _plantedFootRotR;
        private Quaternion _plantedToesRotL, _plantedToesRotR;
        private Vector3 _midHipCenterW;
        private Vector3 _crotchPlus3HipsLocal;
        private Vector3 _plugBaseHipsLocal;
        private float _midKneeMinY, _midToeMinY;
        private bool _hasPlantedRef;

        public struct HipThrustConfig
        {
            public float HalfHipZMeters;         // Half-amplitude of hip-bone forward(-Z)/backward(+Z) arc around planted knees (m)
            public float PelvisThrustTiltDeg;    // Posterior pelvic tilt on forward thrust (deg) -> adds natural thrust stroke!
            public float SpineCounterLean;       // Spine counter-lean to keep shoulders steady over breasts
            public float ChestCounterLean;       // Chest counter-lean

            public static HipThrustConfig Default => new HipThrustConfig
            {
                HalfHipZMeters = 0.044f,
                PelvisThrustTiltDeg = -7.5f,
                SpineCounterLean = -0.11f,
                ChestCounterLean = -0.07f
            };
        }

        public void PlantReferenceFeetAndKneesFromCurrentPose(DiagnosticResult midDiag, Vector3 midPlugBaseWorld)
        {
            if (_lUL != null && _rUL != null && _lLL != null && _rLL != null && _lFoot != null && _rFoot != null && _hips != null)
            {
                _plantedKneeL = _lLL.position;
                _plantedKneeR = _rLL.position;
                _plantedAnkleL = _lFoot.position;
                _plantedAnkleR = _rFoot.position;
                _plantedLLRotL = _lLL.rotation;
                _plantedLLRotR = _rLL.rotation;
                _plantedFootRotL = _lFoot.rotation;
                _plantedFootRotR = _rFoot.rotation;
                if (_lToes != null) _plantedToesRotL = _lToes.rotation;
                if (_rToes != null) _plantedToesRotR = _rToes.rotation;
                _midHipCenterW = 0.5f * (_lUL.position + _rUL.position);
                _crotchPlus3HipsLocal = _hips.InverseTransformPoint(midDiag.CrotchPlus3World);
                _plugBaseHipsLocal = _hips.InverseTransformPoint(midPlugBaseWorld);
                _midKneeMinY = midDiag.KneeMinY;
                _midToeMinY = midDiag.ToeTipMinY;
                _hasPlantedRef = true;
            }
        }

        public DiagnosticResult SolveHipThrustStep(
            Vector3 midpointCrotchTargetW,
            Vector3 plugAxisW,
            Config baseCfg,
            HipThrustConfig thrustCfg,
            float thrustU,
            out Vector3 livePlugBaseWorld,
            out float maxKneeSlideMm,
            out float maxToeSlideMm)
        {
            float u = Mathf.Clamp(thrustU, -1f, 1f);
            if (!_hasPlantedRef)
            {
                var fb = SolveAndPlace(midpointCrotchTargetW, plugAxisW, baseCfg);
                livePlugBaseWorld = fb.CrotchPlus3World + new Vector3(0f, 0.030f, 0f);
                maxKneeSlideMm = 0f; maxToeSlideMm = 0f;
                return fb;
            }

            // 1) Apply pelvic posterior tilt & upper-spine counter-balance via HumanPose (exact v07 at u = 0!)
            int mc = HumanTrait.MuscleCount;
            float hScale = Mathf.Max(0.1f, PartnerAnimator.humanScale);
            float framePelvisPitch = baseCfg.PelvisForwardPitchDeg - u * thrustCfg.PelvisThrustTiltDeg;
            Quaternion bodyRot = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(framePelvisPitch, 0f, 0f);
            var hp = new HumanPose
            {
                bodyPosition = new Vector3(_midHipCenterW.x, _midHipCenterW.y + 0.08f, _midHipCenterW.z + 0.10f) / hScale,
                bodyRotation = bodyRot,
                muscles = new float[mc]
            };
            if (_mSpineFB >= 0) hp.muscles[_mSpineFB] = baseCfg.SpineForwardLean - u * thrustCfg.SpineCounterLean;
            if (_mChestFB >= 0) hp.muscles[_mChestFB] = baseCfg.ChestForwardLean - u * thrustCfg.ChestCounterLean;
            if (_mLShDU >= 0) hp.muscles[_mLShDU] = -0.10f;
            if (_mRShDU >= 0) hp.muscles[_mRShDU] = -0.10f;
            if (_mLArmDU >= 0) hp.muscles[_mLArmDU] = -0.72f;
            if (_mRArmDU >= 0) hp.muscles[_mRArmDU] = -0.72f;
            if (_mLArmFB >= 0) hp.muscles[_mLArmFB] = 0.72f;
            if (_mRArmFB >= 0) hp.muscles[_mRArmFB] = 0.72f;
            if (_mLForeSt >= 0) hp.muscles[_mLForeSt] = -0.05f;
            if (_mRForeSt >= 0) hp.muscles[_mRForeSt] = -0.05f;
            PartnerRoot.transform.position = Vector3.zero;
            PartnerRoot.transform.rotation = Quaternion.identity;
            _handler.SetHumanPose(ref hp);

            // 2) Solve EXACT rigid-thigh arc around 100% PLANTED knees (_plantedKneeL/R): ZERO knee/toe ice-skating!
            Vector3 curHipMid = 0.5f * (_lUL.position + _rUL.position);
            float halfHipX = 0.5f * Mathf.Abs(_lUL.position.x - _rUL.position.x);
            float dxL = Mathf.Abs(_plantedKneeL.x - (_midHipCenterW.x + halfHipX));
            float dxR = Mathf.Abs(_plantedKneeR.x - (_midHipCenterW.x - halfHipX));
            float dxAvg = 0.5f * (dxL + dxR);
            float kneeZAvg = 0.5f * (_plantedKneeL.z + _plantedKneeR.z);
            float kneeYAvg = 0.5f * (_plantedKneeL.y + _plantedKneeR.y);
            float avgL1 = 0.5f * (_thighLenL + _thighLenR);

            float desiredHipZ = _midHipCenterW.z - u * thrustCfg.HalfHipZMeters;
            float maxDz = Mathf.Sqrt(Mathf.Max(0.002f, avgL1 * avgL1 - dxAvg * dxAvg - 0.04f * 0.04f));
            float dzFromKnee = Mathf.Clamp(desiredHipZ - kneeZAvg, 0.02f, maxDz);
            float targetHipZ = kneeZAvg + dzFromKnee;
            float targetHipY = kneeYAvg + Mathf.Sqrt(Mathf.Max(0.002f, avgL1 * avgL1 - dxAvg * dxAvg - dzFromKnee * dzFromKnee));

            Vector3 hipShift = new Vector3(_midHipCenterW.x, targetHipY, targetHipZ) - curHipMid;
            PartnerRoot.transform.position += hipShift;

            // 3) Aim UpperLegs directly at the exact planted knees, and lock shins/feet/toes strictly planted on floor!
            void AimThighToPlantedKnee(Transform ul, Transform ll, Transform foot, Transform toes, Quaternion invRestUL, Vector3 plantedKnee, Quaternion plantedLLRot, Quaternion plantedFootRot, Quaternion plantedToesRot)
            {
                Vector3 uDown = (plantedKnee - ul.position).normalized;
                Vector3 partnerRight = Vector3.left;
                Vector3 uFwd = Vector3.Cross(uDown, partnerRight);
                if (uFwd.sqrMagnitude < 1e-5f) uFwd = Vector3.back;
                uFwd.Normalize();
                ul.rotation = Quaternion.LookRotation(uFwd, -uDown) * invRestUL;
                ll.rotation = plantedLLRot;
                foot.rotation = plantedFootRot;
                if (toes != null) toes.rotation = plantedToesRot;
            }
            AimThighToPlantedKnee(_lUL, _lLL, _lFoot, _lToes, _invRestUL_L, _plantedKneeL, _plantedLLRotL, _plantedFootRotL, _plantedToesRotL);
            AimThighToPlantedKnee(_rUL, _rLL, _rFoot, _rToes, _invRestUL_R, _plantedKneeR, _plantedLLRotR, _plantedFootRotR, _plantedToesRotR);

            Vector3 liveCrotchPlus3 = _hips.TransformPoint(_crotchPlus3HipsLocal);
            livePlugBaseWorld = liveCrotchPlus3 + new Vector3(0f, 0.030f, 0f);
            maxKneeSlideMm = Mathf.Max(Vector3.Distance(_lLL.position, _plantedKneeL), Vector3.Distance(_rLL.position, _plantedKneeR)) * 1000f;
            maxToeSlideMm = Mathf.Max(Vector3.Distance(_lFoot.position, _plantedAnkleL), Vector3.Distance(_rFoot.position, _plantedAnkleR)) * 1000f;

            return new DiagnosticResult
            {
                CrotchPlus3World = liveCrotchPlus3,
                ErrorVsPlugBaseMm = Vector3.zero,
                KneeMinY = _midKneeMinY,
                ToeTipMinY = _midToeMinY
            };
        }

        public float MeasureSpineToHeadChainLength()
        {
            if (_spine == null || _chest == null) return 0.39f;
            float len = Vector3.Distance(_spine.position, _chest.position);
            Transform prev = _chest;
            if (_upperChest != null) { len += Vector3.Distance(prev.position, _upperChest.position); prev = _upperChest; }
            if (_neck != null) { len += Vector3.Distance(prev.position, _neck.position); prev = _neck; }
            if (_head != null) { len += Vector3.Distance(prev.position, _head.position); }
            return len;
        }

        /// <summary>
        /// Gets the partner's live Head world position, rotation, and forward gaze direction
        /// (using the T-pose calibrated local gaze axis so FBX rig bone conventions are exact).
        /// </summary>
        public void GetPartnerHeadPoseWorld(out Vector3 headPosW, out Quaternion headRotW, out Vector3 headGazeW)
        {
            Transform h = _head != null ? _head : (_neck != null ? _neck : _chest);
            if (h == null)
            {
                headPosW = Vector3.zero;
                headRotW = Quaternion.identity;
                headGazeW = Vector3.back;
                return;
            }
            headPosW = h.position;
            headRotW = h.rotation;
            headGazeW = (_head != null ? _head.TransformDirection(_headGazeLocal) : h.forward).normalized;
        }

        /// <summary>
        /// Slouches the partner's upper back ("猫背") smoothly across Spine / Chest / UpperChest / Neck / Head
        /// (keeping Hips, pelvis, crotch plug, knees, and toes 100% unchanged) until the partner's gaze
        /// points gazeForwardFromFloorDeg degrees forward from straight down (-Y) toward Milltina (-Z).
        /// E.g., gazeForwardFromFloorDeg=30 deg -> 60 deg downward from horizontal, gazeDir=(0, -0.866, -0.500).
        /// </summary>
        public float ApplySlouchedBackForGazeAngle(
            float gazeForwardFromFloorDeg,
            out Vector3 headPosW,
            out Quaternion headRotW,
            out Vector3 headGazeW)
        {
            if (_spine == null || _chest == null)
            {
                GetPartnerHeadPoseWorld(out headPosW, out headRotW, out headGazeW);
                return 0f;
            }

            // Partner faces -Z -> positive rotation around Vector3.left (-1, 0, 0) flexes spine/head FORWARD (-Z) and DOWN (-Y)!
            Vector3 flexAxis = Vector3.left;
            float targetPitchDownDeg = 90f - Mathf.Clamp(gazeForwardFromFloorDeg, 5f, 85f);

            GetPartnerHeadPoseWorld(out _, out _, out Vector3 curGaze);
            float curPitchDownDeg = Mathf.Atan2(-curGaze.y, -curGaze.z) * Mathf.Rad2Deg;
            float deltaDeg = targetPitchDownDeg - curPitchDownDeg;

            // Distribute flexion into a genuine upper-back slouch ("猫背": lower spine stays upright so
            // Chest + UpperChest + Neck form a real curved arch with ~50mm reach slack for 0.0mm thrust head-lock!)
            if (_upperChest != null)
            {
                _chest.rotation = Quaternion.AngleAxis(deltaDeg * 0.42f, flexAxis) * _chest.rotation;
                _upperChest.rotation = Quaternion.AngleAxis(deltaDeg * 0.38f, flexAxis) * _upperChest.rotation;
                if (_neck != null) _neck.rotation = Quaternion.AngleAxis(deltaDeg * 0.15f, flexAxis) * _neck.rotation;
                if (_head != null) _head.rotation = Quaternion.AngleAxis(deltaDeg * 0.05f, flexAxis) * _head.rotation;
            }
            else
            {
                _spine.rotation = Quaternion.AngleAxis(deltaDeg * 0.12f, flexAxis) * _spine.rotation;
                _chest.rotation = Quaternion.AngleAxis(deltaDeg * 0.62f, flexAxis) * _chest.rotation;
                if (_neck != null) _neck.rotation = Quaternion.AngleAxis(deltaDeg * 0.20f, flexAxis) * _neck.rotation;
                if (_head != null) _head.rotation = Quaternion.AngleAxis(deltaDeg * 0.06f, flexAxis) * _head.rotation;
            }

            // Exact final pitch polish on Head so gaze matches targetPitchDownDeg to 0.01 deg
            GetPartnerHeadPoseWorld(out _, out _, out curGaze);
            float remDeg = targetPitchDownDeg - Mathf.Atan2(-curGaze.y, -curGaze.z) * Mathf.Rad2Deg;
            if (_head != null && Mathf.Abs(remDeg) > 1e-3f)
                _head.rotation = Quaternion.AngleAxis(remDeg, flexAxis) * _head.rotation;

            GetPartnerHeadPoseWorld(out headPosW, out headRotW, out headGazeW);
            return Mathf.Atan2(-headGazeW.z, -headGazeW.y) * Mathf.Rad2Deg;
        }

        /// <summary>
        /// Analytically solves the 2-DOF YZ spine chain (Spine + Chest/UpperChest) via damped Gauss-Newton
        /// so the partner's Head locks rigidly to targetHeadPosW &amp; targetHeadRotW (0.0mm / 0.0deg drift)
        /// across hip-thrust frames and across motions 0, 1, and 2 while keeping Hips &amp; legs untouched!
        /// </summary>
        public void SolveSpineLockHeadWorld(
            Vector3 targetHeadPosW,
            Quaternion targetHeadRotW,
            out float headPosErrMm,
            out float headRotErrDeg)
        {
            Transform headTf = _head != null ? _head : (_neck != null ? _neck : _chest);
            if (headTf == null || _spine == null || _chest == null)
            {
                headPosErrMm = 999f;
                headRotErrDeg = 180f;
                return;
            }

            Vector3 flexAxis = Vector3.left;
            Transform upperPivot = _upperChest != null ? _upperChest : _chest;

            for (int iter = 0; iter < 24; iter++)
            {
                Vector3 hPos = headTf.position;
                float ey = targetHeadPosW.y - hPos.y;
                float ez = targetHeadPosW.z - hPos.z;
                if (ey * ey + ez * ez < 1e-10f) break;

                // Analytical 2x2 Jacobian in YZ plane: d(hPos)/d(theta_rad) = Cross(flexAxis, hPos - pivotPos)
                Vector3 j0 = Vector3.Cross(flexAxis, hPos - _spine.position);
                Vector3 j1 = Vector3.Cross(flexAxis, hPos - _chest.position);
                if (_upperChest != null)
                    j1 = 0.45f * j1 + 0.35f * Vector3.Cross(flexAxis, hPos - _upperChest.position)
                       + (_neck != null ? 0.20f * Vector3.Cross(flexAxis, hPos - _neck.position) : Vector3.zero);
                else if (_neck != null)
                    j1 = 0.75f * j1 + 0.25f * Vector3.Cross(flexAxis, hPos - _neck.position);

                float a00 = j0.y * j0.y + j0.z * j0.z + 2e-5f;
                float a01 = j0.y * j1.y + j0.z * j1.z;
                float a11 = j1.y * j1.y + j1.z * j1.z + 2e-5f;
                float b0 = j0.y * ey + j0.z * ez;
                float b1 = j1.y * ey + j1.z * ez;

                float det = a00 * a11 - a01 * a01;
                if (Mathf.Abs(det) < 1e-12f) break;

                float d0Deg = Mathf.Clamp(((a11 * b0 - a01 * b1) / det) * Mathf.Rad2Deg, -14f, 14f);
                float d1Deg = Mathf.Clamp(((-a01 * b0 + a00 * b1) / det) * Mathf.Rad2Deg, -14f, 14f);

                _spine.rotation = Quaternion.AngleAxis(d0Deg, flexAxis) * _spine.rotation;
                if (_upperChest != null)
                {
                    _chest.rotation = Quaternion.AngleAxis(d1Deg * 0.45f, flexAxis) * _chest.rotation;
                    _upperChest.rotation = Quaternion.AngleAxis(d1Deg * 0.35f, flexAxis) * _upperChest.rotation;
                    if (_neck != null) _neck.rotation = Quaternion.AngleAxis(d1Deg * 0.20f, flexAxis) * _neck.rotation;
                }
                else
                {
                    _chest.rotation = Quaternion.AngleAxis(d1Deg * (_neck != null ? 0.75f : 1.0f), flexAxis) * _chest.rotation;
                    if (_neck != null) _neck.rotation = Quaternion.AngleAxis(d1Deg * 0.25f, flexAxis) * _neck.rotation;
                }
            }

            // Smoothly absorb 35% of residual head orientation change into Neck, re-polish head pos, then lock Head rotation
            if (_neck != null && _head != null)
            {
                Quaternion curH = _head.rotation;
                Quaternion diff = targetHeadRotW * Quaternion.Inverse(curH);
                diff.ToAngleAxis(out float angDeg, out Vector3 ax);
                if (angDeg > 180f) angDeg -= 360f;
                if (Mathf.Abs(angDeg) > 0.05f && ax.sqrMagnitude > 1e-5f)
                {
                    _neck.rotation = Quaternion.AngleAxis(angDeg * 0.35f, ax.normalized) * _neck.rotation;
                    // Quick 4-iter re-polish so neck rotation causes 0.0mm head position shift
                    for (int iter = 0; iter < 4; iter++)
                    {
                        Vector3 hPos = _head.position;
                        float ey = targetHeadPosW.y - hPos.y;
                        float ez = targetHeadPosW.z - hPos.z;
                        if (ey * ey + ez * ez < 1e-10f) break;
                        Vector3 j0 = Vector3.Cross(flexAxis, hPos - _spine.position);
                        Vector3 j1 = Vector3.Cross(flexAxis, hPos - upperPivot.position);
                        float a00 = j0.y * j0.y + j0.z * j0.z + 2e-5f;
                        float a01 = j0.y * j1.y + j0.z * j1.z;
                        float a11 = j1.y * j1.y + j1.z * j1.z + 2e-5f;
                        float b0 = j0.y * ey + j0.z * ez;
                        float b1 = j1.y * ey + j1.z * ez;
                        float det = a00 * a11 - a01 * a01;
                        if (Mathf.Abs(det) < 1e-12f) break;
                        float d0Deg = Mathf.Clamp(((a11 * b0 - a01 * b1) / det) * Mathf.Rad2Deg, -8f, 8f);
                        float d1Deg = Mathf.Clamp(((-a01 * b0 + a00 * b1) / det) * Mathf.Rad2Deg, -8f, 8f);
                        _spine.rotation = Quaternion.AngleAxis(d0Deg, flexAxis) * _spine.rotation;
                        upperPivot.rotation = Quaternion.AngleAxis(d1Deg, flexAxis) * upperPivot.rotation;
                    }
                }
            }

            headTf.rotation = targetHeadRotW;
            headPosErrMm = Vector3.Distance(headTf.position, targetHeadPosW) * 1000f;
            headRotErrDeg = Quaternion.Angle(headTf.rotation, targetHeadRotW);
        }

        private static float DistSegToSeg(Vector3 p1, Vector3 q1, Vector3 p2, Vector3 q2)
        {
            Vector3 d1 = q1 - p1;
            Vector3 d2 = q2 - p2;
            Vector3 r = p1 - p2;
            float a = Vector3.Dot(d1, d1);
            float e = Vector3.Dot(d2, d2);
            float f = Vector3.Dot(d2, r);
            float s, t;
            if (a <= 1e-8f && e <= 1e-8f) return Vector3.Distance(p1, p2);
            if (a <= 1e-8f) { s = 0f; t = Mathf.Clamp01(f / e); }
            else
            {
                float c = Vector3.Dot(d1, r);
                if (e <= 1e-8f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                else
                {
                    float b = Vector3.Dot(d1, d2);
                    float denom = a * e - b * b;
                    s = denom != 0f ? Mathf.Clamp01((b * f - c * e) / denom) : 0f;
                    t = (b * s + f) / e;
                    if (t < 0f) { t = 0f; s = Mathf.Clamp01(-c / a); }
                    else if (t > 1f) { t = 1f; s = Mathf.Clamp01((b - c) / a); }
                }
            }
            Vector3 c1 = p1 + d1 * s;
            Vector3 c2 = p2 + d2 * t;
            return Vector3.Distance(c1, c2);
        }

        private float EvaluateArmOwnLegClearanceMeters(bool isLeft, Vector3 S, Vector3 E, Vector3 W)
        {
            Transform ul = isLeft ? _lUL : _rUL;
            Transform ll = isLeft ? _lLL : _rLL;
            Transform ft = isLeft ? _lFoot : _rFoot;
            float minClr = 999f;
            if (ul != null && ll != null)
            {
                // Tapered thigh: upper thigh ~0.095m, knee ~0.075m; check upper & lower thigh halves separately
                Vector3 thighMid = 0.5f * (ul.position + ll.position);
                float dUA_Th1 = DistSegToSeg(S, E, ul.position, thighMid) - (0.050f + 0.095f);
                float dUA_Th2 = DistSegToSeg(S, E, thighMid, ll.position) - (0.050f + 0.078f);
                float dLA_Th1 = DistSegToSeg(E, W, ul.position, thighMid) - (0.044f + 0.095f);
                float dLA_Th2 = DistSegToSeg(E, W, thighMid, ll.position) - (0.044f + 0.078f);
                minClr = Mathf.Min(minClr, Mathf.Min(Mathf.Min(dUA_Th1, dUA_Th2), Mathf.Min(dLA_Th1, dLA_Th2)));
            }
            if (ll != null && ft != null)
            {
                float dUA_Sh = DistSegToSeg(S, E, ll.position, ft.position) - (0.050f + 0.062f);
                float dLA_Sh = DistSegToSeg(E, W, ll.position, ft.position) - (0.044f + 0.062f);
                minClr = Mathf.Min(minClr, Mathf.Min(dUA_Sh, dLA_Sh));
            }
            return minClr;
        }

        private Vector3 SolveElbowClearOfOwnLegs(
            bool isLeft, float sideSign, Vector3 S, Vector3 W, float l1, float l2, Vector3 prefPole)
        {
            Vector3 toW = W - S;
            float d = Mathf.Clamp(toW.magnitude, Mathf.Abs(l1 - l2) + 0.015f, (l1 + l2) * 0.992f);
            Vector3 u = toW.sqrMagnitude > 1e-8f ? toW.normalized : Vector3.down;
            float cosA = Mathf.Clamp((l1 * l1 + d * d - l2 * l2) / (2f * l1 * d), -1f, 1f);
            float sinA = Mathf.Sqrt(Mathf.Max(0f, 1f - cosA * cosA));

            Vector3 v0 = Vector3.ProjectOnPlane(prefPole.sqrMagnitude > 1e-6f ? prefPole.normalized : Vector3.up, u);
            if (v0.sqrMagnitude < 1e-5f) v0 = Vector3.ProjectOnPlane(new Vector3(sideSign, 0.5f, -0.3f), u);
            if (v0.sqrMagnitude < 1e-5f) v0 = Vector3.up;
            v0.Normalize();
            Vector3 v1 = Vector3.Cross(u, v0).normalized;

            Vector3 E0 = S + u * (l1 * cosA) + v0 * (l1 * sinA);
            float clr0 = EvaluateArmOwnLegClearanceMeters(isLeft, S, E0, W);
            const float targetClr = 0.030f; // >= +30mm capsule clearance guarantees zero skin penetration
            float minOutX = S.x * sideSign + 0.02f;
            if (clr0 >= targetClr && (E0.x * sideSign) >= minOutX)
                return E0;

            // Continuous minimum-deviation swivel solver: walks outward symmetrically from 0 deg in 1-deg steps
            // (with 0.1-deg binary refinement at the exact feasibility boundary) so swivel angle transitions
            // smoothly from 0 deg -> 0.2 deg -> 1 deg -> ... with ZERO discontinuous 12..15 deg elbow jumps!
            Vector3 EvalElbowAtDeg(float deg)
            {
                float rad = deg * Mathf.Deg2Rad;
                Vector3 v = (Mathf.Cos(rad) * v0 + Mathf.Sin(rad) * v1).normalized;
                return S + u * (l1 * cosA) + v * (l1 * sinA);
            }

            bool IsFeasible(float deg, out Vector3 E, out float clr)
            {
                E = EvalElbowAtDeg(deg);
                clr = EvaluateArmOwnLegClearanceMeters(isLeft, S, E, W);
                return clr >= targetClr && (E.x * sideSign) >= minOutX;
            }

            // Expand outward from 0 deg in small 1-deg increments to find the strictly closest feasible swivel angle
            for (int step = 1; step <= 120; step++)
            {
                float dPlus = step;
                float dMinus = -step;
                bool okPlus = IsFeasible(dPlus, out Vector3 ePlus, out float cPlus);
                bool okMinus = IsFeasible(dMinus, out Vector3 eMinus, out float cMinus);
                if (okPlus || okMinus)
                {
                    float chosenSign;
                    if (okPlus && okMinus)
                    {
                        // Prefer whichever direction opens the armpit more cleanly
                        chosenSign = (ePlus.x * sideSign >= eMinus.x * sideSign) ? 1f : -1f;
                    }
                    else
                    {
                        chosenSign = okPlus ? 1f : -1f;
                    }

                    // Binary-refine between (step - 1) and step to 0.1-deg precision for C1 frame-to-frame smoothness
                    float lo = (step - 1) * chosenSign;
                    float hi = step * chosenSign;
                    Vector3 bestE = okPlus && chosenSign > 0f ? ePlus : eMinus;
                    for (int it = 0; it < 4; it++)
                    {
                        float mid = 0.5f * (lo + hi);
                        if (IsFeasible(mid, out Vector3 eMid, out _))
                        {
                            bestE = eMid;
                            hi = mid;
                        }
                        else
                        {
                            lo = mid;
                        }
                    }
                    return bestE;
                }
            }

            // Fallback if no angle reaches full targetClr: pick highest clearance with gentle deviation tie-breaker
            Vector3 fallbackE = E0;
            float bestScore = float.NegativeInfinity;
            for (int deg = -180; deg <= 180; deg += 2)
            {
                Vector3 E = EvalElbowAtDeg(deg);
                float clr = EvaluateArmOwnLegClearanceMeters(isLeft, S, E, W);
                float inwardPen = (E.x * sideSign < minOutX) ? (E.x * sideSign - minOutX) * 4.0f : 0f;
                float score = clr + inwardPen - Mathf.Abs(deg) * 0.0001f;
                if (score > bestScore)
                {
                    bestScore = score;
                    fallbackE = E;
                }
            }
            return fallbackE;
        }

        /// <summary>
        /// Measures real baked-mesh minimum 3D clearance (mm) between Partner's arms/hands and Partner's own legs (thighs/shins/feet).
        /// Negative value means penetration into own leg skin.
        /// </summary>
        public float MeasureArmVsOwnLegSkinClearanceMm(out float capsuleClearMm, out Vector3 leftElbowW, out Vector3 leftHandW)
        {
            capsuleClearMm = 999f;
            leftElbowW = Vector3.zero;
            leftHandW = Vector3.zero;
            if (PartnerAnimator == null) return 999f;

            Transform lUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform lLA = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform lH  = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform rLA = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform rH  = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            if (lLA != null) leftElbowW = lLA.position;
            if (lH != null) leftHandW = lH.position;

            if (lUA != null && lLA != null && lH != null)
                capsuleClearMm = Mathf.Min(capsuleClearMm, EvaluateArmOwnLegClearanceMeters(true, lUA.position, lLA.position, lH.position) * 1000f);
            if (rUA != null && rLA != null && rH != null)
                capsuleClearMm = Mathf.Min(capsuleClearMm, EvaluateArmOwnLegClearanceMeters(false, rUA.position, rLA.position, rH.position) * 1000f);

            // Real skin mesh check: signed radial distance of arm/forearm/hand vertices outside own-side leg bone capsules
            // plus nearest arm-vertex to leg-vertex distance.
            if (PartnerRenderers == null || PartnerRenderers.Length == 0) return capsuleClearMm;

            var lArmSet = new HashSet<Transform>();
            var rArmSet = new HashSet<Transform>();
            var lLegSet = new HashSet<Transform>();
            var rLegSet = new HashSet<Transform>();
            if (lUA != null) foreach (var t in lUA.GetComponentsInChildren<Transform>(true)) lArmSet.Add(t);
            if (rUA != null) foreach (var t in rUA.GetComponentsInChildren<Transform>(true)) rArmSet.Add(t);
            if (_lUL != null) foreach (var t in _lUL.GetComponentsInChildren<Transform>(true)) lLegSet.Add(t);
            if (_rUL != null) foreach (var t in _rUL.GetComponentsInChildren<Transform>(true)) rLegSet.Add(t);

            var lArmPts = new List<Vector3>(512);
            var rArmPts = new List<Vector3>(512);
            var lLegPts = new List<Vector3>(512);
            var rLegPts = new List<Vector3>(512);
            var tmpBake = new Mesh();
            try
            {
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || s.sharedMesh == null) continue;
                    var bones = s.bones;
                    var bws = s.sharedMesh.boneWeights;
                    s.BakeMesh(tmpBake, true);
                    var vv = tmpBake.vertices;
                    var l2w = s.transform.localToWorldMatrix;
                    var bType = new int[bones.Length]; // 1=LArm, 2=RArm, 3=LLeg, 4=RLeg
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        var bt = bones[bi];
                        if (bt == null) continue;
                        if (lArmSet.Contains(bt)) bType[bi] = 1;
                        else if (rArmSet.Contains(bt)) bType[bi] = 2;
                        else if (lLegSet.Contains(bt)) bType[bi] = 3;
                        else if (rLegSet.Contains(bt)) bType[bi] = 4;
                    }
                    int stride = Mathf.Max(1, vv.Length / 2500);
                    for (int vi = 0; vi < vv.Length && vi < bws.Length; vi += stride)
                    {
                        var bw = bws[vi];
                        int dom = bw.boneIndex0; float w = bw.weight0;
                        if (bw.weight1 > w) { dom = bw.boneIndex1; w = bw.weight1; }
                        if (bw.weight2 > w) { dom = bw.boneIndex2; w = bw.weight2; }
                        if (bw.weight3 > w) { dom = bw.boneIndex3; w = bw.weight3; }
                        if (dom < 0 || dom >= bType.Length || w < 0.5f) continue;
                        int tp = bType[dom];
                        if (tp == 0) continue;
                        Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                        if (tp == 1) lArmPts.Add(wp);
                        else if (tp == 2) rArmPts.Add(wp);
                        else if (tp == 3) lLegPts.Add(wp);
                        else if (tp == 4) rLegPts.Add(wp);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }

            float EvalSideSignedClearMm(List<Vector3> armPts, List<Vector3> legPts, Transform ul, Transform ll, Transform ft)
            {
                if (armPts.Count == 0 || legPts.Count == 0 || ul == null || ll == null) return 999f;
                float minSignedM = 999f;
                for (int i = 0; i < armPts.Count; i++)
                {
                    Vector3 ap = armPts[i];
                    float dBoneTh = DistPointToSeg(ap, ul.position, ll.position);
                    float dBoneSh = ft != null ? DistPointToSeg(ap, ll.position, ft.position) : 999f;
                    float bestD2 = float.MaxValue;
                    Vector3 nearLP = Vector3.zero;
                    for (int j = 0; j < legPts.Count; j++)
                    {
                        float d2 = (ap - legPts[j]).sqrMagnitude;
                        if (d2 < bestD2) { bestD2 = d2; nearLP = legPts[j]; }
                    }
                    float dist = Mathf.Sqrt(bestD2);
                    float lpBoneTh = DistPointToSeg(nearLP, ul.position, ll.position);
                    float lpBoneSh = ft != null ? DistPointToSeg(nearLP, ll.position, ft.position) : 999f;
                    bool useThigh = lpBoneTh <= lpBoneSh;
                    bool inside = useThigh ? (dBoneTh < lpBoneTh - 0.002f) : (dBoneSh < lpBoneSh - 0.002f);
                    float signed = inside ? -dist : dist;
                    if (signed < minSignedM) minSignedM = signed;
                }
                return minSignedM * 1000f;
            }

            float lMm = EvalSideSignedClearMm(lArmPts, lLegPts, _lUL, _lLL, _lFoot);
            float rMm = EvalSideSignedClearMm(rArmPts, rLegPts, _rUL, _rLL, _rFoot);
            return Mathf.Min(lMm, rMm);
        }

        /// <summary>
        /// Poses both Partner arms, palms, and all 10 fingers to firmly grip Partner's OWN waist/hips ("自分の腰を掴む")
        /// using real baked waist skin vertices for flush contact and zero penetration into torso or thighs.
        /// </summary>
        public void PoseArmsGrabOwnWaistWorld(
            out float palmWaistGapMm,
            out float fingerMaxGapMm,
            out float elbowAngleDeg)
        {
            palmWaistGapMm = 0f;
            fingerMaxGapMm = 0f;
            elbowAngleDeg = 0f;
            if (PartnerAnimator == null || _hips == null || _spine == null || _chest == null) return;

            Transform pLUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform pRUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            bool leftIsPosX = (pLUA != null && pRUA != null) ? (pLUA.position.x > pRUA.position.x) : true;

            // 1) Collect Partner's live baked torso/waist skin vertices (Hips/Spine/Chest, excluding arms & legs)
            var waistVertsList = new List<Vector3>(1024);
            var exclBones = new HashSet<Transform>();
            if (pLUA != null) foreach (var t in pLUA.GetComponentsInChildren<Transform>(true)) exclBones.Add(t);
            if (pRUA != null) foreach (var t in pRUA.GetComponentsInChildren<Transform>(true)) exclBones.Add(t);
            if (_lUL != null) foreach (var t in _lUL.GetComponentsInChildren<Transform>(true)) exclBones.Add(t);
            if (_rUL != null) foreach (var t in _rUL.GetComponentsInChildren<Transform>(true)) exclBones.Add(t);

            float waistY = Mathf.Lerp(_hips.position.y, _spine.position.y, 0.90f) + 0.025f;
            var tmpBake = new Mesh();
            try
            {
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || s.sharedMesh == null) continue;
                    var bones = s.bones;
                    var bws = s.sharedMesh.boneWeights;
                    var exclSet = new HashSet<int>();
                    for (int bi = 0; bi < bones.Length; bi++)
                        if (bones[bi] != null && exclBones.Contains(bones[bi])) exclSet.Add(bi);

                    s.BakeMesh(tmpBake, true);
                    var vv = tmpBake.vertices;
                    var l2w = s.transform.localToWorldMatrix;
                    for (int vi = 0; vi < vv.Length && vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float wEx = (exclSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f)
                                  + (exclSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f)
                                  + (exclSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f)
                                  + (exclSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                        if (wEx >= 0.35f) continue;
                        Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                        if (wp.y >= _hips.position.y - 0.02f && wp.y <= _chest.position.y + 0.08f)
                            waistVertsList.Add(wp);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }

            if (waistVertsList.Count < 20)
            {
                PoseArmsBesideTorsoWorld(out _, out _, out elbowAngleDeg);
                return;
            }
            Vector3[] waistVerts = waistVertsList.ToArray();
            Vector3 waistCenter = new Vector3(_spine.position.x, waistY, Mathf.Lerp(_hips.position.z, _spine.position.z, 0.70f));

            // Keep hands safely above straddling thighs
            void SolveWaistGrabSide(bool isLeft, float sideSign, out float pGapMm, out float fMaxMm, out float elbDeg)
            {
                pGapMm = 0f; fMaxMm = 0f; elbDeg = 0f;
                Transform upperArm = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                Transform lowerArm = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                Transform hand     = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand     : HumanBodyBones.RightHand);
                Transform idxP     = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                Transform midP     = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                Transform litP     = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                if (upperArm == null || lowerArm == null || hand == null) return;

                Vector3 S = upperArm.position;
                float l1 = Vector3.Distance(upperArm.position, lowerArm.position);
                float l2 = Vector3.Distance(lowerArm.position, hand.position);
                if (l1 < 1e-4f || l2 < 1e-4f) return;

                Vector3 palmLocal = isLeft ? _lPalmInLocal : _rPalmInLocal;
                Vector3 fingerLocal = isLeft ? _lFingerLocal : _rFingerLocal;
                Vector3 ulnarLocal = isLeft ? _lUlnarLocal : _rUlnarLocal;
                float wristToPalmLen = isLeft ? _lWristToPalmLen : _rWristToPalmLen;
                float palmHalfThick = isLeft ? _lPalmHalfThick : _rPalmHalfThick;
                Vector3[] palmSkinLocal = isLeft ? _lPalmSkinLocal : _rPalmSkinLocal;
                float handToMidPLen = midP != null ? Vector3.Distance(hand.position, midP.position) : (wristToPalmLen / 0.55f);

                // Ensure waist grab height clears partner's own thigh top cleanly
                Transform ul = isLeft ? _lUL : _rUL;
                Transform ll = isLeft ? _lLL : _rLL;
                float localWaistY = waistY;
                if (ul != null && ll != null)
                {
                    float approxSideX = sideSign * 0.16f;
                    float denom = ll.position.x - ul.position.x;
                    float tTh = Mathf.Abs(denom) > 1e-4f ? Mathf.Clamp01((approxSideX - ul.position.x) / denom) : 0.25f;
                    Vector3 thPt = Vector3.Lerp(ul.position, ll.position, tTh);
                    localWaistY = Mathf.Max(localWaistY, thPt.y + 0.155f);
                }
                Vector3 sideAnchor = new Vector3(waistCenter.x, localWaistY, waistCenter.z);

                // Sample the outer-front flank of Partner's own waist ("腰の側面〜前脇")
                Vector3 flankRay = new Vector3(sideSign * 0.94f, 0.04f, -0.32f).normalized;
                SampleBreastSurfaceAlongRay(sideAnchor, flankRay, waistVerts, out Vector3 flankSkinPt, out Vector3 flankOutNrm);
                // Keep surface normal clean horizontal-outward on the waist cylinder
                Vector3 cupOutNrm = new Vector3(flankOutNrm.x, Mathf.Clamp(flankOutNrm.y, -0.18f, 0.22f), flankOutNrm.z).normalized;
                Vector3 targetPalmIn = -cupOutNrm;

                // Fingers wrap forward-inward-slightly-down around the front side of Partner's own waist
                Vector3 rawFng = new Vector3(-sideSign * 0.32f, -0.28f, -0.90f).normalized;
                Vector3 targetFng = Vector3.ProjectOnPlane(rawFng, targetPalmIn);
                if (targetFng.sqrMagnitude < 1e-5f) targetFng = Vector3.ProjectOnPlane(Vector3.back, targetPalmIn);
                targetFng.Normalize();

                Quaternion origUA = upperArm.rotation;
                Quaternion origLA = lowerArm.rotation;
                Quaternion origHnd = hand.rotation;
                float palmNormalShiftM = 0.001f;

                for (int seatPass = 0; seatPass < 4; seatPass++)
                {
                    upperArm.rotation = origUA;
                    lowerArm.rotation = origLA;
                    hand.rotation = origHnd;

                    Vector3 anchorMidP = flankSkinPt + cupOutNrm * (0.0105f + palmNormalShiftM);
                    Vector3 palmBoneTgt = anchorMidP - targetFng * (handToMidPLen - wristToPalmLen);
                    Vector3 targetW = palmBoneTgt - targetFng * wristToPalmLen;

                    Vector3 toW = targetW - S;
                    float rawDist = toW.magnitude;
                    float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.97f);
                    Vector3 u = rawDist > 1e-5f ? (toW / rawDist) : Vector3.down;
                    Vector3 W = S + u * d;

                    // Natural hands-on-waist elbow: flared outward & slightly back, clear of own thighs
                    Vector3 prefPole = new Vector3(sideSign * 0.95f, 0.05f, 0.40f).normalized;
                    Vector3 E = SolveElbowClearOfOwnLegs(isLeft, sideSign, S, W, l1, l2, prefPole);

                    Vector3 curU = (lowerArm.position - upperArm.position).normalized;
                    upperArm.rotation = Quaternion.FromToRotation(curU, (E - S).normalized) * upperArm.rotation;

                    Vector3 curL = (hand.position - lowerArm.position).normalized;
                    Vector3 fDir = (W - E).normalized;
                    lowerArm.rotation = Quaternion.FromToRotation(curL, fDir) * lowerArm.rotation;
                    elbDeg = Vector3.Angle(upperArm.position - lowerArm.position, hand.position - lowerArm.position);

                    Vector3 curPalmProj = Vector3.ProjectOnPlane(hand.TransformDirection(palmLocal).normalized, fDir);
                    Vector3 tgtPalmProj = Vector3.ProjectOnPlane(targetPalmIn, fDir);
                    if (curPalmProj.sqrMagnitude > 1e-4f && tgtPalmProj.sqrMagnitude > 1e-4f)
                    {
                        float rollDeg = Vector3.SignedAngle(curPalmProj.normalized, tgtPalmProj.normalized, fDir);
                        lowerArm.rotation = Quaternion.AngleAxis(rollDeg * 0.60f, fDir) * lowerArm.rotation;
                    }

                    Vector3 curF = hand.TransformDirection(fingerLocal).normalized;
                    Vector3 curP = hand.TransformDirection(palmLocal).normalized;
                    Vector3 curS = Vector3.Cross(curP, curF).normalized;
                    curP = Vector3.Cross(curF, curS).normalized;
                    Quaternion qCur = Quaternion.LookRotation(curF, curP);
                    Quaternion qTgt = Quaternion.LookRotation(targetFng, targetPalmIn);
                    Quaternion baseHandRot = qTgt * Quaternion.Inverse(qCur) * hand.rotation;
                    hand.rotation = baseHandRot;
                    ResetPartnerSideFingersToOpen(isLeft);

                    // Fine roll fit so Index & Little knuckles sit evenly along the curved waist flank
                    if (idxP != null && midP != null && litP != null)
                    {
                        Vector3 rollAxisW = hand.TransformDirection(fingerLocal).normalized;
                        float bestRoll = 0f, bestRollCost = float.MaxValue;
                        const float kPad = 0.0105f;
                        for (int ri = 0; ri <= 40; ri++)
                        {
                            float rDeg = Mathf.Lerp(-26f, 26f, ri / 40f);
                            hand.rotation = Quaternion.AngleAxis(rDeg, rollAxisW) * baseHandRot;
                            float sdIdx = EvalSignedDistToBreastMesh(idxP.position, sideAnchor, waistVerts) - kPad;
                            float sdLit = EvalSignedDistToBreastMesh(litP.position, sideAnchor, waistVerts) - kPad;
                            float sdMid = EvalSignedDistToBreastMesh(midP.position, sideAnchor, waistVerts) - kPad;
                            float pen = (sdIdx < -0.0015f ? (-0.0015f - sdIdx) * 6f : 0f)
                                      + (sdLit < -0.0015f ? (-0.0015f - sdLit) * 6f : 0f)
                                      + (sdMid < -0.0015f ? (-0.0015f - sdMid) * 6f : 0f);
                            float cost = Mathf.Abs(sdIdx - sdLit) + Mathf.Abs(sdMid) * 0.35f + pen;
                            if (cost < bestRollCost) { bestRollCost = cost; bestRoll = rDeg; }
                        }
                        Quaternion rolledHandRot = Quaternion.AngleAxis(bestRoll, rollAxisW) * baseHandRot;
                        hand.rotation = rolledHandRot;

                        // Pitch optimization so BOTH palm heel AND all 4 knuckles sit flush against the waist flank!
                        Vector3 pitchAxisW = hand.TransformDirection(ulnarLocal).normalized;
                        if (Vector3.Dot(Quaternion.AngleAxis(10f, pitchAxisW) * hand.TransformDirection(fingerLocal), hand.TransformDirection(palmLocal)) < 0f)
                            pitchAxisW = -pitchAxisW;
                        float bestPitch = 0f, bestPitchCost = float.MaxValue;
                        for (int pi = 0; pi <= 32; pi++)
                        {
                            float pDeg = Mathf.Lerp(-20f, 20f, pi / 32f);
                            hand.rotation = Quaternion.AngleAxis(pDeg, pitchAxisW) * rolledHandRot;
                            float sdIdx = EvalSignedDistToBreastMesh(idxP.position, sideAnchor, waistVerts) - kPad;
                            float sdMid = EvalSignedDistToBreastMesh(midP.position, sideAnchor, waistVerts) - kPad;
                            float sdLit = EvalSignedDistToBreastMesh(litP.position, sideAnchor, waistVerts) - kPad;
                            float minKn = Mathf.Min(sdIdx, Mathf.Min(sdMid, sdLit));
                            float avgKn = (sdIdx + sdMid + sdLit) / 3f;
                            float pen = minKn < -0.0015f ? (-0.0015f - minKn) * 10f : 0f;
                            float palmTerm = 0f;
                            if (palmSkinLocal != null && palmSkinLocal.Length > 0)
                            {
                                EvalRealSkinMinMean(hand, palmSkinLocal, sideAnchor, waistVerts, out float pMinP, out float pMeanP);
                                if (pMinP < -0.0045f) pen += (-0.0045f - pMinP) * 10f;
                                palmTerm = Mathf.Abs(pMeanP) * 1.4f;
                            }
                            float cost = Mathf.Abs(avgKn) + palmTerm + pen + Mathf.Abs(pDeg) * 0.00008f;
                            if (cost < bestPitchCost) { bestPitchCost = cost; bestPitch = pDeg; }
                        }
                        hand.rotation = Quaternion.AngleAxis(bestPitch, pitchAxisW) * rolledHandRot;
                    }

                    if (seatPass < 3 && palmSkinLocal != null && palmSkinLocal.Length > 0)
                    {
                        EvalRealSkinMinMean(hand, palmSkinLocal, sideAnchor, waistVerts, out float pMin0, out float pMean0);
                        float desiredShift = -pMean0 * 0.85f;
                        if (pMin0 + desiredShift < -0.0045f) desiredShift = (-0.0045f - pMin0) * 0.85f;
                        palmNormalShiftM = Mathf.Clamp(palmNormalShiftM + desiredShift, -0.028f, 0.025f);
                    }
                }

                // Conform all 4 fingers & thumb flush around Partner's own waist skin!
                Vector3 farDummyPlugA = new Vector3(0f, -10f, 0f);
                Vector3 farDummyPlugB = new Vector3(0f, -10.2f, 0f);
                if (_hasPartnerFingers)
                {
                    Vector3 handPalmOut = -hand.TransformDirection(palmLocal).normalized;
                    float splaySign = +1f;
                    if (idxP != null && litP != null)
                    {
                        Vector3 fRef = (idxP.position - hand.position).normalized;
                        Vector3 toLit = (litP.position - idxP.position).normalized;
                        splaySign = Vector3.Dot(Quaternion.AngleAxis(10f, handPalmOut) * fRef, toLit) < 0f ? -1f : +1f;
                    }
                    float gIdx = ConformAnatomicalFingerToBreast(
                        isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal,
                        isLeft ? HumanBodyBones.LeftIndexIntermediate : HumanBodyBones.RightIndexIntermediate,
                        isLeft ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal,
                        handPalmOut, -1.8f * splaySign, sideAnchor, waistVerts, 0.0095f,
                        farDummyPlugA, farDummyPlugB, 0.01f, 0.0f, out _, out _);
                    float gMid = ConformAnatomicalFingerToBreast(
                        isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal,
                        isLeft ? HumanBodyBones.LeftMiddleIntermediate : HumanBodyBones.RightMiddleIntermediate,
                        isLeft ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal,
                        handPalmOut, -0.2f * splaySign, sideAnchor, waistVerts, 0.0095f,
                        farDummyPlugA, farDummyPlugB, 0.01f, 0.0f, out _, out _);
                    float gRng = ConformAnatomicalFingerToBreast(
                        isLeft ? HumanBodyBones.LeftRingProximal : HumanBodyBones.RightRingProximal,
                        isLeft ? HumanBodyBones.LeftRingIntermediate : HumanBodyBones.RightRingIntermediate,
                        isLeft ? HumanBodyBones.LeftRingDistal : HumanBodyBones.RightRingDistal,
                        handPalmOut, +1.4f * splaySign, sideAnchor, waistVerts, 0.0095f,
                        farDummyPlugA, farDummyPlugB, 0.01f, 0.0f, out _, out _);
                    float gLit = ConformAnatomicalFingerToBreast(
                        isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal,
                        isLeft ? HumanBodyBones.LeftLittleIntermediate : HumanBodyBones.RightLittleIntermediate,
                        isLeft ? HumanBodyBones.LeftLittleDistal : HumanBodyBones.RightLittleDistal,
                        handPalmOut, +2.8f * splaySign, sideAnchor, waistVerts, 0.0086f,
                        farDummyPlugA, farDummyPlugB, 0.01f, 0.0f, out _, out _);
                    float gThm = ConformAnatomicalThumbToBreast(
                        isLeft, sideAnchor, waistVerts, 0.0105f,
                        farDummyPlugA, farDummyPlugB, 0.01f, 0.0f, out _, out _);
                    fMaxMm = Mathf.Max(Mathf.Max(Mathf.Max(gIdx, gMid), Mathf.Max(gRng, gLit)), gThm);
                }

                if (palmSkinLocal != null && palmSkinLocal.Length > 0)
                {
                    EvalRealSkinMinMean(hand, palmSkinLocal, sideAnchor, waistVerts, out _, out float pMeanF);
                    pGapMm = pMeanF * 1000f;
                }
                else
                {
                    Vector3 lp = hand.position + hand.TransformDirection(fingerLocal).normalized * wristToPalmLen + hand.TransformDirection(palmLocal).normalized * palmHalfThick;
                    pGapMm = EvalSignedDistToBreastMesh(lp, sideAnchor, waistVerts) * 1000f;
                }
            }

            SolveWaistGrabSide(true, leftIsPosX ? +1f : -1f, out float pL, out float fL, out float eL);
            SolveWaistGrabSide(false, leftIsPosX ? -1f : +1f, out float pR, out float fR, out float eR);
            palmWaistGapMm = 0.5f * (pL + pR);
            fingerMaxGapMm = Mathf.Max(fL, fR);
            elbowAngleDeg = 0.5f * (eL + eR);
        }

        /// <summary>
        /// Poses both Partner arms so hands rest naturally DIRECTLY BESIDE Partner's torso ("胴体の真横")
        /// after upper-back slouching, with zero penetration into torso or own straddling legs.
        /// </summary>
        public void PoseArmsBesideTorsoWorld(
            out float handRelTorsoZMm,
            out float handSideXMm,
            out float elbowAngleDeg)
        {
            handRelTorsoZMm = 0f;
            handSideXMm = 0f;
            elbowAngleDeg = 0f;
            if (PartnerAnimator == null || _spine == null || _chest == null) return;

            Transform pLUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform pRUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            bool leftIsPosX = (pLUA != null && pRUA != null) ? (pLUA.position.x > pRUA.position.x) : true;

            // Mid-torso Z anchor directly at the flank of the partner's torso (between Spine and Chest)
            Vector3 torsoMid = Vector3.Lerp(_spine.position, _chest.position, 0.35f);

            void SolveBesideSide(bool isLeft, float sideSign, out float relZ, out float sideX, out float elbDeg)
            {
                relZ = 0f; sideX = 0f; elbDeg = 0f;
                Transform upperArm = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                Transform lowerArm = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                Transform hand     = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand     : HumanBodyBones.RightHand);
                if (upperArm == null || lowerArm == null || hand == null) return;

                Vector3 S = upperArm.position;
                float l1 = Vector3.Distance(upperArm.position, lowerArm.position);
                float l2 = Vector3.Distance(lowerArm.position, hand.position);
                if (l1 < 1e-4f || l2 < 1e-4f) return;

                // Target hand directly beside partner's mid-torso ("胴体の真横"):
                //   X: just outside torso/ribcage width (clears ribcage skin cleanly)
                //   Z: aligned with mid-torso Z ("胴体の真横")
                //   Y: mid-torso / lower-rib height (~0.33-0.36m), comfortably above partner's own straddling thigh!
                float targetX = sideSign * Mathf.Max(Mathf.Abs(S.x) + 0.085f, 0.260f);
                float targetZ = torsoMid.z;

                // Compute thigh centerline height at targetX so hand & fingers sit clearly ABOVE thigh skin
                Transform ul = isLeft ? _lUL : _rUL;
                Transform ll = isLeft ? _lLL : _rLL;
                float thighSafeY = 0.32f;
                if (ul != null && ll != null)
                {
                    float denom = ll.position.x - ul.position.x;
                    float tTh = Mathf.Abs(denom) > 1e-4f ? Mathf.Clamp01((targetX - ul.position.x) / denom) : 0.55f;
                    Vector3 thPt = Vector3.Lerp(ul.position, ll.position, tTh);
                    thighSafeY = thPt.y + 0.215f; // thigh skin (~0.095m) + hand/fingers (~0.085m) + clear margin (~0.035m)
                }

                float targetY = Mathf.Max(Mathf.Lerp(_spine.position.y, _chest.position.y, 0.45f), thighSafeY - 0.025f);
                Vector3 targetW = new Vector3(targetX, targetY, targetZ);

                // Ensure natural comfortable elbow bend without shifting Z away from torso side
                Vector3 toW = targetW - S;
                float minNaturalDist = (l1 + l2) * 0.58f;
                if (toW.magnitude < minNaturalDist)
                {
                    float curDy = targetW.y - S.y;
                    float curDz = targetW.z - S.z;
                    float needX2 = minNaturalDist * minNaturalDist - curDy * curDy - curDz * curDz;
                    if (needX2 > 0f)
                    {
                        float neededAbsDx = Mathf.Min(Mathf.Sqrt(needX2), 0.14f);
                        targetW.x = S.x + sideSign * Mathf.Max(Mathf.Abs(targetW.x - S.x), neededAbsDx);
                    }
                }

                toW = targetW - S;
                float rawDist = toW.magnitude;
                float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.025f, (l1 + l2) * 0.96f);
                Vector3 u = rawDist > 1e-5f ? (toW / rawDist) : Vector3.down;
                Vector3 W = S + u * d;

                // Elbow pole outward & relaxed so shoulders slope smoothly down while keeping hands well above thighs
                Vector3 prefPole = new Vector3(sideSign * 0.95f, -0.30f, 0.15f).normalized;
                Vector3 E = SolveElbowClearOfOwnLegs(isLeft, sideSign, S, W, l1, l2, prefPole);

                Vector3 curU = (lowerArm.position - upperArm.position).normalized;
                upperArm.rotation = Quaternion.FromToRotation(curU, (E - S).normalized) * upperArm.rotation;

                Vector3 curL = (hand.position - lowerArm.position).normalized;
                Vector3 fDir = (W - E).normalized;
                lowerArm.rotation = Quaternion.FromToRotation(curL, fDir) * lowerArm.rotation;
                elbDeg = Vector3.Angle(upperArm.position - lowerArm.position, hand.position - lowerArm.position);

                // Orient hand naturally beside torso: palm facing inward toward torso (-sideSign X), fingers pointing forward horizontally
                Vector3 palmLocal = isLeft ? _lPalmInLocal : _rPalmInLocal;
                Vector3 fingerLocal = isLeft ? _lFingerLocal : _rFingerLocal;
                Vector3 targetPalmIn = new Vector3(-sideSign * 0.96f, -0.15f, 0.0f).normalized;
                Vector3 targetFng = Vector3.ProjectOnPlane(new Vector3(-sideSign * 0.05f, -0.10f, -0.99f), targetPalmIn);
                if (targetFng.sqrMagnitude < 1e-5f) targetFng = Vector3.ProjectOnPlane(fDir, targetPalmIn);
                targetFng.Normalize();

                Vector3 curPalmProj = Vector3.ProjectOnPlane(hand.TransformDirection(palmLocal).normalized, fDir);
                Vector3 tgtPalmProj = Vector3.ProjectOnPlane(targetPalmIn, fDir);
                if (curPalmProj.sqrMagnitude > 1e-4f && tgtPalmProj.sqrMagnitude > 1e-4f)
                {
                    float rollDeg = Vector3.SignedAngle(curPalmProj.normalized, tgtPalmProj.normalized, fDir);
                    lowerArm.rotation = Quaternion.AngleAxis(rollDeg * 0.60f, fDir) * lowerArm.rotation;
                }

                Vector3 curF = hand.TransformDirection(fingerLocal).normalized;
                Vector3 curP = hand.TransformDirection(palmLocal).normalized;
                Vector3 curS = Vector3.Cross(curP, curF).normalized;
                curP = Vector3.Cross(curF, curS).normalized;
                Quaternion qCur = Quaternion.LookRotation(curF, curP);
                Quaternion qTgt = Quaternion.LookRotation(targetFng, targetPalmIn);
                hand.rotation = qTgt * Quaternion.Inverse(qCur) * hand.rotation;

                // Relaxed natural slight finger curl
                ResetPartnerSideFingersToOpen(isLeft);
                HumanBodyBones[] flexBones = isLeft
                    ? new[] {
                        HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftLittleProximal,
                        HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftLittleIntermediate }
                    : new[] {
                        HumanBodyBones.RightIndexProximal, HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightRingProximal, HumanBodyBones.RightLittleProximal,
                        HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightLittleIntermediate };
                Vector3 handPalmW = hand.TransformDirection(palmLocal).normalized;
                for (int fi = 0; fi < flexBones.Length; fi++)
                {
                    Transform ft = PartnerAnimator.GetBoneTransform(flexBones[fi]);
                    if (ft == null) continue;
                    Vector3 fAxis = ft.childCount > 0 ? (ft.GetChild(0).position - ft.position).normalized : hand.TransformDirection(fingerLocal).normalized;
                    Vector3 curlAx = Vector3.Cross(fAxis, handPalmW);
                    if (curlAx.sqrMagnitude > 1e-5f)
                    {
                        curlAx.Normalize();
                        float deg = fi < 4 ? 16f : 14f;
                        ft.rotation = Quaternion.AngleAxis(deg, curlAx) * ft.rotation;
                    }
                }

                relZ = (hand.position.z - torsoMid.z) * 1000f;
                sideX = Mathf.Abs(hand.position.x) * 1000f;
            }

            SolveBesideSide(true, leftIsPosX ? +1f : -1f, out float rzL, out float sxL, out float eL);
            SolveBesideSide(false, leftIsPosX ? -1f : +1f, out float rzR, out float sxR, out float eR);
            handRelTorsoZMm = 0.5f * (rzL + rzR);
            handSideXMm = 0.5f * (sxL + sxR);
            elbowAngleDeg = 0.5f * (eL + eR);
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

        // =====================================================================
        // Partner Breast-Grab Pose Solver & Milltina Overhead Palms-Up Solver
        // =====================================================================

        public struct BreastGrabConfig
        {
            public float PalmDirOut;             // Outward component from breast center toward palm grab spot
            public float PalmDirUp;              // Upward (+Y) component from breast center toward palm grab spot
            public float PalmDirBack;            // Partner-facing (+Z) component from breast center toward palm grab spot
            public float PalmClearanceMeters;    // Extra skin-to-skin offset (0 = flush contact)
            public float FingerHalfThickMeters;  // Partner finger bone-to-skin half thickness
            public float ThumbHalfThickMeters;   // Partner thumb bone-to-skin half thickness
            public float FingerSplayDeg;         // Gentle fan splay across 4 fingers
            public float FingerDirInwardBias;    // Inward bias of finger drape toward upper-inner chest
            public float FingerDirDownBias;      // Downward (-Y) bias of finger drape so wrist enters from upper-outer (clears own thighs!)
            public float PlugClearanceMeters;    // Minimum clearance of thumbs/fingers from GPZ plug capsule
            public float ElbowOutBias;           // Natural elbow pole outward bias
            public float ElbowUpBias;            // Natural elbow pole upward bias
            public float ElbowBackBias;          // Natural elbow pole backward bias
            public float ClavicleForwardAssist;  // Gentle clavicle protraction toward target breast (0..0.6)

            public static BreastGrabConfig Default => new BreastGrabConfig
            {
                PalmDirOut = 0.90f,
                PalmDirUp = 0.28f,
                PalmDirBack = 0.14f,
                PalmClearanceMeters = 0.0000f,
                FingerHalfThickMeters = 0.0095f,
                ThumbHalfThickMeters = 0.0105f,
                FingerSplayDeg = 2.5f,
                FingerDirInwardBias = 0.34f,
                FingerDirDownBias = 0.04f,
                PlugClearanceMeters = 0.006f,
                ElbowOutBias = 1.00f,
                ElbowUpBias = 0.55f,
                ElbowBackBias = -0.55f,
                ClavicleForwardAssist = 0.00f
            };
        }

        public struct BreastGrabDiag
        {
            public bool HasPartnerFingers;
            public float LeftReachRatio;
            public float RightReachRatio;
            public float LeftElbowDeg;
            public float RightElbowDeg;
            public float LeftWristBendDeg;
            public float RightWristBendDeg;
            public float LeftPalmGapMm;
            public float RightPalmGapMm;
            public float LeftFingerMinGapMm;
            public float LeftFingerMaxGapMm;
            public float RightFingerMinGapMm;
            public float RightFingerMaxGapMm;
            public float LeftThumbGapMm;
            public float RightThumbGapMm;
            public float LeftThumbMinSignedMm;
            public float RightThumbMinSignedMm;
            public float LeftFingerMinSignedMm;
            public float RightFingerMinSignedMm;
            public float LeftPalmMinSignedMm;
            public float RightPalmMinSignedMm;
            public float MinThumbPlugClearMm;
            public float PartnerPalmHalfThickMm;
            public float LeftPalmAlignDot;
            public float RightPalmAlignDot;
            public float LeftPalmRollDeg;
            public float RightPalmRollDeg;
            public string LeftFingerSummary;
            public string RightFingerSummary;
            public Vector3 LeftShoulderWorld;
            public Vector3 LeftElbowWorld;
            public Vector3 LeftHandWorld;
            public Vector3 LeftPalmWorld;
            public Vector3 RightPalmWorld;
            public Vector3 LeftBreastCenterWorld;
            public Vector3 RightBreastCenterWorld;
        }

        public struct OverheadArmConfig
        {
            public float HandOutX;                  // Lateral distance of hands from head center X (m)
            public float HandZOffsetFromHead;       // Z offset relative to Head bone (negative = ABOVE head in -Z!)
            public float HandTargetY;               // Initial hand bone height above floor (m)
            public float TargetElbowDeg;            // Desired anatomical elbow bend angle (deg, ~85 = natural bent overhead)
            public float ElbowOutBias;              // Outward elbow pole bias so elbows clear head/hair
            public float ElbowFloorBias;            // Downward/floor-resting elbow pole bias
            public float ClavicleOverheadLiftDeg;   // Natural scapular/clavicle lift toward -Z (deg)
            public float MinFloorClearanceMeters;   // Minimum arm/hand skin Y above floor y=0 (m)
            public float FingerRelaxCurl;           // 0..1 relaxed finger curl (0.55 = soft natural relaxed curve)

            public static OverheadArmConfig Default => new OverheadArmConfig
            {
                HandOutX = 0.130f,
                HandZOffsetFromHead = -0.175f,
                HandTargetY = 0.042f,
                TargetElbowDeg = 85.0f,
                ElbowOutBias = 0.95f,
                ElbowFloorBias = -0.15f,
                ClavicleOverheadLiftDeg = 20.0f,
                MinFloorClearanceMeters = 0.006f,
                FingerRelaxCurl = 0.55f
            };
        }

        public struct OverheadArmDiag
        {
            public Vector3 HeadWorld;
            public Vector3 LeftShoulderWorld;
            public Vector3 RightShoulderWorld;
            public Vector3 LeftElbowWorld;
            public Vector3 RightElbowWorld;
            public Vector3 LeftHandWorld;
            public Vector3 RightHandWorld;
            public float LeftPalmUpDot;
            public float RightPalmUpDot;
            public float LeftElbowDeg;
            public float RightElbowDeg;
            public float LeftWristBendDeg;
            public float RightWristBendDeg;
            public float LeftReachRatio;
            public float RightReachRatio;
            public float ArmTwistMuscle;
            public float ForearmStretchMuscle;
            public float ForearmTwistMuscle;
            public float ArmHandMinY;
            public float MinHandToHeadDistMm;
        }

        private static readonly HumanBodyBones[] s_AllFingerBones = new[]
        {
            HumanBodyBones.LeftThumbProximal, HumanBodyBones.LeftThumbIntermediate, HumanBodyBones.LeftThumbDistal,
            HumanBodyBones.LeftIndexProximal, HumanBodyBones.LeftIndexIntermediate, HumanBodyBones.LeftIndexDistal,
            HumanBodyBones.LeftMiddleProximal, HumanBodyBones.LeftMiddleIntermediate, HumanBodyBones.LeftMiddleDistal,
            HumanBodyBones.LeftRingProximal, HumanBodyBones.LeftRingIntermediate, HumanBodyBones.LeftRingDistal,
            HumanBodyBones.LeftLittleProximal, HumanBodyBones.LeftLittleIntermediate, HumanBodyBones.LeftLittleDistal,
            HumanBodyBones.RightThumbProximal, HumanBodyBones.RightThumbIntermediate, HumanBodyBones.RightThumbDistal,
            HumanBodyBones.RightIndexProximal, HumanBodyBones.RightIndexIntermediate, HumanBodyBones.RightIndexDistal,
            HumanBodyBones.RightMiddleProximal, HumanBodyBones.RightMiddleIntermediate, HumanBodyBones.RightMiddleDistal,
            HumanBodyBones.RightRingProximal, HumanBodyBones.RightRingIntermediate, HumanBodyBones.RightRingDistal,
            HumanBodyBones.RightLittleProximal, HumanBodyBones.RightLittleIntermediate, HumanBodyBones.RightLittleDistal
        };

        private static bool IsFingerMuscleName(string mn)
        {
            if (string.IsNullOrEmpty(mn)) return false;
            if (!mn.StartsWith("Left ", StringComparison.Ordinal) && !mn.StartsWith("Right ", StringComparison.Ordinal))
                return false;
            return mn.Contains("Thumb") || mn.Contains("Index") || mn.Contains("Middle") || mn.Contains("Ring") || mn.Contains("Little");
        }

        private void CalibratePartnerHandFrames()
        {
            _openHandBoneLocalRots.Clear();
            _fingerLocalFlexAxis.Clear();
            _fingerLocalSpreadAxis.Clear();
            _bonePalmarSkinLocal.Clear();
            _boneTipPadSkinLocal.Clear();
            _boneAllSkinLocal.Clear();
            _boneTipAllSkinLocal.Clear();

            // Save current muscles=0 HumanPose so we leave Partner in the exact same state at the end of Initialize()
            var savedHp = new HumanPose();
            _handler.GetHumanPose(ref savedHp);

            string[] mNames = HumanTrait.MuscleName;
            int mc = HumanTrait.MuscleCount;

            // 1) Set a TRUE ANATOMICAL STRAIGHT OPEN HAND pose (NOT backward-hyperextended +0.95!
            //    MCP 1 Stretched = +0.65 is dead-straight; PIP/DIP = +0.90 are straight;
            //    Thumb 1 Stretched = +0.30, Spread = +0.20 gives a natural relaxed open thumb — NOT hitchhiker-back!)
            var openHp = new HumanPose { bodyPosition = savedHp.bodyPosition, bodyRotation = savedHp.bodyRotation, muscles = new float[mc] };
            Array.Copy(savedHp.muscles, openHp.muscles, Mathf.Min(mc, savedHp.muscles.Length));
            for (int i = 0; i < mc; i++)
            {
                string mn = mNames[i];
                if (!IsFingerMuscleName(mn)) continue;
                if (mn.Contains("Thumb"))
                {
                    if (mn.Contains("Spread")) openHp.muscles[i] = 0.20f;
                    else if (mn.Contains("1 Stretched")) openHp.muscles[i] = 0.30f;
                    else if (mn.Contains("2 Stretched")) openHp.muscles[i] = 0.75f;
                    else openHp.muscles[i] = 0.85f;
                }
                else
                {
                    if (mn.Contains("Spread")) openHp.muscles[i] = 0.0f;
                    else if (mn.Contains("1 Stretched")) openHp.muscles[i] = 0.65f;
                    else openHp.muscles[i] = 0.90f;
                }
            }
            _handler.SetHumanPose(ref openHp);

            foreach (var b in s_AllFingerBones)
            {
                Transform t = PartnerAnimator.GetBoneTransform(b);
                if (t != null) _openHandBoneLocalRots[b] = t.localRotation;
            }
            _hasPartnerFingers =
                PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftIndexProximal) != null &&
                PartnerAnimator.GetBoneTransform(HumanBodyBones.RightIndexProximal) != null &&
                PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftMiddleProximal) != null &&
                PartnerAnimator.GetBoneTransform(HumanBodyBones.RightMiddleProximal) != null;

            // Calibrate palm frame & thickness while hand is flat open (zero curled-finger interference!)
            CalibrateSinglePartnerHand(true, out _lPalmInLocal, out _lFingerLocal, out _lUlnarLocal, out _lWristToPalmLen, out _lPalmHalfThick);
            CalibrateSinglePartnerHand(false, out _rPalmInLocal, out _rFingerLocal, out _rUlnarLocal, out _rWristToPalmLen, out _rPalmHalfThick);

            // Collect ACTUAL palmar skin vertices & fingertip pad ("指尖球") vertices for all 30 finger/thumb bones!
            CollectPartnerPhalanxPalmarSkinSamples();

            // 2) Measure EXACT anatomical 1-DOF flexion hinge axis for every single finger & thumb phalanx
            //    directly from Unity's Humanoid Avatar muscle definition (open -> flexed=-0.55)!
            var flexHp = new HumanPose { bodyPosition = savedHp.bodyPosition, bodyRotation = savedHp.bodyRotation, muscles = new float[mc] };
            Array.Copy(openHp.muscles, flexHp.muscles, mc);
            for (int i = 0; i < mc; i++)
            {
                string mn = mNames[i];
                if (!IsFingerMuscleName(mn)) continue;
                if (!mn.Contains("Spread"))
                    flexHp.muscles[i] = -0.55f;
            }
            _handler.SetHumanPose(ref flexHp);

            foreach (var b in s_AllFingerBones)
            {
                Transform t = PartnerAnimator.GetBoneTransform(b);
                if (t == null || !_openHandBoneLocalRots.TryGetValue(b, out Quaternion qOpen)) continue;
                Quaternion qDelta = Quaternion.Inverse(qOpen) * t.localRotation;
                qDelta.ToAngleAxis(out float ang, out Vector3 ax);
                if (ang > 180f) { ang = 360f - ang; ax = -ax; }
                if (ang > 2f && ax.sqrMagnitude > 1e-5f)
                    _fingerLocalFlexAxis[b] = ax.normalized;
            }

            // 3) Measure EXACT anatomical spread (splay) axis for proximal finger & thumb bones (Spread -> +0.85)
            var spreadHp = new HumanPose { bodyPosition = savedHp.bodyPosition, bodyRotation = savedHp.bodyRotation, muscles = new float[mc] };
            Array.Copy(openHp.muscles, spreadHp.muscles, mc);
            for (int i = 0; i < mc; i++)
            {
                string mn = mNames[i];
                if (!IsFingerMuscleName(mn)) continue;
                if (mn.Contains("Spread"))
                    spreadHp.muscles[i] = mn.Contains("Thumb") ? 0.90f : 0.65f;
            }
            _handler.SetHumanPose(ref spreadHp);

            foreach (var b in s_AllFingerBones)
            {
                Transform t = PartnerAnimator.GetBoneTransform(b);
                if (t == null || !_openHandBoneLocalRots.TryGetValue(b, out Quaternion qOpen)) continue;
                Quaternion qDelta = Quaternion.Inverse(qOpen) * t.localRotation;
                qDelta.ToAngleAxis(out float ang, out Vector3 ax);
                if (ang > 180f) { ang = 360f - ang; ax = -ax; }
                if (ang > 1.5f && ax.sqrMagnitude > 1e-5f)
                    _fingerLocalSpreadAxis[b] = ax.normalized;
            }

            // Restore original pose so Initialize() stays 100% bit-identical for all callers
            _handler.SetHumanPose(ref savedHp);
        }

        /// <summary>
        /// Precollects actual palmar (breast-facing underside) skin vertices AND distal fingertip-pad ("指尖球")
        /// skin vertices in each phalanx bone's local space so finger/thumb conforming achieves 0.0mm true skin contact.
        /// </summary>
        private void CollectPartnerPhalanxPalmarSkinSamples()
        {
            Transform lHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            if (lHand == null && rHand == null) return;

            Vector3 lPalmInW = lHand != null ? lHand.TransformDirection(_lPalmInLocal).normalized : Vector3.down;
            Vector3 rPalmInW = rHand != null ? rHand.TransformDirection(_rPalmInLocal).normalized : Vector3.down;

            var boneByTransform = new Dictionary<Transform, HumanBodyBones>();
            var boneForwardW = new Dictionary<HumanBodyBones, Vector3>();
            var bonePalmarDirW = new Dictionary<HumanBodyBones, Vector3>();

            for (int i = 0; i < s_AllFingerBones.Length; i++)
            {
                var b = s_AllFingerBones[i];
                Transform t = PartnerAnimator.GetBoneTransform(b);
                if (t == null) continue;
                boneByTransform[t] = b;
                bool isLeft = i < 15;
                Vector3 palmInW = isLeft ? lPalmInW : rPalmInW;
                Vector3 fwdW;
                if (t.childCount > 0 && (t.GetChild(0).position - t.position).sqrMagnitude > 1e-6f)
                    fwdW = (t.GetChild(0).position - t.position).normalized;
                else if (t.parent != null && (t.position - t.parent.position).sqrMagnitude > 1e-6f)
                    fwdW = (t.position - t.parent.position).normalized;
                else
                    fwdW = isLeft && lHand != null ? lHand.TransformDirection(_lFingerLocal).normalized : Vector3.forward;
                boneForwardW[b] = fwdW;
                Vector3 palPerp = Vector3.ProjectOnPlane(palmInW, fwdW);
                bonePalmarDirW[b] = palPerp.sqrMagnitude > 1e-4f ? palPerp.normalized : palmInW;
            }

            var rawPerBone = new Dictionary<HumanBodyBones, List<(Vector3 lp, float fwdProj, float palProj)>>();
            var rawAllPerBone = new Dictionary<HumanBodyBones, List<(Vector3 lp, float fwdProj)>>();
            foreach (var b in s_AllFingerBones)
            {
                rawPerBone[b] = new List<(Vector3, float, float)>();
                rawAllPerBone[b] = new List<(Vector3, float)>();
            }
            var lPalmRaw = new List<(Vector3 lp, float f, float p)>(64);
            var rPalmRaw = new List<(Vector3 lp, float f, float p)>(64);
            Vector3 lFngW = lHand != null ? lHand.TransformDirection(_lFingerLocal).normalized : Vector3.forward;
            Vector3 rFngW = rHand != null ? rHand.TransformDirection(_rFingerLocal).normalized : Vector3.forward;

            var tmpBake = new Mesh();
            try
            {
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || s.sharedMesh == null) continue;
                    var bones = s.bones;
                    var boneIdxToEnum = new Dictionary<int, (HumanBodyBones en, Transform tr)>();
                    int lHandBi = -1, rHandBi = -1;
                    for (int bi = 0; bi < bones.Length; bi++)
                    {
                        if (bones[bi] == null) continue;
                        if (bones[bi] == lHand) lHandBi = bi;
                        if (bones[bi] == rHand) rHandBi = bi;
                        if (boneByTransform.TryGetValue(bones[bi], out HumanBodyBones en))
                            boneIdxToEnum[bi] = (en, bones[bi]);
                    }
                    if (boneIdxToEnum.Count == 0 && lHandBi < 0 && rHandBi < 0) continue;

                    s.BakeMesh(tmpBake, true);
                    var vv = tmpBake.vertices;
                    var l2w = s.transform.localToWorldMatrix;
                    var bws = s.sharedMesh.boneWeights;
                    for (int vi = 0; vi < vv.Length && vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        int domBi = bw.boneIndex0;
                        float domW = bw.weight0;
                        if (bw.weight1 > domW) { domBi = bw.boneIndex1; domW = bw.weight1; }
                        if (bw.weight2 > domW) { domBi = bw.boneIndex2; domW = bw.weight2; }
                        if (bw.weight3 > domW) { domBi = bw.boneIndex3; domW = bw.weight3; }
                        if (domW < 0.45f) continue;

                        Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                        if (domBi == lHandBi && lHand != null)
                        {
                            Vector3 rel = wp - lHand.position;
                            float fp = Vector3.Dot(rel, lFngW);
                            float pp = Vector3.Dot(rel, lPalmInW);
                            if (fp >= -0.010f && pp > 0.0010f) lPalmRaw.Add((lHand.InverseTransformPoint(wp), fp, pp));
                        }
                        else if (domBi == rHandBi && rHand != null)
                        {
                            Vector3 rel = wp - rHand.position;
                            float fp = Vector3.Dot(rel, rFngW);
                            float pp = Vector3.Dot(rel, rPalmInW);
                            if (fp >= -0.010f && pp > 0.0010f) rPalmRaw.Add((rHand.InverseTransformPoint(wp), fp, pp));
                        }
                        else if (boneIdxToEnum.TryGetValue(domBi, out var info))
                        {
                            Vector3 rel = wp - info.tr.position;
                            float fwdP = Vector3.Dot(rel, boneForwardW[info.en]);
                            float palP = Vector3.Dot(rel, bonePalmarDirW[info.en]);
                            Vector3 lp = info.tr.InverseTransformPoint(wp);
                            rawAllPerBone[info.en].Add((lp, fwdP));
                            if (palP > 0.0005f)
                            {
                                rawPerBone[info.en].Add((lp, fwdP, palP));
                            }
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }

            Vector3[] SelectPalmSamples(List<(Vector3 lp, float f, float p)> raw)
            {
                if (raw.Count == 0) return Array.Empty<Vector3>();
                float maxP = 0f;
                for (int i = 0; i < raw.Count; i++) if (raw[i].f >= 0.015f && raw[i].p > 0.004f && raw[i].p > maxP) maxP = raw[i].p;
                var filt = new List<(Vector3 lp, float f, float p)>();
                for (int i = 0; i < raw.Count; i++) if (raw[i].f >= 0.015f && raw[i].p > 0.004f && raw[i].p >= maxP * 0.55f) filt.Add(raw[i]);
                filt.Sort((a, b) => a.f.CompareTo(b.f)); // exact original 18-sample distribution for waist grab m0/m1
                var outL = new List<Vector3>(18);
                int step = Mathf.Max(1, filt.Count / 18);
                for (int i = 0; i < filt.Count && outL.Count < 18; i += step) outL.Add(filt[i].lp);
                return outL.ToArray();
            }
            Vector3[] SelectBreastPalmSamples(List<(Vector3 lp, float f, float p)> raw)
            {
                if (raw.Count == 0) return Array.Empty<Vector3>();
                float maxP = 0f;
                for (int i = 0; i < raw.Count; i++) if (raw[i].p > maxP) maxP = raw[i].p;
                var filt = new List<(Vector3 lp, float f, float p)>();
                for (int i = 0; i < raw.Count; i++) if (raw[i].p >= maxP * 0.22f) filt.Add(raw[i]);
                filt.Sort((a, b) => a.f.CompareTo(b.f)); // full coverage from carpal heel (fp=-10mm) through thenar/hypothenar to MCP ridge!
                var outL = new List<Vector3>(48);
                int step = Mathf.Max(1, filt.Count / 48);
                for (int i = 0; i < filt.Count && outL.Count < 48; i += step) outL.Add(filt[i].lp);
                return outL.ToArray();
            }
            _lPalmSkinLocal = SelectPalmSamples(lPalmRaw);
            _rPalmSkinLocal = SelectPalmSamples(rPalmRaw);
            _lBreastPalmSkinLocal = SelectBreastPalmSamples(lPalmRaw);
            _rBreastPalmSkinLocal = SelectBreastPalmSamples(rPalmRaw);

            foreach (var kv in rawPerBone)
            {
                var list = kv.Value;
                if (list.Count == 0) continue;
                float minF = float.MaxValue, maxF = float.MinValue, maxP = 0f;
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].fwdProj < minF) minF = list[i].fwdProj;
                    if (list[i].fwdProj > maxF) maxF = list[i].fwdProj;
                    if (list[i].palProj > maxP) maxP = list[i].palProj;
                }
                // Select top palmar ridge vertices (palProj >= 55% of maxP) sampled evenly along bone length
                var palmar = new List<Vector3>(16);
                var tipPad = new List<Vector3>(12);
                float tipCutF = Mathf.Lerp(minF, maxF, 0.68f); // True distal fingertip pad ("指尖球", distal 32% of distal phalanx)!
                float palCut = maxP * 0.55f;
                var palCand = new List<(Vector3 lp, float f, float p)>();
                var tipCand = new List<(Vector3 lp, float f, float p)>();
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].palProj >= palCut)
                    {
                        palCand.Add(list[i]);
                        if (list[i].fwdProj >= tipCutF) tipCand.Add(list[i]);
                    }
                }
                palCand.Sort((a, b) => b.p.CompareTo(a.p));
                int stepP = Mathf.Max(1, palCand.Count / 14);
                for (int i = 0; i < palCand.Count && palmar.Count < 14; i += stepP) palmar.Add(palCand[i].lp);

                tipCand.Sort((a, b) => (b.f + b.p * 1.4f).CompareTo(a.f + a.p * 1.4f));
                int stepT = Mathf.Max(1, tipCand.Count / 10);
                for (int i = 0; i < tipCand.Count && tipPad.Count < 10; i += stepT) tipPad.Add(tipCand[i].lp);
                if (tipPad.Count == 0) tipPad.AddRange(palmar);

                _bonePalmarSkinLocal[kv.Key] = palmar.ToArray();
                _boneTipPadSkinLocal[kv.Key] = tipPad.ToArray();
            }

            // Also collect full-circumference skin samples for every thumb/finger phalanx so non-palmar
            // sides (crucial for rotated/opposed thumbs!) are strictly checked against breast penetration.
            foreach (var kv in rawAllPerBone)
            {
                var list = kv.Value;
                if (list.Count == 0) continue;
                list.Sort((a, b) => a.fwdProj.CompareTo(b.fwdProj));
                float minF = list[0].fwdProj;
                float maxF = list[list.Count - 1].fwdProj;
                float tipCutF = Mathf.Lerp(minF, maxF, 0.65f);

                var allPts = new List<Vector3>(96);
                bool isThumbProx = kv.Key == HumanBodyBones.LeftThumbProximal || kv.Key == HumanBodyBones.RightThumbProximal;
                if (isThumbProx)
                {
                    // Sample 95% of ThumbProximal (from thenar base all the way to MCP joint) so CMC roll/spread never dips thenar ball!
                    float shaftCutF = Mathf.Lerp(minF, maxF, 0.05f);
                    var shaftCand = new List<Vector3>(64);
                    for (int i = 0; i < list.Count; i++)
                        if (list[i].fwdProj >= shaftCutF) shaftCand.Add(list[i].lp);
                    int stepShaft = Mathf.Max(1, shaftCand.Count / 56);
                    for (int i = 0; i < shaftCand.Count && allPts.Count < 56; i += stepShaft) allPts.Add(shaftCand[i]);
                    if (allPts.Count == 0) allPts.Add(list[list.Count - 1].lp);
                }
                else
                {
                    // Dense full-circumference coverage (up to 96 verts) across ALL 10 finger/thumb phalanges!
                    int stepAll = Mathf.Max(1, list.Count / 96);
                    for (int i = 0; i < list.Count && allPts.Count < 96; i += stepAll) allPts.Add(list[i].lp);
                }

                var tipCandAll = new List<Vector3>(16);
                for (int i = 0; i < list.Count; i++)
                    if (list[i].fwdProj >= tipCutF) tipCandAll.Add(list[i].lp);
                var tipAllPts = new List<Vector3>(14);
                int stepTipAll = Mathf.Max(1, tipCandAll.Count / 14);
                for (int i = 0; i < tipCandAll.Count && tipAllPts.Count < 14; i += stepTipAll) tipAllPts.Add(tipCandAll[i]);
                if (tipAllPts.Count == 0) tipAllPts.AddRange(allPts);

                _boneAllSkinLocal[kv.Key] = allPts.ToArray();
                _boneTipAllSkinLocal[kv.Key] = tipAllPts.ToArray();
            }
        }

        private void CalibrateSinglePartnerHand(
            bool isLeft,
            out Vector3 palmInLocal,
            out Vector3 fingerLocal,
            out Vector3 ulnarLocal,
            out float wristToPalmLen,
            out float palmHalfThick)
        {
            palmInLocal = Vector3.down;
            fingerLocal = Vector3.forward;
            ulnarLocal = Vector3.right;
            wristToPalmLen = 0.050f;
            palmHalfThick = 0.014f;

            Transform hand = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
            Transform idxP = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
            Transform midP = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            Transform litP = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            if (hand == null) return;

            Vector3 fDirW;
            Vector3 uDirW;
            if (idxP != null && midP != null && litP != null)
            {
                fDirW = (midP.position - hand.position).normalized;
                wristToPalmLen = Mathf.Clamp(Vector3.Distance(hand.position, midP.position) * 0.55f, 0.025f, 0.085f);
                uDirW = Vector3.ProjectOnPlane(litP.position - idxP.position, fDirW).normalized;
            }
            else
            {
                Transform lArm = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                fDirW = lArm != null ? (hand.position - lArm.position).normalized : Vector3.down;
                uDirW = Vector3.ProjectOnPlane(Vector3.back, fDirW).normalized;
            }

            Vector3 pInW = Vector3.Cross(fDirW, uDirW).normalized;
            // In muscles=0 upright pose at world origin, both palms face INWARD toward x=0 (and slightly down -Y)
            Vector3 toBodyCenter = new Vector3(-hand.position.x, -0.35f, 0f).normalized;
            if (Vector3.Dot(pInW, toBodyCenter) < 0f) pInW = -pInW;
            uDirW = Vector3.Cross(pInW, fDirW).normalized;

            palmInLocal = hand.InverseTransformDirection(pInW).normalized;
            fingerLocal = hand.InverseTransformDirection(fDirW).normalized;
            ulnarLocal = hand.InverseTransformDirection(uDirW).normalized;

            // Measure actual palm half-thickness strictly from vertices weighted to the Hand bone itself (excluding thumb/fingers!)
            Vector3 palmBoneCenterW = hand.position + fDirW * wristToPalmLen;
            var tmpBake = new Mesh();
            try
            {
                float maxInProj = 0f;
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || s.sharedMesh == null) continue;
                    int handBoneIdx = -1;
                    var bones = s.bones;
                    for (int bi = 0; bi < bones.Length; bi++)
                        if (bones[bi] == hand) { handBoneIdx = bi; break; }
                    if (handBoneIdx < 0) continue;
                    var bws = s.sharedMesh.boneWeights;
                    s.BakeMesh(tmpBake, true);
                    var vv = tmpBake.vertices;
                    var l2w = s.transform.localToWorldMatrix;
                    for (int vi = 0; vi < vv.Length && vi < bws.Length; vi++)
                    {
                        var bw = bws[vi];
                        float wHand = (bw.boneIndex0 == handBoneIdx ? bw.weight0 : 0f)
                                    + (bw.boneIndex1 == handBoneIdx ? bw.weight1 : 0f)
                                    + (bw.boneIndex2 == handBoneIdx ? bw.weight2 : 0f)
                                    + (bw.boneIndex3 == handBoneIdx ? bw.weight3 : 0f);
                        if (wHand < 0.65f) continue;
                        Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                        Vector3 rel = wp - palmBoneCenterW;
                        if (Mathf.Abs(Vector3.Dot(rel, fDirW)) < 0.018f && Mathf.Abs(Vector3.Dot(rel, uDirW)) < 0.018f)
                        {
                            float pr = Vector3.Dot(rel, pInW);
                            if (pr > maxInProj && pr < 0.024f) maxInProj = pr;
                        }
                    }
                }
                if (maxInProj > 0.006f) palmHalfThick = Mathf.Clamp(maxInProj, 0.009f, 0.016f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }
        }

        /// <summary>
        /// Extracts both core breast dome vertices (w &gt;= 0.35, for dome center/ray sampling) AND seamless continuous
        /// breast + surrounding chest/sternum/ribcage skin surface vertices + true deformed world outward normals
        /// from Milltina's live SkinnedMeshRenderer so thumb, palm, and all 4 fingers never sink into low-weight upper/outer slopes!
        /// </summary>
        public static bool ExtractSupineBreastAndTorsoSkinSurface(
            GameObject milltinaGo,
            SoftBodyBreastController sb,
            SkinnedMeshRenderer explicitBodySmr,
            out SkinnedMeshRenderer bodySmr,
            out Vector3[] coreL,
            out Vector3[] coreR,
            out Vector3[] skinL,
            out Vector3[] skinNrmL,
            out Vector3[] skinR,
            out Vector3[] skinNrmR)
        {
            bodySmr = explicitBodySmr;
            coreL = Array.Empty<Vector3>();
            coreR = Array.Empty<Vector3>();
            skinL = Array.Empty<Vector3>();
            skinNrmL = Array.Empty<Vector3>();
            skinR = Array.Empty<Vector3>();
            skinNrmR = Array.Empty<Vector3>();

            if (milltinaGo == null || sb == null || sb.breastLeft == null || sb.breastRight == null)
                return false;

            if (bodySmr == null)
            {
                foreach (var s in milltinaGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (s != null && s.sharedMesh != null &&
                        s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        s.name.IndexOf("Milltina", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        bodySmr = s;
                        break;
                    }
                }
            }
            if (bodySmr == null)
            {
                foreach (var s in milltinaGo.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (s != null && s.sharedMesh != null && s.name.IndexOf("body", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        bodySmr = s;
                        break;
                    }
                }
            }
            if (bodySmr == null || bodySmr.sharedMesh == null) return false;

            var coreLList = new List<Vector3>(1024);
            var coreRList = new List<Vector3>(1024);
            var skinLList = new List<Vector3>(2048);
            var nrmLList = new List<Vector3>(2048);
            var skinRList = new List<Vector3>(2048);
            var nrmRList = new List<Vector3>(2048);

            var tmpBake = new Mesh();
            try
            {
                bodySmr.BakeMesh(tmpBake, true);
                var vv = tmpBake.vertices;
                var nn = tmpBake.normals;
                if (nn == null || nn.Length != vv.Length)
                {
                    tmpBake.RecalculateNormals();
                    nn = tmpBake.normals;
                }
                Matrix4x4 l2w = bodySmr.transform.localToWorldMatrix;
                Matrix4x4 nrmMat = l2w.inverse.transpose;

                var bones = bodySmr.bones;
                var lTree = new HashSet<Transform>(sb.breastLeft.GetComponentsInChildren<Transform>(true));
                var rTree = new HashSet<Transform>(sb.breastRight.GetComponentsInChildren<Transform>(true));
                var armTree = new HashSet<Transform>();
                var millAnim = milltinaGo.GetComponentInChildren<Animator>(true);
                if (millAnim != null)
                {
                    Transform mLUA = millAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
                    Transform mRUA = millAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
                    if (mLUA != null) foreach (var t in mLUA.GetComponentsInChildren<Transform>(true)) armTree.Add(t);
                    if (mRUA != null) foreach (var t in mRUA.GetComponentsInChildren<Transform>(true)) armTree.Add(t);
                }
                var bLSet = new HashSet<int>();
                var bRSet = new HashSet<int>();
                var armSet = new HashSet<int>();
                for (int bi = 0; bi < bones.Length; bi++)
                {
                    if (bones[bi] == null) continue;
                    if (lTree.Contains(bones[bi])) bLSet.Add(bi);
                    if (rTree.Contains(bones[bi])) bRSet.Add(bi);
                    if (armTree.Contains(bones[bi])) armSet.Add(bi);
                }

                var bws = bodySmr.sharedMesh.boneWeights;
                int count = Mathf.Min(vv.Length, bws.Length);
                var wpArr = new Vector3[count];
                var wnArr = new Vector3[count];
                var wLArr = new float[count];
                var wRArr = new float[count];
                var wArmArr = new float[count];

                Vector3 minL = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 maxL = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                Vector3 minR = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                Vector3 maxR = new Vector3(float.MinValue, float.MinValue, float.MinValue);

                for (int vi = 0; vi < count; vi++)
                {
                    var bw = bws[vi];
                    float wL = (bLSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bLSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (bLSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bLSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wR = (bRSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (bRSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                               (bRSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (bRSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    float wArm = (armSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (armSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                                 (armSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (armSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    wLArr[vi] = wL;
                    wRArr[vi] = wR;
                    wArmArr[vi] = wArm;
                    Vector3 wp = l2w.MultiplyPoint3x4(vv[vi]);
                    Vector3 wn = nrmMat.MultiplyVector(nn[vi]);
                    wn = wn.sqrMagnitude > 1e-8f ? wn.normalized : Vector3.up;
                    wpArr[vi] = wp;
                    wnArr[vi] = wn;

                    if (wL >= 0.35f)
                    {
                        coreLList.Add(wp);
                        minL = Vector3.Min(minL, wp);
                        maxL = Vector3.Max(maxL, wp);
                    }
                    if (wR >= 0.35f)
                    {
                        coreRList.Add(wp);
                        minR = Vector3.Min(minR, wp);
                        maxR = Vector3.Max(maxR, wp);
                    }
                }

                if (coreLList.Count < 10 || coreRList.Count < 10)
                    return false;

                bool leftIsPosX = sb.breastLeft.position.x >= sb.breastRight.position.x;
                float signL = leftIsPosX ? +1f : -1f;
                float signR = -signL;

                const float padOut = 0.055f;
                const float padIn = 0.025f;
                const float padYLow = 0.020f;
                const float padYHigh = 0.045f;
                const float padZ = 0.065f;

                float xMinL = leftIsPosX ? (minL.x - padIn) : (minL.x - padOut);
                float xMaxL = leftIsPosX ? (maxL.x + padOut) : (maxL.x + padIn);
                float xMinR = (!leftIsPosX) ? (minR.x - padIn) : (minR.x - padOut);
                float xMaxR = (!leftIsPosX) ? (maxR.x + padOut) : (maxR.x + padIn);

                for (int vi = 0; vi < count; vi++)
                {
                    Vector3 wp = wpArr[vi];
                    Vector3 wn = wnArr[vi];
                    float wL = wLArr[vi];
                    float wR = wRArr[vi];
                    float wArm = wArmArr[vi];

                    // Exclude raised upper arms and non-breast vertical flank/back walls so open air beside torso has zero phantom half-planes!
                    if (wArm >= 0.30f && wL < 0.08f && wR < 0.08f)
                        continue;
                    if (wn.y < 0.15f && wL < 0.08f && wR < 0.08f)
                        continue;

                    bool inBoxL = wp.x >= xMinL && wp.x <= xMaxL &&
                                  wp.y >= minL.y - padYLow && wp.y <= maxL.y + padYHigh &&
                                  wp.z >= minL.z - padZ && wp.z <= maxL.z + padZ;
                    // Include full Left breast + surrounding chest/collarbone/ribcage + top dome of opposite breast (excluding deep opposing cleavage wall)
                    if (wL >= 0.02f || (inBoxL && !(wR >= 0.25f && signL * wn.x < -0.55f)))
                    {
                        skinLList.Add(wp);
                        nrmLList.Add(wn);
                    }

                    bool inBoxR = wp.x >= xMinR && wp.x <= xMaxR &&
                                  wp.y >= minR.y - padYLow && wp.y <= maxR.y + padYHigh &&
                                  wp.z >= minR.z - padZ && wp.z <= maxR.z + padZ;
                    if (wR >= 0.02f || (inBoxR && !(wL >= 0.25f && signR * wn.x < -0.55f)))
                    {
                        skinRList.Add(wp);
                        nrmRList.Add(wn);
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpBake);
            }

            coreL = coreLList.ToArray();
            coreR = coreRList.ToArray();
            skinL = skinLList.ToArray();
            skinNrmL = nrmLList.ToArray();
            skinR = skinRList.ToArray();
            skinNrmR = nrmRList.ToArray();
            return coreL.Length >= 10 && coreR.Length >= 10 && skinL.Length >= 10 && skinR.Length >= 10;
        }

        /// <summary>
        /// Poses the kneeling straddle partner's arms, hands, and all 5 fingers on both sides to firmly cup/grab
        /// supine Milltina's live deformed breasts with zero skin penetration and flush contour conformance.
        /// </summary>
        public BreastGrabDiag ApplyPartnerBreastGrabPose(
            GameObject milltinaGo,
            SoftBodyBreastController sb,
            Vector3 plugBaseWorld,
            Vector3 plugTipWorld,
            float plugRadiusMeters,
            BreastGrabConfig cfg,
            SkinnedMeshRenderer explicitBodySmr = null,
            Dictionary<HumanBodyBones, Quaternion> smoothFingerCache = null,
            float fingerSmoothAlpha = 1.0f,
            bool fastReuseCachedFingers = false)
        {
            var diag = new BreastGrabDiag
            {
                HasPartnerFingers = _hasPartnerFingers,
                PartnerPalmHalfThickMm = 0.5f * (_lPalmHalfThick + _rPalmHalfThick) * 1000f,
                MinThumbPlugClearMm = 999f
            };
            if (PartnerAnimator == null || milltinaGo == null || sb == null || sb.breastLeft == null || sb.breastRight == null)
                return diag;

            if (!ExtractSupineBreastAndTorsoSkinSurface(
                    milltinaGo, sb, explicitBodySmr,
                    out _, out Vector3[] bLVerts, out Vector3[] bRVerts,
                    out Vector3[] skinL, out Vector3[] skinNrmL,
                    out Vector3[] skinR, out Vector3[] skinNrmR))
            {
                return diag;
            }

            // Partner faces -Z: Partner Left arm is at +X, Partner Right arm is at -X.
            // Match each partner hand dynamically to whichever Milltina breast sits on the SAME world X side!
            Transform pLUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform pRUA = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            bool partnerLeftIsPosX = pLUA != null && pRUA != null ? (pLUA.position.x > pRUA.position.x) : true;
            bool millLeftIsPosX = sb.breastLeft.position.x > sb.breastRight.position.x;

            Vector3[] partnerLeftBreastVerts  = (partnerLeftIsPosX == millLeftIsPosX) ? bLVerts : bRVerts;
            Vector3[] partnerLeftSkinVerts    = (partnerLeftIsPosX == millLeftIsPosX) ? skinL : skinR;
            Vector3[] partnerLeftSkinNrms     = (partnerLeftIsPosX == millLeftIsPosX) ? skinNrmL : skinNrmR;
            Transform partnerLeftBreastRoot   = (partnerLeftIsPosX == millLeftIsPosX) ? sb.breastLeft : sb.breastRight;

            Vector3[] partnerRightBreastVerts = (partnerLeftIsPosX == millLeftIsPosX) ? bRVerts : bLVerts;
            Vector3[] partnerRightSkinVerts   = (partnerLeftIsPosX == millLeftIsPosX) ? skinR : skinL;
            Vector3[] partnerRightSkinNrms    = (partnerLeftIsPosX == millLeftIsPosX) ? skinNrmR : skinNrmL;
            Transform partnerRightBreastRoot  = (partnerLeftIsPosX == millLeftIsPosX) ? sb.breastRight : sb.breastLeft;

            float sideSignL = partnerLeftIsPosX ? +1f : -1f;
            float sideSignR = -sideSignL;

            bool useFastCached = fastReuseCachedFingers && smoothFingerCache != null && smoothFingerCache.Count >= 20;
            SolveSinglePartnerBreastGrabArm(
                true, sideSignL, partnerLeftBreastRoot, partnerLeftBreastVerts, partnerLeftSkinVerts, partnerLeftSkinNrms,
                _lPalmInLocal, _lFingerLocal, _lUlnarLocal, _lWristToPalmLen, _lPalmHalfThick,
                plugBaseWorld, plugTipWorld, plugRadiusMeters, cfg, useFastCached ? smoothFingerCache : null, !useFastCached,
                out diag.LeftReachRatio, out diag.LeftElbowDeg, out diag.LeftWristBendDeg,
                out diag.LeftPalmGapMm, out diag.LeftPalmMinSignedMm,
                out diag.LeftFingerMinGapMm, out diag.LeftFingerMaxGapMm, out diag.LeftFingerMinSignedMm,
                out diag.LeftThumbGapMm, out diag.LeftThumbMinSignedMm, out float lPlugClrMm, out diag.LeftPalmAlignDot,
                out diag.LeftPalmRollDeg, out diag.LeftFingerSummary,
                out diag.LeftShoulderWorld, out diag.LeftElbowWorld, out diag.LeftHandWorld, out diag.LeftPalmWorld, out diag.LeftBreastCenterWorld);

            SolveSinglePartnerBreastGrabArm(
                false, sideSignR, partnerRightBreastRoot, partnerRightBreastVerts, partnerRightSkinVerts, partnerRightSkinNrms,
                _rPalmInLocal, _rFingerLocal, _rUlnarLocal, _rWristToPalmLen, _rPalmHalfThick,
                plugBaseWorld, plugTipWorld, plugRadiusMeters, cfg, useFastCached ? smoothFingerCache : null, !useFastCached,
                out diag.RightReachRatio, out diag.RightElbowDeg, out diag.RightWristBendDeg,
                out diag.RightPalmGapMm, out diag.RightPalmMinSignedMm,
                out diag.RightFingerMinGapMm, out diag.RightFingerMaxGapMm, out diag.RightFingerMinSignedMm,
                out diag.RightThumbGapMm, out diag.RightThumbMinSignedMm, out float rPlugClrMm, out diag.RightPalmAlignDot,
                out diag.RightPalmRollDeg, out diag.RightFingerSummary,
                out _, out _, out _, out diag.RightPalmWorld, out diag.RightBreastCenterWorld);

            diag.MinThumbPlugClearMm = Mathf.Min(lPlugClrMm, rPlugClrMm);
            if (smoothFingerCache != null && _hasPartnerFingers && !useFastCached)
            {
                float alpha = Mathf.Clamp01(fingerSmoothAlpha);
                for (int i = 0; i < s_AllFingerBones.Length; i++)
                {
                    var b = s_AllFingerBones[i];
                    Transform t = PartnerAnimator.GetBoneTransform(b);
                    if (t == null) continue;
                    if (smoothFingerCache.TryGetValue(b, out Quaternion prevQ) && alpha < 0.999f)
                    {
                        t.localRotation = Quaternion.Slerp(prevQ, t.localRotation, alpha);
                    }
                    smoothFingerCache[b] = t.localRotation;
                }
            }
            return diag;
        }

        private void SolveSinglePartnerBreastGrabArm(
            bool isPartnerLeft,
            float sideSign,
            Transform breastRoot,
            Vector3[] breastVerts,
            Vector3[] skinVerts,
            Vector3[] skinNormals,
            Vector3 palmInLocal,
            Vector3 fingerLocal,
            Vector3 ulnarLocal,
            float wristToPalmLen,
            float palmHalfThick,
            Vector3 plugBaseW,
            Vector3 plugTipW,
            float plugRadiusM,
            BreastGrabConfig cfg,
            Dictionary<HumanBodyBones, Quaternion> reuseCachedFingers,
            bool logChainDiag,
            out float reachRatio,
            out float elbowDeg,
            out float wristBendDeg,
            out float palmGapMm,
            out float palmMinSignedMm,
            out float fingerMinGapMm,
            out float fingerMaxGapMm,
            out float fingerMinSignedMm,
            out float thumbGapMm,
            out float thumbMinSignedMm,
            out float minPlugClearMm,
            out float palmAlignDot,
            out float fittedPalmRollDeg,
            out string fingerSummary,
            out Vector3 shoulderWorld,
            out Vector3 elbowWorld,
            out Vector3 handWorld,
            out Vector3 palmWorld,
            out Vector3 breastCenterWorld)
        {
            reachRatio = 0f; elbowDeg = 0f; wristBendDeg = 0f;
            palmGapMm = 0f; palmMinSignedMm = 0f;
            fingerMinGapMm = 0f; fingerMaxGapMm = 0f; fingerMinSignedMm = 0f;
            thumbGapMm = 0f; thumbMinSignedMm = 0f;
            minPlugClearMm = 999f; palmAlignDot = 0f; fittedPalmRollDeg = 0f; fingerSummary = "";
            shoulderWorld = Vector3.zero; elbowWorld = Vector3.zero; handWorld = Vector3.zero;
            palmWorld = Vector3.zero; breastCenterWorld = Vector3.zero;

            Transform shoulder = PartnerAnimator.GetBoneTransform(isPartnerLeft ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder);
            Transform upperArm = PartnerAnimator.GetBoneTransform(isPartnerLeft ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
            Transform lowerArm = PartnerAnimator.GetBoneTransform(isPartnerLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
            Transform hand     = PartnerAnimator.GetBoneTransform(isPartnerLeft ? HumanBodyBones.LeftHand     : HumanBodyBones.RightHand);
            if (upperArm == null || lowerArm == null || hand == null) return;

            // Compute true geometric breast dome core & bounding box (for supine breast mound sitting above chest wall)
            Vector3 vSum = Vector3.zero;
            Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < breastVerts.Length; i++)
            {
                vSum += breastVerts[i];
                bMin = Vector3.Min(bMin, breastVerts[i]);
                bMax = Vector3.Max(bMax, breastVerts[i]);
            }
            Vector3 bMean = vSum / breastVerts.Length;
            Vector3 bAnchor = new Vector3(bMean.x, Mathf.Lerp(bMin.y, bMean.y, 0.55f), bMean.z);
            Vector3 rayAnchor = new Vector3(bMean.x, Mathf.Lerp(bMin.y, bMean.y, 0.55f), 0.5f * (bMin.z + bMax.z));
            breastCenterWorld = bMean;

            // Sample the outer-lower breast equator (knuckle ridge anchor) from the true geometric Z-center of the dome
            // and orient the cupped palm tangent to the front-outer hemisphere so [Hand -> PalmCenter -> MidP] wraps INWARD (-X)
            // around the outer breast wall consistently across Cow0, Cow100, and PlusXL!
            Vector3 knuckleRay = new Vector3(sideSign * cfg.PalmDirOut, cfg.PalmDirUp, cfg.PalmDirBack).normalized;
            SampleBreastSurfaceAlongRay(rayAnchor, knuckleRay, breastVerts, out Vector3 knuckleSkinPt, out Vector3 knuckleOutNrm);

            // Gentle clavicle protraction toward target breast for natural forward-reaching shoulder silhouette
            if (shoulder != null && cfg.ClavicleForwardAssist > 1e-3f)
            {
                Vector3 curClavDir = (upperArm.position - shoulder.position).normalized;
                Vector3 toBreast = (knuckleSkinPt - shoulder.position).normalized;
                Vector3 desClavDir = Vector3.Slerp(curClavDir, toBreast, Mathf.Clamp(cfg.ClavicleForwardAssist, 0f, 0.55f)).normalized;
                Quaternion clavDelta = Quaternion.FromToRotation(curClavDir, desClavDir);
                float clavAng = Quaternion.Angle(Quaternion.identity, clavDelta);
                if (clavAng > 18f) clavDelta = Quaternion.RotateTowards(Quaternion.identity, clavDelta, 18f);
                shoulder.rotation = clavDelta * shoulder.rotation;
            }

            // Keep palm smoothly tangent to the front-outer breast octant:
            // PlusXL already has knuckleOutNrm.z <= -0.38 (untouched!), while laterally-gathered Cow0/Cow100 blend smoothly to match PlusXL's outer-front wrap!
            Vector3 frontOuterHint = new Vector3(sideSign * 0.72f, 0.48f, -0.50f).normalized;
            float hintBlend = Mathf.Clamp01((knuckleOutNrm.z - (-0.38f)) / 0.38f) * 0.62f;
            Vector3 blendedOutNrm = Vector3.Slerp(knuckleOutNrm, frontOuterHint, hintBlend).normalized;
            Vector3 cupOutNrm = new Vector3(
                blendedOutNrm.x,
                blendedOutNrm.y,
                Mathf.Min(blendedOutNrm.z - 0.05f, -0.44f)).normalized;
            Vector3 targetPalmIn = -cupOutNrm;
            Vector3[] palmSkinLocal = isPartnerLeft
                ? (_lBreastPalmSkinLocal != null && _lBreastPalmSkinLocal.Length > 0 ? _lBreastPalmSkinLocal : _lPalmSkinLocal)
                : (_rBreastPalmSkinLocal != null && _rBreastPalmSkinLocal.Length > 0 ? _rBreastPalmSkinLocal : _rPalmSkinLocal);

            float downBias = Mathf.Clamp(cfg.FingerDirDownBias, 0.02f, 0.75f);
            float fwdZ = -Mathf.Sqrt(Mathf.Max(0.10f, 1f - cfg.FingerDirInwardBias * cfg.FingerDirInwardBias - downBias * downBias));
            Vector3 rawFingerHint = new Vector3(-sideSign * cfg.FingerDirInwardBias, -downBias, fwdZ).normalized;
            Vector3 targetFingerDir = Vector3.ProjectOnPlane(rawFingerHint, targetPalmIn);
            if (targetFingerDir.sqrMagnitude < 1e-5f) targetFingerDir = Vector3.ProjectOnPlane(Vector3.back, targetPalmIn);
            targetFingerDir.Normalize();

            Vector3 S = upperArm.position;
            float l1 = Vector3.Distance(upperArm.position, lowerArm.position);
            float l2 = Vector3.Distance(lowerArm.position, hand.position);
            if (l1 < 1e-4f || l2 < 1e-4f) return;

            Transform idxP = PartnerAnimator.GetBoneTransform(isPartnerLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
            Transform midP = PartnerAnimator.GetBoneTransform(isPartnerLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
            Transform litP = PartnerAnimator.GetBoneTransform(isPartnerLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            HumanBodyBones thmProxEnum = isPartnerLeft ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal;
            Transform thmP = PartnerAnimator.GetBoneTransform(thmProxEnum);
            _boneAllSkinLocal.TryGetValue(thmProxEnum, out Vector3[] thmProxAllLocal);
            float handToMidPLen = midP != null ? Vector3.Distance(hand.position, midP.position) : (wristToPalmLen / 0.55f);

            Quaternion origUA = upperArm.rotation;
            Quaternion origLA = lowerArm.rotation;
            Quaternion origHnd = hand.rotation;
            float palmNormalShiftM = cfg.PalmClearanceMeters;
            float localReach = 0f, localElbow = 0f;
            Vector3 newForearmDir = Vector3.forward;

            void ApplyArmAndHandBase(Vector3 pBoneTgt, Vector3 fDir, out Vector3 forearmDirOut, out Quaternion baseHandRotOut)
            {
                upperArm.rotation = origUA;
                lowerArm.rotation = origLA;
                hand.rotation = origHnd;

                Vector3 targetWristPos = pBoneTgt - fDir * wristToPalmLen;
                Vector3 toW = targetWristPos - S;
                float rawDist = toW.magnitude;
                localReach = rawDist / (l1 + l2);
                float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.985f);
                Vector3 u = rawDist > 1e-5f ? (toW / rawDist) : Vector3.down;
                Vector3 W = S + u * d;

                Vector3 pole = new Vector3(sideSign * cfg.ElbowOutBias, cfg.ElbowUpBias, cfg.ElbowBackBias).normalized;
                Vector3 E = SolveElbowClearOfOwnLegs(isPartnerLeft, sideSign, S, W, l1, l2, pole);

                Vector3 curUpperDir = (lowerArm.position - upperArm.position).normalized;
                upperArm.rotation = Quaternion.FromToRotation(curUpperDir, (E - S).normalized) * upperArm.rotation;

                Vector3 curLowerDir = (hand.position - lowerArm.position).normalized;
                forearmDirOut = (W - E).normalized;
                lowerArm.rotation = Quaternion.FromToRotation(curLowerDir, forearmDirOut) * lowerArm.rotation;
                localElbow = Vector3.Angle(upperArm.position - lowerArm.position, hand.position - lowerArm.position);

                Vector3 curPalmInBeforeRoll = hand.TransformDirection(palmInLocal).normalized;
                Vector3 curPalmProj = Vector3.ProjectOnPlane(curPalmInBeforeRoll, forearmDirOut);
                Vector3 tgtPalmProj = Vector3.ProjectOnPlane(targetPalmIn, forearmDirOut);
                if (curPalmProj.sqrMagnitude > 1e-4f && tgtPalmProj.sqrMagnitude > 1e-4f)
                {
                    float rollDeg = Vector3.SignedAngle(curPalmProj.normalized, tgtPalmProj.normalized, forearmDirOut);
                    lowerArm.rotation = Quaternion.AngleAxis(rollDeg * 0.60f, forearmDirOut) * lowerArm.rotation;
                }

                Vector3 curF = hand.TransformDirection(fingerLocal).normalized;
                Vector3 curP = hand.TransformDirection(palmInLocal).normalized;
                Vector3 curS = Vector3.Cross(curP, curF).normalized;
                curP = Vector3.Cross(curF, curS).normalized;
                Quaternion qCur = Quaternion.LookRotation(curF, curP);
                Quaternion qTgt = Quaternion.LookRotation(fDir, targetPalmIn);
                baseHandRotOut = qTgt * Quaternion.Inverse(qCur) * hand.rotation;
                hand.rotation = baseHandRotOut;
                ResetPartnerSideFingersToOpen(isPartnerLeft);
            }

            // 5-pass closed-loop ZERO-PENETRATION tangent palm + knuckle seating on true continuous skin surface normals:
            //   Eliminates the old -7.5mm palm sink so palm, thenar eminence (thumb base), and all 4 knuckles sit strictly >= +0.5mm!
            for (int seatPass = 0; seatPass < 5; seatPass++)
            {
                Vector3 anchorMidP = knuckleSkinPt + knuckleOutNrm * (cfg.FingerHalfThickMeters + 0.0018f) + cupOutNrm * palmNormalShiftM;
                Vector3 palmBoneTarget = anchorMidP - targetFingerDir * (handToMidPLen - wristToPalmLen);
                ApplyArmAndHandBase(palmBoneTarget, targetFingerDir, out newForearmDir, out Quaternion baseHandRot);

                if (idxP != null && midP != null && litP != null)
                {
                    Vector3 rollAxisW = hand.TransformDirection(fingerLocal).normalized;
                    float bestRoll = 0f, bestRollCost = float.MaxValue;
                    float knuckleTargetPad = cfg.FingerHalfThickMeters + 0.0014f;
                    for (int ri = 0; ri <= 56; ri++)
                    {
                        float rDeg = Mathf.Lerp(-36f, 36f, ri / 56f);
                        hand.rotation = Quaternion.AngleAxis(rDeg, rollAxisW) * baseHandRot;
                        float sdIdx = EvalSignedDistToSkinSurface(idxP.position, skinVerts, skinNormals) - knuckleTargetPad;
                        float sdLit = EvalSignedDistToSkinSurface(litP.position, skinVerts, skinNormals) - knuckleTargetPad;
                        float sdMid = EvalSignedDistToSkinSurface(midP.position, skinVerts, skinNormals) - knuckleTargetPad;
                        float pen = (sdIdx < 0f ? (-sdIdx) * 16f : 0f)
                                  + (sdLit < 0f ? (-sdLit) * 16f : 0f)
                                  + (sdMid < 0f ? (-sdMid) * 16f : 0f);
                        float palmRollTerm = 0f;
                        if (palmSkinLocal != null && palmSkinLocal.Length > 0)
                        {
                            EvalRealSkinMinMean(hand, palmSkinLocal, bAnchor, skinVerts, skinNormals, out float pMinR, out float pMeanR);
                            float pSpanR = Mathf.Max(0f, pMeanR - pMinR);
                            palmRollTerm = pSpanR * 1.6f + (pMinR < 0.0004f ? (0.0004f - pMinR) * 24f : 0f);
                        }
                        float cost = Mathf.Abs(sdIdx - sdLit) + Mathf.Abs(sdMid) * 0.45f + palmRollTerm + pen;
                        if (cost < bestRollCost) { bestRollCost = cost; bestRoll = rDeg; }
                    }
                    fittedPalmRollDeg = bestRoll;
                    Quaternion rolledHandRot = Quaternion.AngleAxis(bestRoll, rollAxisW) * baseHandRot;
                    hand.rotation = rolledHandRot;

                    Vector3 pitchAxisW = hand.TransformDirection(ulnarLocal).normalized;
                    if (Vector3.Dot(Quaternion.AngleAxis(10f, pitchAxisW) * hand.TransformDirection(fingerLocal), hand.TransformDirection(palmInLocal)) < 0f)
                        pitchAxisW = -pitchAxisW;
                    float bestPitch = 0f, bestPitchCost = float.MaxValue;
                    for (int pi = 0; pi <= 36; pi++)
                    {
                        float pDeg = Mathf.Lerp(-14f, 16f, pi / 36f);
                        hand.rotation = Quaternion.AngleAxis(pDeg, pitchAxisW) * rolledHandRot;
                        float sdIdx = EvalSignedDistToSkinSurface(idxP.position, skinVerts, skinNormals) - knuckleTargetPad;
                        float sdMid = EvalSignedDistToSkinSurface(midP.position, skinVerts, skinNormals) - knuckleTargetPad;
                        float sdLit = EvalSignedDistToSkinSurface(litP.position, skinVerts, skinNormals) - knuckleTargetPad;
                        float minKn = Mathf.Min(sdIdx, Mathf.Min(sdMid, sdLit));
                        float avgKn = (sdIdx + sdMid + sdLit) / 3f;
                        float pen = minKn < 0f ? (-minKn) * 20f : 0f;
                        float knFloat = Mathf.Max(0f, avgKn - 0.0035f) * 3.5f;
                        float palmTerm = 0f;
                        if (palmSkinLocal != null && palmSkinLocal.Length > 0)
                        {
                            EvalRealSkinMinMean(hand, palmSkinLocal, bAnchor, skinVerts, skinNormals, out float pMinP, out float pMeanP);
                            if (pMinP < 0.0004f) pen += (0.0004f - pMinP) * 28f;
                            float palmTilt = Mathf.Max(0f, pMeanP - pMinP);
                            palmTerm = Mathf.Max(0f, pMinP - 0.0008f) * 1.8f + palmTilt * 2.2f;
                        }
                        float cost = Mathf.Abs(avgKn) * 0.90f + knFloat + palmTerm + pen + Mathf.Abs(pDeg) * 0.00008f;
                        if (cost < bestPitchCost) { bestPitchCost = cost; bestPitch = pDeg; }
                    }
                    hand.rotation = Quaternion.AngleAxis(bestPitch, pitchAxisW) * rolledHandRot;
                }

                // Closed-loop non-penetrating palm seating on outer breast wall: seat closest palm contact strictly at +0.6mm!
                if (seatPass < 4 && palmSkinLocal != null && palmSkinLocal.Length > 0)
                {
                    EvalRealSkinMinMean(hand, palmSkinLocal, bAnchor, skinVerts, skinNormals, out float pMin0, out _);
                    float desiredShift = (0.0006f - pMin0) * 0.92f;
                    palmNormalShiftM = Mathf.Clamp(palmNormalShiftM + desiredShift, -0.020f, 0.045f);
                }
            }
            // Pre-finger 4-bone skinned palm/wrist/CMC base zero-penetration seating:
            //   Ensures carpal heel & palm base sit strictly >= +0.60mm BEFORE the 5 fingers curl onto the breast,
            //   preventing Stage 2 from lifting the hand after fingers are posed!
            var palmOnlyVerts = isPartnerLeft ? _lPalmOnlyVertsPerSmr : _rPalmOnlyVertsPerSmr;
            if (PartnerRenderers != null && palmOnlyVerts != null)
            {
                var tmpPalmMesh = new Mesh();
                try
                {
                    for (int pIt = 0; pIt < 3; pIt++)
                    {
                        float minPalmSkinnedM = float.MaxValue;
                        for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                        {
                            var s = PartnerRenderers[ri];
                            if (s == null || s.sharedMesh == null || ri >= palmOnlyVerts.Length || palmOnlyVerts[ri] == null || palmOnlyVerts[ri].Count == 0)
                                continue;
                            s.BakeMesh(tmpPalmMesh, true);
                            var vv = tmpPalmMesh.vertices;
                            Matrix4x4 l2w = s.transform.localToWorldMatrix;
                            var pl = palmOnlyVerts[ri];
                            for (int idx = 0; idx < pl.Count; idx++)
                            {
                                int vi = pl[idx];
                                if (vi < 0 || vi >= vv.Length) continue;
                                float sd = EvalSignedDistToSkinSurface(l2w.MultiplyPoint3x4(vv[vi]), skinVerts, skinNormals);
                                if (sd < minPalmSkinnedM) minPalmSkinnedM = sd;
                            }
                        }
                        if (minPalmSkinnedM >= 0.00060f || minPalmSkinnedM > 1e4f) break;
                        Vector3 palmLiftDirW = (cupOutNrm + Vector3.up * 0.65f).normalized;
                        float liftM = Mathf.Clamp(0.00075f - minPalmSkinnedM, 0.0002f, 0.015f);
                        Quaternion keepHandRotW = hand.rotation;
                        Vector3 liftedWristW = hand.position + palmLiftDirW * liftM;
                        upperArm.rotation = origUA;
                        lowerArm.rotation = origLA;
                        Vector3 toW = liftedWristW - S;
                        float rawDist = toW.magnitude;
                        localReach = rawDist / (l1 + l2);
                        float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.985f);
                        Vector3 u = rawDist > 1e-5f ? (toW / rawDist) : Vector3.down;
                        Vector3 W = S + u * d;
                        Vector3 pole = new Vector3(sideSign * cfg.ElbowOutBias, cfg.ElbowUpBias, cfg.ElbowBackBias).normalized;
                        Vector3 E = SolveElbowClearOfOwnLegs(isPartnerLeft, sideSign, S, W, l1, l2, pole);
                        upperArm.rotation = Quaternion.FromToRotation((lowerArm.position - upperArm.position).normalized, (E - S).normalized) * upperArm.rotation;
                        newForearmDir = (W - E).normalized;
                        lowerArm.rotation = Quaternion.FromToRotation((hand.position - lowerArm.position).normalized, newForearmDir) * lowerArm.rotation;
                        localElbow = Vector3.Angle(upperArm.position - lowerArm.position, hand.position - lowerArm.position);
                        hand.rotation = keepHandRotW;
                    }
                }
                finally
                {
                    UnityEngine.Object.DestroyImmediate(tmpPalmMesh);
                }
            }

            reachRatio = localReach;
            elbowDeg = localElbow;

            Vector3 finalHandDir = midP != null ? (midP.position - hand.position).normalized : hand.TransformDirection(fingerLocal).normalized;
            wristBendDeg = Vector3.Angle(newForearmDir, finalHandDir);

            // Conform all 4 fingers & thumb using STRICT 1-DOF ANATOMICAL HINGE FLEXION (or fast cached grip during animation loops!)
            if (_hasPartnerFingers)
            {
                if (reuseCachedFingers != null && reuseCachedFingers.Count >= 20)
                {
                    int start = isPartnerLeft ? 0 : 15;
                    for (int i = start; i < start + 15; i++)
                    {
                        var b = s_AllFingerBones[i];
                        Transform t = PartnerAnimator.GetBoneTransform(b);
                        if (t != null && reuseCachedFingers.TryGetValue(b, out Quaternion cachedQ))
                            t.localRotation = cachedQ;
                    }
                    // Evaluate exact live fingertip-pad & plug clearance against live moving breast & plug!
                    HumanBodyBones[] distBones = isPartnerLeft
                        ? new[] { HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal, HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleDistal }
                        : new[] { HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal };
                    float fMinG = 999f, fMaxG = -999f, pClrMin = 999f;
                    for (int di = 0; di < distBones.Length; di++)
                    {
                        Transform td = PartnerAnimator.GetBoneTransform(distBones[di]);
                        if (td == null) continue;
                        _boneTipPadSkinLocal.TryGetValue(distBones[di], out Vector3[] tp);
                        EvalRealPalmarSkinMinSd(td, tp, td.position, cfg.FingerHalfThickMeters * 0.75f, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadiusM, out float meanM, out float pcM);
                        float gMm = meanM * 1000f;
                        if (gMm < fMinG) fMinG = gMm;
                        if (gMm > fMaxG) fMaxG = gMm;
                        if (pcM * 1000f < pClrMin) pClrMin = pcM * 1000f;
                    }
                    HumanBodyBones thmDist = isPartnerLeft ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal;
                    Transform tThm = PartnerAnimator.GetBoneTransform(thmDist);
                    if (tThm != null)
                    {
                        _boneTipPadSkinLocal.TryGetValue(thmDist, out Vector3[] tpThm);
                        EvalRealPalmarSkinMinSd(tThm, tpThm, tThm.position, cfg.ThumbHalfThickMeters * 0.80f, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadiusM, out float tMeanM, out float tPcM);
                        thumbGapMm = tMeanM * 1000f;
                        if (tPcM * 1000f < pClrMin) pClrMin = tPcM * 1000f;
                    }
                    fingerMinGapMm = fMinG < 900f ? fMinG : 0f;
                    fingerMaxGapMm = fMaxG > -900f ? fMaxG : 0f;
                    minPlugClearMm = pClrMin;
                    fingerSummary = "cached";
                }
                else
                {
                    Vector3 handPalmOut = -hand.TransformDirection(palmInLocal).normalized;
                    float splaySign = +1f;
                    if (idxP != null && litP != null)
                    {
                        Vector3 fRef = (idxP.position - hand.position).normalized;
                        Vector3 toLit = (litP.position - idxP.position).normalized;
                        splaySign = Vector3.Dot(Quaternion.AngleAxis(10f, handPalmOut) * fRef, toLit) < 0f ? -1f : +1f;
                    }

                    float clrIdx = 999f, clrMid = 999f, clrRng = 999f, clrLit = 999f, clrThm = 999f;
                    string sIdx = "", sMid = "", sRng = "", sLit = "", sThm = "";
                    float fMinGapLocal = 0f, fMaxGapLocal = 0f, fMinSdLocal = 0f, thmGapLocal = 0f, thmMinSdLocal = 0f;

                    void ConformAllFiveFingers()
                    {
                        ResetPartnerSideFingersToOpen(isPartnerLeft);
                        float gIdx = ConformAnatomicalFingerToBreast(
                            isPartnerLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal,
                            isPartnerLeft ? HumanBodyBones.LeftIndexIntermediate : HumanBodyBones.RightIndexIntermediate,
                            isPartnerLeft ? HumanBodyBones.LeftIndexDistal : HumanBodyBones.RightIndexDistal,
                            handPalmOut, -0.75f * cfg.FingerSplayDeg * splaySign, bAnchor, skinVerts, skinNormals, cfg.FingerHalfThickMeters,
                            plugBaseW, plugTipW, plugRadiusM, cfg.PlugClearanceMeters, out clrIdx, out sIdx, out float minSdIdx);
                        float gMid = ConformAnatomicalFingerToBreast(
                            isPartnerLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal,
                            isPartnerLeft ? HumanBodyBones.LeftMiddleIntermediate : HumanBodyBones.RightMiddleIntermediate,
                            isPartnerLeft ? HumanBodyBones.LeftMiddleDistal : HumanBodyBones.RightMiddleDistal,
                            handPalmOut, -0.10f * cfg.FingerSplayDeg * splaySign, bAnchor, skinVerts, skinNormals, cfg.FingerHalfThickMeters,
                            plugBaseW, plugTipW, plugRadiusM, cfg.PlugClearanceMeters, out clrMid, out sMid, out float minSdMid);
                        float gRng = ConformAnatomicalFingerToBreast(
                            isPartnerLeft ? HumanBodyBones.LeftRingProximal : HumanBodyBones.RightRingProximal,
                            isPartnerLeft ? HumanBodyBones.LeftRingIntermediate : HumanBodyBones.RightRingIntermediate,
                            isPartnerLeft ? HumanBodyBones.LeftRingDistal : HumanBodyBones.RightRingDistal,
                            handPalmOut, +0.55f * cfg.FingerSplayDeg * splaySign, bAnchor, skinVerts, skinNormals, cfg.FingerHalfThickMeters,
                            plugBaseW, plugTipW, plugRadiusM, cfg.PlugClearanceMeters, out clrRng, out sRng, out float minSdRng);
                        float gLit = ConformAnatomicalFingerToBreast(
                            isPartnerLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal,
                            isPartnerLeft ? HumanBodyBones.LeftLittleIntermediate : HumanBodyBones.RightLittleIntermediate,
                            isPartnerLeft ? HumanBodyBones.LeftLittleDistal : HumanBodyBones.RightLittleDistal,
                            handPalmOut, +1.15f * cfg.FingerSplayDeg * splaySign, bAnchor, skinVerts, skinNormals, cfg.FingerHalfThickMeters * 0.90f,
                            plugBaseW, plugTipW, plugRadiusM, cfg.PlugClearanceMeters, out clrLit, out sLit, out float minSdLit);

                        fMinGapLocal = Mathf.Min(Mathf.Min(gIdx, gMid), Mathf.Min(gRng, gLit));
                        fMaxGapLocal = Mathf.Max(Mathf.Max(gIdx, gMid), Mathf.Max(gRng, gLit));
                        fMinSdLocal = Mathf.Min(Mathf.Min(minSdIdx, minSdMid), Mathf.Min(minSdRng, minSdLit));

                        thmGapLocal = ConformAnatomicalThumbToBreast(
                            isPartnerLeft, bAnchor, skinVerts, skinNormals, cfg.ThumbHalfThickMeters,
                            plugBaseW, plugTipW, plugRadiusM, cfg.PlugClearanceMeters,
                            out clrThm, out sThm, out thmMinSdLocal, strictNoPenetration: true);
                    }

                    ConformAllFiveFingers();

                    // Stage 2: Exact per-phalanx bidirectional 4-bone skinned BakeMesh closed-loop polish
                    //   (zero penetration >= +0.52mm AND flush distal contact <= +2.0mm across thumb, all 4 fingers, and palm!)
                    PolishSkinnedArmZeroPenetration(
                        isPartnerLeft, sideSign, upperArm, lowerArm, hand, origUA, origLA, S, l1, l2, cfg,
                        cupOutNrm, skinVerts, skinNormals,
                        ref thmGapLocal, ref thmMinSdLocal, ref fMaxGapLocal, ref fMinSdLocal, out palmMinSignedMm, out _);

                    fingerMinGapMm = fMinGapLocal;
                    fingerMaxGapMm = fMaxGapLocal;
                    fingerMinSignedMm = fMinSdLocal;
                    thumbGapMm = thmGapLocal;
                    thumbMinSignedMm = thmMinSdLocal;
                    minPlugClearMm = Mathf.Min(Mathf.Min(clrIdx, clrMid), Mathf.Min(Mathf.Min(clrRng, clrLit), clrThm));
                    fingerSummary = $"Idx({sIdx}) Mid({sMid}) Rng({sRng}) Lit({sLit}) Thm({sThm})";
                }

                if (logChainDiag && isPartnerLeft && midP != null)
                {
                    Transform midI = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftMiddleIntermediate);
                    Transform midD = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftMiddleDistal);
                    float sdH = EvalSignedDistToBreastMesh(hand.position, bAnchor, breastVerts) * 1000f;
                    float sdP = EvalSignedDistToBreastMesh(midP.position, bAnchor, breastVerts) * 1000f;
                    float sdI = midI != null ? EvalSignedDistToBreastMesh(midI.position, bAnchor, breastVerts) * 1000f : 0f;
                    float sdD = midD != null ? EvalSignedDistToBreastMesh(midD.position, bAnchor, breastVerts) * 1000f : 0f;
                    float sdIdxP = idxP != null ? EvalSignedDistToBreastMesh(idxP.position, bAnchor, breastVerts) * 1000f : 0f;
                    float sdLitP = litP != null ? EvalSignedDistToBreastMesh(litP.position, bAnchor, breastVerts) * 1000f : 0f;
                    float pMin = 0f, pMean = 0f;
                    if (palmSkinLocal != null && palmSkinLocal.Length > 0)
                        EvalRealSkinMinMean(hand, palmSkinLocal, bAnchor, skinVerts, skinNormals, out pMin, out pMean);
                    Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "PARTNER_MID_CHAIN_DIAG: BBox(X=[{26:F3}..{27:F3}],Y=[{28:F3}..{29:F3}],Z=[{30:F3}..{31:F3}]) bAnchor=({0:F3},{1:F3},{2:F3}) | PalmSkin3D(min={23:+0.0;-0.0}mm,mean={24:+0.0;-0.0}mm,n={25}) | Hand=({3:F3},{4:F3},{5:F3})[{6:+0.0;-0.0}mm] MidP=({7:F3},{8:F3},{9:F3})[{10:+0.0;-0.0}mm] MidI=({11:F3},{12:F3},{13:F3})[{14:+0.0;-0.0}mm] MidD=({15:F3},{16:F3},{17:F3})[{18:+0.0;-0.0}mm] | IdxP={19:+0.0;-0.0}mm LitP={20:+0.0;-0.0}mm | FlexAxes={21} PalmarSkinBones={22}",
                        bAnchor.x, bAnchor.y, bAnchor.z,
                        hand.position.x, hand.position.y, hand.position.z, sdH,
                        midP.position.x, midP.position.y, midP.position.z, sdP,
                        midI != null ? midI.position.x : 0f, midI != null ? midI.position.y : 0f, midI != null ? midI.position.z : 0f, sdI,
                        midD != null ? midD.position.x : 0f, midD != null ? midD.position.y : 0f, midD != null ? midD.position.z : 0f, sdD,
                        sdIdxP, sdLitP, _fingerLocalFlexAxis.Count, _boneTipPadSkinLocal.Count,
                        pMin * 1000f, pMean * 1000f, palmSkinLocal != null ? palmSkinLocal.Length : 0,
                        bMin.x, bMax.x, bMin.y, bMax.y, bMin.z, bMax.z));
                }
            }

            Vector3 livePalmBone = hand.position + hand.TransformDirection(fingerLocal).normalized * wristToPalmLen;
            Vector3 livePalmInDir = hand.TransformDirection(palmInLocal).normalized;
            Vector3 livePalmSkin = livePalmBone + livePalmInDir * palmHalfThick;
            shoulderWorld = upperArm.position;
            elbowWorld = lowerArm.position;
            handWorld = hand.position;
            palmWorld = livePalmSkin;
            palmAlignDot = Vector3.Dot(livePalmInDir, targetPalmIn);
            if (palmSkinLocal != null && palmSkinLocal.Length > 0)
            {
                EvalRealSkinMinMean(hand, palmSkinLocal, bAnchor, skinVerts, skinNormals, out float pMinFinal, out float pMeanFinal);
                palmGapMm = Mathf.Min(pMinFinal * 1000f, Mathf.Max(0f, palmMinSignedMm));
            }
            else
            {
                palmGapMm = EvalSignedDistToSkinSurface(livePalmSkin, skinVerts, skinNormals) * 1000f;
            }
        }

        private void PolishSkinnedArmZeroPenetration(
            bool isPartnerLeft,
            float sideSign,
            Transform upperArm,
            Transform lowerArm,
            Transform hand,
            Quaternion origUA,
            Quaternion origLA,
            Vector3 shoulderPosW,
            float l1,
            float l2,
            BreastGrabConfig cfg,
            Vector3 cupOutNrm,
            Vector3[] skinVerts,
            Vector3[] skinNormals,
            ref float thumbGapMm,
            ref float thumbMinSignedMm,
            ref float fingerMaxGapMm,
            ref float fingerMinSignedMm,
            out float palmMinSignedMm,
            out float totalHandLiftM)
        {
            palmMinSignedMm = 0f;
            totalHandLiftM = 0f;
            if (PartnerRenderers == null || PartnerRenderers.Length == 0 || skinVerts == null || skinNormals == null)
                return;

            int fgBase = isPartnerLeft ? 0 : 5;
            int boneBase = isPartnerLeft ? 0 : 15;
            var tmpMesh = new Mesh();
            var fMinSd = new float[5];
            var phMinSd = new float[5, 3];
            try
            {
                void EvalSkinnedArmMins(out float wholeHandMinM)
                {
                    wholeHandMinM = float.MaxValue;
                    for (int k = 0; k < 5; k++)
                    {
                        fMinSd[k] = float.MaxValue;
                        phMinSd[k, 0] = float.MaxValue;
                        phMinSd[k, 1] = float.MaxValue;
                        phMinSd[k, 2] = float.MaxValue;
                    }

                    var handVertLists = isPartnerLeft ? _lHandAllVertsPerSmr : _rHandAllVertsPerSmr;
                    for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                    {
                        var s = PartnerRenderers[ri];
                        if (s == null || s.sharedMesh == null) continue;
                        bool hasAny = (handVertLists != null && ri < handVertLists.Length && handVertLists[ri] != null && handVertLists[ri].Count > 0);
                        if (!hasAny) continue;

                        s.BakeMesh(tmpMesh, true);
                        var vv = tmpMesh.vertices;
                        Matrix4x4 l2w = s.transform.localToWorldMatrix;

                        var hl = handVertLists[ri];
                        for (int idx = 0; idx < hl.Count; idx++)
                        {
                            int vi = hl[idx];
                            if (vi < 0 || vi >= vv.Length) continue;
                            float sd = EvalSignedDistToSkinSurface(l2w.MultiplyPoint3x4(vv[vi]), skinVerts, skinNormals);
                            if (sd < wholeHandMinM) wholeHandMinM = sd;
                        }

                        if (_phalanxVertsPerSmr != null && ri < _phalanxVertsPerSmr.GetLength(0))
                        {
                            for (int k = 0; k < 5; k++)
                            {
                                for (int ph = 0; ph < 3; ph++)
                                {
                                    var pl = _phalanxVertsPerSmr[ri, boneBase + k * 3 + ph];
                                    if (pl == null) continue;
                                    for (int idx = 0; idx < pl.Count; idx++)
                                    {
                                        int vi = pl[idx];
                                        if (vi < 0 || vi >= vv.Length) continue;
                                        float sd = EvalSignedDistToSkinSurface(l2w.MultiplyPoint3x4(vv[vi]), skinVerts, skinNormals);
                                        if (sd < phMinSd[k, ph]) phMinSd[k, ph] = sd;
                                        if (sd < fMinSd[k]) fMinSd[k] = sd;
                                    }
                                }
                            }
                        }
                    }
                    if (wholeHandMinM > 1e5f) wholeHandMinM = 0f;
                    for (int k = 0; k < 5; k++)
                    {
                        if (fMinSd[k] > 1e5f) fMinSd[k] = 0f;
                        for (int ph = 0; ph < 3; ph++)
                            if (phMinSd[k, ph] > 1e5f) phMinSd[k, ph] = fMinSd[k];
                    }
                }

                void RunPurePushOutPasses(int maxIters)
                {
                    for (int iter = 0; iter < maxIters; iter++)
                    {
                        EvalSkinnedArmMins(out _);
                        bool anyAdjusted = false;
                        for (int k = 0; k < 5; k++)
                        {
                            if (fMinSd[k] >= 0.00055f) continue;

                            HumanBodyBones b0 = s_AllFingerBones[boneBase + k * 3 + 0];
                            HumanBodyBones b1 = s_AllFingerBones[boneBase + k * 3 + 1];
                            HumanBodyBones b2 = s_AllFingerBones[boneBase + k * 3 + 2];
                            Transform t0 = PartnerAnimator.GetBoneTransform(b0);
                            Transform t1 = PartnerAnimator.GetBoneTransform(b1);
                            Transform t2 = PartnerAnimator.GetBoneTransform(b2);
                            Vector3 ax0 = _fingerLocalFlexAxis.TryGetValue(b0, out Vector3 a0) ? a0 : Vector3.right;
                            Vector3 ax1 = _fingerLocalFlexAxis.TryGetValue(b1, out Vector3 a1) ? a1 : ax0;
                            Vector3 ax2 = _fingerLocalFlexAxis.TryGetValue(b2, out Vector3 a2) ? a2 : ax1;

                            float p0 = phMinSd[k, 0], p1 = phMinSd[k, 1], p2 = phMinSd[k, 2];
                            if (p0 < 0.00055f)
                            {
                                float deg = Mathf.Clamp((0.00070f - p0) * 380f, 0.6f, 3.5f);
                                if (k == 0 && t0 != null)
                                {
                                    Vector3 t0Dir = (t1 != null ? (t1.position - t0.position) : t0.forward).normalized;
                                    Quaternion toOut = Quaternion.FromToRotation(t0Dir, cupOutNrm);
                                    t0.rotation = Quaternion.RotateTowards(Quaternion.identity, toOut, deg * 0.70f) * t0.rotation;
                                }
                                else if (t0 != null)
                                {
                                    t0.localRotation = t0.localRotation * Quaternion.AngleAxis(-deg, ax0);
                                }
                                anyAdjusted = true;
                            }
                            if (p1 < 0.00055f)
                            {
                                float deg = Mathf.Clamp((0.00070f - p1) * 400f, 0.6f, 3.8f);
                                if (t1 != null) t1.localRotation = t1.localRotation * Quaternion.AngleAxis(-deg, ax1);
                                anyAdjusted = true;
                            }
                            if (p2 < 0.00055f)
                            {
                                float deg = Mathf.Clamp((0.00070f - p2) * 420f, 0.6f, 4.0f);
                                if (t2 != null) t2.localRotation = t2.localRotation * Quaternion.AngleAxis(-deg, ax2);
                                anyAdjusted = true;
                            }
                        }
                        if (!anyAdjusted) break;
                    }
                }

                // Pass A: Strictly monotonic per-phalanx zero-penetration push-out (uncurl ONLY the touching phalanx!)
                RunPurePushOutPasses(14);

                // Pass B: If stationary palm / MCP-knuckle-web blended skin still sits below +0.50mm, lift upward-outward off chest/ribcage!
                Vector3 handLiftDirW = (cupOutNrm + Vector3.up * 0.65f).normalized;
                for (int liftIter = 0; liftIter < 3; liftIter++)
                {
                    EvalSkinnedArmMins(out float wholeMinM);
                    if (wholeMinM >= 0.00050f) break;

                    float liftM = Mathf.Clamp(0.00068f - wholeMinM, 0.0002f, 0.015f);
                    totalHandLiftM += liftM;
                    Quaternion keepHandRotW = hand.rotation;
                    Vector3 liftedWristW = hand.position + handLiftDirW * liftM;

                    upperArm.rotation = origUA;
                    lowerArm.rotation = origLA;
                    Vector3 toW = liftedWristW - shoulderPosW;
                    float rawDist = toW.magnitude;
                    float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.985f);
                    Vector3 u = rawDist > 1e-5f ? (toW / rawDist) : Vector3.down;
                    Vector3 W = shoulderPosW + u * d;
                    Vector3 pole = new Vector3(sideSign * cfg.ElbowOutBias, cfg.ElbowUpBias, cfg.ElbowBackBias).normalized;
                    Vector3 E = SolveElbowClearOfOwnLegs(isPartnerLeft, sideSign, shoulderPosW, W, l1, l2, pole);
                    upperArm.rotation = Quaternion.FromToRotation((lowerArm.position - upperArm.position).normalized, (E - shoulderPosW).normalized) * upperArm.rotation;
                    lowerArm.rotation = Quaternion.FromToRotation((hand.position - lowerArm.position).normalized, (W - E).normalized) * lowerArm.rotation;
                    hand.rotation = keepHandRotW;
                }

                // Pass C: If Pass B lifted the hand, gently seat ONLY PIP & DIP (t1 & t2) back down onto the breast skin,
                //         leaving t0 & palm untouched, followed by a final non-penetration push-out guard!
                if (totalHandLiftM > 0.0010f)
                {
                    for (int cIt = 0; cIt < 10; cIt++)
                    {
                        EvalSkinnedArmMins(out _);
                        bool anyCurled = false;
                        for (int k = 0; k < 5; k++)
                        {
                            float distalMinM = Mathf.Min(phMinSd[k, 1], phMinSd[k, 2]);
                            if (phMinSd[k, 0] < 0.00060f || distalMinM <= 0.0018f) continue;
                            HumanBodyBones b1 = s_AllFingerBones[boneBase + k * 3 + 1];
                            HumanBodyBones b2 = s_AllFingerBones[boneBase + k * 3 + 2];
                            Transform t1 = PartnerAnimator.GetBoneTransform(b1);
                            Transform t2 = PartnerAnimator.GetBoneTransform(b2);
                            Vector3 ax1 = _fingerLocalFlexAxis.TryGetValue(b1, out Vector3 a1) ? a1 : Vector3.right;
                            Vector3 ax2 = _fingerLocalFlexAxis.TryGetValue(b2, out Vector3 a2) ? a2 : ax1;
                            float curlDeg = Mathf.Clamp((distalMinM - 0.0010f) * 240f, 0.6f, 3.2f);
                            if (t1 != null) t1.localRotation = t1.localRotation * Quaternion.AngleAxis(+curlDeg * 0.80f, ax1);
                            if (t2 != null) t2.localRotation = t2.localRotation * Quaternion.AngleAxis(+curlDeg * 0.85f, ax2);
                            anyCurled = true;
                        }
                        if (!anyCurled) break;
                    }
                    RunPurePushOutPasses(6);
                }

                EvalSkinnedArmMins(out float finalWholeMinM);
                palmMinSignedMm = finalWholeMinM * 1000f;
                thumbMinSignedMm = fMinSd[0] * 1000f;
                thumbGapMm = Mathf.Max(0f, Mathf.Min(phMinSd[0, 1], phMinSd[0, 2])) * 1000f;
                fingerMinSignedMm = Mathf.Min(Mathf.Min(fMinSd[1], fMinSd[2]), Mathf.Min(fMinSd[3], fMinSd[4])) * 1000f;
                float fGap1 = Mathf.Max(0f, Mathf.Min(phMinSd[1, 1], phMinSd[1, 2]));
                float fGap2 = Mathf.Max(0f, Mathf.Min(phMinSd[2, 1], phMinSd[2, 2]));
                float fGap3 = Mathf.Max(0f, Mathf.Min(phMinSd[3, 1], phMinSd[3, 2]));
                float fGap4 = Mathf.Max(0f, Mathf.Min(phMinSd[4, 1], phMinSd[4, 2]));
                fingerMaxGapMm = Mathf.Max(Mathf.Max(fGap1, fGap2), Mathf.Max(fGap3, fGap4)) * 1000f;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpMesh);
            }
        }

        private void ResetPartnerSideFingersToOpen(bool isLeft)
        {
            int start = isLeft ? 0 : 15;
            for (int i = start; i < start + 15; i++)
            {
                var b = s_AllFingerBones[i];
                Transform t = PartnerAnimator.GetBoneTransform(b);
                if (t != null && _openHandBoneLocalRots.TryGetValue(b, out Quaternion q))
                    t.localRotation = q;
            }
        }

        /// <summary>
        /// Conforms one finger strictly using its calibrated 1-DOF anatomical flexion hinge axes AND
        /// ACTUAL baked palmar/fingertip-pad ("指尖球") skin vertices so the entire finger and fingertip pad
        /// press flush onto the curved breast dome with ZERO air gap, ZERO deep clipping, and ZERO twist!
        /// </summary>
        private float ConformAnatomicalFingerToBreast(
            HumanBodyBones bProx, HumanBodyBones bInter, HumanBodyBones bDist,
            Vector3 handPalmOut, float splayDeg,
            Vector3 bAnchor, Vector3[] breastVerts, float targetPadM,
            Vector3 plugBaseW, Vector3 plugTipW, float plugRadM, float plugClrM,
            out float minPlugClrMm, out string summary)
        {
            return ConformAnatomicalFingerToBreast(
                bProx, bInter, bDist, handPalmOut, splayDeg,
                bAnchor, breastVerts, null, targetPadM,
                plugBaseW, plugTipW, plugRadM, plugClrM,
                out minPlugClrMm, out summary, out _);
        }

        private float ConformAnatomicalFingerToBreast(
            HumanBodyBones bProx, HumanBodyBones bInter, HumanBodyBones bDist,
            Vector3 handPalmOut, float splayDeg,
            Vector3 bAnchor, Vector3[] breastVerts, Vector3[] skinNormals, float targetPadM,
            Vector3 plugBaseW, Vector3 plugTipW, float plugRadM, float plugClrM,
            out float minPlugClrMm, out string summary, out float allVertMinSignedMm)
        {
            minPlugClrMm = 999f;
            allVertMinSignedMm = 0f;
            summary = "n/a";
            Transform t0 = PartnerAnimator.GetBoneTransform(bProx);
            Transform t1 = PartnerAnimator.GetBoneTransform(bInter);
            Transform t2 = PartnerAnimator.GetBoneTransform(bDist);
            if (t0 == null || t1 == null) return 0f;

            Quaternion qOpen0 = _openHandBoneLocalRots.TryGetValue(bProx, out Quaternion ro0) ? ro0 : t0.localRotation;
            if (Mathf.Abs(splayDeg) > 0.05f)
            {
                t0.localRotation = qOpen0;
                t0.rotation = Quaternion.AngleAxis(splayDeg, handPalmOut) * t0.rotation;
                qOpen0 = t0.localRotation;
            }
            else
            {
                t0.localRotation = qOpen0;
            }

            Vector3 ax0 = _fingerLocalFlexAxis.TryGetValue(bProx, out Vector3 a0) ? a0 : Vector3.right;
            Vector3 ax1 = _fingerLocalFlexAxis.TryGetValue(bInter, out Vector3 a1) ? a1 : ax0;
            Vector3 ax2 = _fingerLocalFlexAxis.TryGetValue(bDist, out Vector3 a2) ? a2 : ax1;
            Quaternion qOpen1 = _openHandBoneLocalRots.TryGetValue(bInter, out Quaternion ro1) ? ro1 : t1.localRotation;
            Quaternion qOpen2 = t2 != null && _openHandBoneLocalRots.TryGetValue(bDist, out Quaternion ro2) ? ro2 : (t2 != null ? t2.localRotation : Quaternion.identity);

            // Strict zero-penetration full-circumference contour-hugging mode on continuous breast+torso skin normals!
            if (skinNormals != null && skinNormals.Length == breastVerts.Length)
            {
                _boneAllSkinLocal.TryGetValue(bProx, out Vector3[] all0);
                _boneAllSkinLocal.TryGetValue(bInter, out Vector3[] all1);
                _boneAllSkinLocal.TryGetValue(bDist, out Vector3[] all2);
                _boneTipAllSkinLocal.TryGetValue(bDist, out Vector3[] tipAll);

                if (all0 != null && all1 != null && all0.Length > 0 && all1.Length > 0)
                {
                    float sBestD0 = 14f, sBestD1 = 16f, sBestD2 = 12f;
                    float sBestCost = float.MaxValue;

                    float EvalFingerAllVertCost(
                        float d0, float d1, float d2,
                        out float min0Out, out float min1Out, out float min2Out, out float minTipOut,
                        out float near0Out, out float near1Out, out float near2Out, out float nearTipOut,
                        out float plugMinM)
                    {
                        t0.localRotation = qOpen0 * Quaternion.AngleAxis(d0, ax0);
                        t1.localRotation = qOpen1 * Quaternion.AngleAxis(d1, ax1);
                        if (t2 != null) t2.localRotation = qOpen2 * Quaternion.AngleAxis(d2, ax2);

                        min0Out = EvalAllSkinContactBand(t0, all0, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out near0Out, out float p0);
                        min1Out = EvalAllSkinContactBand(t1, all1, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out near1Out, out float p1);
                        float p2 = 999f, pt = 999f;
                        near2Out = near1Out;
                        min2Out = (t2 != null && all2 != null && all2.Length > 0)
                            ? EvalAllSkinContactBand(t2, all2, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out near2Out, out p2)
                            : min1Out;
                        nearTipOut = near2Out;
                        minTipOut = (t2 != null && tipAll != null && tipAll.Length > 0)
                            ? EvalAllSkinContactBand(t2, tipAll, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out nearTipOut, out pt)
                            : min2Out;
                        plugMinM = Mathf.Min(Mathf.Min(p0, p1), Mathf.Min(p2, pt));

                        // Hard zero-penetration wall (+0.6mm clearance across ALL circumference vertices of ALL 3 phalanges!)
                        float pen0 = Mathf.Max(0f, 0.0005f - min0Out) * 440.0f + Mathf.Max(0f, 0.0009f - min0Out) * 40.0f;
                        float pen1 = Mathf.Max(0f, 0.0006f - min1Out) * 480.0f + Mathf.Max(0f, 0.0010f - min1Out) * 45.0f;
                        float pen2 = Mathf.Max(0f, 0.0006f - min2Out) * 500.0f + Mathf.Max(0f, 0.0010f - min2Out) * 50.0f;
                        float penT = Mathf.Max(0f, 0.0006f - minTipOut) * 500.0f + Mathf.Max(0f, 0.0010f - minTipOut) * 50.0f;

                        // Gentle contour-hugging attraction (+0.6..+1.8mm target band, zero push-in!)
                        float flt0 = Mathf.Max(0f, min0Out - 0.0012f) * 18.0f;
                        float flt1 = Mathf.Max(0f, min1Out - 0.0009f) * 32.0f + Mathf.Max(0f, near1Out - 0.0020f) * 16.0f;
                        float flt2 = Mathf.Max(0f, min2Out - 0.0009f) * 42.0f + Mathf.Max(0f, near2Out - 0.0018f) * 22.0f;
                        float fltT = Mathf.Max(0f, minTipOut - 0.0009f) * 44.0f + Mathf.Max(0f, nearTipOut - 0.0018f) * 22.0f;
                        float plugPen = Mathf.Max(0f, plugClrM - plugMinM) * 35.0f;

                        // Smooth anatomical C-curve prior (prevents swan-neck PIP=0 / DIP=56 deg kinks!)
                        float hyperExt = Mathf.Max(0f, -d0 - 6f) * 0.0003f + Mathf.Max(0f, -d1) * 0.0006f + Mathf.Max(0f, -d2) * 0.0006f;
                        float coupling = Mathf.Max(0f, d2 - (d1 + 14f)) * 0.0032f;
                        float smooth = Mathf.Abs(d1 - d0 * 0.85f) * 0.00014f + Mathf.Abs(d2 - d1 * 0.85f) * 0.00018f + hyperExt + coupling;

                        return pen0 + pen1 + pen2 + penT + flt0 + flt1 + flt2 + fltT + plugPen + smooth;
                    }

                    // Hierarchical DP coarse grid: t0 depends only on d0 (10x fewer calls), t1 depends only on (d0,d1) (8x fewer calls)!
                    for (int i0 = 0; i0 <= 9; i0++)
                    {
                        float d0 = Mathf.Lerp(-12f, 76f, i0 / 9f);
                        t0.localRotation = qOpen0 * Quaternion.AngleAxis(d0, ax0);
                        float cMin0 = EvalAllSkinContactBand(t0, all0, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out _, out float cP0);
                        if (cMin0 < -0.004f) continue;
                        float cPen0 = Mathf.Max(0f, 0.0005f - cMin0) * 440.0f + Mathf.Max(0f, 0.0009f - cMin0) * 40.0f;
                        float cFlt0 = Mathf.Max(0f, cMin0 - 0.0012f) * 18.0f;

                        for (int i1 = 0; i1 <= 9; i1++)
                        {
                            float d1 = Mathf.Lerp(0f, 74f, i1 / 9f);
                            t1.localRotation = qOpen1 * Quaternion.AngleAxis(d1, ax1);
                            float cMin1 = EvalAllSkinContactBand(t1, all1, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out float cNear1, out float cP1);
                            if (cMin1 < -0.004f) continue;
                            float cPen1 = Mathf.Max(0f, 0.0006f - cMin1) * 480.0f + Mathf.Max(0f, 0.0010f - cMin1) * 45.0f;
                            float cFlt1 = Mathf.Max(0f, cMin1 - 0.0009f) * 32.0f + Mathf.Max(0f, cNear1 - 0.0020f) * 16.0f;

                            for (int i2 = 0; i2 <= 7; i2++)
                            {
                                float d2 = Mathf.Lerp(0f, 62f, i2 / 7f);
                                if (t2 != null) t2.localRotation = qOpen2 * Quaternion.AngleAxis(d2, ax2);
                                float cP2 = 999f, cPt = 999f;
                                float cNear2 = cNear1;
                                float cMin2 = (t2 != null && all2 != null && all2.Length > 0)
                                    ? EvalAllSkinContactBand(t2, all2, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out cNear2, out cP2)
                                    : cMin1;
                                float cNearTip = cNear2;
                                float cMinTip = (t2 != null && tipAll != null && tipAll.Length > 0)
                                    ? EvalAllSkinContactBand(t2, tipAll, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out cNearTip, out cPt)
                                    : cMin2;
                                float cPlugM = Mathf.Min(Mathf.Min(cP0, cP1), Mathf.Min(cP2, cPt));

                                float cPen2 = Mathf.Max(0f, 0.0006f - cMin2) * 500.0f + Mathf.Max(0f, 0.0010f - cMin2) * 50.0f;
                                float cPenT = Mathf.Max(0f, 0.0006f - cMinTip) * 500.0f + Mathf.Max(0f, 0.0010f - cMinTip) * 50.0f;
                                float cFlt2 = Mathf.Max(0f, cMin2 - 0.0009f) * 42.0f + Mathf.Max(0f, cNear2 - 0.0018f) * 22.0f;
                                float cFltT = Mathf.Max(0f, cMinTip - 0.0009f) * 44.0f + Mathf.Max(0f, cNearTip - 0.0018f) * 22.0f;
                                float cPlugPen = Mathf.Max(0f, plugClrM - cPlugM) * 35.0f;
                                float hyperExt = Mathf.Max(0f, -d0 - 6f) * 0.0003f + Mathf.Max(0f, -d1) * 0.0006f + Mathf.Max(0f, -d2) * 0.0006f;
                                float coupling = Mathf.Max(0f, d2 - (d1 + 14f)) * 0.0032f;
                                float smooth = Mathf.Abs(d1 - d0 * 0.85f) * 0.00014f + Mathf.Abs(d2 - d1 * 0.85f) * 0.00018f + hyperExt + coupling;
                                float c = cPen0 + cPen1 + cPen2 + cPenT + cFlt0 + cFlt1 + cFlt2 + cFltT + cPlugPen + smooth;
                                if (c < sBestCost) { sBestCost = c; sBestD0 = d0; sBestD1 = d1; sBestD2 = d2; }
                            }
                        }
                    }

                    float[] fSpans = { 6.0f, 2.0f, 0.6f };
                    for (int sp = 0; sp < fSpans.Length; sp++)
                    {
                        float h = fSpans[sp];
                        float c0 = sBestD0, c1 = sBestD1, c2 = sBestD2;
                        for (int k = -4; k <= 4; k++)
                        {
                            float v = Mathf.Clamp(c0 + k * (h / 4f), -16f, 80f);
                            float c = EvalFingerAllVertCost(v, sBestD1, sBestD2, out _, out _, out _, out _, out _, out _, out _, out _, out _);
                            if (c < sBestCost) { sBestCost = c; sBestD0 = v; }
                        }
                        for (int k = -4; k <= 4; k++)
                        {
                            float v = Mathf.Clamp(c1 + k * (h / 4f), -2f, 78f);
                            float c = EvalFingerAllVertCost(sBestD0, v, sBestD2, out _, out _, out _, out _, out _, out _, out _, out _, out _);
                            if (c < sBestCost) { sBestCost = c; sBestD1 = v; }
                        }
                        for (int k = -4; k <= 4; k++)
                        {
                            float v = Mathf.Clamp(c2 + k * (h / 4f), -2f, 66f);
                            float c = EvalFingerAllVertCost(sBestD0, sBestD1, v, out _, out _, out _, out _, out _, out _, out _, out _, out _);
                            if (c < sBestCost) { sBestCost = c; sBestD2 = v; }
                        }
                    }

                    EvalFingerAllVertCost(sBestD0, sBestD1, sBestD2,
                        out float fMin0, out float fMin1, out float fMin2, out float fMinTip,
                        out _, out _, out _, out float fNearTip, out float fPlugM);
                    minPlugClrMm = fPlugM * 1000f;
                    allVertMinSignedMm = Mathf.Min(Mathf.Min(fMin0, fMin1), Mathf.Min(fMin2, fMinTip)) * 1000f;
                    float contactGapMm = Mathf.Min(fMin1, Mathf.Min(fMin2, fMinTip)) * 1000f;
                    summary = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{0:F0}/{1:F0}/{2:F0}deg,P{3:+0.0;-0.0}/I{4:+0.0;-0.0}/D{5:+0.0;-0.0}/T{6:+0.0;-0.0}(band{7:+0.0;-0.0})mm",
                        sBestD0, sBestD1, sBestD2, fMin0 * 1000f, fMin1 * 1000f, fMin2 * 1000f, fMinTip * 1000f, fNearTip * 1000f);
                    return contactGapMm;
                }
            }

            _bonePalmarSkinLocal.TryGetValue(bProx, out Vector3[] pal0);
            _bonePalmarSkinLocal.TryGetValue(bInter, out Vector3[] pal1);
            _bonePalmarSkinLocal.TryGetValue(bDist, out Vector3[] pal2);
            _boneTipPadSkinLocal.TryGetValue(bDist, out Vector3[] tipPad);

            // Joint smooth optimization over (deg0, deg1, deg2) directly on REAL baked palmar skin vertices!
            // Target: Proximal & Intermediate palmar skin softly flush (~0.0..-0.4mm),
            //         Distal fingertip pad ("指尖球") firmly flush (~-0.6mm, ZERO air gap, ZERO deep clip < -2.2mm)!
            float bestD0 = 18f, bestD1 = 22f, bestD2 = 16f;
            float bestCost = float.MaxValue;

            float EvalFingerRealSkinCost(float d0, float d1, float d2, out float pMeanOut, out float iMeanOut, out float dMeanOut, out float tipPadMinM, out float tipPadMeanM, out float tipPadMaxM, out float plugMinM)
            {
                t0.localRotation = qOpen0 * Quaternion.AngleAxis(d0, ax0);
                t1.localRotation = qOpen1 * Quaternion.AngleAxis(d1, ax1);
                if (t2 != null) t2.localRotation = qOpen2 * Quaternion.AngleAxis(d2, ax2);

                float sd0 = EvalRealPalmarSkinMinSd(t0, pal0, t1.position, targetPadM, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadM, out float sd0Mean, out float p0);
                float sd1 = EvalRealPalmarSkinMinSd(t1, pal1, t2 != null ? t2.position : t1.position, targetPadM, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadM, out float sd1Mean, out float p1);
                float p2a = 999f, p2t = 999f, sd2Mean = sd1Mean, sdTipMean = sd1Mean, sdTipMax = sd1Mean;
                float sd2All = t2 != null ? EvalRealPalmarSkinMinSd(t2, pal2, t2.position, targetPadM * 0.85f, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadM, out sd2Mean, out p2a) : sd1;
                float sdTip = t2 != null ? EvalRealPalmarSkinMinSd(t2, tipPad, t2.position, targetPadM * 0.75f, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadM, out sdTipMean, out p2t) : sd1;
                if (t2 != null && tipPad != null && tipPad.Length > 0)
                {
                    sdTipMax = float.MinValue;
                    for (int ti = 0; ti < tipPad.Length; ti++)
                    {
                        float sdV = EvalSignedDistToBreastMesh(t2.TransformPoint(tipPad[ti]), bAnchor, breastVerts);
                        if (sdV > sdTipMax) sdTipMax = sdV;
                    }
                }
                pMeanOut = sd0Mean;
                iMeanOut = sd1Mean;
                dMeanOut = sd2Mean;
                tipPadMinM = sdTip;
                tipPadMeanM = sdTipMean;
                tipPadMaxM = sdTipMax;
                plugMinM = Mathf.Min(Mathf.Min(p0, p1), Mathf.Min(p2a, p2t));

                // Target EVERY phalanx AND the ENTIRE true fingertip pad ("指尖球" min/mean/max) flush!
                float proxFloat    = Mathf.Max(0f, sd0 - 0.0005f) + Mathf.Max(0f, sd0Mean - 0.0012f) * 1.25f;
                float proxDeep     = Mathf.Max(0f, -0.0022f - sd0);
                float interFloat   = Mathf.Max(0f, sd1 - 0.0004f) + Mathf.Max(0f, sd1Mean - 0.0010f) * 1.40f;
                float interDeep    = Mathf.Max(0f, -0.0022f - sd1);
                float distFloat    = Mathf.Max(0f, sd2All - 0.0002f) + Mathf.Max(0f, sd2Mean - 0.0008f) * 1.60f;
                float distDeep     = Mathf.Max(0f, -0.0024f - sd2All);
                float tipFloat     = Mathf.Max(0f, sdTip + 0.0008f);
                float tipMeanFloat = Mathf.Max(0f, sdTipMean - 0.0002f);
                float tipMaxFloat  = Mathf.Max(0f, sdTipMax - 0.0012f);
                float tipDeep      = Mathf.Max(0f, -0.0026f - sdTip);
                float plugPen      = Mathf.Max(0f, plugClrM - plugMinM);

                // Smooth anatomical C-curve prior + natural PIP/DIP coupling (zero sharp hook!)
                float couplingPen = Mathf.Max(0f, d2 - (d1 + 10f)) * 0.0010f
                                  + Mathf.Max(0f, d0 * 0.45f - d1) * 0.0005f;
                float smoothPen = Mathf.Abs(d1 - d0 * 0.95f) * 0.00022f
                                + Mathf.Abs(d2 - d1 * 0.82f) * 0.00022f
                                + couplingPen;

                return proxFloat * 14.0f + proxDeep * 26.0f
                     + interFloat * 18.0f + interDeep * 26.0f
                     + distFloat * 20.0f + distDeep * 26.0f
                     + tipFloat * 22.0f + tipMeanFloat * 28.0f + tipMaxFloat * 18.0f + tipDeep * 28.0f
                     + plugPen * 25.0f
                     + smoothPen;
            }

            // Coarse 3D joint grid (10 x 10 x 8 = 800 fast real-skin evaluations) with full natural human flexion range
            for (int i0 = 0; i0 <= 9; i0++)
            {
                float d0 = Mathf.Lerp(0f, 66f, i0 / 9f);
                for (int i1 = 0; i1 <= 9; i1++)
                {
                    float d1 = Mathf.Lerp(8f, 70f, i1 / 9f);
                    for (int i2 = 0; i2 <= 7; i2++)
                    {
                        float d2 = Mathf.Lerp(8f, 56f, i2 / 7f);
                        float c = EvalFingerRealSkinCost(d0, d1, d2, out _, out _, out _, out _, out _, out _, out _);
                        if (c < bestCost) { bestCost = c; bestD0 = d0; bestD1 = d1; bestD2 = d2; }
                    }
                }
            }
            // 2-stage coordinate refinement (±5 deg then ±1.8 deg) for sub-0.1mm flush precision!
            float[] spans = { 5.0f, 1.8f };
            for (int sp = 0; sp < spans.Length; sp++)
            {
                float h = spans[sp];
                float c0 = bestD0, c1 = bestD1, c2 = bestD2;
                for (int k = -4; k <= 4; k++)
                {
                    float d0 = Mathf.Clamp(c0 + k * (h / 4f), -2f, 70f);
                    float c = EvalFingerRealSkinCost(d0, bestD1, bestD2, out _, out _, out _, out _, out _, out _, out _);
                    if (c < bestCost) { bestCost = c; bestD0 = d0; }
                }
                for (int k = -4; k <= 4; k++)
                {
                    float d1 = Mathf.Clamp(c1 + k * (h / 4f), 6f, 74f);
                    float c = EvalFingerRealSkinCost(bestD0, d1, bestD2, out _, out _, out _, out _, out _, out _, out _);
                    if (c < bestCost) { bestCost = c; bestD1 = d1; }
                }
                for (int k = -4; k <= 4; k++)
                {
                    float d2 = Mathf.Clamp(c2 + k * (h / 4f), 8f, 60f);
                    float c = EvalFingerRealSkinCost(bestD0, bestD1, d2, out _, out _, out _, out _, out _, out _, out _);
                    if (c < bestCost) { bestCost = c; bestD2 = d2; }
                }
            }

            EvalFingerRealSkinCost(bestD0, bestD1, bestD2, out float fPMean, out float fIMean, out float fDMean, out float finalTipM, out float finalTipMeanM, out float finalTipMaxM, out float finalPlugM);
            minPlugClrMm = finalPlugM * 1000f;
            float tipGapMm = finalTipMeanM * 1000f;
            summary = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0:F0}/{1:F0}/{2:F0}deg,P{3:+0.0;-0.0}/I{4:+0.0;-0.0}/D{5:+0.0;-0.0}/T{6:+0.0;-0.0}/{7:+0.0;-0.0}/{8:+0.0;-0.0}mm",
                bestD0, bestD1, bestD2, fPMean * 1000f, fIMean * 1000f, fDMean * 1000f, finalTipM * 1000f, tipGapMm, finalTipMaxM * 1000f);
            return tipGapMm;
        }

        /// <summary>
        /// Jointly solves Partner's thumb (CMC spread + CMC/MCP/IP anatomical flexion) directly on REAL baked
        /// thumb palmar &amp; fingertip-pad ("指尖球") skin vertices within strict natural anatomical limits
        /// (ZERO backward CMC bend, ZERO sharp 65-deg hook, flush skin-to-skin contact, GPZ plug clearance)!
        /// </summary>
        private float ConformAnatomicalThumbToBreast(
            bool isLeft, Vector3 bAnchor, Vector3[] breastVerts, float targetPadM,
            Vector3 plugBaseW, Vector3 plugTipW, float plugRadM, float plugClrM,
            out float minPlugClrMm, out string summary)
        {
            return ConformAnatomicalThumbToBreast(
                isLeft, bAnchor, breastVerts, null, targetPadM,
                plugBaseW, plugTipW, plugRadM, plugClrM,
                out minPlugClrMm, out summary, out _, strictNoPenetration: false);
        }

        private float ConformAnatomicalThumbToBreast(
            bool isLeft, Vector3 bAnchor, Vector3[] breastVerts, Vector3[] skinNormals, float targetPadM,
            Vector3 plugBaseW, Vector3 plugTipW, float plugRadM, float plugClrM,
            out float minPlugClrMm, out string summary,
            out float allVertMinSignedMm,
            bool strictNoPenetration)
        {
            minPlugClrMm = 999f;
            allVertMinSignedMm = 0f;
            summary = "n/a";
            HumanBodyBones b0 = isLeft ? HumanBodyBones.LeftThumbProximal : HumanBodyBones.RightThumbProximal;
            HumanBodyBones b1 = isLeft ? HumanBodyBones.LeftThumbIntermediate : HumanBodyBones.RightThumbIntermediate;
            HumanBodyBones b2 = isLeft ? HumanBodyBones.LeftThumbDistal : HumanBodyBones.RightThumbDistal;
            Transform t0 = PartnerAnimator.GetBoneTransform(b0);
            Transform t1 = PartnerAnimator.GetBoneTransform(b1);
            Transform t2 = PartnerAnimator.GetBoneTransform(b2);
            if (t0 == null || t1 == null) return 0f;

            Quaternion qOpen0 = _openHandBoneLocalRots.TryGetValue(b0, out Quaternion ro0) ? ro0 : t0.localRotation;
            Quaternion qOpen1 = _openHandBoneLocalRots.TryGetValue(b1, out Quaternion ro1) ? ro1 : t1.localRotation;
            Quaternion qOpen2 = t2 != null && _openHandBoneLocalRots.TryGetValue(b2, out Quaternion ro2) ? ro2 : (t2 != null ? t2.localRotation : Quaternion.identity);
            Vector3 ax0 = _fingerLocalFlexAxis.TryGetValue(b0, out Vector3 a0) ? a0 : Vector3.right;
            Vector3 ax1 = _fingerLocalFlexAxis.TryGetValue(b1, out Vector3 a1) ? a1 : ax0;
            Vector3 ax2 = _fingerLocalFlexAxis.TryGetValue(b2, out Vector3 a2) ? a2 : ax1;
            Vector3 spAx0 = _fingerLocalSpreadAxis.TryGetValue(b0, out Vector3 sa0) ? sa0 : Vector3.up;

            _bonePalmarSkinLocal.TryGetValue(b0, out Vector3[] pal0);
            _bonePalmarSkinLocal.TryGetValue(b1, out Vector3[] pal1);
            _bonePalmarSkinLocal.TryGetValue(b2, out Vector3[] pal2);
            _boneTipPadSkinLocal.TryGetValue(b2, out Vector3[] tipPad);
            _boneAllSkinLocal.TryGetValue(b0, out Vector3[] all0);
            _boneAllSkinLocal.TryGetValue(b1, out Vector3[] all1);
            _boneAllSkinLocal.TryGetValue(b2, out Vector3[] all2);
            _boneTipAllSkinLocal.TryGetValue(b2, out Vector3[] tipAll);

            if (strictNoPenetration && all0 != null && all1 != null && all2 != null && all0.Length > 0 && all1.Length > 0 && all2.Length > 0)
            {
                // Mirror-symmetric anatomical CMC pronation roll axis along the thumb proximal bone shaft (t0 -> t1):
                // Negate on Right hand (!isLeft) because an axial rotation vector is a pseudovector under Left/Right reflection,
                // guaranteeing +rollDeg ALWAYS pronates the thumb pad naturally toward the breast on BOTH hands!
                Vector3 rollAx0 = t0.InverseTransformPoint(t1.position);
                if (rollAx0.sqrMagnitude > 1e-6f) rollAx0.Normalize();
                else rollAx0 = Vector3.forward;
                if (!isLeft) rollAx0 = -rollAx0;
                Transform idxProx = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);

                float sBestSp = -24f, sBestRoll = 20f, sBestF0 = 28f, sBestF1 = 16f, sBestF2 = 18f;
                float sBestCost = float.MaxValue;

                float EvalThumbAllVertCost(
                    float spDeg, float rollDeg, float f0, float f1, float f2,
                    out float min0Out, out float min1Out, out float min2Out, out float minTipOut,
                    out float near0Out, out float near1Out, out float near2Out, out float nearTipOut, out float plugMinM)
                {
                    t0.localRotation = qOpen0
                        * Quaternion.AngleAxis(spDeg, spAx0)
                        * Quaternion.AngleAxis(f0, ax0)
                        * Quaternion.AngleAxis(rollDeg, rollAx0);
                    t1.localRotation = qOpen1 * Quaternion.AngleAxis(f1, ax1);
                    if (t2 != null) t2.localRotation = qOpen2 * Quaternion.AngleAxis(f2, ax2);

                    min0Out = EvalAllSkinContactBand(t0, all0, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out near0Out, out float p0);
                    min1Out = EvalAllSkinContactBand(t1, all1, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out near1Out, out float p1);
                    float p2 = 999f, pt = 999f;
                    near2Out = near1Out;
                    min2Out = t2 != null ? EvalAllSkinContactBand(t2, all2, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out near2Out, out p2) : min1Out;
                    nearTipOut = near2Out;
                    minTipOut = (t2 != null && tipAll != null && tipAll.Length > 0)
                        ? EvalAllSkinContactBand(t2, tipAll, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out nearTipOut, out pt)
                        : min2Out;
                    plugMinM = Mathf.Min(Mathf.Min(p0, p1), Mathf.Min(p2, pt));

                    // Strict zero-penetration wall (+0.6mm clearance across ALL 3 thumb phalanges including proximal shaft!)
                    float pen0 = Mathf.Max(0f, 0.0005f - min0Out) * 420.0f + Mathf.Max(0f, 0.0009f - min0Out) * 40.0f;
                    float pen1 = Mathf.Max(0f, 0.0006f - min1Out) * 480.0f + Mathf.Max(0f, 0.0010f - min1Out) * 50.0f;
                    float pen2 = Mathf.Max(0f, 0.0006f - min2Out) * 500.0f + Mathf.Max(0f, 0.0010f - min2Out) * 55.0f;
                    float penT = Mathf.Max(0f, 0.0006f - minTipOut) * 500.0f + Mathf.Max(0f, 0.0010f - minTipOut) * 55.0f;

                    // Flush contour-hugging attraction: keep the breast-facing contact band at +0.6..+1.8mm (zero penetration, zero visible gap!)
                    float flt0 = Mathf.Max(0f, min0Out - 0.0014f) * 18.0f + Mathf.Max(0f, near0Out - 0.0026f) * 10.0f;
                    float flt1 = Mathf.Max(0f, min1Out - 0.0009f) * 44.0f + Mathf.Max(0f, near1Out - 0.0020f) * 24.0f;
                    float flt2 = Mathf.Max(0f, min2Out - 0.0009f) * 56.0f + Mathf.Max(0f, near2Out - 0.0018f) * 30.0f;
                    float fltT = Mathf.Max(0f, minTipOut - 0.0009f) * 54.0f + Mathf.Max(0f, nearTipOut - 0.0020f) * 30.0f;
                    float plugPen = Mathf.Max(0f, plugClrM - plugMinM) * 35.0f;

                    // Natural V-web separation from Index knuckle (prevents mitten/karate-chop thumb tucked against IdxP!)
                    float crowdPen = (t2 != null && idxProx != null)
                        ? Mathf.Max(0f, 0.022f - Vector3.Distance(t2.position, idxProx.position)) * 22.0f
                        : 0f;

                    // Smooth natural outer-breast opposing V-grip prior (matching Variant 3 natural outer thumb hold, zero straight-MCP / bent-IP kink!)
                    float couplingPen = Mathf.Max(0f, Mathf.Abs(f2 - f1) - 10f) * 0.0040f;
                    float naturalPrior =
                        Mathf.Abs(spDeg - (-25f)) * 0.000060f +
                        Mathf.Abs(rollDeg - 22f) * 0.000045f +
                        Mathf.Abs(f0 - 24f) * 0.000040f +
                        Mathf.Abs(f1 - 20f) * 0.000050f +
                        Mathf.Abs(f2 - 22f) * 0.000050f +
                        couplingPen;

                    return pen0 + pen1 + pen2 + penT + flt0 + flt1 + flt2 + fltT + plugPen + crowdPen + naturalPrior;
                }

                // Hierarchical DP 5D coarse grid strictly within natural opposing outer-breast V-grip anatomical cone:
                //   sp=[-34..-16] (open V-web opposition), roll=[+4..+32] (pad pronation), f0=[+10..+42], f1=[+10..+36], f2=[+10..+38]
                for (int isp = 0; isp <= 5; isp++)
                {
                    float spDeg = Mathf.Lerp(-34f, -16f, isp / 5f);
                    for (int irl = 0; irl <= 4; irl++)
                    {
                        float rollDeg = Mathf.Lerp(4f, 32f, irl / 4f);
                        for (int i0 = 0; i0 <= 5; i0++)
                        {
                            float f0 = Mathf.Lerp(10f, 42f, i0 / 5f);
                            t0.localRotation = qOpen0
                                * Quaternion.AngleAxis(spDeg, spAx0)
                                * Quaternion.AngleAxis(f0, ax0)
                                * Quaternion.AngleAxis(rollDeg, rollAx0);
                            float cMin0 = EvalAllSkinContactBand(t0, all0, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out float cNear0, out float cP0);
                            if (cMin0 < -0.004f) continue;
                            float cPen0 = Mathf.Max(0f, 0.0005f - cMin0) * 420.0f + Mathf.Max(0f, 0.0009f - cMin0) * 40.0f;
                            float cFlt0 = Mathf.Max(0f, cMin0 - 0.0014f) * 18.0f + Mathf.Max(0f, cNear0 - 0.0026f) * 10.0f;

                            for (int i1 = 0; i1 <= 4; i1++)
                            {
                                float f1 = Mathf.Lerp(10f, 36f, i1 / 4f);
                                t1.localRotation = qOpen1 * Quaternion.AngleAxis(f1, ax1);
                                float cMin1 = EvalAllSkinContactBand(t1, all1, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out float cNear1, out float cP1);
                                if (cMin1 < -0.004f) continue;
                                float cPen1 = Mathf.Max(0f, 0.0006f - cMin1) * 480.0f + Mathf.Max(0f, 0.0010f - cMin1) * 50.0f;
                                float cFlt1 = Mathf.Max(0f, cMin1 - 0.0009f) * 44.0f + Mathf.Max(0f, cNear1 - 0.0020f) * 24.0f;

                                for (int i2 = 0; i2 <= 4; i2++)
                                {
                                    float f2 = Mathf.Lerp(10f, 38f, i2 / 4f);
                                    if (t2 != null) t2.localRotation = qOpen2 * Quaternion.AngleAxis(f2, ax2);
                                    float cP2 = 999f, cPt = 999f;
                                    float cNear2 = cNear1;
                                    float cMin2 = t2 != null ? EvalAllSkinContactBand(t2, all2, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out cNear2, out cP2) : cMin1;
                                    float cNearTip = cNear2;
                                    float cMinTip = (t2 != null && tipAll != null && tipAll.Length > 0)
                                        ? EvalAllSkinContactBand(t2, tipAll, bAnchor, breastVerts, skinNormals, plugBaseW, plugTipW, plugRadM, out cNearTip, out cPt)
                                        : cMin2;
                                    float cPlugM = Mathf.Min(Mathf.Min(cP0, cP1), Mathf.Min(cP2, cPt));

                                    float cPen2 = Mathf.Max(0f, 0.0006f - cMin2) * 500.0f + Mathf.Max(0f, 0.0010f - cMin2) * 55.0f;
                                    float cPenT = Mathf.Max(0f, 0.0006f - cMinTip) * 500.0f + Mathf.Max(0f, 0.0010f - cMinTip) * 55.0f;
                                    float cFlt2 = Mathf.Max(0f, cMin2 - 0.0009f) * 56.0f + Mathf.Max(0f, cNear2 - 0.0018f) * 30.0f;
                                    float cFltT = Mathf.Max(0f, cMinTip - 0.0009f) * 54.0f + Mathf.Max(0f, cNearTip - 0.0020f) * 30.0f;
                                    float cPlugPen = Mathf.Max(0f, plugClrM - cPlugM) * 35.0f;
                                    float crowdPen = (t2 != null && idxProx != null)
                                        ? Mathf.Max(0f, 0.022f - Vector3.Distance(t2.position, idxProx.position)) * 22.0f
                                        : 0f;
                                    float couplingPen = Mathf.Max(0f, Mathf.Abs(f2 - f1) - 10f) * 0.0040f;
                                    float naturalPrior =
                                        Mathf.Abs(spDeg - (-25f)) * 0.000060f +
                                        Mathf.Abs(rollDeg - 22f) * 0.000045f +
                                        Mathf.Abs(f0 - 24f) * 0.000040f +
                                        Mathf.Abs(f1 - 20f) * 0.000050f +
                                        Mathf.Abs(f2 - 22f) * 0.000050f +
                                        couplingPen;
                                    float c = cPen0 + cPen1 + cPen2 + cPenT + cFlt0 + cFlt1 + cFlt2 + cFltT + cPlugPen + crowdPen + naturalPrior;
                                    if (c < sBestCost) { sBestCost = c; sBestSp = spDeg; sBestRoll = rollDeg; sBestF0 = f0; sBestF1 = f1; sBestF2 = f2; }
                                }
                            }
                        }
                    }
                }
                float[] sSpans = { 8.0f, 3.0f, 1.0f, 0.35f };
                for (int s = 0; s < sSpans.Length; s++)
                {
                    float h = sSpans[s];
                    float cs = sBestSp, cr = sBestRoll, c0 = sBestF0, c1 = sBestF1, c2 = sBestF2;
                    for (int k = -4; k <= 4; k++)
                    {
                        float v = Mathf.Clamp(cs + k * (h / 4f), -38f, -14f);
                        float c = EvalThumbAllVertCost(v, sBestRoll, sBestF0, sBestF1, sBestF2, out _, out _, out _, out _, out _, out _, out _, out _, out _);
                        if (c < sBestCost) { sBestCost = c; sBestSp = v; }
                    }
                    for (int k = -4; k <= 4; k++)
                    {
                        float v = Mathf.Clamp(cr + k * (h / 4f), 0f, 36f);
                        float c = EvalThumbAllVertCost(sBestSp, v, sBestF0, sBestF1, sBestF2, out _, out _, out _, out _, out _, out _, out _, out _, out _);
                        if (c < sBestCost) { sBestCost = c; sBestRoll = v; }
                    }
                    for (int k = -4; k <= 4; k++)
                    {
                        float v = Mathf.Clamp(c0 + k * (h / 4f), 6f, 46f);
                        float c = EvalThumbAllVertCost(sBestSp, sBestRoll, v, sBestF1, sBestF2, out _, out _, out _, out _, out _, out _, out _, out _, out _);
                        if (c < sBestCost) { sBestCost = c; sBestF0 = v; }
                    }
                    for (int k = -4; k <= 4; k++)
                    {
                        float v = Mathf.Clamp(c1 + k * (h / 4f), 8f, 40f);
                        float c = EvalThumbAllVertCost(sBestSp, sBestRoll, sBestF0, v, sBestF2, out _, out _, out _, out _, out _, out _, out _, out _, out _);
                        if (c < sBestCost) { sBestCost = c; sBestF1 = v; }
                    }
                    for (int k = -4; k <= 4; k++)
                    {
                        float v = Mathf.Clamp(c2 + k * (h / 4f), 8f, 42f);
                        float c = EvalThumbAllVertCost(sBestSp, sBestRoll, sBestF0, sBestF1, v, out _, out _, out _, out _, out _, out _, out _, out _, out _);
                        if (c < sBestCost) { sBestCost = c; sBestF2 = v; }
                    }
                }

                EvalThumbAllVertCost(sBestSp, sBestRoll, sBestF0, sBestF1, sBestF2,
                    out float fMin0, out float fMin1, out float fMin2, out float fMinTip,
                    out _, out float fNear1, out float fNear2, out float fNearTip, out float fPlugM);
                minPlugClrMm = fPlugM * 1000f;
                allVertMinSignedMm = Mathf.Min(Mathf.Min(fMin0, fMin1), Mathf.Min(fMin2, fMinTip)) * 1000f;
                float contactGapMm = Mathf.Min(fMin1, Mathf.Min(fMin2, fMinTip)) * 1000f;
                summary = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "sp{0:+0;-0}/rl{1:+0;-0}/{2:+0;-0}/{3:+0;-0}/{4:+0;-0}deg,P{5:+0.0;-0.0}/I{6:+0.0;-0.0}/D{7:+0.0;-0.0}/T{8:+0.0;-0.0}(band{9:+0.0;-0.0})mm",
                    sBestSp, sBestRoll, sBestF0, sBestF1, sBestF2, fMin0 * 1000f, fMin1 * 1000f, fMin2 * 1000f, fMinTip * 1000f, fNearTip * 1000f);
                return contactGapMm;
            }

            float bestSp = 0f, bestF0 = 14f, bestF1 = 14f, bestF2 = 10f;
            float bestCost = float.MaxValue;

            float EvalThumbRealSkinCost(float spDeg, float f0, float f1, float f2, out float tIMeanOut, out float tDMeanOut, out float tipPadMinM, out float tipPadMeanM, out float plugMinM)
            {
                t0.localRotation = qOpen0 * Quaternion.AngleAxis(spDeg, spAx0) * Quaternion.AngleAxis(f0, ax0);
                t1.localRotation = qOpen1 * Quaternion.AngleAxis(f1, ax1);
                if (t2 != null) t2.localRotation = qOpen2 * Quaternion.AngleAxis(f2, ax2);

                float sd0 = EvalRealPalmarSkinMinSd(t0, pal0, t1.position, targetPadM, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadM, out _, out float p0);
                float sd1 = EvalRealPalmarSkinMinSd(t1, pal1, t2 != null ? t2.position : t1.position, targetPadM, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadM, out float sd1Mean, out float p1);
                float p2a = 999f, p2t = 999f, sd2Mean = sd1Mean, sdTipMean = sd1Mean;
                float sd2All = t2 != null ? EvalRealPalmarSkinMinSd(t2, pal2, t2.position, targetPadM * 0.85f, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadM, out sd2Mean, out p2a) : sd1;
                float sdTip = t2 != null ? EvalRealPalmarSkinMinSd(t2, tipPad, t2.position, targetPadM * 0.80f, bAnchor, breastVerts, plugBaseW, plugTipW, plugRadM, out sdTipMean, out p2t) : sd1;
                tIMeanOut = sd1Mean;
                tDMeanOut = sd2Mean;
                tipPadMinM = sdTip;
                tipPadMeanM = sdTipMean;
                plugMinM = Mathf.Min(Mathf.Min(p0, p1), Mathf.Min(p2a, p2t));

                float interFloat   = Mathf.Max(0f, sd1 - 0.0008f) + Mathf.Max(0f, sd1Mean - 0.0014f) * 1.25f;
                float interDeep    = Mathf.Max(0f, -0.0024f - sd1);
                float proxDeep     = Mathf.Max(0f, -0.0026f - sd0);
                float distFloat    = Mathf.Max(0f, sd2All - 0.0004f) + Mathf.Max(0f, sd2Mean - 0.0010f) * 1.40f;
                float distDeep     = Mathf.Max(0f, -0.0026f - sd2All);
                float tipFloat     = Mathf.Max(0f, sdTip + 0.0008f);
                float tipMeanFloat = Mathf.Max(0f, sdTipMean - 0.0005f);
                float tipDeep      = Mathf.Max(0f, -0.0026f - sdTip);
                float plugPen      = Mathf.Max(0f, plugClrM - plugMinM);

                // Smooth natural anatomical thumb posture prior (gentle curve, zero sharp kinks!)
                float naturalPrior =
                    Mathf.Abs(spDeg - 2f) * 0.00006f +
                    Mathf.Abs(f0 - 16f) * 0.00005f +
                    Mathf.Abs(f1 - 16f) * 0.00006f +
                    Mathf.Abs(f2 - 12f) * 0.00006f +
                    Mathf.Abs(f1 - f0) * 0.00005f;

                return interFloat * 14.0f + interDeep * 20.0f
                     + proxDeep * 16.0f
                     + distFloat * 18.0f + distDeep * 20.0f
                     + tipFloat * 18.0f + tipMeanFloat * 20.0f + tipDeep * 22.0f
                     + plugPen * 25.0f
                     + naturalPrior;
            }

            // Coarse 4D joint grid (strictly natural limits: sp=[-20..+20], f0=[0..40], f1=[2..34], f2=[2..28]!)
            for (int isp = 0; isp <= 6; isp++)
            {
                float spDeg = Mathf.Lerp(-20f, 20f, isp / 6f);
                for (int i0 = 0; i0 <= 6; i0++)
                {
                    float f0 = Mathf.Lerp(0f, 40f, i0 / 6f);
                    for (int i1 = 0; i1 <= 5; i1++)
                    {
                        float f1 = Mathf.Lerp(2f, 34f, i1 / 5f);
                        for (int i2 = 0; i2 <= 4; i2++)
                        {
                            float f2 = Mathf.Lerp(2f, 28f, i2 / 4f);
                            float c = EvalThumbRealSkinCost(spDeg, f0, f1, f2, out _, out _, out _, out _, out _);
                            if (c < bestCost) { bestCost = c; bestSp = spDeg; bestF0 = f0; bestF1 = f1; bestF2 = f2; }
                        }
                    }
                }
            }
            // Coordinate refinement
            float[] spans = { 5.0f, 1.8f };
            for (int s = 0; s < spans.Length; s++)
            {
                float h = spans[s];
                float cs = bestSp, c0 = bestF0, c1 = bestF1, c2 = bestF2;
                for (int k = -4; k <= 4; k++)
                {
                    float v = Mathf.Clamp(cs + k * (h / 4f), -22f, 22f);
                    float c = EvalThumbRealSkinCost(v, bestF0, bestF1, bestF2, out _, out _, out _, out _, out _);
                    if (c < bestCost) { bestCost = c; bestSp = v; }
                }
                for (int k = -4; k <= 4; k++)
                {
                    float v = Mathf.Clamp(c0 + k * (h / 4f), 0f, 42f);
                    float c = EvalThumbRealSkinCost(bestSp, v, bestF1, bestF2, out _, out _, out _, out _, out _);
                    if (c < bestCost) { bestCost = c; bestF0 = v; }
                }
                for (int k = -4; k <= 4; k++)
                {
                    float v = Mathf.Clamp(c1 + k * (h / 4f), 2f, 36f);
                    float c = EvalThumbRealSkinCost(bestSp, bestF0, v, bestF2, out _, out _, out _, out _, out _);
                    if (c < bestCost) { bestCost = c; bestF1 = v; }
                }
                for (int k = -4; k <= 4; k++)
                {
                    float v = Mathf.Clamp(c2 + k * (h / 4f), 0f, 30f);
                    float c = EvalThumbRealSkinCost(bestSp, bestF0, bestF1, v, out _, out _, out _, out _, out _);
                    if (c < bestCost) { bestCost = c; bestF2 = v; }
                }
            }

            EvalThumbRealSkinCost(bestSp, bestF0, bestF1, bestF2, out float tIMean, out float tDMean, out float finalTipM, out float finalTipMeanM, out float finalPlugM);
            minPlugClrMm = finalPlugM * 1000f;
            float tipGapMm = finalTipMeanM * 1000f;
            summary = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "sp{0:+0;-0}/{1:F0}/{2:F0}/{3:F0}deg,I{4:+0.0;-0.0}/D{5:+0.0;-0.0}/T{6:+0.0;-0.0}/{7:+0.0;-0.0}mm",
                bestSp, bestF0, bestF1, bestF2, tIMean * 1000f, tDMean * 1000f, finalTipM * 1000f, tipGapMm);
            return tipGapMm;
        }

        private static float EvalRealPalmarSkinMinSd(
            Transform bone, Vector3[] localSkinPts, Vector3 fallbackWorldPt, float fallbackRadM,
            Vector3 bAnchor, Vector3[] breastVerts,
            Vector3 plugBaseW, Vector3 plugTipW, float plugRadM,
            out float meanSd,
            out float minPlugClrM)
        {
            minPlugClrM = 999f;
            if (localSkinPts == null || localSkinPts.Length == 0)
            {
                minPlugClrM = DistPointToSeg(fallbackWorldPt, plugBaseW, plugTipW) - plugRadM - fallbackRadM;
                float fb = EvalSignedDistToBreastMesh(fallbackWorldPt, bAnchor, breastVerts) - fallbackRadM;
                meanSd = fb;
                return fb;
            }
            float minSd = float.MaxValue;
            float sum = 0f;
            for (int i = 0; i < localSkinPts.Length; i++)
            {
                Vector3 wp = bone.TransformPoint(localSkinPts[i]);
                float sd = EvalSignedDistToBreastMesh(wp, bAnchor, breastVerts);
                if (sd < minSd) minSd = sd;
                sum += sd;
                float pc = DistPointToSeg(wp, plugBaseW, plugTipW) - plugRadM;
                if (pc < minPlugClrM) minPlugClrM = pc;
            }
            meanSd = sum / localSkinPts.Length;
            return minSd < 1e5f ? minSd : 0f;
        }

        private static float EvalAllSkinContactBand(
            Transform bone, Vector3[] localAllPts,
            Vector3 bAnchor, Vector3[] breastVerts, Vector3[] skinNormals,
            Vector3 plugBaseW, Vector3 plugTipW, float plugRadM,
            out float nearBandMeanSd,
            out float minPlugClrM)
        {
            minPlugClrM = 999f;
            if (localAllPts == null || localAllPts.Length == 0)
            {
                nearBandMeanSd = 0f;
                return 0f;
            }
            bool useNormals = skinNormals != null && skinNormals.Length == breastVerts.Length;
            float m0 = float.MaxValue, m1 = float.MaxValue, m2 = float.MaxValue, m3 = float.MaxValue;
            for (int i = 0; i < localAllPts.Length; i++)
            {
                Vector3 wp = bone.TransformPoint(localAllPts[i]);
                float sd = useNormals
                    ? EvalSignedDistToSkinSurface(wp, breastVerts, skinNormals)
                    : EvalSignedDistToBreastMesh(wp, bAnchor, breastVerts);
                if (sd < m0) { m3 = m2; m2 = m1; m1 = m0; m0 = sd; }
                else if (sd < m1) { m3 = m2; m2 = m1; m1 = sd; }
                else if (sd < m2) { m3 = m2; m2 = sd; }
                else if (sd < m3) { m3 = sd; }

                float pc = DistPointToSeg(wp, plugBaseW, plugTipW) - plugRadM;
                if (pc < minPlugClrM) minPlugClrM = pc;
            }
            int k = Mathf.Min(4, localAllPts.Length);
            float sum = m0;
            if (k >= 2) sum += m1;
            if (k >= 3) sum += m2;
            if (k >= 4) sum += m3;
            nearBandMeanSd = sum / k;
            return m0 < 1e5f ? m0 : 0f;
        }

        private static void SampleBreastSurfaceAlongRay(
            Vector3 bAnchor, Vector3 unitRay, Vector3[] breastVerts,
            out Vector3 surfPt, out Vector3 surfOutNrm)
        {
            // Weighted average of vertices aligned with unitRay (cos >= 0.92, fallback to top aligned vertices)
            Vector3 pSum = Vector3.zero;
            float wSum = 0f;
            float bestDot = -2f;
            Vector3 bestV = bAnchor + unitRay * 0.065f;
            for (int i = 0; i < breastVerts.Length; i++)
            {
                Vector3 rel = breastVerts[i] - bAnchor;
                float mag = rel.magnitude;
                if (mag < 0.015f) continue;
                float dot = Vector3.Dot(rel / mag, unitRay);
                if (dot > bestDot) { bestDot = dot; bestV = breastVerts[i]; }
                if (dot >= 0.92f)
                {
                    float w = (dot - 0.92f) / 0.08f;
                    w = w * w + 0.05f;
                    pSum += breastVerts[i] * w;
                    wSum += w;
                }
            }
            surfPt = wSum > 1e-4f ? (pSum / wSum) : bestV;

            // Smooth local outward surface normal via radial direction blended with local tangent covariance
            Vector3 radNrm = (surfPt - bAnchor);
            radNrm = radNrm.sqrMagnitude > 1e-6f ? radNrm.normalized : unitRay;
            // Refine using nearby vertices within 2.8cm to capture dome curvature accurately
            Vector3 avgDir = Vector3.zero;
            int nNear = 0;
            for (int i = 0; i < breastVerts.Length; i++)
            {
                if ((breastVerts[i] - surfPt).sqrMagnitude <= 0.028f * 0.028f)
                {
                    Vector3 d = (breastVerts[i] - bAnchor);
                    if (d.sqrMagnitude > 1e-5f) { avgDir += d.normalized; nNear++; }
                }
            }
            surfOutNrm = nNear > 0 ? avgDir.normalized : radNrm;
        }

        private static void EvalRealSkinMinMean(
            Transform bone, Vector3[] localSkinPts, Vector3 bAnchor, Vector3[] breastVerts,
            out float minSd, out float meanSd)
        {
            EvalRealSkinMinMean(bone, localSkinPts, bAnchor, breastVerts, null, out minSd, out meanSd);
        }

        private static void EvalRealSkinMinMean(
            Transform bone, Vector3[] localSkinPts, Vector3 bAnchor, Vector3[] breastVerts, Vector3[] skinNormals,
            out float minSd, out float meanSd)
        {
            minSd = float.MaxValue;
            float sum = 0f;
            bool useNormals = skinNormals != null && skinNormals.Length == breastVerts.Length;
            for (int i = 0; i < localSkinPts.Length; i++)
            {
                Vector3 wp = bone.TransformPoint(localSkinPts[i]);
                float sd = useNormals
                    ? EvalSignedDistToSkinSurface(wp, breastVerts, skinNormals)
                    : EvalSignedDistToBreastMesh(wp, bAnchor, breastVerts);
                if (sd < minSd) minSd = sd;
                sum += sd;
            }
            if (localSkinPts.Length > 0) meanSd = sum / localSkinPts.Length;
            else { minSd = 0f; meanSd = 0f; }
        }

        /// <summary>
        /// Smooth Gaussian-weighted MLS tangent-plane signed distance to a continuous deformed skin mesh
        /// (eliminates polygon chord push-in bias at triangle centers and works seamlessly across breast + ribcage/collarbone!).
        /// </summary>
        public static float EvalSignedDistToSkinSurface(Vector3 pt, Vector3[] skinVerts, Vector3[] skinNormals)
        {
            if (skinVerts == null || skinVerts.Length == 0 || skinNormals == null || skinNormals.Length != skinVerts.Length)
                return 0f;

            float d0 = float.MaxValue, d1 = float.MaxValue, d2 = float.MaxValue, d3 = float.MaxValue;
            int i0 = 0, i1 = 0, i2 = 0, i3 = 0;
            for (int i = 0; i < skinVerts.Length; i++)
            {
                float dSq = (pt - skinVerts[i]).sqrMagnitude;
                if (dSq < d0) { d3 = d2; i3 = i2; d2 = d1; i2 = i1; d1 = d0; i1 = i0; d0 = dSq; i0 = i; }
                else if (dSq < d1) { d3 = d2; i3 = i2; d2 = d1; i2 = i1; d1 = dSq; i1 = i; }
                else if (dSq < d2) { d3 = d2; i3 = i2; d2 = dSq; i2 = i; }
                else if (dSq < d3) { d3 = dSq; i3 = i; }
            }

            const float invTwoSigmaSq = 1.0f / (2.0f * 0.009f * 0.009f); // sigma = 9mm
            float w0 = 1.0f;
            float w1 = skinVerts.Length >= 2 ? Mathf.Exp(-(d1 - d0) * invTwoSigmaSq) : 0f;
            float w2 = skinVerts.Length >= 3 ? Mathf.Exp(-(d2 - d0) * invTwoSigmaSq) : 0f;
            float w3 = skinVerts.Length >= 4 ? Mathf.Exp(-(d3 - d0) * invTwoSigmaSq) : 0f;
            float wSum = w0 + w1 + w2 + w3;

            Vector3 avgP = (skinVerts[i0] * w0 + skinVerts[i1] * w1 + skinVerts[i2] * w2 + skinVerts[i3] * w3) / wSum;
            Vector3 avgN = skinNormals[i0] * w0 + skinNormals[i1] * w1 + skinNormals[i2] * w2 + skinNormals[i3] * w3;
            avgN = avgN.sqrMagnitude > 1e-8f ? avgN.normalized : skinNormals[i0];

            Vector3 rel = pt - avgP;
            float h = Vector3.Dot(rel, avgN);
            float tangSq = Mathf.Max(0f, rel.sqrMagnitude - h * h);
            float tang = Mathf.Sqrt(tangSq);
            float tExcess = Mathf.Max(0f, tang - 0.0065f);

            if (h >= 0f)
                return Mathf.Sqrt(h * h + tExcess * tExcess);
            if (tExcess >= 0.0035f)
                return tExcess;
            return Mathf.Lerp(h, tExcess, tExcess / 0.0035f);
        }

        private static float EvalSignedDistToBreastMesh(Vector3 pt, Vector3 bAnchor, Vector3[] breastVerts)
        {
            // TRUE 3D Euclidean signed distance to the breast mesh surface!
            // Strictly negative ONLY when truly inside the breast dome (behind outward tangent AND closer to core than skin),
            // so tangential overhang past the breast edge ALWAYS reports true positive air-gap distance (never false 0mm!).
            float bestDistSq = float.MaxValue;
            Vector3 nearest = breastVerts[0];
            for (int i = 0; i < breastVerts.Length; i++)
            {
                float dSq = (pt - breastVerts[i]).sqrMagnitude;
                if (dSq < bestDistSq) { bestDistSq = dSq; nearest = breastVerts[i]; }
            }
            float euclid = Mathf.Sqrt(bestDistSq);
            Vector3 toNear = nearest - bAnchor;
            if (toNear.sqrMagnitude < 1e-6f) return euclid;
            Vector3 outDir = toNear.normalized;
            bool isInside = Vector3.Dot(pt - nearest, outDir) < 0f && (pt - bAnchor).sqrMagnitude < toNear.sqrMagnitude;
            return isInside ? -euclid : euclid;
        }

        private static float DistPointToSeg(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float lenSq = ab.sqrMagnitude;
            if (lenSq < 1e-8f) return Vector3.Distance(p, a);
            float t = Mathf.Clamp01(Vector3.Dot(p - a, ab) / lenSq);
            return Vector3.Distance(p, a + ab * t);
        }

        /// <summary>
        /// Poses supine Milltina's arms gracefully ABOVE her head (-Z) with clearly bent elbows (~85 deg),
        /// ZERO elbow candy-wrapper twist (strictly solved in Unity Humanoid anatomical muscle space!),
        /// palms facing UP (+Y), relaxed gently curved fingers, and automatic floor grounding.
        /// </summary>
        public static OverheadArmDiag ApplyMilltinaSupineHandsOverheadPalmsUp(
            Animator millAnim,
            SelfHandBreastRigController rig,
            SkinnedMeshRenderer millBodySmr,
            OverheadArmConfig cfg)
        {
            var diag = new OverheadArmDiag();
            if (millAnim == null || millAnim.avatar == null || !millAnim.avatar.isHuman) return diag;

            Transform head = millAnim.GetBoneTransform(HumanBodyBones.Head);
            Transform lUA  = millAnim.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            Transform rUA  = millAnim.GetBoneTransform(HumanBodyBones.RightUpperArm);
            Transform lLA  = millAnim.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            Transform rLA  = millAnim.GetBoneTransform(HumanBodyBones.RightLowerArm);
            Transform lHnd = millAnim.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHnd = millAnim.GetBoneTransform(HumanBodyBones.RightHand);
            if (head == null || lUA == null || rUA == null || lLA == null || rLA == null || lHnd == null || rHnd == null)
                return diag;

            var hph = new HumanPoseHandler(millAnim.avatar, millAnim.transform);
            var hp = new HumanPose();
            hph.GetHumanPose(ref hp);
            string[] mNames = HumanTrait.MuscleName;

            int mLShDU = -1, mRShDU = -1, mLShFB = -1, mRShFB = -1;
            int mLArmDU = -1, mRArmDU = -1, mLArmFB = -1, mRArmFB = -1, mLArmTw = -1, mRArmTw = -1;
            int mLForeSt = -1, mRForeSt = -1, mLForeTw = -1, mRForeTw = -1;
            int mLHndDU = -1, mRHndDU = -1, mLHndIO = -1, mRHndIO = -1;

            float fStretch = Mathf.Clamp(cfg.FingerRelaxCurl, -1f, 1f);
            for (int i = 0; i < mNames.Length && i < hp.muscles.Length; i++)
            {
                string mn = mNames[i];
                if (mn == "Left Shoulder Down-Up") mLShDU = i;
                else if (mn == "Right Shoulder Down-Up") mRShDU = i;
                else if (mn == "Left Shoulder Front-Back") mLShFB = i;
                else if (mn == "Right Shoulder Front-Back") mRShFB = i;
                else if (mn == "Left Arm Down-Up") mLArmDU = i;
                else if (mn == "Right Arm Down-Up") mRArmDU = i;
                else if (mn == "Left Arm Front-Back") mLArmFB = i;
                else if (mn == "Right Arm Front-Back") mRArmFB = i;
                else if (mn == "Left Arm Twist In-Out") mLArmTw = i;
                else if (mn == "Right Arm Twist In-Out") mRArmTw = i;
                else if (mn == "Left Forearm Stretch") mLForeSt = i;
                else if (mn == "Right Forearm Stretch") mRForeSt = i;
                else if (mn == "Left Forearm Twist In-Out") mLForeTw = i;
                else if (mn == "Right Forearm Twist In-Out") mRForeTw = i;
                else if (mn == "Left Hand Down-Up") mLHndDU = i;
                else if (mn == "Right Hand Down-Up") mRHndDU = i;
                else if (mn == "Left Hand In-Out") mLHndIO = i;
                else if (mn == "Right Hand In-Out") mRHndIO = i;
                else if (IsFingerMuscleName(mn))
                {
                    if (mn.Contains("Spread"))
                        hp.muscles[i] = mn.Contains("Thumb") ? 0.35f : 0.12f;
                    else if (mn.Contains("Thumb"))
                        hp.muscles[i] = 0.45f;
                    else if (mn.Contains("1 Stretched"))
                        hp.muscles[i] = fStretch;
                    else if (mn.Contains("2 Stretched"))
                        hp.muscles[i] = fStretch - 0.08f;
                    else if (mn.Contains("3 Stretched"))
                        hp.muscles[i] = fStretch + 0.05f;
                }
            }

            Vector3 headPos = head.position;
            diag.HeadWorld = headPos;
            float lSide = lUA.position.x >= headPos.x ? +1f : -1f;

            // Precollect arm/hand vertex indices on millBodySmr for exact floor grounding verification
            var armVertIdxs = new List<int>(1024);
            if (millBodySmr != null && millBodySmr.sharedMesh != null)
            {
                var lTree = new HashSet<Transform>(lUA.GetComponentsInChildren<Transform>(true));
                var rTree = new HashSet<Transform>(rUA.GetComponentsInChildren<Transform>(true));
                var armSet = new HashSet<int>();
                var bones = millBodySmr.bones;
                for (int bi = 0; bi < bones.Length; bi++)
                    if (bones[bi] != null && (lTree.Contains(bones[bi]) || rTree.Contains(bones[bi]))) armSet.Add(bi);
                var bws = millBodySmr.sharedMesh.boneWeights;
                for (int vi = 0; vi < bws.Length; vi++)
                {
                    var bw = bws[vi];
                    float w = (armSet.Contains(bw.boneIndex0) ? bw.weight0 : 0f) + (armSet.Contains(bw.boneIndex1) ? bw.weight1 : 0f) +
                              (armSet.Contains(bw.boneIndex2) ? bw.weight2 : 0f) + (armSet.Contains(bw.boneIndex3) ? bw.weight3 : 0f);
                    if (w >= 0.45f) armVertIdxs.Add(vi);
                }
            }

            Vector3 GetLivePalmIn(bool isLeft)
            {
                if (rig != null)
                    return isLeft ? rig.GetLeftPalmInnerNormalWorld() : rig.GetRightPalmInnerNormalWorld();
                Transform hnd = isLeft ? lHnd : rHnd;
                Transform iP = millAnim.GetBoneTransform(isLeft ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                Transform mP = millAnim.GetBoneTransform(isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                Transform lP = millAnim.GetBoneTransform(isLeft ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
                if (iP != null && mP != null && lP != null)
                {
                    Vector3 p = Vector3.Cross((mP.position - hnd.position).normalized, (lP.position - iP.position).normalized);
                    if (!isLeft) p = -p;
                    if (p.sqrMagnitude > 1e-5f) return p.normalized;
                }
                return Vector3.up;
            }

            Transform hips = millAnim.GetBoneTransform(HumanBodyBones.Hips);
            Vector3 savedHipsPos = hips != null ? hips.position : Vector3.zero;
            Quaternion savedHipsRot = hips != null ? hips.rotation : Quaternion.identity;

            void ApplySymArmMuscles(float shDU, float armDU, float armFB, float armTw, float foreSt, float foreTw)
            {
                if (mLShDU >= 0) hp.muscles[mLShDU] = shDU;
                if (mRShDU >= 0) hp.muscles[mRShDU] = shDU;
                if (mLShFB >= 0) hp.muscles[mLShFB] = 0.0f;
                if (mRShFB >= 0) hp.muscles[mRShFB] = 0.0f;
                if (mLArmDU >= 0) hp.muscles[mLArmDU] = armDU;
                if (mRArmDU >= 0) hp.muscles[mRArmDU] = armDU;
                if (mLArmFB >= 0) hp.muscles[mLArmFB] = armFB;
                if (mRArmFB >= 0) hp.muscles[mRArmFB] = armFB;
                if (mLArmTw >= 0) hp.muscles[mLArmTw] = armTw;
                if (mRArmTw >= 0) hp.muscles[mRArmTw] = armTw;
                if (mLForeSt >= 0) hp.muscles[mLForeSt] = foreSt;
                if (mRForeSt >= 0) hp.muscles[mRForeSt] = foreSt;
                if (mLForeTw >= 0) hp.muscles[mLForeTw] = foreTw;
                if (mRForeTw >= 0) hp.muscles[mRForeTw] = foreTw;
                if (mLHndDU >= 0) hp.muscles[mLHndDU] = 0.0f;
                if (mRHndDU >= 0) hp.muscles[mRHndDU] = 0.0f;
                if (mLHndIO >= 0) hp.muscles[mLHndIO] = 0.0f;
                if (mRHndIO >= 0) hp.muscles[mRHndIO] = 0.0f;
                hph.SetHumanPose(ref hp);
                // Lock Hips world transform so raising arms overhead NEVER shifts torso/breasts via HumanPose CoM!
                if (hips != null)
                {
                    hips.position = savedHipsPos;
                    hips.rotation = savedHipsRot;
                }
            }

            // Target overhead bent-elbow pose: hands framing above her head, palms facing UP (+Y),
            // elbows bent cleanly (~85 deg), ZERO elbow twist (ForearmTwist strictly within [-0.55..+0.55]!).
            float targetElbDeg = cfg.TargetElbowDeg > 10f ? cfg.TargetElbowDeg : 85.0f;
            float handTargetY = cfg.HandTargetY;
            Vector3 tgtLHand = new Vector3(headPos.x + lSide * cfg.HandOutX, handTargetY, headPos.z + cfg.HandZOffsetFromHead);

            // Solve strictly inside Unity Humanoid muscle space -> 100% anatomical 1-DOF elbow hinge, ZERO elbow twist!
            float bestShDU = 0.40f, bestArmDU = 0.42f, bestArmFB = 0.05f, bestArmTw = -0.65f, bestForeSt = -0.35f, bestForeTw = 0.45f;
            float EvalArmPoseCost(float shDU, float armDU, float armFB, float armTw, float foreSt, float foreTw)
            {
                ApplySymArmMuscles(shDU, armDU, armFB, armTw, foreSt, foreTw);
                Vector3 hpL = lHnd.position;
                Vector3 epL = lLA.position;
                Vector3 spL = lUA.position;
                float elbDeg = Vector3.Angle(spL - epL, hpL - epL);
                Vector3 palmL = GetLivePalmIn(true);
                float palmUp = Vector3.Dot(palmL, Vector3.up);

                // Hand target match (XZ overhead frame + gentle floor-clearance height)
                float dx = hpL.x - tgtLHand.x;
                float dz = hpL.z - tgtLHand.z;
                float dy = hpL.y - handTargetY;
                float posCost = Mathf.Sqrt(dx * dx + dz * dz) * 4.0f + Mathf.Abs(dy) * 5.0f;

                // Keep elbow naturally out to the side of her head and comfortably low near the floor (never sticking straight up!)
                float elbOutWant = headPos.x + lSide * (cfg.HandOutX + 0.11f);
                float elbOutErr = Mathf.Max(0f, (elbOutWant - epL.x) * lSide);
                float elbHighPen = Mathf.Max(0f, epL.y - (handTargetY + 0.055f)) * 7.0f;
                float elbLowPen = Mathf.Max(0f, (handTargetY - 0.005f) - epL.y) * 14.0f;

                // Keep hands strictly clear of head/hair
                float headClearPen = Mathf.Max(0f, 0.175f - Vector3.Distance(hpL, headPos)) * 12.0f;

                // Target clearly bent elbow (~85 deg) & palm facing UP (+Y)
                float elbCost = Mathf.Abs(elbDeg - targetElbDeg) * 0.018f;
                float palmCost = (1.0f - palmUp) * 3.8f;

                // Prefer minimal forearm twist AND comfortable shoulder twist (smooth armpit & smooth elbow!)
                float twistCost = (foreTw * foreTw) * 0.45f + Mathf.Max(0f, Mathf.Abs(armTw) - 0.65f) * 1.8f;

                return posCost + elbOutErr * 2.5f + elbHighPen + elbLowPen + headClearPen + elbCost + palmCost + twistCost;
            }

            // Coarse sign/quadrant probe over ArmTwist x ForearmTwist x ArmDU so exact anatomical sign is auto-discovered!
            float bestCost = float.MaxValue;
            float[] twSigns = { -0.75f, -0.45f, 0.0f, +0.45f, +0.75f };
            float[] ftVals  = { -0.50f, -0.25f, 0.0f, +0.25f, +0.50f };
            float[] duVals  = { 0.25f, 0.45f, 0.65f };
            for (int ia = 0; ia < duVals.Length; ia++)
            {
                for (int it = 0; it < twSigns.Length; it++)
                {
                    for (int ift = 0; ift < ftVals.Length; ift++)
                    {
                        float c = EvalArmPoseCost(bestShDU, duVals[ia], 0.05f, twSigns[it], -0.35f, ftVals[ift]);
                        if (c < bestCost)
                        {
                            bestCost = c;
                            bestArmDU = duVals[ia];
                            bestArmTw = twSigns[it];
                            bestForeTw = ftVals[ift];
                        }
                    }
                }
            }

            // 3-stage coordinate refinement across all 6 symmetric muscles (strictly bounded for zero elbow twist!)
            float[] steps = { 0.22f, 0.08f, 0.025f };
            for (int st = 0; st < steps.Length; st++)
            {
                float h = steps[st];
                for (int k = -2; k <= 2; k++)
                {
                    float v = Mathf.Clamp(bestArmDU + k * h, 0.05f, 0.85f);
                    float c = EvalArmPoseCost(bestShDU, v, bestArmFB, bestArmTw, bestForeSt, bestForeTw);
                    if (c < bestCost) { bestCost = c; bestArmDU = v; }
                }
                for (int k = -2; k <= 2; k++)
                {
                    float v = Mathf.Clamp(bestArmFB + k * h, -0.25f, 0.55f);
                    float c = EvalArmPoseCost(bestShDU, bestArmDU, v, bestArmTw, bestForeSt, bestForeTw);
                    if (c < bestCost) { bestCost = c; bestArmFB = v; }
                }
                for (int k = -2; k <= 2; k++)
                {
                    float v = Mathf.Clamp(bestArmTw + k * h, -0.78f, 0.78f);
                    float c = EvalArmPoseCost(bestShDU, bestArmDU, bestArmFB, v, bestForeSt, bestForeTw);
                    if (c < bestCost) { bestCost = c; bestArmTw = v; }
                }
                for (int k = -2; k <= 2; k++)
                {
                    float v = Mathf.Clamp(bestForeSt + k * h, -0.65f, 0.10f);
                    float c = EvalArmPoseCost(bestShDU, bestArmDU, bestArmFB, bestArmTw, v, bestForeTw);
                    if (c < bestCost) { bestCost = c; bestForeSt = v; }
                }
                for (int k = -2; k <= 2; k++)
                {
                    // Hard cap |ForearmTwist| <= 0.55 -> strictly eliminates elbow candy-wrapper twist!
                    float v = Mathf.Clamp(bestForeTw + k * h, -0.55f, 0.55f);
                    float c = EvalArmPoseCost(bestShDU, bestArmDU, bestArmFB, bestArmTw, bestForeSt, v);
                    if (c < bestCost) { bestCost = c; bestForeTw = v; }
                }
                for (int k = -2; k <= 2; k++)
                {
                    float v = Mathf.Clamp(bestShDU + k * h, 0.05f, 0.70f);
                    float c = EvalArmPoseCost(v, bestArmDU, bestArmFB, bestArmTw, bestForeSt, bestForeTw);
                    if (c < bestCost) { bestCost = c; bestShDU = v; }
                }
            }

            ApplySymArmMuscles(bestShDU, bestArmDU, bestArmFB, bestArmTw, bestForeSt, bestForeTw);

            // Floor-grounding pass: if any arm/hand vertex dips below MinFloorClearanceMeters, gently lift via ArmFB
            // (preserving exact 1-DOF bent elbow & zero twist!)
            float armMinY = 0f;
            var tmpM = new Mesh();
            try
            {
                for (int pass = 0; pass < 5; pass++)
                {
                    if (millBodySmr != null && armVertIdxs.Count > 0)
                    {
                        millBodySmr.BakeMesh(tmpM);
                        var vv = tmpM.vertices;
                        var l2w = millBodySmr.transform.localToWorldMatrix;
                        armMinY = float.MaxValue;
                        for (int k = 0; k < armVertIdxs.Count; k++)
                        {
                            float y = l2w.MultiplyPoint3x4(vv[armVertIdxs[k]]).y;
                            if (y < armMinY) armMinY = y;
                        }
                        if (armMinY < cfg.MinFloorClearanceMeters - 0.0005f)
                        {
                            float deficit = cfg.MinFloorClearanceMeters - armMinY;
                            bestArmFB = Mathf.Clamp(bestArmFB + Mathf.Max(0.025f, deficit * 3.0f), -0.25f, 0.65f);
                            ApplySymArmMuscles(bestShDU, bestArmDU, bestArmFB, bestArmTw, bestForeSt, bestForeTw);
                        }
                        else break;
                    }
                    else break;
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpM);
            }

            // Tiny optional gentle wrist roll (<= 14 deg max, NEVER touching LowerArm!) to finish PalmUpDot ~ 0.99
            void GentleWristPalmPolish(bool isLeft, Transform la, Transform hnd, out float palmUpDot, out float wBendDeg)
            {
                Vector3 foreDir = (hnd.position - la.position).normalized;
                Vector3 curP = GetLivePalmIn(isLeft);
                Vector3 cpProj = Vector3.ProjectOnPlane(curP, foreDir);
                Vector3 tpProj = Vector3.ProjectOnPlane(Vector3.up, foreDir);
                if (cpProj.sqrMagnitude > 1e-4f && tpProj.sqrMagnitude > 1e-4f)
                {
                    float rollDeg = Mathf.Clamp(Vector3.SignedAngle(cpProj.normalized, tpProj.normalized, foreDir), -14f, 14f);
                    hnd.rotation = Quaternion.AngleAxis(rollDeg, foreDir) * hnd.rotation;
                }
                palmUpDot = Vector3.Dot(GetLivePalmIn(isLeft), Vector3.up);
                Transform midP = millAnim.GetBoneTransform(isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                Vector3 fDir = midP != null ? (midP.position - hnd.position).normalized : foreDir;
                wBendDeg = Vector3.Angle(foreDir, fDir);
            }

            GentleWristPalmPolish(true, lLA, lHnd, out diag.LeftPalmUpDot, out diag.LeftWristBendDeg);
            GentleWristPalmPolish(false, rLA, rHnd, out diag.RightPalmUpDot, out diag.RightWristBendDeg);

            float lLen = Vector3.Distance(lUA.position, lLA.position) + Vector3.Distance(lLA.position, lHnd.position);
            float rLen = Vector3.Distance(rUA.position, rLA.position) + Vector3.Distance(rLA.position, rHnd.position);
            diag.LeftReachRatio = lLen > 1e-4f ? Vector3.Distance(lUA.position, lHnd.position) / lLen : 0f;
            diag.RightReachRatio = rLen > 1e-4f ? Vector3.Distance(rUA.position, rHnd.position) / rLen : 0f;
            diag.LeftElbowDeg = Vector3.Angle(lUA.position - lLA.position, lHnd.position - lLA.position);
            diag.RightElbowDeg = Vector3.Angle(rUA.position - rLA.position, rHnd.position - rLA.position);
            diag.ArmTwistMuscle = bestArmTw;
            diag.ForearmStretchMuscle = bestForeSt;
            diag.ForearmTwistMuscle = bestForeTw;

            diag.LeftShoulderWorld = lUA.position;
            diag.RightShoulderWorld = rUA.position;
            diag.LeftElbowWorld = lLA.position;
            diag.RightElbowWorld = rLA.position;
            diag.LeftHandWorld = lHnd.position;
            diag.RightHandWorld = rHnd.position;
            diag.ArmHandMinY = armMinY;
            diag.MinHandToHeadDistMm = Mathf.Min(
                Vector3.Distance(lHnd.position, headPos),
                Vector3.Distance(rHnd.position, headPos)) * 1000f;
            return diag;
        }

        public sealed class OverheadArmBoneSnapshot
        {
            public readonly Dictionary<HumanBodyBones, Quaternion> LocalRots = new Dictionary<HumanBodyBones, Quaternion>(40);
        }

        /// <summary>
        /// Captures the exact solved partner hands &amp; all 30 finger bones anchored in Milltina's live Breast_L/R
        /// local space so animated frames track the jiggling breasts with 0.00mm drift and ZERO discrete grid jitter!
        /// </summary>
        public sealed class BreastLockedHandSnapshot
        {
            public bool IsPartnerLeftOnMilltinaLeft;
            public Vector3 LeftHandPosInBreast;
            public Quaternion LeftHandRotInBreast;
            public Vector3 RightHandPosInBreast;
            public Quaternion RightHandRotInBreast;
            public readonly Dictionary<HumanBodyBones, Quaternion> FingerLocalRots = new Dictionary<HumanBodyBones, Quaternion>(32);
        }

        public BreastLockedHandSnapshot CaptureBreastLockedHandSnapshot(SoftBodyBreastController sb)
        {
            var snap = new BreastLockedHandSnapshot();
            if (PartnerAnimator == null || sb == null || sb.breastLeft == null || sb.breastRight == null) return snap;
            Transform lHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand);
            Transform rHand = PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand);
            if (lHand == null || rHand == null) return snap;

            snap.IsPartnerLeftOnMilltinaLeft = sb.breastLeft.position.x >= sb.breastRight.position.x;
            Transform bL = snap.IsPartnerLeftOnMilltinaLeft ? sb.breastLeft : sb.breastRight;
            Transform bR = snap.IsPartnerLeftOnMilltinaLeft ? sb.breastRight : sb.breastLeft;

            snap.LeftHandPosInBreast = bL.InverseTransformPoint(lHand.position);
            snap.LeftHandRotInBreast = Quaternion.Inverse(bL.rotation) * lHand.rotation;
            snap.RightHandPosInBreast = bR.InverseTransformPoint(rHand.position);
            snap.RightHandRotInBreast = Quaternion.Inverse(bR.rotation) * rHand.rotation;

            for (int i = 0; i < s_AllFingerBones.Length; i++)
            {
                var b = s_AllFingerBones[i];
                Transform t = PartnerAnimator.GetBoneTransform(b);
                if (t != null) snap.FingerLocalRots[b] = t.localRotation;
            }
            return snap;
        }

        public BreastGrabDiag ApplyBreastLockedHandPose(
            SoftBodyBreastController sb,
            BreastLockedHandSnapshot snap,
            Vector3 plugBaseWorld,
            Vector3 plugTipWorld,
            float plugRadiusMeters,
            BreastGrabConfig cfg,
            Vector3 extraLeftLiftWorld = default,
            Vector3 extraRightLiftWorld = default)
        {
            var diag = new BreastGrabDiag
            {
                HasPartnerFingers = _hasPartnerFingers,
                PartnerPalmHalfThickMm = 0.5f * (_lPalmHalfThick + _rPalmHalfThick) * 1000f,
                MinThumbPlugClearMm = 999f
            };
            if (PartnerAnimator == null || sb == null || snap == null || sb.breastLeft == null || sb.breastRight == null)
                return diag;

            Transform bL = snap.IsPartnerLeftOnMilltinaLeft ? sb.breastLeft : sb.breastRight;
            Transform bR = snap.IsPartnerLeftOnMilltinaLeft ? sb.breastRight : sb.breastLeft;

            void SolveLockedSide(
                bool isLeft, float sideSign, Transform breastRoot,
                Vector3 handPosInB, Quaternion handRotInB, Vector3 extraLiftW,
                Vector3 palmInLocal, Vector3 fingerLocal,
                out float reachR, out float elbDeg, out float wBendDeg, out float minPlugClrMm,
                out Vector3 handW, out Vector3 breastW)
            {
                reachR = 0f; elbDeg = 0f; wBendDeg = 0f; minPlugClrMm = 999f;
                handW = Vector3.zero; breastW = breastRoot.position;

                Transform shoulder = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftShoulder : HumanBodyBones.RightShoulder);
                Transform upperArm = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                Transform lowerArm = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                Transform hand     = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftHand     : HumanBodyBones.RightHand);
                Transform midP     = PartnerAnimator.GetBoneTransform(isLeft ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                if (upperArm == null || lowerArm == null || hand == null) return;

                Vector3 targetW = breastRoot.TransformPoint(handPosInB) + extraLiftW;
                Quaternion targetHRot = breastRoot.rotation * handRotInB;

                if (shoulder != null && cfg.ClavicleForwardAssist > 1e-3f)
                {
                    Vector3 curClavDir = (upperArm.position - shoulder.position).normalized;
                    Vector3 toTarget = (targetW - shoulder.position).normalized;
                    Vector3 desClavDir = Vector3.Slerp(curClavDir, toTarget, Mathf.Clamp(cfg.ClavicleForwardAssist, 0f, 0.55f)).normalized;
                    Quaternion clavDelta = Quaternion.FromToRotation(curClavDir, desClavDir);
                    float clavAng = Quaternion.Angle(Quaternion.identity, clavDelta);
                    if (clavAng > 18f) clavDelta = Quaternion.RotateTowards(Quaternion.identity, clavDelta, 18f);
                    shoulder.rotation = clavDelta * shoulder.rotation;
                }

                Vector3 S = upperArm.position;
                float l1 = Vector3.Distance(upperArm.position, lowerArm.position);
                float l2 = Vector3.Distance(lowerArm.position, hand.position);
                if (l1 < 1e-4f || l2 < 1e-4f) return;

                Vector3 toW = targetW - S;
                float rawDist = toW.magnitude;
                reachR = rawDist / (l1 + l2);
                float d = Mathf.Clamp(rawDist, Mathf.Abs(l1 - l2) + 0.02f, (l1 + l2) * 0.985f);
                Vector3 u = rawDist > 1e-5f ? (toW / rawDist) : Vector3.down;
                Vector3 W = S + u * d;

                Vector3 pole = new Vector3(sideSign * cfg.ElbowOutBias, cfg.ElbowUpBias, cfg.ElbowBackBias).normalized;
                Vector3 E = SolveElbowClearOfOwnLegs(isLeft, sideSign, S, W, l1, l2, pole);

                Vector3 curU = (lowerArm.position - upperArm.position).normalized;
                upperArm.rotation = Quaternion.FromToRotation(curU, (E - S).normalized) * upperArm.rotation;

                Vector3 curL = (hand.position - lowerArm.position).normalized;
                Vector3 fDir = (W - E).normalized;
                lowerArm.rotation = Quaternion.FromToRotation(curL, fDir) * lowerArm.rotation;
                elbDeg = Vector3.Angle(upperArm.position - lowerArm.position, hand.position - lowerArm.position);

                Vector3 targetPalmIn = (targetHRot * palmInLocal).normalized;
                Vector3 curPalmProj = Vector3.ProjectOnPlane(hand.TransformDirection(palmInLocal).normalized, fDir);
                Vector3 tgtPalmProj = Vector3.ProjectOnPlane(targetPalmIn, fDir);
                if (curPalmProj.sqrMagnitude > 1e-4f && tgtPalmProj.sqrMagnitude > 1e-4f)
                {
                    float rollDeg = Vector3.SignedAngle(curPalmProj.normalized, tgtPalmProj.normalized, fDir);
                    lowerArm.rotation = Quaternion.AngleAxis(rollDeg * 0.60f, fDir) * lowerArm.rotation;
                }

                hand.rotation = targetHRot;
                int start = isLeft ? 0 : 15;
                for (int i = start; i < start + 15; i++)
                {
                    var b = s_AllFingerBones[i];
                    Transform t = PartnerAnimator.GetBoneTransform(b);
                    if (t != null && snap.FingerLocalRots.TryGetValue(b, out Quaternion fq))
                        t.localRotation = fq;
                }

                Vector3 finalHandDir = midP != null ? (midP.position - hand.position).normalized : hand.TransformDirection(fingerLocal).normalized;
                wBendDeg = Vector3.Angle(fDir, finalHandDir);
                handW = hand.position;

                // Measure live fingertip/thumb clearance against moving GPZ plug
                HumanBodyBones[] chkBones = isLeft
                    ? new[] { HumanBodyBones.LeftThumbDistal, HumanBodyBones.LeftIndexDistal, HumanBodyBones.LeftMiddleDistal, HumanBodyBones.LeftRingDistal, HumanBodyBones.LeftLittleDistal }
                    : new[] { HumanBodyBones.RightThumbDistal, HumanBodyBones.RightIndexDistal, HumanBodyBones.RightMiddleDistal, HumanBodyBones.RightRingDistal, HumanBodyBones.RightLittleDistal };
                for (int ci = 0; ci < chkBones.Length; ci++)
                {
                    Transform td = PartnerAnimator.GetBoneTransform(chkBones[ci]);
                    if (td == null) continue;
                    if (_boneTipPadSkinLocal.TryGetValue(chkBones[ci], out Vector3[] pts) && pts != null && pts.Length > 0)
                    {
                        for (int pi = 0; pi < pts.Length; pi++)
                        {
                            float pc = (DistPointToSeg(td.TransformPoint(pts[pi]), plugBaseWorld, plugTipWorld) - plugRadiusMeters) * 1000f;
                            if (pc < minPlugClrMm) minPlugClrMm = pc;
                        }
                    }
                    else
                    {
                        float pc = (DistPointToSeg(td.position, plugBaseWorld, plugTipWorld) - plugRadiusMeters - cfg.FingerHalfThickMeters) * 1000f;
                        if (pc < minPlugClrMm) minPlugClrMm = pc;
                    }
                }
            }

            SolveLockedSide(true, +1f, bL, snap.LeftHandPosInBreast, snap.LeftHandRotInBreast, extraLeftLiftWorld, _lPalmInLocal, _lFingerLocal,
                out diag.LeftReachRatio, out diag.LeftElbowDeg, out diag.LeftWristBendDeg, out float lClr, out diag.LeftHandWorld, out diag.LeftBreastCenterWorld);
            SolveLockedSide(false, -1f, bR, snap.RightHandPosInBreast, snap.RightHandRotInBreast, extraRightLiftWorld, _rPalmInLocal, _rFingerLocal,
                out diag.RightReachRatio, out diag.RightElbowDeg, out diag.RightWristBendDeg, out float rClr, out _, out diag.RightBreastCenterWorld);
            diag.MinThumbPlugClearMm = Mathf.Min(lClr, rClr);
            return diag;
        }

        /// <summary>
        /// Evaluates the true 4-bone skinned BakeMesh minimum signed distance across every vertex of Partner's
        /// Left and Right hands + all 10 fingers against Milltina's live continuous breast+torso skin surface.
        /// </summary>
        public void MeasureSkinnedHandsMinSignedDist(
            GameObject milltinaGo,
            SoftBodyBreastController sb,
            SkinnedMeshRenderer explicitBodySmr,
            bool isPartnerLeftOnMilltinaLeft,
            out float leftMinSdM,
            out float rightMinSdM,
            out Vector3 leftOutDirW,
            out Vector3 rightOutDirW)
        {
            leftMinSdM = 0.01f;
            rightMinSdM = 0.01f;
            Transform lH = PartnerAnimator != null ? PartnerAnimator.GetBoneTransform(HumanBodyBones.LeftHand) : null;
            Transform rH = PartnerAnimator != null ? PartnerAnimator.GetBoneTransform(HumanBodyBones.RightHand) : null;
            leftOutDirW = lH != null ? -lH.TransformDirection(_lPalmInLocal).normalized : Vector3.up;
            rightOutDirW = rH != null ? -rH.TransformDirection(_rPalmInLocal).normalized : Vector3.up;

            if (PartnerRenderers == null || PartnerRenderers.Length == 0) return;
            if (!ExtractSupineBreastAndTorsoSkinSurface(
                    milltinaGo, sb, explicitBodySmr,
                    out _, out _, out _,
                    out Vector3[] skinL, out Vector3[] nrmL,
                    out Vector3[] skinR, out Vector3[] nrmR))
            {
                return;
            }

            Vector3[] pLeftSkinV = isPartnerLeftOnMilltinaLeft ? skinL : skinR;
            Vector3[] pLeftSkinN = isPartnerLeftOnMilltinaLeft ? nrmL : nrmR;
            Vector3[] pRightSkinV = isPartnerLeftOnMilltinaLeft ? skinR : skinL;
            Vector3[] pRightSkinN = isPartnerLeftOnMilltinaLeft ? nrmR : nrmL;

            float minL = float.MaxValue, minR = float.MaxValue;
            var tmpMesh = new Mesh();
            try
            {
                for (int ri = 0; ri < PartnerRenderers.Length; ri++)
                {
                    var s = PartnerRenderers[ri];
                    if (s == null || s.sharedMesh == null) continue;
                    var hlL = (_lHandAllVertsPerSmr != null && ri < _lHandAllVertsPerSmr.Length) ? _lHandAllVertsPerSmr[ri] : null;
                    var hlR = (_rHandAllVertsPerSmr != null && ri < _rHandAllVertsPerSmr.Length) ? _rHandAllVertsPerSmr[ri] : null;
                    if ((hlL == null || hlL.Count == 0) && (hlR == null || hlR.Count == 0)) continue;

                    s.BakeMesh(tmpMesh, true);
                    var vv = tmpMesh.vertices;
                    Matrix4x4 l2w = s.transform.localToWorldMatrix;

                    if (hlL != null)
                    {
                        for (int idx = 0; idx < hlL.Count; idx++)
                        {
                            int vi = hlL[idx];
                            if (vi < 0 || vi >= vv.Length) continue;
                            float sd = EvalSignedDistToSkinSurface(l2w.MultiplyPoint3x4(vv[vi]), pLeftSkinV, pLeftSkinN);
                            if (sd < minL) minL = sd;
                        }
                    }
                    if (hlR != null)
                    {
                        for (int idx = 0; idx < hlR.Count; idx++)
                        {
                            int vi = hlR[idx];
                            if (vi < 0 || vi >= vv.Length) continue;
                            float sd = EvalSignedDistToSkinSurface(l2w.MultiplyPoint3x4(vv[vi]), pRightSkinV, pRightSkinN);
                            if (sd < minR) minR = sd;
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tmpMesh);
            }

            leftMinSdM = minL < 1e5f ? minL : 0.01f;
            rightMinSdM = minR < 1e5f ? minR : 0.01f;
        }

        private static readonly HumanBodyBones[] s_OverheadSnapshotBones = new[]
        {
            HumanBodyBones.LeftShoulder, HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightShoulder, HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand
        };

        public static OverheadArmBoneSnapshot CaptureMilltinaOverheadBoneSnapshot(Animator millAnim)
        {
            var snap = new OverheadArmBoneSnapshot();
            if (millAnim == null) return snap;
            for (int i = 0; i < s_OverheadSnapshotBones.Length; i++)
            {
                var b = s_OverheadSnapshotBones[i];
                Transform t = millAnim.GetBoneTransform(b);
                if (t != null) snap.LocalRots[b] = t.localRotation;
            }
            for (int i = 0; i < s_AllFingerBones.Length; i++)
            {
                var b = s_AllFingerBones[i];
                Transform t = millAnim.GetBoneTransform(b);
                if (t != null) snap.LocalRots[b] = t.localRotation;
            }
            return snap;
        }

        public static void ApplyMilltinaOverheadBoneSnapshot(Animator millAnim, OverheadArmBoneSnapshot snap)
        {
            if (millAnim == null || snap == null) return;
            foreach (var kv in snap.LocalRots)
            {
                Transform t = millAnim.GetBoneTransform(kv.Key);
                if (t != null) t.localRotation = kv.Value;
            }
        }

        public void Dispose()
        {
            _handler?.Dispose();
            _handler = null;
        }
    }
}
